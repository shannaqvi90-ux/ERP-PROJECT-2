using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Notifications.Tests;

public sealed class NotificationsFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class NotificationsCollection : ICollectionFixture<NotificationsFixture>
{
    public const string Name = "notifications";
}

/// <summary>The bell and its list, the choices of what to receive, the local mail catcher, and the e-mails identity sends through the service.</summary>
[Collection(NotificationsCollection.Name)]
public sealed class NotificationsTests(NotificationsFixture fixture)
{
    private ErpTestEnvironment Env => fixture.Env;

    private static async Task<JsonElement> Ok(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<List<JsonElement>> Rows(HttpClient client, string path) => [.. (await Ok(await client.GetAsync(path))).GetProperty("items").EnumerateArray()];

    /// <summary>A kind's key is the product's own code, listed to every person of every workspace by the notification
    /// settings: each one is a product key (a declared catalogue), so the isolation gates never take it for one
    /// tenant's data (p13 r3: tenant B's notification of kind approvals.recalled made the key a "marker" that every
    /// tenant's GET /api/notifications/preferences holds).</summary>
    [Fact]
    public void Every_kind_of_notification_is_a_product_key_declared_by_the_module_that_sends_it()
    {
        var catalog = Env.Factory.Services.GetRequiredService<Erp.Kernel.Modules.ModuleCatalog>();
        var kinds = Env.Factory.Services.GetServices<Erp.Modules.Notifications.Contracts.NotificationKindRegistration>().Select(r => r.Kind.Key).ToList();
        Assert.Contains("approvals.recalled", kinds);
        Assert.Contains("identity.invitation", kinds);
        Assert.Contains("notifications.welcome", kinds);
        Assert.All(kinds, k => Assert.Contains(k, catalog.ProductKeys));
        foreach (var module in catalog.Modules)
        {
            var declared = module.Catalogues.Where(c => c.Name == module.Name + ".notificationKinds").SelectMany(c => c.Keys).ToList();
            Assert.Equal(kinds.Where(k => k.StartsWith(module.Name + ".", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal), declared.OrderBy(k => k, StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task Each_person_has_their_own_notifications_the_count_of_unread_and_can_mark_them_read()
    {
        using var mariam = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var fatima = await Env.SignInAsync(Env.Email(Env.TenantA, "admin.ar"));
        var mine = await Rows(mariam, "/api/notifications/inbox?take=100");
        Assert.NotEmpty(mine);
        Assert.Contains(mine, n => n.GetProperty("notificationKind").GetString() == "notifications.welcome");
        var count = (await Ok(await mariam.GetAsync("/api/notifications/inbox/unread-count"))).GetProperty("count").GetInt32();
        Assert.Equal(mine.Count(n => !n.GetProperty("isRead").GetBoolean()), count);

        // One person's notification is not found by another, whatever its id.
        var id = mine.First().GetProperty("id").GetGuid();
        Assert.Equal(0, (await Ok(await fatima.PostAsJsonAsync("/api/notifications/inbox/mark-read", new { ids = new[] { id } }))).GetProperty("count").GetInt32());
        Assert.Equal(1, (await Ok(await mariam.PostAsJsonAsync("/api/notifications/inbox/mark-read", new { ids = new[] { id } }))).GetProperty("count").GetInt32());
        Assert.Equal(0, (await Ok(await mariam.PostAsJsonAsync("/api/notifications/inbox/mark-read", new { ids = new[] { id } }))).GetProperty("count").GetInt32());
        Assert.True((await Rows(mariam, "/api/notifications/inbox?take=100")).First(n => n.GetProperty("id").GetGuid() == id).GetProperty("isRead").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await mariam.PostAsJsonAsync("/api/notifications/inbox/mark-read", new { })).StatusCode);
        var all = await Ok(await mariam.PostAsync("/api/notifications/inbox/read-all", null));
        Assert.True(all.GetProperty("count").GetInt32() >= 0);
        Assert.Equal(0, (await Ok(await mariam.GetAsync("/api/notifications/inbox/unread-count"))).GetProperty("count").GetInt32());
        Assert.DoesNotContain(await Rows(mariam, "/api/notifications/inbox?take=100&unread=true"), _ => true);
        Assert.Contains(await Rows(fatima, "/api/notifications/inbox?take=100"), n => n.GetProperty("notificationKind").GetString() == "notifications.welcome");
    }

    [Fact]
    public async Task A_person_chooses_what_they_receive_and_required_kinds_cannot_be_switched_off()
    {
        using var viewer = await Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));
        var kinds = await Ok(await viewer.GetAsync("/api/notifications/preferences"));
        var list = kinds.EnumerateArray().ToList();
        Assert.Contains(list, k => k.GetProperty("kind").GetString() == "approvals.requested" && k.GetProperty("inApp").GetBoolean());
        Assert.Contains(list, k => k.GetProperty("kind").GetString() == "identity.invitation" && k.GetProperty("required").GetBoolean() && !k.GetProperty("hasInApp").GetBoolean());
        Assert.All(list, k => Assert.NotEmpty(k.GetProperty("nameAr").GetString()!));

        var changed = await Ok(await viewer.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "approvals.requested", inApp = false, email = true } } }));
        var row = changed.EnumerateArray().First(k => k.GetProperty("kind").GetString() == "approvals.requested");
        Assert.False(row.GetProperty("inApp").GetBoolean());
        Assert.True(row.GetProperty("email").GetBoolean());

