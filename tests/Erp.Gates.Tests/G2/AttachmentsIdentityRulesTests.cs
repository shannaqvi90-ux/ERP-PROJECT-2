using System.Net.Http.Json;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2 for files of users and roles (critic p11 round 5, a real permission fault): a file is part of its record
/// (docs/decisions/p11-attachments-record-write-rules.md), so it is added and deleted only where identity's own record rules let
/// the caller change the record (docs/decisions/p03-identity-file-write-rules.md). A clerk holding identity.users.update and
/// identity.roles.update in every company is refused a change of the Administrator's account (<c>identity.userBeyondOwn</c>),
/// of the Administrator system role (<c>identity.systemRole</c>) and of the seeded Company manager role
/// (<c>identity.roleBeyondOwn</c>) by the records' own PUT; the same clerk is refused adding and deleting their files with the
/// same code, the administrator's file stays, nothing is written, and the list says canChange=false. Each refusal has its
/// allowed control: a user and a role within the clerk's own grants, and the clerk's own account.
/// The same environment as <see cref="AttachmentsWriteSetTests"/> (tenant A's files only).
/// </summary>
public sealed partial class AttachmentsWriteSetTests
{
    private static readonly Kind IdentityUsers = new("identity.users", "/api/identity/users");
    private static readonly Kind IdentityRoles = new("identity.roles", "/api/identity/roles");

    private static readonly string[] IdentityClerk = ["identity.users.read", "identity.users.update", "identity.roles.read", "identity.roles.update"];

    [Fact]
    public async Task Files_of_users_and_roles_follow_identitys_own_record_rules()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var clerk = await UserHoldingAsync(admin, "aws.identity.clerk", IdentityClerk);
        var session = await admin.GetFromJsonAsync<JsonElement>("/api/auth/session");
        var administrator = session.GetProperty("user").GetProperty("id").GetGuid();
        var clerkId = (await clerk.GetFromJsonAsync<JsonElement>("/api/auth/session")).GetProperty("user").GetProperty("id").GetGuid();
        var roles = (await admin.GetFromJsonAsync<JsonElement>("/api/identity/roles?take=200")).GetProperty("items").EnumerateArray().ToList();
        var systemRole = roles.Single(r => r.GetProperty("isSystem").GetBoolean()).GetProperty("id").GetGuid();
        var companyManager = roles.Single(r => r.GetProperty("nameEn").GetString()!.Contains("Company manager", StringComparison.Ordinal)).GetProperty("id").GetGuid();
        // A user holding the Company manager role in every company: more than the clerk holds.
        var manager = await CreateAsync(admin, "/api/identity/users", new
        {
            email = $"aws.identity.manager@{Env.TenantA.EmailDomain}", displayName = "Files manager", language = "en", password = ErpTestEnvironment.Password,
            mustChangePassword = false, roleIds = new[] { companyManager },
        });
        // Within the clerk's own grants: a role granting only what the clerk holds, a user holding it, and a user holding no role.
        var within = await CreateAsync(admin, "/api/identity/roles", new { nameEn = "Files clerk peer", nameAr = "نظير كاتب الملفات", permissions = new[] { "identity.users.read", "identity.roles.read" } });
        var peer = await CreateAsync(admin, "/api/identity/users", new
        {
            email = $"aws.identity.peer@{Env.TenantA.EmailDomain}", displayName = "Files peer", language = "en", password = ErpTestEnvironment.Password,
            mustChangePassword = false, roleIds = new[] { within },
        });
        var plain = await CreateAsync(admin, "/api/identity/users", new
        {
            email = $"aws.identity.plain@{Env.TenantA.EmailDomain}", displayName = "Files plain", language = "en", password = ErpTestEnvironment.Password,
            mustChangePassword = false, roleIds = Array.Empty<Guid>(),
        });

        // Not blind: the records' own PUT refuses the clerk with the codes the files must answer.
        await ExpectRecordRefusalAsync(clerk, $"/api/identity/users/{administrator}", "identity.userBeyondOwn");
        await ExpectRecordRefusalAsync(clerk, $"/api/identity/roles/{systemRole}", "identity.systemRole");
        await ExpectRecordRefusalAsync(clerk, $"/api/identity/roles/{companyManager}", "identity.roleBeyondOwn");

        var problems = new List<string>();
        var checks = 0;
        var refused = new (Kind Kind, Guid Record, string Code, string What)[]
        {
            (IdentityUsers, administrator, "identity.userBeyondOwn", "the Administrator's account"),
            (IdentityUsers, manager, "identity.userBeyondOwn", "a user holding the Company manager role"),
            (IdentityRoles, systemRole, "identity.systemRole", "the Administrator system role"),
            (IdentityRoles, companyManager, "identity.roleBeyondOwn", "the Company manager role"),
        };
        var kept = new List<Guid>();
        foreach (var (kind, record, code, _) in refused)
        {
            // Nobody adds a file to a system role (the second test), so its kept file is the one the seed put there.
            kept.Add(code == "identity.systemRole" ? await SeededFileAsync(admin, kind, record) : await AdminUploadAsync(admin, kind, record));
        }
        var before = await LastAuditIdAsync();
        for (var i = 0; i < refused.Length; i++)
        {
            var (kind, record, code, what) = refused[i];
            checks += await ExpectRefusedAsync(clerk, kind, record, kept[i], code, $"{what}, clerk holding identity.users.update and identity.roles.update everywhere", problems);
        }
        if ((await WritesSinceAsync(before)).Any(w => w.Table.StartsWith("attachments.", StringComparison.Ordinal)))
        {
            problems.Add("a refused file write on a user or role wrote an attachments row");
        }
        for (var i = 0; i < refused.Length; i++)
        {
            if (!await StillThereAsync(admin, refused[i].Kind, refused[i].Record, kept[i]))
            {
                problems.Add($"{refused[i].What}: the administrator's file is gone after the clerk's refused delete");
            }
        }

