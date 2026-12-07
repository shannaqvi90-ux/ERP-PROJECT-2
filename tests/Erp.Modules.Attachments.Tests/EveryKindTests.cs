using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Kernel.Attachments;
using Erp.Kernel.Modules;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Attachments.Tests;

/// <summary>
/// Attachments are a capability of every kind of record that registers for it (p11 round 4): the same behaviour, permissions, isolation
/// and audit trail for each kind, not only contacts. A kind that registers and does not behave like contacts fails here.
/// </summary>
public sealed class EveryKindTests(AttachmentsFixture fixture) : IClassFixture<AttachmentsFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static readonly string[] Kinds =
        ["contacts.contacts", "tenancy.companies", "tenancy.branches", "identity.users", "identity.roles", "currency.currencies", "numbering.sequences"];

    public static TheoryData<string> Every => [.. Kinds];

    private AttachmentRecordType Kind(string table) => Env.Factory.Services.GetRequiredService<ModuleCatalog>().AttachmentRecordTypes.Single(k => k.Table == table);

    /// <summary>The first record of the kind's list whose files the client may change. A record's own write rules may refuse even the
    /// administrator (the Administrator system role, first in the roles list, is maintained by the platform; p03 round 15), so the
    /// first record the list says may be changed (canChange) is taken, and there must be one on the first page.</summary>
    private async Task<Guid> FirstRecordAsync(HttpClient client, AttachmentRecordType kind)
    {
        var page = await client.GetFromJsonAsync<JsonElement>(kind.ListPath!, Cancel);
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            var id = item.GetProperty("id").GetGuid();
            var files = await client.GetFromJsonAsync<JsonElement>($"/api/attachments/{kind.Table}/{id}/files", Cancel);
            if (files.GetProperty("canChange").GetBoolean())
            {
                return id;
            }
        }
        Assert.Fail($"{kind.Table}: no record on the first page of {kind.ListPath} whose files the administrator may change");
        return Guid.Empty;
    }

    [Fact]
    public void The_kinds_this_class_checks_are_exactly_the_registered_ones()
    {
        var registered = Env.Factory.Services.GetRequiredService<ModuleCatalog>().AttachmentRecordTypes.Select(k => k.Table).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Kinds.Order(StringComparer.Ordinal), registered);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public async Task A_file_is_attached_listed_found_downloaded_removed_and_audited_on_every_kind(string table)
    {
        var kind = Kind(table);
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var record = await FirstRecordAsync(admin, kind);
        var root = $"/api/attachments/{table}";
        var name = $"kind-{Guid.NewGuid():N}.pdf";
        var content = new ByteArrayContent(Api.Pdf(table));
        content.Headers.ContentType = new("application/octet-stream");
        content.Headers.Add("X-File-Name", Uri.EscapeDataString(name));
        using var added = await admin.PostAsync($"{root}/{record}/files", content, Cancel);
        var body = await added.Content.ReadAsStringAsync(Cancel);
        Assert.True(added.StatusCode == HttpStatusCode.Created, $"{table}: {(int)added.StatusCode} {body}");
        var id = JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid();

        var list = await admin.GetFromJsonAsync<JsonElement>($"{root}/{record}/files", Cancel);
        Assert.Contains(list.GetProperty("items").EnumerateArray(), f => f.GetProperty("id").GetGuid() == id);
        var found = await admin.GetFromJsonAsync<JsonElement>($"{root}/files?search={Uri.EscapeDataString(name[..14])}", Cancel);
        Assert.Contains(found.GetProperty("matches").EnumerateArray(), m => m.GetProperty("id").GetGuid() == id && m.GetProperty("recordId").GetGuid() == record);
        using var download = await admin.GetAsync($"{root}/files/{id}/content", Cancel);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Api.Pdf(table), await download.Content.ReadAsByteArrayAsync(Cancel));
        // A file is only reachable under its own kind.
        var other = Kinds.First(k => k != table);
        using var wrongKind = await admin.GetAsync($"/api/attachments/{other}/files/{id}/content", Cancel);
        Assert.Equal(HttpStatusCode.NotFound, wrongKind.StatusCode);

        var history = await admin.GetFromJsonAsync<JsonElement>($"/api/audit/records/{record}?type=attachments.files", Cancel);
        Assert.Contains(history.GetProperty("items").EnumerateArray(), i => i.GetProperty("action").GetString() == "insert");

        using var removed = await admin.DeleteAsync($"{root}/files/{id}", Cancel);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var gone = await admin.GetAsync($"{root}/files/{id}/content", Cancel);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public async Task Files_follow_the_permissions_of_the_record_on_every_kind(string table)
    {
        var kind = Kind(table);
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var record = await FirstRecordAsync(admin, kind);
        var root = $"/api/attachments/{table}";
        var file = await Api.UploadAnyAsync(admin, root, record, "perm.pdf", Api.Pdf("perm"));

        using var reader = await Env.SignInAsync(await Api.UserHoldingAsync(Env, admin, "kreader", kind.ReadPermission));
        using var listed = await reader.GetAsync($"{root}/{record}/files", Cancel);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var cannotAdd = await Api.UploadAnyAsync(reader, root, record, "x.pdf", Api.Pdf("x"), expectCreated: false);
        Assert.Equal(HttpStatusCode.Forbidden, cannotAdd.StatusCode);
        using var cannotDelete = await reader.DeleteAsync($"{root}/files/{file}", Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, cannotDelete.StatusCode);

        using var writer = await Env.SignInAsync(await Api.UserHoldingAsync(Env, admin, "kwriter", kind.WritePermission));
        using var cannotList = await writer.GetAsync($"{root}/{record}/files", Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, cannotList.StatusCode);
        using var cannotRead = await writer.GetAsync($"{root}/files/{file}/content", Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, cannotRead.StatusCode);

        using var nothing = await Env.SignInAsync(await Api.UserHoldingAsync(Env, admin, "knothing", "currency.rates.read"));
        using var denied = await nothing.GetAsync($"{root}/{record}/files", Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var anonymous = Env.CreateClient();
        using var unsigned = await anonymous.GetAsync($"{root}/{record}/files", Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public async Task Another_workspace_cannot_reach_a_file_or_a_record_of_this_kind(string table)
    {
        var kind = Kind(table);
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var other = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        var record = await FirstRecordAsync(admin, kind);
        var root = $"/api/attachments/{table}";
        var file = await Api.UploadAnyAsync(admin, root, record, "mine.pdf", Api.Pdf("mine"));
        using var list = await other.GetAsync($"{root}/{record}/files", Cancel);
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        using var read = await other.GetAsync($"{root}/files/{file}/content", Cancel);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        using var planted = await Api.UploadAnyAsync(other, root, record, "planted.pdf", Api.Pdf("planted"), expectCreated: false);
        Assert.Equal(HttpStatusCode.NotFound, planted.StatusCode);
        var mine = await admin.GetFromJsonAsync<JsonElement>($"{root}/{record}/files", Cancel);
        Assert.DoesNotContain(mine.GetProperty("items").EnumerateArray(), f => f.GetProperty("name").GetString() == "planted.pdf");
    }

    [Theory]
    [MemberData(nameof(Every))]
    public async Task The_demo_workspaces_come_with_seeded_files_on_every_kind(string table)
    {
        var kind = Kind(table);
        foreach (var tenant in new[] { Env.TenantA, Env.TenantB })
        {
            using var admin = await Env.SignInAsync(Env.Email(tenant, "admin"));
            var found = await admin.GetFromJsonAsync<JsonElement>($"/api/attachments/{table}/files?search=Delivery%20note", Cancel);
            Assert.True(found.GetProperty("matches").GetArrayLength() > 0, $"{table}: no seeded file in {tenant.EmailDomain} ({kind.ListPath})");
        }
    }
}
