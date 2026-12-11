using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Gates.Tests.G1;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2, who may change a contact's status (round 2's gate backlog row 16). The generic write-set gate
/// (<see cref="WriteSets"/>) sends restore at an active contact, which writes nothing, and never
/// sends an edit at an archived one. This gate does what it does not: as a user holding exactly
/// contacts.contacts.update it edits an active and an archived contact (the status must not move, the
/// audit trail must show no is_active change, and the edit's writes must stay inside the reviewed
/// write set of that permission) and is refused archive and restore with nothing written; as a user
/// holding exactly contacts.contacts.archive it archives and restores (only is_active may change,
/// inside the reviewed write set) and is refused an edit and a create with nothing written.
/// </summary>
public sealed class ContactsWriteSetTests(ContactsWriteSetFixture fixture) : IClassFixture<ContactsWriteSetFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_editor_cannot_change_a_contacts_status_and_an_archiver_changes_nothing_else()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var editor = await UserHoldingAsync(admin, "cws.editor", ["contacts.contacts.update"]);
        using var archiver = await UserHoldingAsync(admin, "cws.archiver", ["contacts.contacts.archive"]);
        var reviewed = WriteSets.Load();
        var problems = new List<string>();

        var active = await CreateAsync(admin, "Write set active " + Guid.NewGuid().ToString("N")[..8]);
        var archived = await CreateAsync(admin, "Write set archived " + Guid.NewGuid().ToString("N")[..8]);
        using (var archiveIt = await admin.PostAsync($"/api/contacts/contacts/{archived}/archive", null, Cancel))
        {
            Assert.Equal(HttpStatusCode.OK, archiveIt.StatusCode);
        }

        // The editor edits an active and an archived contact: accepted or refused, the status never moves.
        foreach (var (id, expectActive, label) in new[] { (active, true, "an active contact"), (archived, false, "an archived contact") })
        {
            var body = await EditableAsync(admin, id);
            body["notes"] = "edited by the write-set gate " + label;
            var before = await LastAuditIdAsync();
            using var put = await editor.PutAsJsonAsync($"/api/contacts/contacts/{id}", body, Cancel);
            if (put.StatusCode != HttpStatusCode.OK)
            {
                problems.Add($"PUT {label} as contacts.contacts.update answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync(Cancel)}");
            }
            foreach (var write in await WritesSinceAsync(before))
            {
                if (write.Table == "contacts.contacts" && write.Columns.Contains("is_active"))
                {
                    problems.Add($"PUT {label} as contacts.contacts.update changed is_active ({write})");
                }
                if (!reviewed.Any(l => l.Covers("contacts.contacts.update", write) || l.Covers("*", write)))
                {
                    problems.Add($"PUT {label} as contacts.contacts.update wrote {write}, outside its reviewed write set");
                }
            }
            if (await IsActiveAsync(admin, id) != expectActive)
            {
                problems.Add($"PUT {label} as contacts.contacts.update left the contact {(expectActive ? "archived" : "active")}");
            }
        }

        // The editor may not archive or restore; nothing is written.
        foreach (var (id, action) in new[] { (active, "archive"), (archived, "restore") })
        {
            var before = await LastAuditIdAsync();
            using var response = await editor.PostAsync($"/api/contacts/contacts/{id}/{action}", null, Cancel);
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                problems.Add($"POST {action} as contacts.contacts.update answered {(int)response.StatusCode}, not 403");
            }
            if ((await WritesSinceAsync(before)).Any(w => w.Table == "contacts.contacts"))
            {
                problems.Add($"POST {action} as contacts.contacts.update was refused but wrote to contacts.contacts");
            }
        }

        // The archiver changes the status alone, both ways, and nothing else.
        foreach (var (id, action, expectActive) in new[] { (active, "archive", false), (archived, "restore", true), (active, "restore", true) })
        {
            var before = await LastAuditIdAsync();
            using var response = await archiver.PostAsync($"/api/contacts/contacts/{id}/{action}", null, Cancel);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                problems.Add($"POST {action} as contacts.contacts.archive answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Cancel)}");
                continue;
            }
            foreach (var write in await WritesSinceAsync(before))
            {
                if (write.Table == "contacts.contacts" && write.Columns.Any(c => c != "is_active"))
                {
                    problems.Add($"POST {action} as contacts.contacts.archive changed more than the status ({write})");
                }
                if (!reviewed.Any(l => l.Covers("contacts.contacts.archive", write) || l.Covers("*", write)))
                {
                    problems.Add($"POST {action} as contacts.contacts.archive wrote {write}, outside its reviewed write set");
                }
            }
            if (await IsActiveAsync(admin, id) != expectActive)
            {
                problems.Add($"POST {action} as contacts.contacts.archive did not leave the contact {(expectActive ? "active" : "archived")}");
            }
        }

        // A creator: the new contact, and its automatic reference from the workspace's contact sequence in
        // document numbering (p16 round 5): that one sequence's counter moves on (next_value, last_issued and
        // last_issued_at alone) and the number is recorded once, with the created contact as its source.
        // Nothing else is written: no company's sequence, no other workspace sequence, no other record.
        // The caller works in a company, as the generic gate's callers do not, so this is reviewed here.
        {
            using var creator = await UserHoldingAsync(admin, "cws.creator", ["contacts.contacts.create"]);
            var before = await LastAuditIdAsync();
            using var post = await creator.PostAsJsonAsync("/api/contacts/contacts", NewBody("Write set created " + Guid.NewGuid().ToString("N")[..8]), Cancel);
            if (post.StatusCode != HttpStatusCode.Created)
            {
                problems.Add($"POST as contacts.contacts.create answered {(int)post.StatusCode}: {await post.Content.ReadAsStringAsync(Cancel)}");
            }
            else
            {
                var created = await post.Content.ReadFromJsonAsync<JsonElement>(Cancel);
                var id = created.GetProperty("id").GetGuid();
                var code = created.GetProperty("code").GetString();
                if (string.IsNullOrEmpty(code))
                {
                    problems.Add("POST as contacts.contacts.create saved a contact without its automatic reference");
                }
                await using var owner = await Env.OpenAdminAsync();
                var sequence = await DbCatalog.ScalarAsync<Guid>(owner,
                    "SELECT id FROM numbering.workspace_sequences WHERE tenant_id = @t AND document_type = 'contacts.contact'", ("t", Env.TenantA.Id));
                var counters = (await DbCatalog.ReadAsync(owner, "SELECT id FROM numbering.workspace_counters WHERE sequence_id = @s", r => r.GetGuid(0), ("s", sequence))).ToHashSet();
                var records = await DbCatalog.ReadAsync(owner,
                    "SELECT number, source_id FROM numbering.workspace_issued_numbers WHERE sequence_id = @s AND number = @n",
                    r => (Number: r.GetString(0), Source: r.IsDBNull(1) ? (Guid?)null : r.GetGuid(1)), ("s", sequence), ("n", code ?? ""));
                if (records.Count != 1 || records[0].Source != id)
                {
                    problems.Add($"the reference {code} is not recorded once in the contact sequence with the created contact {id} as its source ({records.Count} records)");
                }
                var writes = await DbCatalog.ReadAsync(owner,
                    "SELECT table_schema || '.' || table_name, action, record_id, ARRAY(SELECT jsonb_object_keys(changes) ORDER BY 1) FROM audit.entries WHERE id > @after AND table_schema = 'numbering' ORDER BY id",
                    r => (Table: r.GetString(0), Action: r.GetString(1), Record: r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), Columns: r.GetFieldValue<string[]>(3)), ("after", before));
                foreach (var write in writes)
                {
                    var allowed = (write.Table, write.Action) switch
                    {
                        ("numbering.workspace_counters", "insert") => write.Record is { } made && counters.Contains(made),
                        ("numbering.workspace_counters", "update") => write.Record is { } moved && counters.Contains(moved) && write.Columns.All(c => c is "next_value" or "last_issued" or "last_issued_at"),
                        ("numbering.workspace_issued_numbers", "insert") => true,
                        _ => false,
                    };
                    if (!allowed)
                    {
                        problems.Add($"POST as contacts.contacts.create wrote {write.Action} {write.Table} ({string.Join(", ", write.Columns)}) on {write.Record}, not the contact sequence's own counter or issued numbers");
                    }
                }
                if (writes.Count(w => w.Table == "numbering.workspace_issued_numbers") != 1)
                {
                    problems.Add($"POST as contacts.contacts.create recorded {writes.Count(w => w.Table == "numbering.workspace_issued_numbers")} issued numbers, not exactly its own reference");
                }
            }
            // Every other write against the reviewed write set. The numbering rows are judged above, record by
            // record, as NumberingWriteSetTests judges the sequences' own (the generic gate sends a reference
            // with every create, so it never takes a number and cannot hold a line of the reviewed file to them).
            foreach (var write in await WritesSinceAsync(before))
            {
                if (post.StatusCode == HttpStatusCode.Created && write.Table is "numbering.workspace_counters" or "numbering.workspace_issued_numbers")
                {
                    continue;
                }
                if (!reviewed.Any(l => l.Covers("contacts.contacts.create", write) || l.Covers("*", write)))
                {
                    problems.Add($"POST as contacts.contacts.create wrote {write}, outside its reviewed write set");
                }
            }
        }

        // The archiver may not edit or create; nothing is written.
        {
            var body = await EditableAsync(admin, active);
            body["notes"] = "edited by an archiver";
            var before = await LastAuditIdAsync();
            using var put = await archiver.PutAsJsonAsync($"/api/contacts/contacts/{active}", body, Cancel);
            using var post = await archiver.PostAsJsonAsync("/api/contacts/contacts", NewBody("Write set refused " + Guid.NewGuid().ToString("N")[..8]), Cancel);
            if (put.StatusCode != HttpStatusCode.Forbidden || post.StatusCode != HttpStatusCode.Forbidden)
            {
                problems.Add($"PUT and POST as contacts.contacts.archive answered {(int)put.StatusCode} and {(int)post.StatusCode}, not 403");
            }
            if ((await WritesSinceAsync(before)).Any(w => w.Table == "contacts.contacts"))
            {
                problems.Add("a refused edit or create as contacts.contacts.archive wrote to contacts.contacts");
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static Dictionary<string, object?> NewBody(string name) => new()
    {
        ["kind"] = "organisation", ["nameEn"] = name, ["nameAr"] = "", ["email"] = null, ["phone"] = null,
        ["country"] = "AE", ["defaultCurrency"] = "AED", ["tags"] = Array.Empty<string>(),
    };

    private static async Task<Guid> CreateAsync(HttpClient admin, string name)
    {
        using var response = await admin.PostAsJsonAsync("/api/contacts/contacts", NewBody(name), Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancel));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
    }

    private static async Task<bool> IsActiveAsync(HttpClient admin, Guid id) =>
        (await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/{id}", Cancel)).GetProperty("isActive").GetBoolean();

    private static async Task<Dictionary<string, object?>> EditableAsync(HttpClient admin, Guid id)
    {
        var contact = await admin.GetFromJsonAsync<JsonElement>($"/api/contacts/contacts/{id}", Cancel);
        var body = new Dictionary<string, object?>();
        foreach (var name in new[] { "kind", "code", "nameEn", "nameAr", "jobTitle", "email", "phone", "mobile", "website", "addressLine1", "addressLine2", "area", "city", "emirate", "poBox", "country", "addressAr", "tradeLicenceNumber", "taxRegistrationNumber", "defaultCurrency", "notes" })
        {
            body[name] = contact.GetProperty(name).ValueKind == JsonValueKind.Null ? null : contact.GetProperty(name).GetString();
        }
        body["organisationId"] = contact.GetProperty("organisationId").ValueKind == JsonValueKind.Null ? null : contact.GetProperty("organisationId").GetGuid();
        body["tags"] = contact.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray();
        body["version"] = contact.GetProperty("version").GetUInt32();
        return body;
    }

    private async Task<HttpClient> UserHoldingAsync(HttpClient admin, string local, string[] permissions)
    {
        using var role = await admin.PostAsJsonAsync("/api/identity/roles", new { nameEn = $"Role {local}", nameAr = $"دور {local}", permissions }, Cancel);
        Assert.True(role.StatusCode == HttpStatusCode.Created, await role.Content.ReadAsStringAsync(Cancel));
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
        using var user = await admin.PostAsJsonAsync("/api/identity/users", new
        {
            email = $"{local}@{Env.TenantA.EmailDomain}", displayName = local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false,
            roleIds = new[] { roleId },
        }, Cancel);
        Assert.True(user.StatusCode == HttpStatusCode.Created, await user.Content.ReadAsStringAsync(Cancel));
        var userId = (await user.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
        var access = await admin.GetFromJsonAsync<JsonObject>($"/api/tenancy/access/{userId}", Cancel) ?? [];
        var options = (access["options"] as JsonArray ?? []).ToList();
        var given = options.Select(o => new { companyId = o!["id"]!.GetValue<Guid>(), allBranches = true, branchIds = Array.Empty<Guid>() });
        using var put = await admin.PutAsJsonAsync($"/api/tenancy/access/{userId}", new { companies = given, version = access["version"]?.GetValue<uint>() }, Cancel);
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync(Cancel));
        return await Env.SignInAsync($"{local}@{Env.TenantA.EmailDomain}");
    }

    private async Task<long> LastAuditIdAsync()
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ScalarAsync<long>(owner, "SELECT COALESCE(max(id), 0) FROM audit.entries");
    }

    private async Task<List<WriteSets.Write>> WritesSinceAsync(long after)
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ReadAsync(owner,
            "SELECT id, table_schema || '.' || table_name, action, ARRAY(SELECT jsonb_object_keys(changes) ORDER BY 1) FROM audit.entries WHERE id > @after ORDER BY id",
            r => new WriteSets.Write(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetFieldValue<string[]>(3)), ("after", after));
    }
}

/// <summary>Its own environment: the gate changes contacts of tenant A.</summary>
public sealed class ContactsWriteSetFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}