        var refused = await viewer.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "identity.passwordReset", inApp = false, email = false } } });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "no.such", inApp = true, email = true } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "identity.invitation", inApp = true } } })).StatusCode);
    }

    [Fact]
    public async Task An_invitation_and_a_password_reset_go_by_e_mail_to_the_local_catcher_in_the_persons_language()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var roles = await Rows(admin, "/api/identity/roles?take=50");
        var readOnly = roles.First(r => !r.GetProperty("isSystem").GetBoolean()).GetProperty("id").GetGuid();
        var email = Env.Email(Env.TenantA, "invited.person");
        var created = await Ok(await admin.PostAsJsonAsync("/api/identity/users", new { email, displayName = "Invited Person", language = "ar", roleIds = new[] { readOnly } }), HttpStatusCode.Created);
        var code = created.GetProperty("setupCode").GetString()!;

        var mails = await Rows(admin, "/api/notifications/mail?take=50&filter=" + Uri.EscapeDataString($"mailTo eq '{email}'"));
        var invitation = Assert.Single(mails);
        Assert.Equal("caught", invitation.GetProperty("deliveryState").GetString());
        Assert.Equal("ar", invitation.GetProperty("language").GetString());
        var full = await Ok(await admin.GetAsync($"/api/notifications/mail/{invitation.GetProperty("id").GetGuid()}"));
        Assert.Contains(code, full.GetProperty("body").GetString());
        Assert.Contains("دعوتك", full.GetProperty("subject").GetString());

        var reset = await Ok(await admin.PostAsJsonAsync($"/api/identity/users/{created.GetProperty("id").GetGuid()}/password", new { }));
        var second = await Rows(admin, "/api/notifications/mail?take=50&filter=" + Uri.EscapeDataString($"mailTo eq '{email}'"));
        Assert.Equal(2, second.Count);
        Assert.Contains(second, m => m.GetProperty("mailKind").GetString() == "identity.passwordReset");
        Assert.NotNull(reset.GetProperty("setupCode").GetString());

        // Another person cannot open the catcher, and an invited person without a bell has no in-app row.
        using var viewer = await Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/notifications/mail")).StatusCode);
        using var b = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        Assert.DoesNotContain(await Rows(b, "/api/notifications/mail?take=200"), m => m.GetProperty("mailTo").GetString() == email);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/notifications/mail/{invitation.GetProperty("id").GetGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Nothing_works_without_its_permission()
    {
        using var none = await Env.SignInAsync(Env.Email(Env.TenantA, "noaccess"));
        foreach (var path in new[] { "/api/notifications/inbox", "/api/notifications/inbox/unread-count", "/api/notifications/preferences", "/api/notifications/mail" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await none.PostAsync("/api/notifications/inbox/read-all", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.PutAsJsonAsync("/api/notifications/preferences", new { preferences = Array.Empty<object>() })).StatusCode);
    }
}
