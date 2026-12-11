using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Erp.Modules.Platform.Licences;
using Erp.Modules.Platform.Plans;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Tests;

/// <summary>Plans and limits (refused on the server, nothing half written), signed licence files (altered, expired, foreign,
/// grace period), and the tenant lifecycle (suspend, close, reactivate).</summary>
[Collection(PlatformCollection.Name)]
public sealed class PlanTests(PlatformFixture fixture)
{
    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private Task ResetAsync() => fixture.SqlAsync(
        "UPDATE platform.tenant_plans SET plan_key = 'starter', source = 'operator', modules = '{}', max_users = 50, max_storage_bytes = 53687091200, state = 'active', closed_at = NULL, retention_until = NULL, " +
        "licence_id = NULL, licence_holder = NULL, licence_valid_until = NULL, licence_grace_days = NULL WHERE tenant_id = @t; UPDATE tenancy.tenants SET status = 'active' WHERE id = @t", ("t", fixture.B.Id));

    private string Licence(string holder, string[] modules, DateTimeOffset validUntil, int grace = 30, int? maxUsers = 10, long? maxStorage = 1_000_000_000)
    {
        using var key = LicenceSigner.LoadPrivate(fixture.PrivatePem);
        return LicenceSigner.Sign(new LicencePayload("LIC-" + Guid.NewGuid().ToString("N")[..8], holder, modules, maxUsers, maxStorage, DateTimeOffset.UtcNow, validUntil, grace), key);
    }