        // The controls: what the clerk may change, the clerk changes the files of.
        checks += await ExpectAcceptedAsync(clerk, IdentityUsers, plain, "a user holding no role (control)", problems);
        checks += await ExpectAcceptedAsync(clerk, IdentityUsers, peer, "a user whose role grants only what the clerk holds (control)", problems);
        checks += await ExpectAcceptedAsync(clerk, IdentityUsers, clerkId, "the clerk's own account (control)", problems);
        checks += await ExpectAcceptedAsync(clerk, IdentityRoles, within, "a role granting only what the clerk holds (control)", problems);
        // And the administrator, who holds everything, changes the files of every refused record (the refusal is the clerk's, not the kind's).
        foreach (var (kind, record, _, what) in refused.Where(r => r.Code != "identity.systemRole"))
        {
            checks += await ExpectAcceptedAsync(admin, kind, record, $"{what}, as the administrator (control)", problems);
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(checks >= Ratchet.Min("g2.attachmentIdentityRuleChecks"), $"{checks} checks; ratchet minimum {Ratchet.Min("g2.attachmentIdentityRuleChecks")}");
    }

    [Fact]
    public async Task No_one_changes_the_files_of_a_system_role()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var roles = (await admin.GetFromJsonAsync<JsonElement>("/api/identity/roles?take=200")).GetProperty("items").EnumerateArray().ToList();
        var systemRole = roles.Single(r => r.GetProperty("isSystem").GetBoolean()).GetProperty("id").GetGuid();
        await ExpectRecordRefusalAsync(admin, $"/api/identity/roles/{systemRole}", "identity.systemRole");
        var problems = new List<string>();
        using var add = await UploadAsync(admin, IdentityRoles.Table, systemRole, "system.pdf");
        var text = await add.Content.ReadAsStringAsync();
        if (add.StatusCode != System.Net.HttpStatusCode.Forbidden || !text.Contains("\"identity.systemRole\"", StringComparison.Ordinal))
        {
            problems.Add($"the administrator attaching to the Administrator system role answered {(int)add.StatusCode} (expected 403 identity.systemRole): {Short(text)}");
        }
        var seeded = await SeededFileAsync(admin, IdentityRoles, systemRole);
        using var delete = await admin.DeleteAsync($"/api/attachments/{IdentityRoles.Table}/files/{seeded}");
        var deleteText = await delete.Content.ReadAsStringAsync();
        if (delete.StatusCode != System.Net.HttpStatusCode.Forbidden || !deleteText.Contains("\"identity.systemRole\"", StringComparison.Ordinal))
        {
            problems.Add($"the administrator deleting the Administrator system role's file answered {(int)delete.StatusCode} (expected 403 identity.systemRole): {Short(deleteText)}");
        }
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/attachments/{IdentityRoles.Table}/{systemRole}/files");
        if (list.GetProperty("canChange").GetBoolean())
        {
            problems.Add("the Administrator system role's files list says canChange=true to the administrator");
        }
        if (!list.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("id").GetGuid() == seeded))
        {
            problems.Add("the Administrator system role's seeded file is gone after the refused delete");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>A file the seed put on the record (the attachments seeder gives the first role by name, the Administrator, its files).</summary>
    private static async Task<Guid> SeededFileAsync(HttpClient admin, Kind kind, Guid record)
    {
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/attachments/{kind.Table}/{record}/files");
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.True(items.Count > 0, $"{kind.Table} {record}: the gate needs a seeded file on the Administrator system role (AttachmentsSeeder, first role by name)");
        return items[0].GetProperty("id").GetGuid();
    }

    /// <summary>The record's own edit refuses the caller with this code: a PUT of the record as read, unchanged.</summary>
    private static async Task ExpectRecordRefusalAsync(HttpClient client, string path, string code)
    {
        var record = await client.GetFromJsonAsync<JsonElement>(path);
        var body = System.Text.Json.Nodes.JsonNode.Parse(record.GetRawText())!.AsObject();
        using var put = await client.PutAsJsonAsync(path, body);
        var text = await put.Content.ReadAsStringAsync();
        Assert.True(put.StatusCode == System.Net.HttpStatusCode.Forbidden && text.Contains($"\"{code}\"", StringComparison.Ordinal),
            $"PUT {path} answered {(int)put.StatusCode} (expected 403 {code}): {Short(text)}");
    }
}
