using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2, what contacts.contacts.update lets a request write through the attachments endpoints. The generic
/// write-set gate (<see cref="WriteSets"/>) cannot reach them: the record an upload names in {id} is a
/// contact, made by another module's endpoint, and a delete needs a file that exists, so POST and DELETE under
/// /api/attachments/ are listed in tests/Gates/write-set-unexercised.txt. This gate sends both itself, as a user holding exactly the
/// permission the endpoint declares: the audit trail must show one new
/// attachments.files row for an upload and the removal of that row for a delete, and nothing else (no
/// change to the contact), and users holding every other contacts permission, or only the read one,
/// must be refused with nothing written.
/// </summary>
public sealed partial class AttachmentsWriteSetTests(AttachmentsWriteSetFixture fixture) : IClassFixture<AttachmentsWriteSetFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private static readonly byte[] Pdf = "%PDF-1.4\n% write set\n%%EOF\n"u8.ToArray();

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid contact, string name)
    {
        var content = new ByteArrayContent(Pdf);
        content.Headers.Add("X-File-Name", Uri.EscapeDataString(name));
        return await client.PostAsync($"/api/attachments/contacts.contacts/{contact}/files", content);
    }

    private async Task<Guid> ContactAsync(HttpClient admin)
    {
        using var created = await admin.PostAsJsonAsync("/api/contacts/contacts", new
        {
            kind = "organisation", nameEn = $"Write set files {Guid.NewGuid():N}", nameAr = "", country = "AE", defaultCurrency = "AED", tags = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Attaching_and_deleting_a_file_write_only_the_file_row()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var writer = await UserHoldingAsync(admin, "aws.writer", ["contacts.contacts.update"]);
        var contact = await ContactAsync(admin);

        var before = await LastAuditIdAsync();
        using var uploaded = await UploadAsync(writer, contact, "write-set.pdf");
        var text = await uploaded.Content.ReadAsStringAsync();
        Assert.True(uploaded.StatusCode == HttpStatusCode.Created, text);
        var file = JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
        var added = await WritesSinceAsync(before);
        Assert.Equal([("attachments.files", "insert", (Guid?)file)], added.Select(w => (w.Table, w.Action, w.Record)));
        Assert.DoesNotContain(added.Single().Columns, c => c is "storage_key");
        Assert.Contains("name", added.Single().Columns);

        before = await LastAuditIdAsync();
        using var removed = await writer.DeleteAsync($"/api/attachments/contacts.contacts/files/{file}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal([("attachments.files", "delete", (Guid?)file)], (await WritesSinceAsync(before)).Select(w => (w.Table, w.Action, w.Record)));
    }

    [Fact]
    public async Task Only_the_permission_that_changes_the_record_attaches_or_deletes_and_only_the_one_that_reads_it_lists_or_downloads()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var contact = await ContactAsync(admin);
        using var seeded = await UploadAsync(admin, contact, "seeded.pdf");
        var file = (await seeded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var others = new[] { "contacts.contacts.read", "contacts.contacts.create", "contacts.contacts.archive" };
        var before = await LastAuditIdAsync();
        foreach (var held in others)
        {
            using var user = await UserHoldingAsync(admin, $"aws.{held.Replace('.', '-')}", [held]);
            using var add = await UploadAsync(user, contact, "refused.pdf");
            Assert.True(add.StatusCode == HttpStatusCode.Forbidden, $"{held}: attaching got {(int)add.StatusCode}");
            using var delete = await user.DeleteAsync($"/api/attachments/contacts.contacts/files/{file}");
            Assert.True(delete.StatusCode == HttpStatusCode.Forbidden, $"{held}: deleting got {(int)delete.StatusCode}");
            using var list = await user.GetAsync($"/api/attachments/contacts.contacts/{contact}/files");
            using var content = await user.GetAsync($"/api/attachments/contacts.contacts/files/{file}/content");
            var mayRead = held == "contacts.contacts.read";
            Assert.True(mayRead == list.IsSuccessStatusCode, $"{held}: listing got {(int)list.StatusCode}");
            Assert.True(mayRead == content.IsSuccessStatusCode, $"{held}: downloading got {(int)content.StatusCode}");
        }
        Assert.DoesNotContain(await WritesSinceAsync(before), w => w.Table.StartsWith("attachments.", StringComparison.Ordinal));
    }

    public static TheoryData<string, string, string> OtherKinds => new()
    {
        { "tenancy.companies", "/api/tenancy/companies", "tenancy.companies.update" },
        { "tenancy.branches", "/api/tenancy/branches", "tenancy.branches.update" },
        { "identity.users", "/api/identity/users", "identity.users.update" },
        { "identity.roles", "/api/identity/roles", "identity.roles.update" },
        { "currency.currencies", "/api/currency/currencies", "currency.currencies.update" },
        { "numbering.sequences", "/api/numbering/sequences", "numbering.sequences.update" },
    };

    /// <summary>The other kinds of record that take files (round 4): the generic gate cannot name their records in {id} either (the
    /// records are made by other modules, or seeded), so each is listed in write-set-unexercised.txt and judged here: a user holding
    /// exactly the kind's update permission attaches and deletes one file and writes that one row and nothing else; the kind's
    /// read permission alone is refused with nothing written.</summary>
    [Theory]
    [MemberData(nameof(OtherKinds))]
    public async Task Attaching_and_deleting_a_file_of_any_other_kind_write_only_the_file_row(string kind, string listPath, string update)
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var local = "aws." + kind.Replace('.', '-');
        var record = await RecordWithinReachAsync(admin, kind, listPath, update, local);
        using var writer = await UserHoldingAsync(admin, local + ".w", [update]);
        using var reader = await UserHoldingAsync(admin, local + ".r", [kind + ".read"]);

        var before = await LastAuditIdAsync();
        var content = new ByteArrayContent(Pdf);
        content.Headers.Add("X-File-Name", Uri.EscapeDataString("write-set.pdf"));
        using var uploaded = await writer.PostAsync($"/api/attachments/{kind}/{record}/files", content);
        var text = await uploaded.Content.ReadAsStringAsync();
        Assert.True(uploaded.StatusCode == HttpStatusCode.Created, $"{kind}: {text}");
        var file = JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
        Assert.Equal([("attachments.files", "insert", (Guid?)file)], (await WritesSinceAsync(before)).Select(w => (w.Table, w.Action, w.Record)));

        before = await LastAuditIdAsync();
        using var removed = await writer.DeleteAsync($"/api/attachments/{kind}/files/{file}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal([("attachments.files", "delete", (Guid?)file)], (await WritesSinceAsync(before)).Select(w => (w.Table, w.Action, w.Record)));

        using var seeded = await admin.PostAsync($"/api/attachments/{kind}/{record}/files", Copy());
        var kept = (await seeded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        before = await LastAuditIdAsync();
        var refused = new ByteArrayContent(Pdf);
        refused.Headers.Add("X-File-Name", "refused.pdf");
        using var add = await reader.PostAsync($"/api/attachments/{kind}/{record}/files", refused);
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        using var delete = await reader.DeleteAsync($"/api/attachments/{kind}/files/{kept}");
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        using var listed = await reader.GetAsync($"/api/attachments/{kind}/{record}/files");
        Assert.True(listed.IsSuccessStatusCode, $"{kind}: the reader's listing got {(int)listed.StatusCode}");
        Assert.Empty(await WritesSinceAsync(before));
    }

    /// <summary>The record the writer attaches to: the first of the list, except for users and roles, whose own record rules refuse a
    /// holder of exactly the update permission on anyone or any role granting more than that (p03 round 15, critic p11 round 5): a
    /// user holding no role, and a role granting only the update permission, are within that holder's reach.</summary>
    private async Task<Guid> RecordWithinReachAsync(HttpClient admin, string kind, string listPath, string update, string local) => kind switch
    {
        "identity.users" => await CreateAsync(admin, "/api/identity/users", new
        {
            email = $"{local}.target@{Env.TenantA.EmailDomain}", displayName = local + " target", language = "en", password = ErpTestEnvironment.Password,
            mustChangePassword = false, roleIds = Array.Empty<Guid>(),
        }),
        "identity.roles" => await CreateAsync(admin, "/api/identity/roles", new { nameEn = $"Target {local}", nameAr = $"هدف {local}", permissions = new[] { update } }),
        _ => (await admin.GetFromJsonAsync<JsonElement>($"{listPath}?take=1")).GetProperty("items")[0].GetProperty("id").GetGuid(),
    };

    private static ByteArrayContent Copy()
    {
        var copy = new ByteArrayContent(Pdf);
        copy.Headers.Add("X-File-Name", Uri.EscapeDataString("kept.pdf"));
        return copy;
    }

    private async Task<HttpClient> UserHoldingAsync(HttpClient admin, string local, string[] permissions)
    {
        using var role = await admin.PostAsJsonAsync("/api/identity/roles", new { nameEn = $"Role {local}", nameAr = $"دور {local}", permissions });
        Assert.True(role.StatusCode == HttpStatusCode.Created, await role.Content.ReadAsStringAsync());
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var user = await admin.PostAsJsonAsync("/api/identity/users", new
        {
            email = $"{local}@{Env.TenantA.EmailDomain}", displayName = local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false,
            roleIds = new[] { roleId },
        });
        Assert.True(user.StatusCode == HttpStatusCode.Created, await user.Content.ReadAsStringAsync());
        var userId = (await user.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var access = await admin.GetFromJsonAsync<JsonElement>($"/api/tenancy/access/{userId}");
        var given = access.GetProperty("options").EnumerateArray()
            .Select(o => new { companyId = o.GetProperty("id").GetGuid(), allBranches = true, branchIds = Array.Empty<Guid>() }).ToList();
        using var put = await admin.PutAsJsonAsync($"/api/tenancy/access/{userId}", new { companies = given, version = access.GetProperty("version").GetUInt32() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        return await Env.SignInAsync($"{local}@{Env.TenantA.EmailDomain}");
    }

    private async Task<long> LastAuditIdAsync()
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ScalarAsync<long>(owner, "SELECT COALESCE(max(id), 0) FROM audit.entries");
    }

    private async Task<List<(string Table, string Action, Guid? Record, string[] Columns)>> WritesSinceAsync(long after)
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ReadAsync(owner,
            "SELECT table_schema || '.' || table_name, action, record_id, ARRAY(SELECT jsonb_object_keys(changes) ORDER BY 1) FROM audit.entries WHERE id > @after ORDER BY id",
            r => (r.GetString(0), r.GetString(1), r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), r.GetFieldValue<string[]>(3)), ("after", after));
    }
}

/// <summary>Its own environment: the gate writes files of tenant A.</summary>
public sealed class AttachmentsWriteSetFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}
