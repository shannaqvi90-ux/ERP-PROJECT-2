using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Modules.Numbering.Contracts;
using Erp.Testing;
using Npgsql;

namespace Erp.Modules.Contacts.Tests;

public sealed class ContactsFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}

/// <summary>The contacts API: organisations and people, validation in the caller's language, the
/// organisation a person belongs to, duplicates, archive and restore, the credit limit as money,
/// optimistic concurrency, permissions, and the workspace boundary.</summary>
public sealed class ContactTests(ContactsFixture fixture) : IClassFixture<ContactsFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);

    internal static Dictionary<string, object?> Organisation(string name, string? nameAr = null) => new()
    {
        ["kind"] = "organisation",
        ["nameEn"] = name,
        ["nameAr"] = nameAr ?? "",
        ["email"] = null,
        ["phone"] = null,
        ["country"] = "AE",
        ["defaultCurrency"] = "AED",
        ["tags"] = Array.Empty<string>(),
    };

    internal static Dictionary<string, object?> Person(string name, Guid? organisation = null) => new()
    {
        ["kind"] = "person",
        ["nameEn"] = name,
        ["nameAr"] = "",
        ["organisationId"] = organisation,
        ["country"] = "AE",
        ["defaultCurrency"] = "AED",
    };

    private static Dictionary<string, object?> With(Dictionary<string, object?> body, params (string Key, object? Value)[] changes)
    {
        var copy = new Dictionary<string, object?>(body);
        foreach (var (key, value) in changes)
        {
            copy[key] = value;
        }
        return copy;
    }

    private static Dictionary<string, object?> Editable(JsonElement contact)
    {
        var body = new Dictionary<string, object?>();
        foreach (var name in new[] { "kind", "code", "nameEn", "nameAr", "jobTitle", "email", "phone", "mobile", "website", "addressLine1", "addressLine2", "area", "city", "emirate", "poBox", "country", "addressAr", "tradeLicenceNumber", "taxRegistrationNumber", "defaultCurrency", "notes" })
        {
            body[name] = contact.GetProperty(name).ValueKind == JsonValueKind.Null ? null : contact.GetProperty(name).GetString();
        }
        body["organisationId"] = contact.GetProperty("organisationId").ValueKind == JsonValueKind.Null ? null : contact.GetProperty("organisationId").GetGuid();
        body["tags"] = contact.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray();
        if (contact.GetProperty("creditLimit") is { ValueKind: JsonValueKind.Object } limit)
        {
            body["creditLimitAmount"] = limit.GetProperty("amount").GetString();
            body["creditLimitCurrency"] = limit.GetProperty("currency").GetString();
            body["creditLimitExchangeRate"] = limit.GetProperty("exchangeRate").GetString();
        }
        body["version"] = contact.GetProperty("version").GetUInt32();
        return body;
    }

    internal static async Task<JsonElement> CreateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/contacts/contacts", body, Cancel);
        var text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Unique(string stem) => $"{stem} {Guid.NewGuid().ToString("N")[..8]}";

    [Fact]
    public async Task An_organisation_and_its_person_are_created_and_read_back_with_every_field()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var name = Unique("Horizon Steel Trading LLC");
        var organisation = await CreateAsync(admin, With(Organisation(name, "الأفق لتجارة الحديد ذ.م.م"),
            ("code", "T-ORG-1"), ("email", "  Accounts@Horizon.example "), ("phone", "+971 4 555 0100"), ("website", "www.horizon-steel.example"),
            ("addressLine1", "Warehouse 4"), ("area", "Al Quoz"), ("city", "Dubai"), ("emirate", "dubai"), ("poBox", "12345"), ("country", "ae"),
            ("tags", new[] { "Customer", " VIP ", "customer" }), ("tradeLicenceNumber", "DED-99"), ("taxRegistrationNumber", "١٠٠-١٢٣٤-٥٦٧٨-٩٠٠٣"),
            ("defaultCurrency", "aed"), ("creditLimitAmount", "250000.00"), ("notes", "Pays in 30 days.")));
        Assert.Equal("organisation", organisation.GetProperty("kind").GetString());
        Assert.Equal("T-ORG-1", organisation.GetProperty("code").GetString());
        Assert.Equal("Accounts@Horizon.example", organisation.GetProperty("email").GetString());
        Assert.Equal("https://www.horizon-steel.example", organisation.GetProperty("website").GetString());
        Assert.Equal("AE", organisation.GetProperty("country").GetString());
        Assert.Equal("AED", organisation.GetProperty("defaultCurrency").GetString());
        Assert.Equal(["Customer", "VIP"], organisation.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        // docs/compliance/vat-trn-format.md: Arabic-Indic digits become 0 to 9, dashes go.
        Assert.Equal("100123456789003", organisation.GetProperty("taxRegistrationNumber").GetString());
        var limit = organisation.GetProperty("creditLimit");
        Assert.Equal("250000.00", decimal.Parse(limit.GetProperty("amount").GetString()!, System.Globalization.CultureInfo.InvariantCulture).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("AED", limit.GetProperty("currency").GetString());
        Assert.Equal("AED", limit.GetProperty("baseCurrency").GetString());
        Assert.Equal(1m, decimal.Parse(limit.GetProperty("exchangeRate").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(organisation.GetProperty("isActive").GetBoolean());

        var person = await CreateAsync(admin, With(Person(Unique("Salem Rashid Al Shamsi"), organisation.GetProperty("id").GetGuid()),
            ("jobTitle", "Purchasing Manager"), ("mobile", "+971 50 555 0102")));
        Assert.Equal(name, person.GetProperty("organisationName").GetString());
        Assert.Equal("الأفق لتجارة الحديد ذ.م.م", person.GetProperty("organisationNameAr").GetString());
        Assert.Equal("Purchasing Manager", person.GetProperty("jobTitle").GetString());

        var read = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/{organisation.GetProperty("id").GetGuid()}", Cancel);
        Assert.Equal(1, read.GetProperty("peopleCount").GetInt32());
    }

    [Fact]
    public async Task Fields_are_refused_with_reasons_in_the_callers_language()
    {
        using var arabic = await Env.SignInAsync(Env.Email(Env.TenantA, "admin.ar"));
        var response = await arabic.PostAsJsonAsync("/api/contacts/contacts", With(Organisation(""),
            ("nameAr", " "), ("email", "not-an-email"), ("phone", "+971 50 123"), ("mobile", "abc"), ("website", "not a site"),
            ("emirate", "dubai"), ("country", "OM"), ("taxRegistrationNumber", "12345"), ("defaultCurrency", "XYZ"),
            ("creditLimitAmount", "10.005"), ("tags", Enumerable.Range(1, 11).Select(i => $"Tag {i}").ToArray()), ("code", "-bad")), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response)).GetProperty("errors");
        foreach (var field in new[] { "nameEn", "email", "phone", "mobile", "website", "emirate", "taxRegistrationNumber", "defaultCurrency", "tags", "code" })
        {
            Assert.True(errors.TryGetProperty(field, out var list), $"no error for {field}: {errors}");
            Assert.Matches("[؀-ۿ]", list[0].GetProperty("message").GetString()!);
        }

        // A credit limit with more decimals than its currency has is refused once the rest is valid.
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var decimals = await admin.PostAsJsonAsync("/api/contacts/contacts", With(Organisation(Unique("Decimals LLC")), ("creditLimitAmount", "10.005")), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, decimals.StatusCode);
        Assert.Equal("contactsAmountDecimals", (await Json(decimals)).GetProperty("errors").GetProperty("creditLimitAmount")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_person_belongs_only_to_an_active_organisation_of_the_workspace()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var organisation = await CreateAsync(admin, Organisation(Unique("Pearl Packaging LLC")));
        var person = await CreateAsync(admin, Person(Unique("Reem Haddad"), organisation.GetProperty("id").GetGuid()));

        async Task<string> RefusedAsync(object body, string field)
        {
            var response = await admin.PostAsJsonAsync("/api/contacts/contacts", body, Cancel);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await Json(response)).GetProperty("errors").GetProperty(field)[0].GetProperty("code").GetString()!;
        }

        Assert.Equal("contactsOrganisationNotOrganisation", await RefusedAsync(Person(Unique("Under a person"), person.GetProperty("id").GetGuid()), "organisationId"));
        Assert.Equal("contactsOrganisationUnknown", await RefusedAsync(Person(Unique("Nowhere"), Guid.CreateVersion7()), "organisationId"));
        // An organisation belongs to no other contact and has no job title: they are left empty.
        var nested = await CreateAsync(admin, With(Organisation(Unique("Nested LLC")), ("organisationId", organisation.GetProperty("id").GetGuid()), ("jobTitle", "Boss")));
        Assert.Equal(JsonValueKind.Null, nested.GetProperty("organisationId").ValueKind);
        Assert.Equal(JsonValueKind.Null, nested.GetProperty("jobTitle").ValueKind);

        // An organisation with people stays one.
        var asPerson = With(Editable(organisation), ("kind", "person"));
        var change = await admin.PutAsJsonAsync($"/api/contacts/contacts/{organisation.GetProperty("id").GetGuid()}", asPerson, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Equal("contactsOrganisationHasPeople", (await Json(change)).GetProperty("errors").GetProperty("kind")[0].GetProperty("code").GetString());

        // An archived organisation takes no new people; its people stay.
        var archived = await admin.PostAsync($"/api/contacts/contacts/{organisation.GetProperty("id").GetGuid()}/archive", null, Cancel);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        Assert.Equal("contactsOrganisationArchived", await RefusedAsync(Person(Unique("Late joiner"), organisation.GetProperty("id").GetGuid()), "organisationId"));
        var stays = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/{person.GetProperty("id").GetGuid()}", Cancel);
        var save = await admin.PutAsJsonAsync($"/api/contacts/contacts/{person.GetProperty("id").GetGuid()}", With(Editable(stays), ("jobTitle", "Accountant")), Cancel);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
    }

    [Fact]
    public async Task Archive_and_restore_keep_the_contact_and_the_list_filters_by_status()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var name = Unique("Coral Furniture Est.");
        var contact = await CreateAsync(admin, Organisation(name));
        var id = contact.GetProperty("id").GetGuid();
        var archived = await Json(await admin.PostAsync($"/api/contacts/contacts/{id}/archive", null, Cancel));
        Assert.False(archived.GetProperty("isActive").GetBoolean());
        var search = Uri.EscapeDataString(name);
        var active = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts?search={search}&filter={Uri.EscapeDataString("isActive eq true")}", Cancel);
        Assert.Equal(0, active.GetProperty("total").GetInt32());
        var all = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts?search={search}", Cancel);
        Assert.Equal(1, all.GetProperty("total").GetInt32());
        var restored = await Json(await admin.PostAsync($"/api/contacts/contacts/{id}/restore", null, Cancel));
        Assert.True(restored.GetProperty("isActive").GetBoolean());

        // The trail names who archived and restored it.
        await using var owner = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM audit.entries WHERE table_schema = 'contacts' AND table_name = 'contacts' AND record_id = @id AND action = 'update' AND changes ? 'is_active' AND actor_id IS NOT NULL", owner);
        command.Parameters.AddWithValue("id", id);
        Assert.Equal(2L, (long)(await command.ExecuteScalarAsync(Cancel))!);
    }

    [Fact]
    public async Task Contacts_are_never_deleted_by_the_application()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var contact = await CreateAsync(admin, Organisation(Unique("Kept LLC")));
        await using var app = await Env.OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync(Cancel);
        await using (var bind = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", app, transaction))
        {
            bind.Parameters.AddWithValue("t", Env.TenantA.Id.ToString());
            await bind.ExecuteNonQueryAsync(Cancel);
        }
        await using var delete = new NpgsqlCommand("DELETE FROM contacts.contacts WHERE id = @id", app, transaction);
        delete.Parameters.AddWithValue("id", contact.GetProperty("id").GetGuid());
        var refused = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync(Cancel));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Possible_duplicates_are_found_by_name_email_number_or_tax_number_however_they_were_typed()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var stem = Guid.NewGuid().ToString("N")[..6];
        var original = await CreateAsync(admin, With(Organisation($"Desert Rose Trading {stem} LLC", $"وردة الصحراء {stem} للتجارة"),
            ("email", $"sales.{stem}@desertrose.example"), ("phone", "+971 4 555 0177"), ("mobile", "+971 52 555 0178"), ("taxRegistrationNumber", $"1009{Random.Shared.NextInt64(0, 99_999_999_999):00000000000}")));
        var id = original.GetProperty("id").GetGuid();
        var trn = original.GetProperty("taxRegistrationNumber").GetString()!;

        async Task<IReadOnlyList<string>> MatchesAsync(string query)
        {
            var found = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/duplicates?{query}", Cancel);
            var hit = found.EnumerateArray().FirstOrDefault(d => d.GetProperty("id").GetGuid() == id);
            return hit.ValueKind == JsonValueKind.Undefined ? [] : hit.GetProperty("matches").EnumerateArray().Select(m => m.GetString()!).ToList();
        }

        Assert.Contains("name", await MatchesAsync($"sameName={Uri.EscapeDataString($"desert rose TRADING  {stem}, LLC.")}"));
        Assert.Contains("name", await MatchesAsync($"sameNameAr={Uri.EscapeDataString($"وردة الصحراء {stem} للتجاره")}"));
        Assert.Contains("email", await MatchesAsync($"sameEmail={Uri.EscapeDataString($"SALES.{stem}@DesertRose.example")}"));
        Assert.Contains("phone", await MatchesAsync($"samePhone={Uri.EscapeDataString("04 555 0177")}"));
        Assert.Contains("phone", await MatchesAsync($"sameMobile={Uri.EscapeDataString("00971525550178")}"));
        Assert.Contains("taxRegistrationNumber", await MatchesAsync($"sameTaxNumber={Uri.EscapeDataString(string.Join(" ", trn.Chunk(5).Select(c => new string(c))))}"));
        // The contact being changed is not its own duplicate.
        Assert.Empty(await MatchesAsync($"sameEmail={Uri.EscapeDataString($"sales.{stem}@desertrose.example")}&except={id}"));
        // Nothing typed, nothing found.
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/contacts/contacts/duplicates?sameName=ab", Cancel)).GetArrayLength());
    }

    [Fact]
    public async Task The_tag_choices_list_each_tag_of_the_workspace_once_and_never_another_workspaces()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var other = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        var stem = Guid.NewGuid().ToString("N")[..6];
        var mine = $"Zq{stem}";
        var theirs = $"Zr{stem}";
        await CreateAsync(admin, With(Organisation($"Tag Maker One {stem} LLC"), ("tags", new[] { mine, "shared " + stem })));
        await CreateAsync(admin, With(Organisation($"Tag Maker Two {stem} LLC"), ("tags", new[] { mine.ToUpperInvariant() })));
        await CreateAsync(other, With(Organisation($"Tag Maker Three {stem} LLC"), ("tags", new[] { theirs })));

        var choices = (await admin.GetFromJsonAsync<JsonElement>("/api/contacts/contacts/tags", Cancel)).EnumerateArray().Select(t => t.GetString()!).ToList();
        Assert.Single(choices, c => string.Equals(c, mine, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("shared " + stem, choices);
        Assert.DoesNotContain(theirs, choices);
        Assert.Equal(choices.Count, choices.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task Another_workspaces_contacts_are_neither_seen_nor_matched_nor_linked()
    {
        using var attacker = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var victim = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        var theirs = (await victim.GetFromJsonAsync<JsonElement>("/api/contacts/contacts?take=200&filter=" + Uri.EscapeDataString("kind eq 'organisation'"), Cancel))
            .GetProperty("items").EnumerateArray().First();
        var theirId = theirs.GetProperty("id").GetGuid();
        var theirName = theirs.GetProperty("nameEn").GetString()!;
        var before = await victim.GetStringAsync($"/api/contacts/contacts/{theirId}", Cancel);

        Assert.Equal(HttpStatusCode.NotFound, (await attacker.GetAsync($"/api/contacts/contacts/{theirId}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await attacker.PostAsync($"/api/contacts/contacts/{theirId}/archive", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await attacker.PostAsync($"/api/contacts/contacts/{theirId}/restore", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await attacker.PutAsJsonAsync($"/api/contacts/contacts/{theirId}", With(Organisation("Taken over LLC"), ("version", 1u)), Cancel)).StatusCode);
        var link = await attacker.PostAsJsonAsync("/api/contacts/contacts", Person("Spy", theirId), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, link.StatusCode);
        Assert.Equal("contactsOrganisationUnknown", (await Json(link)).GetProperty("errors").GetProperty("organisationId")[0].GetProperty("code").GetString());
        var duplicates = await attacker.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/duplicates?sameName={Uri.EscapeDataString(theirName)}&sameEmail={Uri.EscapeDataString(theirs.GetProperty("email").GetString() ?? "")}", Cancel);
        Assert.Equal(0, duplicates.GetArrayLength());
        var search = await attacker.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts?search={Uri.EscapeDataString(theirName)}", Cancel);
        Assert.Equal(0, search.GetProperty("total").GetInt32());
        Assert.Equal(before, await victim.GetStringAsync($"/api/contacts/contacts/{theirId}", Cancel));
    }

    [Fact]
    public async Task Each_action_needs_its_own_permission()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var contact = await CreateAsync(admin, Organisation(Unique("Union Plastics FZE")));
        var id = contact.GetProperty("id").GetGuid();
        using var viewer = await Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/contacts/contacts/{id}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/contacts/contacts/duplicates?sameName=Union", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/contacts/contacts", Organisation(Unique("Viewer LLC")), Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"/api/contacts/contacts/{id}", Editable(contact), Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/contacts/contacts/{id}/archive", null, Cancel)).StatusCode);
        using var nobody = await Env.SignInAsync(Env.Email(Env.TenantA, "noaccess"));
        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.GetAsync("/api/contacts/contacts", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.GetAsync($"/api/contacts/contacts/{id}", Cancel)).StatusCode);
    }

    [Fact]
    public async Task A_credit_limit_in_another_currency_keeps_the_rate_and_the_base_amount()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        // A currency the workspace has no rate for (the gate workspaces hold yen but record no yen rate): the rate must be typed.
        var missing = await admin.PostAsJsonAsync("/api/contacts/contacts", With(Organisation(Unique("Import Partner Ltd")), ("defaultCurrency", "JPY"), ("creditLimitAmount", "1000")), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("contactsRateRequired", (await Json(missing)).GetProperty("errors").GetProperty("creditLimitExchangeRate")[0].GetProperty("code").GetString());

        // p16 round 4: a currency with a recorded rate needs none typed: the workspace's latest rate is used and kept.
        var rated = await CreateAsync(admin, With(Organisation(Unique("Rated Partner Ltd")), ("defaultCurrency", "USD"), ("creditLimitAmount", "1000.00")));
        var ratedLimit = rated.GetProperty("creditLimit");
        var usedRate = decimal.Parse(ratedLimit.GetProperty("exchangeRate").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(usedRate > 0m, $"rate {usedRate}");
        Assert.Equal(Math.Round(1000.00m * usedRate, 2, MidpointRounding.AwayFromZero), decimal.Parse(ratedLimit.GetProperty("baseAmount").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("AED", ratedLimit.GetProperty("baseCurrency").GetString());
        // The rate is the one the currency module applies to the dollar today (its own lookup, in the workspace's time zone).
        var applies = await admin.GetFromJsonAsync<JsonElement>("/api/currency/rates/lookup?currency=USD", Cancel);
        var appliedRate = applies.GetProperty("rate");
        Assert.Equal(appliedRate.ValueKind == JsonValueKind.String ? decimal.Parse(appliedRate.GetString()!, System.Globalization.CultureInfo.InvariantCulture) : appliedRate.GetDecimal(), usedRate);

        var contact = await CreateAsync(admin, With(Organisation(Unique("Import Partner Ltd")), ("defaultCurrency", "USD"), ("creditLimitAmount", "1000.05"), ("creditLimitExchangeRate", "3.6725")));
        var limit = contact.GetProperty("creditLimit");
        Assert.Equal("USD", limit.GetProperty("currency").GetString());
        Assert.Equal(3.6725m, decimal.Parse(limit.GetProperty("exchangeRate").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        // 1000.05 × 3.6725 = 3672.683625, rounded once half away from zero to fils.
        Assert.Equal(3672.68m, decimal.Parse(limit.GetProperty("baseAmount").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("AED", limit.GetProperty("baseCurrency").GetString());

        // Saved again unchanged, the limit keeps its rate; cleared, it is gone (no limit, not zero).
        var body = Editable(contact);
        body.Remove("creditLimitExchangeRate");
        var same = await Json(await admin.PutAsJsonAsync($"/api/contacts/contacts/{contact.GetProperty("id").GetGuid()}", body, Cancel));
        Assert.Equal(3.6725m, decimal.Parse(same.GetProperty("creditLimit").GetProperty("exchangeRate").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        var cleared = Editable(same);
        cleared["creditLimitAmount"] = null;
        cleared["creditLimitExchangeRate"] = null;
        var none = await Json(await admin.PutAsJsonAsync($"/api/contacts/contacts/{contact.GetProperty("id").GetGuid()}", cleared, Cancel));
        Assert.Equal(JsonValueKind.Null, none.GetProperty("creditLimit").ValueKind);
    }

    [Fact]
    public async Task A_change_made_on_an_old_version_is_refused()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var contact = await CreateAsync(admin, Organisation(Unique("Palm Logistics LLC")));
        var id = contact.GetProperty("id").GetGuid();
        var first = await admin.PutAsJsonAsync($"/api/contacts/contacts/{id}", With(Editable(contact), ("city", "Dubai")), Cancel);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var stale = await admin.PutAsJsonAsync($"/api/contacts/contacts/{id}", With(Editable(contact), ("city", "Sharjah")), Cancel);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var reference = await admin.PostAsJsonAsync("/api/contacts/contacts", With(Organisation(Unique("Same ref LLC")), ("code", "T-DUP-REF")), Cancel);
        Assert.Equal(HttpStatusCode.Created, reference.StatusCode);
        var taken = await admin.PostAsJsonAsync("/api/contacts/contacts", With(Organisation(Unique("Same ref LLC")), ("code", "T-DUP-REF")), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Equal("contactsCodeTaken", (await Json(taken)).GetProperty("errors").GetProperty("code")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_list_searches_names_in_both_scripts_numbers_e_mail_and_initials_and_names_each_persons_organisation()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var stem = Guid.NewGuid().ToString("N")[..6];
        var organisation = await CreateAsync(admin, Organisation($"Sahara Textiles {stem} LLC", $"الصحراء للمنسوجات {stem}"));
        var person = await CreateAsync(admin, With(Person($"Zainab Qx{stem} Darwish", organisation.GetProperty("id").GetGuid()),
            ("nameAr", $"زينب {stem} درويش"), ("email", $"zainab.{stem}@sahara.example"), ("mobile", "+971 56 555 0199")));
        var id = person.GetProperty("id").GetGuid();

        async Task<JsonElement> FirstAsync(string search)
        {
            var page = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts?search={Uri.EscapeDataString(search)}", Cancel);
            Assert.True(page.GetProperty("items").EnumerateArray().Any(r => r.GetProperty("id").GetGuid() == id), $"'{search}' did not find the person");
            return page.GetProperty("items").EnumerateArray().First(r => r.GetProperty("id").GetGuid() == id);
        }

        var row = await FirstAsync($"zainab qx{stem}");
        Assert.Equal($"Sahara Textiles {stem} LLC", row.GetProperty("organisationName").GetString());
        await FirstAsync($"زينب {stem}");
        await FirstAsync($"zainab.{stem}@");
        await FirstAsync("555 0199");
        var definition = await admin.GetFromJsonAsync<JsonElement>("/api/lists/contacts.contacts/definition", Cancel);
        Assert.Equal("nameEn", definition.GetProperty("defaultSort").GetString());
    }

    [Fact]
    public async Task The_list_prints_and_a_contact_card_prints_in_both_languages()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var contact = await CreateAsync(admin, With(Organisation(Unique("Crescent Auto Spare Parts LLC"), "الهلال لقطع غيار السيارات"), ("creditLimitAmount", "1000.00")));
        foreach (var language in new[] { "en", "ar" })
        {
            var card = await admin.GetAsync($"/api/reports/run/contacts.contactCard?contact={contact.GetProperty("id").GetGuid()}&format=pdf&language={language}", Cancel);
            Assert.True(card.StatusCode == HttpStatusCode.OK, $"{language}: {(int)card.StatusCode} {await card.Content.ReadAsStringAsync(Cancel)}");
            Assert.Equal("application/pdf", card.Content.Headers.ContentType?.MediaType);
        }
        var csv = await admin.GetAsync($"/api/reports/lists/contacts.contacts?format=csv&language=en&search={Uri.EscapeDataString("Crescent Auto")}", Cancel);
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("Crescent Auto Spare Parts", await csv.Content.ReadAsStringAsync(Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_english_list_export_names_a_contact_that_has_only_an_arabic_name_and_writes_phone_numbers_as_they_are()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var arabic = "مؤسسة النخيل " + new string(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('ا' + (c % 20))).ToArray());
        var contact = new Dictionary<string, object?>(Organisation("", arabic)) { ["phone"] = "+971 4 555 0142", ["mobile"] = "+971 50 555 0142" };
        await CreateAsync(admin, contact);
        // The list's own columns (the phone is one of them), then the mobile number asked for by name.
        foreach (var (columns, number) in new[] { ("", "+971 4 555 0142"), ("&columns=nameEn,phone,mobile", "+971 50 555 0142") })
        {
            var csv = await admin.GetAsync($"/api/reports/lists/contacts.contacts?format=csv&language=en&search={Uri.EscapeDataString(arabic)}{columns}", Cancel);
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            var text = await csv.Content.ReadAsStringAsync(Cancel);
            Assert.Contains(arabic, text, StringComparison.Ordinal);
            Assert.Contains(number, text, StringComparison.Ordinal);
            Assert.DoesNotContain("'+971", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Each_gate_workspace_is_seeded_with_its_own_named_and_generated_contacts()
    {
        foreach (var tenant in new[] { Env.TenantA, Env.TenantB })
        {
            using var admin = await Env.SignInAsync(Env.Email(tenant, "admin"));
            var page = await admin.GetFromJsonAsync<JsonElement>("/api/contacts/contacts?take=1", Cancel);
            Assert.True(page.GetProperty("total").GetInt32() >= tenant.Volume, $"{tenant.Code}: {page.GetProperty("total").GetInt32()} contacts");
            var falcon = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts?search={Uri.EscapeDataString("Falcon Building Materials")}", Cancel);
            var row = falcon.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "C-DEMO-1");
            if (tenant.Canary is { } canary)
            {
                Assert.Contains(canary, row.GetProperty("nameEn").GetString(), StringComparison.Ordinal);
            }
        }
    }

    /// <summary>The workspace's contact sequence as the Document numbering screen lists it (one for every
    /// company): its pattern, the number the next contact gets, and its version.</summary>
    private sealed record Series(Guid Id, string Prefix, string Suffix, int Padding, string Reset, bool Gapless, string NextNumber, long NextValue, uint Version)
    {
        /// <summary>The counter value inside a reference this pattern printed today.</summary>
        public long ValueOf(string? code)
        {
            Assert.NotNull(code);
            var (prefix, suffix) = NumberPattern.Affixes(Prefix, Suffix, Today(), null);
            var value = NumberPattern.ValueIn(code, prefix, suffix, Padding);
            Assert.True(value is not null, $"'{code}' is not a number of the contact sequence {Prefix} (padding {Padding}) {Suffix}");
            return value!.Value;
        }

        /// <summary>The reference this pattern prints today for <paramref name="value"/>.</summary>
        public string Number(long value) => NumberPattern.Format(Prefix, Suffix, Padding, Today(), null, value);
    }

    /// <summary>Today in the gate workspaces' time zone (they name none, so Asia/Dubai).</summary>
    private static DateOnly Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai")).DateTime);

    private static async Task<Series> SeriesAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<JsonElement>("/api/numbering/sequences?take=200", Cancel);
        var row = page.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("documentType").GetString() == "contacts.contact");
        Assert.Equal("workspace", row.GetProperty("scope").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("companyId").ValueKind);
        return new Series(row.GetProperty("id").GetGuid(), row.GetProperty("prefix").GetString()!, row.GetProperty("suffix").GetString()!, row.GetProperty("padding").GetInt32(),
            row.GetProperty("reset").GetString()!, row.GetProperty("gapless").GetBoolean(), row.GetProperty("nextNumber").GetString()!, row.GetProperty("nextValue").GetInt64(),
            row.GetProperty("version").GetUInt32());
    }

    /// <summary>Changes the contact sequence's pattern on the Document numbering API, as an administrator
    /// does on its screen; returns the answer.</summary>
    private static async Task<HttpResponseMessage> PatternAsync(HttpClient admin, Series series, string prefix, string suffix, int padding) =>
        await admin.PutAsJsonAsync($"/api/numbering/sequences/{series.Id}", new Dictionary<string, object?>
        {
            ["prefix"] = prefix, ["suffix"] = suffix, ["padding"] = padding, ["reset"] = series.Reset, ["gapless"] = series.Gapless,
            ["perBranch"] = false, ["nextValue"] = null, ["version"] = series.Version,
        }, Cancel);

    private static async Task<Guid> WorkingCompanyAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/tenancy/workplace", Cancel)).GetProperty("companyId").GetGuid();

    private static async Task WorkInAsync(HttpClient client, Guid company)
    {
        using var put = await client.PutAsJsonAsync("/api/tenancy/workplace", new { companyId = company }, Cancel);
        Assert.True(put.IsSuccessStatusCode, $"{(int)put.StatusCode} {await put.Content.ReadAsStringAsync(Cancel)}");
        Assert.Equal(company, await WorkingCompanyAsync(client));
    }

    private async Task<long> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var db = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, db);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return Convert.ToInt64(await command.ExecuteScalarAsync(Cancel), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task A_new_contact_without_a_reference_gets_the_next_number_of_the_workspace_and_a_typed_one_is_kept()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var first = await CreateAsync(admin, Organisation(Unique("Numbered one")));
        var second = await CreateAsync(admin, Organisation(Unique("Numbered two")));
        var a = first.GetProperty("code").GetString();
        var b = second.GetProperty("code").GetString();
        var series = await SeriesAsync(admin);
        Assert.Equal(series.ValueOf(a) + 1, series.ValueOf(b));
        var typed = await CreateAsync(admin, With(Organisation(Unique("Typed reference")), ("code", Unique("TYPED").Replace(' ', '-'))));
        Assert.StartsWith("TYPED-", typed.GetProperty("code").GetString(), StringComparison.Ordinal);
        // A saved change leaves the reference as it is.
        var edit = Editable(first);
        edit["jobTitle"] = null;
        edit["notes"] = "changed";
        using var put = await admin.PutAsJsonAsync($"/api/contacts/contacts/{first.GetProperty("id").GetGuid()}", edit, Cancel);
        Assert.Equal(a, (await Json(put)).GetProperty("code").GetString());
    }

    /// <summary>The r3 fault (each company had its own CT- sequence while a reference is unique in the whole
    /// workspace) and the r4 one (an in-module counter made from the references contacts hold, so a cleared
    /// reference was given again): references come from the one sequence document numbering keeps for the
    /// whole workspace, whichever company the user works in, and each number is recorded with its contact.</summary>
    [Fact]
    public async Task Every_company_of_the_workspace_numbers_new_contacts_from_the_workspace_sequence_and_each_number_is_recorded_with_its_contact()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var home = await WorkingCompanyAsync(admin);
        var companies = (await admin.GetFromJsonAsync<JsonElement>("/api/tenancy/workplace", Cancel)).GetProperty("companies").EnumerateArray()
            .Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.True(companies.Count >= 2, $"the gate workspace has {companies.Count} companies");
        var companyIssuedBefore = await ScalarAsync("SELECT count(*) FROM numbering.issued_numbers WHERE document_type LIKE 'contacts%'");
        var created = new List<(Guid Id, string Code)>();
        try
        {
            foreach (var company in companies.Append(home))
            {
                await WorkInAsync(admin, company);
                var contact = await CreateAsync(admin, Organisation(Unique("Numbered in a company")));
                var code = contact.GetProperty("code").GetString();
                Assert.False(string.IsNullOrEmpty(code), $"a contact created in company {company} was saved without a reference");
                created.Add((contact.GetProperty("id").GetGuid(), code!));
            }
        }
        finally
        {
            await WorkInAsync(admin, home);
        }
        var series = await SeriesAsync(admin);
        for (var i = 1; i < created.Count; i++)
        {
            Assert.Equal(series.ValueOf(created[i - 1].Code) + 1, series.ValueOf(created[i].Code));
        }
        // The Document numbering screen's next number is the one after the last reference given.
        Assert.Equal(series.Number(series.ValueOf(created[^1].Code) + 1), series.NextNumber);
        // Each number is recorded once in the workspace's sequence, with the contact it went to; no company
        // sequence numbers contacts.
        foreach (var (id, code) in created)
        {
            Assert.Equal(1, await ScalarAsync(
                "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND document_type = 'contacts.contact' AND number = @n AND source_id = @id",
                ("t", Env.TenantA.Id), ("n", code), ("id", id)));
        }
        Assert.Equal(companyIssuedBefore, await ScalarAsync("SELECT count(*) FROM numbering.issued_numbers WHERE document_type LIKE 'contacts%'"));
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM numbering.sequences WHERE document_type LIKE 'contacts%'"));
        Assert.Equal(created.Count, await ScalarAsync("SELECT count(*) FROM contacts.contacts WHERE code = ANY(@codes)", ("codes", created.Select(c => c.Code).ToArray())));
    }

    [Fact]
    public async Task Contacts_created_at_the_same_time_get_different_consecutive_references()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var tasks = Enumerable.Range(0, 8).Select(i => CreateAsync(admin, Organisation(Unique($"Concurrent {i}")))).ToList();
        var codes = (await Task.WhenAll(tasks)).Select(c => c.GetProperty("code").GetString()).ToList();
        var series = await SeriesAsync(admin);
        var numbers = codes.Select(series.ValueOf).Order().ToList();
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        Assert.Equal(numbers[0] + numbers.Count - 1, numbers[^1]);
    }

    /// <summary>The r4 critic's repro: a contact's reference changed (or cleared) after it was given, and the
    /// next new contact got the same number, so two contacts carried it in the audit trail.</summary>
    [Fact]
    public async Task A_reference_changed_or_cleared_after_it_was_given_is_never_given_to_another_contact()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var given = new List<string>();
        foreach (var replacement in new[] { Unique("VIP-REUSE").Replace(' ', '-'), null })
        {
            var first = await CreateAsync(admin, Organisation(Unique("Reuse probe first")));
            var code = first.GetProperty("code").GetString()!;
            given.Add(code);
            var edit = Editable(first);
            edit["code"] = replacement;
            using var put = await admin.PutAsJsonAsync($"/api/contacts/contacts/{first.GetProperty("id").GetGuid()}", edit, Cancel);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.NotEqual(code, (await Json(put)).GetProperty("code").GetString());
            var second = await CreateAsync(admin, Organisation(Unique("Reuse probe second")));
            var next = second.GetProperty("code").GetString()!;
            given.Add(next);
            var series = await SeriesAsync(admin);
            Assert.NotEqual(code, next);
            Assert.Equal(series.ValueOf(code) + 1, series.ValueOf(next));
        }
        // No reference was ever inserted for two different contacts.
        Assert.Equal(0, await ScalarAsync(
            "SELECT count(*) FROM (SELECT record_code FROM audit.entries WHERE table_schema = 'contacts' AND table_name = 'contacts' AND action = 'insert' AND record_code = ANY(@codes) GROUP BY record_code HAVING count(DISTINCT record_id) > 1) twice",
            ("codes", given.ToArray())));
    }

    /// <summary>A typed reference never moves the sequence (r4: one typed in the automatic form did, and a
    /// typed CT-999999999999999999 stopped automatic references for the whole workspace). When the sequence
    /// reaches a number a contact already holds, that number is recorded as that contact's and passed over.</summary>
    [Fact]
    public async Task A_typed_reference_never_moves_the_sequence_and_a_number_a_contact_already_holds_is_passed_over()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var series = await SeriesAsync(admin);
        var next = series.NextValue;
        var ahead = await CreateAsync(admin, With(Organisation(Unique("Typed ahead")), ("code", series.Number(next + 1))));
        var highest = await CreateAsync(admin, With(Organisation(Unique("Typed highest")), ("code", series.Number(NumberPattern.MaxValue))));
        Assert.Equal(series.NextNumber, (await SeriesAsync(admin)).NextNumber);
        var first = await CreateAsync(admin, Organisation(Unique("After typed one")));
        Assert.Equal(series.Number(next), first.GetProperty("code").GetString());
        var second = await CreateAsync(admin, Organisation(Unique("After typed two")));
        Assert.Equal(series.Number(next + 2), second.GetProperty("code").GetString());
        Assert.Equal(series.Number(next + 3), (await SeriesAsync(admin)).NextNumber);
        // The passed-over number is recorded as the typed contact's, never as the contact being saved.
        Assert.Equal(1, await ScalarAsync(
            "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND document_type = 'contacts.contact' AND number = @n AND source_id = @id",
            ("t", Env.TenantA.Id), ("n", series.Number(next + 1)), ("id", ahead.GetProperty("id").GetGuid())));
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM contacts.contacts WHERE code = @n", ("n", series.Number(next + 1))));
        Assert.Equal(series.Number(NumberPattern.MaxValue), highest.GetProperty("code").GetString());
    }

    /// <summary>The preview on the Document numbering screen is the reference the next contact gets, and a
    /// format the workspace chooses there (CUS- and the year, five digits) is the one new contacts get.</summary>
    [Fact]
    public async Task The_document_numbering_preview_is_the_next_contacts_reference_and_a_format_chosen_there_is_used()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var before = await SeriesAsync(admin);
        Assert.Equal(before.NextNumber, (await CreateAsync(admin, Organisation(Unique("Preview agrees")))).GetProperty("code").GetString());
        var series = await SeriesAsync(admin);
        using (var changed = await PatternAsync(admin, series, "CUS-{YYYY}-", series.Suffix, 5))
        {
            Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Cancel));
        }
        try
        {
            var custom = await SeriesAsync(admin);
            Assert.StartsWith($"CUS-{Today().Year}-", custom.NextNumber, StringComparison.Ordinal);
            Assert.Equal(series.NextValue, custom.NextValue);
            var contact = await CreateAsync(admin, Organisation(Unique("Customer format")));
            Assert.Equal(custom.NextNumber, contact.GetProperty("code").GetString());
            Assert.Equal(custom.Number(custom.NextValue + 1), (await SeriesAsync(admin)).NextNumber);
        }
        finally
        {
            using var back = await PatternAsync(admin, await SeriesAsync(admin), before.Prefix, before.Suffix, before.Padding);
            Assert.True(back.StatusCode == HttpStatusCode.OK, await back.Content.ReadAsStringAsync(Cancel));
        }
    }

    /// <summary>Document numbering lets a prefix hold '#', which a contact's reference may not: the save is
    /// refused on the reference with the number named, in English and Arabic, nothing is saved and no number
    /// is used up; a typed reference is still accepted.</summary>
    [Fact]
    public async Task A_sequence_format_a_reference_cannot_hold_is_refused_on_the_reference_in_both_languages_and_nothing_is_saved()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var before = await SeriesAsync(admin);
        using (var changed = await PatternAsync(admin, before, "#CT-", before.Suffix, before.Padding))
        {
            Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Cancel));
        }
        try
        {
            var unfit = await SeriesAsync(admin);
            var name = Unique("Unfit sequence");
            using var arabic = await Env.SignInAsync(Env.Email(Env.TenantA, "admin.ar"));
            foreach (var (client, text) in new[] { (admin, "cannot hold"), (arabic, "لا يصلح مرجعًا") })
            {
                using var refused = await client.PostAsJsonAsync("/api/contacts/contacts", Organisation(name), Cancel);
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                var error = (await Json(refused)).GetProperty("errors").GetProperty("code")[0];
                Assert.Equal("contactsCodeSequenceUnfit", error.GetProperty("code").GetString());
                Assert.Contains(text, error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.Contains(unfit.NextNumber, error.GetProperty("message").GetString(), StringComparison.Ordinal);
            }
            Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM contacts.contacts WHERE name_en = @n", ("n", name)));
            Assert.Equal(unfit.NextNumber, (await SeriesAsync(admin)).NextNumber);
            await CreateAsync(admin, With(Organisation(Unique("Typed when unfit")), ("code", Unique("HAND").Replace(' ', '-'))));
        }
        finally
        {
            using var back = await PatternAsync(admin, await SeriesAsync(admin), before.Prefix, before.Suffix, before.Padding);
            Assert.True(back.StatusCode == HttpStatusCode.OK, await back.Content.ReadAsStringAsync(Cancel));
        }
        Assert.Equal(before.NextNumber, (await CreateAsync(admin, Organisation(Unique("After unfit")))).GetProperty("code").GetString());
    }
}
