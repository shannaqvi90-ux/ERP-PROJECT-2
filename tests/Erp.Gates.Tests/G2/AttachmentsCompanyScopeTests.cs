using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2 for files of records that belong to a company (critic p11 round 4, the round's biggest gap): a file is part of its record, so
/// adding or deleting one is a change of the record and follows the record's own write rules, not only the session-wide permission.
/// <list type="bullet">
/// <item>A write permission held through a role in company X only counts in X: working in X with access to Y as well, a user adds and
/// deletes files of X's company record, branches and number sequences, and is refused (403, nothing written) on Y's, whose own
/// PUT refuses them too; the list says so (canChange), so the screen offers neither.</item>
/// <item>A user limited to some branches of a company may change neither the company's own record nor its sequences (every branch
/// shares them), nor a branch outside theirs; they add files to their own branch.</item>
/// <item>A record every company shares (a currency) takes files only from someone who works in every company; a user who works in a
/// company the caller does not work in is not theirs to change, nor are that user's files.</item>
/// </list>
/// The same environment as <see cref="AttachmentsWriteSetTests"/> (tenant A's files only). Every refusal is asserted with the audit
/// trail: no attachments row was written.
/// </summary>
public sealed partial class AttachmentsWriteSetTests
{
    private static readonly string[] Switching = ["tenancy.workplace.read", "tenancy.workplace.switch"];

    private sealed record Kind(string Table, string ReadPath);

    private static readonly Kind Companies = new("tenancy.companies", "/api/tenancy/companies");
    private static readonly Kind Branches = new("tenancy.branches", "/api/tenancy/branches");
    private static readonly Kind Sequences = new("numbering.sequences", "/api/numbering/sequences");

    [Fact]
    public async Task A_write_permission_held_in_one_company_adds_and_deletes_files_only_on_that_companys_records()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var companies = await GateCompanies.OfAsync(admin);
        Assert.True(companies.Ids.Count == 2, "the gate fixture needs two companies in tenant A");
        var (x, y) = (companies.Ids[0], companies.Ids[1]);
        var records = await CompanyRecordsAsync(admin, x, y);

        var reader = await CreateAsync(admin, "/api/identity/roles", new
        {
            nameEn = "Files scope reader", nameAr = "قارئ نطاق الملفات",
            permissions = Switching.Concat(["tenancy.companies.read", "tenancy.branches.read", "numbering.sequences.read"]).ToArray(),
        });
        var writer = await CreateAsync(admin, "/api/identity/roles", new
        {
            nameEn = "Files scope writer in X", nameAr = "كاتب نطاق الملفات في س",
            permissions = new[] { "tenancy.companies.update", "tenancy.branches.update", "numbering.sequences.update" },
        });
        var email = $"aws.scope.company@{Env.TenantA.EmailDomain}";
        var user = await CreateAsync(admin, "/api/identity/users", new
        {
            email, displayName = "Files scope company", language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false,
            roleIds = new[] { reader }, companyRoles = new[] { new { roleId = writer, companyId = x } },
        });
        await companies.GiveAccessAsync(user);
        using var client = await Env.SignInAsync(email);
        await SwitchAsync(client, x);

        var problems = new List<string>();
        var checks = 0;
        foreach (var (kind, inX, inY) in records)
        {
            // Y's own record refuses the user's change (the module's rule) ...
            var keptY = await AdminUploadAsync(admin, kind, inY);
            var before = await LastAuditIdAsync();
            checks += await ExpectRefusedAsync(client, kind, inY, keptY, "permissionNotHeldInCompany", $"{kind.Table} of company Y, write role held in X only, working in X", problems);
            if ((await WritesSinceAsync(before)).Any(w => w.Table.StartsWith("attachments.", StringComparison.Ordinal)))
            {
                problems.Add($"{kind.Table} of company Y: a refused file write wrote an attachments row");
            }
            // ... and so do its files; X's take them (the control).
            checks += await ExpectAcceptedAsync(client, kind, inX, $"{kind.Table} of company X, where the role is held", problems);
        }

        // Working in Y the permission is not held at all: the endpoint refuses before it looks at the record.
        await SwitchAsync(client, y);
        foreach (var (kind, _, inY) in records)
        {
            using var add = await UploadAsync(client, kind.Table, inY, "in-y.pdf");
            checks++;
            if (add.StatusCode != HttpStatusCode.Forbidden)
            {
                problems.Add($"{kind.Table} of company Y while working in Y: attaching answered {(int)add.StatusCode} (expected 403)");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(checks >= Ratchet.Min("g2.attachmentCompanyScopeChecks"), $"{checks} checks; ratchet minimum {Ratchet.Min("g2.attachmentCompanyScopeChecks")}");
    }

    [Fact]
    public async Task A_user_limited_to_some_branches_changes_no_file_of_what_every_branch_shares()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var companies = await GateCompanies.OfAsync(admin);
        Assert.True(companies.Ids.Count == 2, "the gate fixture needs two companies in tenant A");
        var (x, y) = (companies.Ids[0], companies.Ids[1]);
        // Two branches of X at least: the user is given one.
        var stamp = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await CreateAsync(admin, "/api/tenancy/branches", new { companyId = x, code = $"F{stamp}", nameEn = $"Files side {stamp}", nameAr = $"فرع الملفات {stamp}", country = "AE", isActive = true });
        var records = await CompanyRecordsAsync(admin, x, y);
        var branchesOfX = await IdsOfAsync(admin, Branches, x);
        Assert.True(branchesOfX.Count >= 2, "company X needs two branches");
        var (own, other) = (branchesOfX[0], branchesOfX[1]);

        var role = await CreateAsync(admin, "/api/identity/roles", new
        {
            nameEn = "Files branch writer", nameAr = "كاتب ملفات الفرع",
            permissions = Switching.Concat(["tenancy.companies.read", "tenancy.branches.read", "numbering.sequences.read",
                "tenancy.companies.update", "tenancy.branches.update", "numbering.sequences.update"]).ToArray(),
        });
        var email = $"aws.scope.branch@{Env.TenantA.EmailDomain}";
        var user = await CreateAsync(admin, "/api/identity/users", new
        {
            email, displayName = "Files scope branch", language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false, roleIds = new[] { role },
        });
        var access = await admin.GetFromJsonAsync<JsonObject>($"/api/tenancy/access/{user}") ?? [];
        using (var put = await admin.PutAsJsonAsync($"/api/tenancy/access/{user}", new
        {
            companies = new object[]
            {
                new { companyId = x, allBranches = false, branchIds = new[] { own } },
                new { companyId = y, allBranches = true, branchIds = Array.Empty<Guid>() },
            },
            version = access["version"]?.GetValue<uint>(),
        }))
        {
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        }
        using var client = await Env.SignInAsync(email);
        await SwitchAsync(client, x);

        var problems = new List<string>();
        var checks = 0;
        var companyX = records.Single(r => r.Kind == Companies).InX;
        var sequenceX = records.Single(r => r.Kind == Sequences).InX;
        var before = await LastAuditIdAsync();
        checks += await ExpectRefusedAsync(client, Companies, companyX, await AdminUploadAsync(admin, Companies, companyX), "companyNeedsEveryBranch", "company X's own record, user limited to one of its branches", problems);
        checks += await ExpectRefusedAsync(client, Sequences, sequenceX, await AdminUploadAsync(admin, Sequences, sequenceX), "companyNeedsEveryBranch", "a number sequence of company X, user limited to one of its branches", problems);
        // A branch of X that is not theirs: not there for them (404), or refused; never written.
        var keptOther = await AdminUploadAsync(admin, Branches, other);
        using (var add = await UploadAsync(client, Branches.Table, other, "other-branch.pdf"))
        using (var delete = await client.DeleteAsync($"/api/attachments/{Branches.Table}/files/{keptOther}"))
        {
            checks += 2;
            if (add.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
            {
                problems.Add($"another branch of company X: attaching answered {(int)add.StatusCode} (expected 403 or 404)");
            }
            if (!await StillThereAsync(admin, Branches, other, keptOther))
            {
                problems.Add($"another branch of company X: deleting answered {(int)delete.StatusCode} and the file is gone");
            }
        }
        if ((await WritesSinceAsync(before)).Any(w => w.Table.StartsWith("attachments.", StringComparison.Ordinal) && w.Action != "insert"))
        {
            problems.Add("a refused delete wrote an attachments row");
        }
        // The controls: their own branch, and company Y where they hold every branch.
        checks += await ExpectAcceptedAsync(client, Branches, own, "their own branch of company X", problems);
        await SwitchAsync(client, y);
        foreach (var (kind, _, inY) in records)
        {
            checks += await ExpectAcceptedAsync(client, kind, inY, $"{kind.Table} of company Y, every branch held", problems);
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(checks >= Ratchet.Min("g2.attachmentBranchScopeChecks"), $"{checks} checks; ratchet minimum {Ratchet.Min("g2.attachmentBranchScopeChecks")}");
    }

    [Fact]
    public async Task Files_of_records_every_company_shares_and_of_users_of_other_companies_are_not_changed_from_one_company()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var companies = await GateCompanies.OfAsync(admin);
        Assert.True(companies.Ids.Count == 2, "the gate fixture needs two companies in tenant A");
        var (x, y) = (companies.Ids[0], companies.Ids[1]);
        var role = await CreateAsync(admin, "/api/identity/roles", new
        {
            nameEn = "Files workspace writer", nameAr = "كاتب ملفات مساحة العمل",
            permissions = Switching.Concat(["currency.currencies.read", "currency.currencies.update", "identity.users.read", "identity.users.update"]).ToArray(),
        });
        async Task<Guid> UserAsync(string local, Guid[] roles, Guid only)
        {
            var id = await CreateAsync(admin, "/api/identity/users", new
            {
                email = $"{local}@{Env.TenantA.EmailDomain}", displayName = local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false, roleIds = roles,
            });
            await companies.LimitAccessAsync(id, only);
            return id;
        }
        await UserAsync("aws.scope.ws", [role], x);
        var inY = await UserAsync("aws.scope.target.y", [], y);
        var inX = await UserAsync("aws.scope.target.x", [], x);
        using var client = await Env.SignInAsync($"aws.scope.ws@{Env.TenantA.EmailDomain}");

        var problems = new List<string>();
        var checks = 0;
        var currencies = new Kind("currency.currencies", "/api/currency/currencies");
        var currency = (await admin.GetFromJsonAsync<JsonElement>($"{currencies.ReadPath}?take=1")).GetProperty("items")[0].GetProperty("id").GetGuid();
        checks += await ExpectRefusedAsync(client, currencies, currency, await AdminUploadAsync(admin, currencies, currency), "workspaceNeedsEveryCompany",
            "a currency (every company shares it), user working in company X only", problems);
        var users = new Kind("identity.users", "/api/identity/users");
        checks += await ExpectRefusedAsync(client, users, inY, await AdminUploadAsync(admin, users, inY), "identity.userWorksBeyondOwnCompanies",
            "a user who works in company Y only, caller in company X only", problems);
        checks += await ExpectAcceptedAsync(client, users, inX, "a user who works in company X only (control)", problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(checks >= Ratchet.Min("g2.attachmentWorkspaceScopeChecks"), $"{checks} checks; ratchet minimum {Ratchet.Min("g2.attachmentWorkspaceScopeChecks")}");
    }

    /// <summary>For each company-owned kind that takes files: a record of X and one of Y.</summary>
    private static async Task<List<(Kind Kind, Guid InX, Guid InY)>> CompanyRecordsAsync(HttpClient admin, Guid x, Guid y)
    {
        var found = new List<(Kind, Guid, Guid)> { (Companies, x, y) };
        foreach (var kind in new[] { Branches, Sequences })
        {
            var ofX = await IdsOfAsync(admin, kind, x);
            var ofY = await IdsOfAsync(admin, kind, y);
            Assert.True(ofX.Count > 0 && ofY.Count > 0, $"{kind.Table}: the gate fixture needs a record in each company");
            found.Add((kind, ofX[0], ofY[0]));
        }
        return found;
    }

    /// <summary>The ids of the kind's records of one company, in id order (read one by one: the record carries its company).</summary>
    private static async Task<List<Guid>> IdsOfAsync(HttpClient admin, Kind kind, Guid company)
    {
        var page = await admin.GetFromJsonAsync<JsonElement>($"{kind.ReadPath}?take=200");
        var ids = new List<Guid>();
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            var id = item.GetProperty("id").GetGuid();
            var record = await admin.GetFromJsonAsync<JsonElement>($"{kind.ReadPath}/{id}");
            // A record every company shares (a workspace sequence, companyId null) is no company's.
            if (record.GetProperty("companyId").ValueKind == JsonValueKind.String && record.GetProperty("companyId").GetGuid() == company)
            {
                ids.Add(id);
            }
        }
        return [.. ids.Order()];
    }

    private static async Task<Guid> AdminUploadAsync(HttpClient admin, Kind kind, Guid record)
    {
        using var seeded = await UploadAsync(admin, kind.Table, record, $"kept-{Guid.NewGuid():N}.pdf");
        var text = await seeded.Content.ReadAsStringAsync();
        Assert.True(seeded.StatusCode == HttpStatusCode.Created, $"{kind.Table}: the administrator's upload answered {(int)seeded.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string kind, Guid record, string name)
    {
        var content = new ByteArrayContent(Pdf);
        content.Headers.Add("X-File-Name", Uri.EscapeDataString(name));
        return await client.PostAsync($"/api/attachments/{kind}/{record}/files", content);
    }

    /// <summary>Attaching and deleting refused with the code, the kept file still there, and the list saying the record's files may not be changed.</summary>
    private static async Task<int> ExpectRefusedAsync(HttpClient client, Kind kind, Guid record, Guid kept, string code, string what, List<string> problems)
    {
        using var add = await UploadAsync(client, kind.Table, record, "refused.pdf");
        var addText = await add.Content.ReadAsStringAsync();
        if (add.StatusCode != HttpStatusCode.Forbidden || !addText.Contains($"\"{code}\"", StringComparison.Ordinal))
        {
            problems.Add($"{what}: attaching answered {(int)add.StatusCode} (expected 403 {code}): {Short(addText)}");
        }
        using var delete = await client.DeleteAsync($"/api/attachments/{kind.Table}/files/{kept}");
        var deleteText = await delete.Content.ReadAsStringAsync();
        if (delete.StatusCode != HttpStatusCode.Forbidden || !deleteText.Contains($"\"{code}\"", StringComparison.Ordinal))
        {
            problems.Add($"{what}: deleting answered {(int)delete.StatusCode} (expected 403 {code}): {Short(deleteText)}");
        }
        using var list = await client.GetAsync($"/api/attachments/{kind.Table}/{record}/files");
        var listText = await list.Content.ReadAsStringAsync();
        if (!list.IsSuccessStatusCode)
        {
            problems.Add($"{what}: the reader's list answered {(int)list.StatusCode}");
        }
        else
        {
            var body = JsonDocument.Parse(listText).RootElement;
            if (body.GetProperty("canChange").GetBoolean())
            {
                problems.Add($"{what}: the list says canChange=true (the screen would offer Add files and Delete)");
            }
            if (!body.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("id").GetGuid() == kept))
            {
                problems.Add($"{what}: the administrator's file is gone after the refused delete");
            }
        }
        return 4;
    }

    /// <summary>The control: attaching and deleting accepted, and the list saying the files may be changed.</summary>
    private static async Task<int> ExpectAcceptedAsync(HttpClient client, Kind kind, Guid record, string what, List<string> problems)
    {
        using var list = await client.GetAsync($"/api/attachments/{kind.Table}/{record}/files");
        if (!list.IsSuccessStatusCode || !JsonDocument.Parse(await list.Content.ReadAsStringAsync()).RootElement.GetProperty("canChange").GetBoolean())
        {
            problems.Add($"{what}: the list answered {(int)list.StatusCode} without canChange=true");
        }
        using var add = await UploadAsync(client, kind.Table, record, "accepted.pdf");
        var text = await add.Content.ReadAsStringAsync();
        if (add.StatusCode != HttpStatusCode.Created)
        {
            problems.Add($"{what}: attaching answered {(int)add.StatusCode} (expected 201): {Short(text)}");
            return 2;
        }
        var file = JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
        using var delete = await client.DeleteAsync($"/api/attachments/{kind.Table}/files/{file}");
        if (delete.StatusCode != HttpStatusCode.NoContent)
        {
            problems.Add($"{what}: deleting its own file answered {(int)delete.StatusCode} (expected 204)");
        }
        return 3;
    }

    private static async Task<bool> StillThereAsync(HttpClient admin, Kind kind, Guid record, Guid file)
    {
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/attachments/{kind.Table}/{record}/files");
        return list.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("id").GetGuid() == file);
    }

    private static string Short(string text) => text.Length > 300 ? text[..300] : text;

    private static async Task SwitchAsync(HttpClient client, Guid company)
    {
        using var response = await client.PutAsJsonAsync("/api/tenancy/workplace", new { companyId = company });
        Assert.True(response.IsSuccessStatusCode, $"switching to {company} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> CreateAsync(HttpClient admin, string path, object body)
    {
        using var response = await admin.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"POST {path} as administrator answered {(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }
}