    private Task ApplyAsync(string licence) =>
        fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().ApplyLicenceAsync(licence, CancellationToken.None));

    [Fact]
    public async Task A_plan_at_its_limit_of_active_users_refuses_one_more_with_a_message_in_the_callers_language_and_writes_nothing()
    {
        try
        {
            var active = await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.users WHERE tenant_id = @t AND is_active", ("t", fixture.B.Id));
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET max_users = @n WHERE tenant_id = @t", ("n", (int)active), ("t", fixture.B.Id));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var before = await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.users WHERE tenant_id = @t", ("t", fixture.B.Id));
            var (status, body) = await SendAsync(admin, HttpMethod.Post, "/api/identity/users", new { email = "one.more@" + fixture.B.EmailDomain, displayName = "One More", language = "en", roleIds = Array.Empty<Guid>() });
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal("plan.limit.users", body.GetProperty("code").GetString());
            Assert.Contains(active.ToString(), body.GetProperty("title").GetString());
            Assert.Equal(before, await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.users WHERE tenant_id = @t", ("t", fixture.B.Id)));

            using var arabicAdmin = await fixture.Env.SignInAsync(fixture.Email(fixture.B, "admin.ar"));
            var (_, arabic) = await SendAsync(arabicAdmin, HttpMethod.Post, "/api/identity/users", new { email = "one.more@" + fixture.B.EmailDomain, displayName = "One More", language = "en", roleIds = Array.Empty<Guid>() });
            Assert.Contains(arabic.GetProperty("title").GetString()!, c => c is >= '؀' and <= 'ۿ');

            // The workspace sees its use against its limit.
            var (_, plan) = await SendAsync(admin, HttpMethod.Get, "/api/platform/plan");
            var users = plan.GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("limit").GetString() == "users");
            Assert.Equal((long)active, users.GetProperty("max").GetInt64());
            Assert.Equal((long)active, users.GetProperty("used").GetInt64());

            // A plan with room lets the same request through.
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET max_users = @n WHERE tenant_id = @t", ("n", (int)active + 1), ("t", fixture.B.Id));
            var (created, _) = await SendAsync(admin, HttpMethod.Post, "/api/identity/users", new { email = "one.more@" + fixture.B.EmailDomain, displayName = "One More", language = "en", roleIds = Array.Empty<Guid>() });
            Assert.Equal(HttpStatusCode.Created, created);
        }
        finally
        {
            await fixture.SqlAsync("DELETE FROM identity.users WHERE tenant_id = @t AND email_normalized LIKE 'one.more@%'", ("t", fixture.B.Id));
            await ResetAsync();
        }
    }

    [Fact]
    public async Task A_plan_with_no_room_for_files_refuses_an_upload_and_stores_nothing()
    {
        try
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET max_storage_bytes = 4 WHERE tenant_id = @t", ("t", fixture.B.Id));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var (_, contacts) = await SendAsync(admin, HttpMethod.Get, "/api/contacts/contacts?take=1");
            var contact = contacts.GetProperty("items")[0].GetProperty("id").GetString();
            using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/attachments/contacts.contacts/{contact}/files") { Content = new ByteArrayContent("hello world"u8.ToArray()) };
            upload.Headers.Add("X-File-Name", "note.txt");
            upload.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var response = await admin.SendAsync(upload);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden && text.Contains("plan.limit.storage", StringComparison.Ordinal), $"{(int)response.StatusCode} {text}");
            Assert.Equal(0, await fixture.ScalarAsync<long>("SELECT count(*) FROM attachments.files WHERE tenant_id = @t AND name = 'note.txt'", ("t", fixture.B.Id)));
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task A_plan_cannot_be_set_below_what_the_workspace_already_uses()
    {
        try
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET plan_key = 'zzz' WHERE tenant_id = @t", ("t", fixture.B.Id));
            var refusal = await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(Licence(fixture.B.Code, [], DateTimeOffset.UtcNow.AddDays(100), maxUsers: 1)));
            Assert.Equal("limitBelowUse", refusal.Code);
            var unknown = await Assert.ThrowsAsync<PlatformException>(() => fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().SetPlanAsync("nonesuch", CancellationToken.None)));
            Assert.Equal("planUnknown", unknown.Code);
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task A_genuine_licence_sets_the_plan_the_modules_and_the_limits_and_every_other_licence_is_refused()
    {
        try
        {
            await ApplyAsync(Licence(fixture.B.Code, ["demo"], DateTimeOffset.UtcNow.AddDays(100), maxUsers: 500, maxStorage: 2_000_000_000));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var (status, _) = await SendAsync(admin, HttpMethod.Get, "/api/demo/notes");
            Assert.Equal(HttpStatusCode.OK, status);
            var (_, plan) = await SendAsync(admin, HttpMethod.Get, "/api/platform/plan");
            Assert.Equal("licence", plan.GetProperty("source").GetString());
            Assert.Equal(500, plan.GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("limit").GetString() == "users").GetProperty("max").GetInt64());
            Assert.False(plan.GetProperty("licence").GetProperty("expired").GetBoolean());

            // The plan now comes from the licence: the operator cannot switch its modules by hand.
            var fixedByLicence = await Assert.ThrowsAsync<PlatformException>(() => fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().SetModuleAsync("demo", false, CancellationToken.None)));
            Assert.Equal("planFromLicence", fixedByLicence.Code);
            await ResetAsync();

            var good = Licence(fixture.B.Code, ["demo"], DateTimeOffset.UtcNow.AddDays(100));
            // Altered: one byte of what was signed changes.
            var file = JsonSerializer.Deserialize<LicenceFile>(good, LicenceVerifier.Json)!;
            var bytes = Convert.FromBase64String(file.Payload);
            bytes[bytes.Length / 2] ^= 1;
            var altered = JsonSerializer.Serialize(file with { Payload = Convert.ToBase64String(bytes) }, LicenceVerifier.Json);
            Assert.Equal("licence.altered", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(altered))).Code);
            // Signed by someone else.
            var (otherPem, _) = LicenceSigner.NewTestKeyPair();
            using (var other = LicenceSigner.LoadPrivate(otherPem))
            {
                var forged = LicenceSigner.Sign(new LicencePayload("LIC-x", fixture.B.Code, ["demo"], null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(9), 0), other);
                Assert.Equal("licence.altered", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(forged))).Code);
            }
            // Made for another workspace.
            var foreign = await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(Licence(fixture.A.Code, ["demo"], DateTimeOffset.UtcNow.AddDays(100))));
            Assert.Equal("licence.foreign", foreign.Code);
            // Already ended.
            Assert.Equal("licence.expired", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(Licence(fixture.B.Code, ["demo"], DateTimeOffset.UtcNow.AddDays(-1))))).Code);
            // Not a licence at all.
            Assert.Equal("licence.malformed", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync("{\"hello\":1}"))).Code);
            Assert.Equal("licence.malformed", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync("not json"))).Code);
            // A module this product does not have.
            Assert.Equal("licence.unknownModule", (await Assert.ThrowsAsync<PlatformException>(() => ApplyAsync(Licence(fixture.B.Code, ["payroll"], DateTimeOffset.UtcNow.AddDays(100))))).Code);
            Assert.Equal("starter", await fixture.ScalarAsync<string>("SELECT plan_key FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task An_expired_licence_leaves_the_data_readable_and_stops_new_writes_once_its_grace_period_has_passed()
    {
        try
        {
            await ApplyAsync(Licence(fixture.B.Code, ["demo"], DateTimeOffset.UtcNow.AddDays(100), grace: 5, maxUsers: null, maxStorage: null));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            // Time passes: the end date is 3 days ago, the grace period 5 days: writes still work.
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET licence_valid_until = now() - interval '3 days' WHERE tenant_id = @t", ("t", fixture.B.Id));
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(admin, HttpMethod.Post, "/api/demo/notes", new { title = "In grace" })).Status);
            // Past the grace period: reads work, writes are refused with the licence's reason.
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET licence_valid_until = now() - interval '6 days' WHERE tenant_id = @t", ("t", fixture.B.Id));
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin, HttpMethod.Get, "/api/demo/notes")).Status);
            var (status, body) = await SendAsync(admin, HttpMethod.Post, "/api/demo/notes", new { title = "After grace" });
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal("plan.writesStopped", body.GetProperty("code").GetString());
            Assert.Equal(0, await fixture.ScalarAsync<long>("SELECT count(*) FROM demo.notes WHERE tenant_id = @t AND title = 'After grace'", ("t", fixture.B.Id)));
            var (_, plan) = await SendAsync(admin, HttpMethod.Get, "/api/platform/plan");
            Assert.True(plan.GetProperty("licence").GetProperty("writesStopped").GetBoolean());
            // The data stays exportable (critic p17 round 2: the full export answered plan.writesStopped): the export starts.
            var (export, started) = await SendAsync(admin, HttpMethod.Post, "/api/importexport/tenant-exports", new { format = "csv" });
            Assert.True(export is HttpStatusCode.Created or HttpStatusCode.Accepted or HttpStatusCode.OK, $"full export after the grace period: {export} {started}");
            // Other writes of the same kind of request stay refused.
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(admin, HttpMethod.Post, "/api/jobs/jobs", new { type = "jobs.selfCheck" })).Status);
        }
        finally
        {
            await fixture.SqlAsync("DELETE FROM importexport.tenant_exports WHERE tenant_id = @t", ("t", fixture.B.Id));
            await fixture.SqlAsync("DELETE FROM jobs.jobs WHERE tenant_id = @t AND type = 'importexport.tenantExport'", ("t", fixture.B.Id));
            await fixture.SqlAsync("DELETE FROM demo.notes WHERE tenant_id = @t AND title = 'In grace'", ("t", fixture.B.Id));
            await ResetAsync();
        }
    }

    [Fact]
    public async Task Suspending_or_closing_a_workspace_stops_its_sign_ins_and_a_closed_one_can_be_reactivated_during_retention()
    {
        try
        {
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin, HttpMethod.Get, "/api/platform/plan")).Status);
            await fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().SuspendAsync(CancellationToken.None));
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(admin, HttpMethod.Get, "/api/platform/plan")).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Env.SignInAsync(fixture.Email(fixture.B)));
            await fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().ReactivateAsync(CancellationToken.None));

            var range = await Assert.ThrowsAsync<PlatformException>(() => fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().CloseAsync(0, CancellationToken.None)));
            Assert.Equal("retentionRange", range.Code);
            await fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().CloseAsync(30, CancellationToken.None));
            Assert.Equal("closing", await fixture.ScalarAsync<string>("SELECT state FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
            Assert.True(await fixture.ScalarAsync<bool>("SELECT retention_until > now() + interval '29 days' FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Env.SignInAsync(fixture.Email(fixture.B)));
            // Nothing is deleted while the retention period runs.
            Assert.True(await fixture.ScalarAsync<long>("SELECT count(*) FROM demo.notes WHERE tenant_id = @t", ("t", fixture.B.Id)) >= 3);
            await fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().ReactivateAsync(CancellationToken.None));
            using var back = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(back, HttpMethod.Get, "/api/platform/plan")).Status);
        }
        finally
        {
            await ResetAsync();
        }
    }
}
