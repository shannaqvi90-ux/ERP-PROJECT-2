using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Testing;

namespace Erp.Modules.Integrations.Tests;

/// <summary>API tokens: made with some of the maker's own permissions, working as a bearer token with no more than those,
/// revocable, expiring, audited, and never readable again after they are made.</summary>
[Collection(IntegrationsCollection.Name)]
public sealed class TokenTests(IntegrationsFixture fixture)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<(JsonElement Token, string Secret)> MakeAsync(HttpClient client, string name, string[] permissions, int? days = null)
    {
        var response = await client.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = name, permissions, expiresInDays = days }, Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancel));
        var body = await IntegrationsFixture.Json(response);
        return (body, body.GetProperty("secret").GetString()!);
    }

    [Fact]
    public async Task A_token_works_as_a_bearer_with_exactly_the_permissions_it_was_made_with()
    {
        using var admin = await fixture.AdminAsync();
        var (token, secret) = await MakeAsync(admin, "Contacts reader " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        Assert.Equal(43, secret.Length);
        Assert.EndsWith(token.GetProperty("tokenHint").GetString()!, secret, StringComparison.Ordinal);
        using var bearer = fixture.Bearer(secret);

        // What it holds opens.
        var contacts = await bearer.GetAsync("/api/contacts/contacts?take=3", Cancel);
        Assert.Equal(HttpStatusCode.OK, contacts.StatusCode);
        // What it does not hold is refused, though its maker (an administrator) holds it.
        Assert.Equal(HttpStatusCode.Forbidden, (await bearer.GetAsync("/api/currency/rates?take=1", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bearer.GetAsync("/api/identity/users?take=1", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bearer.PostAsJsonAsync("/api/contacts/contacts", new { kind = "organisation", nameEn = "X", nameAr = "س" }, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bearer.GetAsync("/api/integrations/tokens", Cancel)).StatusCode);
        // The same call with the maker's own session still works: the token narrowed nothing but itself.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/currency/rates?take=1", Cancel)).StatusCode);
    }

    [Fact]
    public async Task A_token_is_made_only_with_valid_names_days_and_permissions_and_a_viewer_makes_none()
    {
        using var viewer = await fixture.ViewerAsync();
        // A viewer may not make tokens at all.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "x", permissions = new[] { "contacts.contacts.read" } }, Cancel)).StatusCode);

        using var admin = await fixture.AdminAsync();
        var unknown = await admin.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "Unknown", permissions = new[] { "nothing.at.all" } }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var none = await admin.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "None", permissions = Array.Empty<string>() }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("integrationsTokenPermissionsNeeded", await none.Content.ReadAsStringAsync(Cancel));
        var days = await admin.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "Days", permissions = new[] { "contacts.contacts.read" }, expiresInDays = 400 }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, days.StatusCode);
        var blank = await admin.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "  ", permissions = new[] { "contacts.contacts.read" } }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
    }

    [Fact]
    public async Task A_user_cannot_give_a_token_a_permission_they_lack()
    {
        // The accountant holds some permissions, not all: whatever they lack cannot be given away.
        using var accountant = await fixture.Env.SignInAsync(fixture.Env.Email(fixture.Env.TenantA, "accountant"));
        var offered = await accountant.GetAsync("/api/integrations/tokens/permissions", Cancel);
        if (offered.StatusCode == HttpStatusCode.Forbidden)
        {
            return; // the accountant may not make tokens: nothing more to prove here (G2 covers who may)
        }
        var keys = (await IntegrationsFixture.Json(offered)).EnumerateArray().Select(p => p.GetProperty("key").GetString()!).ToHashSet();
        using var admin = await fixture.AdminAsync();
        var adminKeys = (await IntegrationsFixture.Json(await admin.GetAsync("/api/integrations/tokens/permissions", Cancel))).EnumerateArray().Select(p => p.GetProperty("key").GetString()!).ToHashSet();
        Assert.True(keys.IsSubsetOf(adminKeys));
        var lacking = adminKeys.Except(keys).FirstOrDefault();
        if (lacking is not null)
        {
            var refused = await accountant.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "Escalate " + Guid.NewGuid().ToString("N")[..6], permissions = new[] { lacking } }, Cancel);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    [Fact]
    public async Task A_token_cannot_make_another_token()
    {
        using var admin = await fixture.AdminAsync();
        // Even a token given the permission to make tokens is refused: a token that could make tokens would outlive its own revocation.
        var (_, secret) = await MakeAsync(admin, "Maker " + Guid.NewGuid().ToString("N")[..6], ["integrations.tokens.create", "contacts.contacts.read"]);
        using var bearer = fixture.Bearer(secret);
        var attempt = await bearer.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = "Child", permissions = new[] { "contacts.contacts.read" } }, Cancel);
        Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode);
        Assert.Contains("integrations.tokenCannotMakeTokens", await attempt.Content.ReadAsStringAsync(Cancel));
        // What else it holds still works.
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);
    }

    [Fact]
    public async Task The_secret_is_in_the_answer_that_made_the_token_and_nowhere_else()
    {
        using var admin = await fixture.AdminAsync();
        var (token, secret) = await MakeAsync(admin, "Once " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        var id = token.GetProperty("id").GetGuid();
        var one = await admin.GetStringAsync($"/api/integrations/tokens/{id}", Cancel);
        var list = await admin.GetStringAsync("/api/integrations/tokens?take=200", Cancel);
        Assert.DoesNotContain(secret, one, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, list, StringComparison.Ordinal);
        // Nor in the database: only the hash of the session token is.
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM integrations.api_tokens WHERE token_hint <> right(@s, 4)  AND id = @id", ("s", secret), ("id", id)));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.sessions WHERE token_hash = convert_to(@s, 'UTF8')", ("s", secret)));
    }

    [Fact]
    public async Task A_revoked_token_stops_working_at_once_and_stays_listed_as_revoked()
    {
        using var admin = await fixture.AdminAsync();
        var (token, secret) = await MakeAsync(admin, "Revoke me " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        var id = token.GetProperty("id").GetGuid();
        using var bearer = fixture.Bearer(secret);
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);

        var revoke = await admin.PostAsync($"/api/integrations/tokens/{id}/revoke", null, Cancel);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var revokedJson = await IntegrationsFixture.Json(revoke);
        Assert.Equal("revoked", revokedJson.GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);
        // Revoking again is safe: the answer is the token as it is, with the moment of the first revoke.
        var again = await admin.PostAsync($"/api/integrations/tokens/{id}/revoke", null, Cancel);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var againJson = await IntegrationsFixture.Json(again);
        Assert.Equal("revoked", againJson.GetProperty("state").GetString());
        Assert.True(Math.Abs((revokedJson.GetProperty("revokedAt").GetDateTimeOffset() - againJson.GetProperty("revokedAt").GetDateTimeOffset()).TotalMilliseconds) < 1);

        var active = await IntegrationsFixture.Json(await admin.GetAsync("/api/integrations/tokens?take=200&filter=" + Uri.EscapeDataString("revokedAt is null"), Cancel));
        Assert.DoesNotContain(active.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);
        var all = await IntegrationsFixture.Json(await admin.GetAsync("/api/integrations/tokens?take=200", Cancel));
        Assert.Contains(all.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetGuid() == id && r.GetProperty("state").GetString() == "revoked");
    }

    [Fact]
    public async Task A_viewer_may_read_tokens_but_not_revoke_them()
    {
        using var admin = await fixture.AdminAsync();
        var (token, _) = await MakeAsync(admin, "Seen " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        var id = token.GetProperty("id").GetGuid();
        using var viewer = await fixture.ViewerAsync();
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/integrations/tokens/{id}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/integrations/tokens/{id}/revoke", null, Cancel)).StatusCode);
    }

    [Fact]
    public async Task A_token_past_its_end_date_or_whose_user_is_deactivated_stops_working()
    {
        using var admin = await fixture.AdminAsync();
        var (token, secret) = await MakeAsync(admin, "Ends " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"], days: 1);
        var id = token.GetProperty("id").GetGuid();
        using var bearer = fixture.Bearer(secret);
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);
        // The end date passes (the session ends with it).
        await fixture.ExecuteAsync("UPDATE integrations.api_tokens SET expires_at = now() - interval '1 minute' WHERE id = @id; UPDATE identity.sessions SET expires_at = now() - interval '1 minute' WHERE id = (SELECT session_id FROM integrations.api_tokens WHERE id = @id)", ("id", id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);
        var row = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/tokens/{id}", Cancel));
        Assert.Equal("expired", row.GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_token_whose_makers_sessions_were_ended_shows_as_ended()
    {
        using var admin = await fixture.AdminAsync();
        var (token, secret) = await MakeAsync(admin, "Cut " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        var id = token.GetProperty("id").GetGuid();
        await fixture.ExecuteAsync("UPDATE identity.sessions SET revoked_at = now() WHERE id = (SELECT session_id FROM integrations.api_tokens WHERE id = @id)", ("id", id));
        using var bearer = fixture.Bearer(secret);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/contacts/contacts?take=1", Cancel)).StatusCode);
        Assert.Equal("ended", (await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/tokens/{id}", Cancel))).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Making_and_revoking_a_token_are_in_the_audit_trail()
    {
        using var admin = await fixture.AdminAsync();
        var (token, _) = await MakeAsync(admin, "Audited " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        var id = token.GetProperty("id").GetGuid();
        await admin.PostAsync($"/api/integrations/tokens/{id}/revoke", null, Cancel);
        var entries = await fixture.ScalarAsync<long>("SELECT count(*) FROM audit.entries WHERE table_schema = 'integrations' AND table_name = 'api_tokens' AND record_id = @id", ("id", id));
        Assert.True(entries >= 2, $"{entries} audit rows");
    }

    [Fact]
    public async Task Two_tokens_of_a_workspace_cannot_share_a_name_and_the_other_workspace_has_its_own()
    {
        using var admin = await fixture.AdminAsync();
        var name = "Same " + Guid.NewGuid().ToString("N")[..6];
        await MakeAsync(admin, name, ["contacts.contacts.read"]);
        var again = await admin.PostAsJsonAsync("/api/integrations/tokens", new { tokenName = name, permissions = new[] { "contacts.contacts.read" } }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("integrationsTokenNameTaken", await again.Content.ReadAsStringAsync(Cancel));
        using var other = await fixture.AdminBAsync();
        await MakeAsync(other, name, ["contacts.contacts.read"]);
    }

    [Fact]
    public async Task A_token_of_one_workspace_reaches_nothing_of_another()
    {
        using var adminB = await fixture.AdminBAsync();
        var (_, secret) = await MakeAsync(adminB, "B reader " + Guid.NewGuid().ToString("N")[..6], ["contacts.contacts.read"]);
        using var bearer = fixture.Bearer(secret);
        var contacts = await bearer.GetStringAsync("/api/contacts/contacts?take=100", Cancel);
        Assert.Contains(fixture.Env.TenantB.Canary!, contacts, StringComparison.Ordinal);
        using var adminA = await fixture.AdminAsync();
        var tokensOfA = await adminA.GetStringAsync("/api/integrations/tokens?take=200", Cancel);
        Assert.DoesNotContain(secret, tokensOfA, StringComparison.Ordinal);
        // Tenant switch headers change nothing.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/contacts/contacts?take=100");
        request.Headers.TryAddWithoutValidation("X-Tenant-Id", fixture.Env.TenantA.Id.ToString());
        var switched = await (await bearer.SendAsync(request, Cancel)).Content.ReadAsStringAsync(Cancel);
        Assert.Contains(fixture.Env.TenantB.Canary!, switched, StringComparison.Ordinal);
        Assert.DoesNotContain("alpha.example", switched, StringComparison.Ordinal);
    }
}
