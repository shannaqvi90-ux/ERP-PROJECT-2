using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.G1;

/// <summary>Its own environment, behind a configured proxy so each request can name its client
/// address (X-Forwarded-For) the way a real deployment sees it. <see cref="SharedNetwork"/> is
/// declared shared by many clients, as the compose gateway is in the shipped deployment.</summary>
public sealed class ThrottleFixture : IAsyncLifetime
{
    public const string Proxy = "192.0.2.1";

    /// <summary>Addresses many clients share (Erp:Auth:SharedAddresses).</summary>
    public const string SharedNetwork = "203.0.113.240/28";

    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() =>
        Env = await ErpTestEnvironment.StartGateAsync(new Dictionary<string, string?>
        {
            ["Erp:Http:KnownProxies"] = Proxy,
            ["Erp:Auth:SharedAddresses"] = SharedNetwork,
            // The product's own hashing cost, not the suites' cheaper one: what an answer's time
            // can tell (G1SignInThrottleTests' outside-address check) is judged at the cost an
            // attacker meets, where each key derivation takes tens of milliseconds.
            [Erp.Kernel.Security.PasswordHashing.IterationsSetting] = Erp.Kernel.Security.PasswordHasher.Iterations.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}

/// <summary>
/// G1, sign-in throttling. Failed sign-ins pause only the client that failed, for only the address
/// it failed on: knowing an address (one's own tenant's, another tenant's, or one that exists in
/// both) never lets anyone stop that account's owner signing in from their own client, and
/// failures against one tenant's account never touch another tenant's account. A paused client is
/// told so, and until when (critic p00 rounds 7 to 10, routed to p03), with the right password as
/// with a wrong one; and every answer, attempt by attempt (status, code, words, the time left), is
/// the same for an address no account has, one in tenant B only, one in both tenants and a
/// deactivated account, so neither a failure nor a pause tells whether or where an account
/// exists. A failure (before the pause) states no policy: no number in it.
/// </summary>
public sealed class G1SignInThrottleTests(ThrottleFixture fixture) : IClassFixture<ThrottleFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private const int Attempts = 12;

    [Fact]
    public async Task Failed_sign_ins_from_one_client_never_lock_the_account_out_for_anyone_else()
    {
        var shared = $"shared.{Guid.NewGuid():N}@both.example";
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        await CreateUserAsync(adminA, shared, "Password-Of-A-2026");
        await CreateUserAsync(adminB, shared, "Password-Of-B-2026");

        const string attacker = "203.0.113.7";
        var pausedAnswers = new List<string>();
        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInAsync(attacker, shared, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
            if (status == HttpStatusCode.TooManyRequests)
            {
                pausedAnswers.Add(Answer(body));
            }
        }
        // The attacker's client is now paused for both accounts: even the right password is
        // refused, with the same answer as a wrong one.
        var (pausedStatus, pausedBody) = await SignInAsync(attacker, shared, "Password-Of-B-2026");
        Assert.Equal(HttpStatusCode.TooManyRequests, pausedStatus);
        Assert.Single(pausedAnswers.Append(Answer(pausedBody)).Distinct());

        // The owners, from their own clients, are not affected in either tenant.
        var (okB, bodyB) = await SignInAsync("198.51.100.20", shared, "Password-Of-B-2026");
        Assert.Equal(HttpStatusCode.OK, okB);
        Assert.Equal(Env.TenantB.Code, bodyB.GetProperty("tenant").GetProperty("code").GetString());
        var (okA, bodyA) = await SignInAsync("198.51.100.21", shared, "Password-Of-A-2026");
        Assert.Equal(HttpStatusCode.OK, okA);
        Assert.Equal(Env.TenantA.Code, bodyA.GetProperty("tenant").GetProperty("code").GetString());

        // An address that exists only in tenant B, attacked from a client in the same office as a
        // tenant A user: tenant A's users and B's owner elsewhere still sign in.
        var victim = Env.Email(Env.TenantB, "viewer");
        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInAsync(attacker, victim, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync("198.51.100.22", victim, ErpTestEnvironment.Password)).Status);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(attacker, Env.Email(Env.TenantA, "viewer"), ErpTestEnvironment.Password)).Status);
    }

    [Fact]
    public async Task Failures_and_pauses_answer_alike_whether_or_not_and_wherever_an_account_has_the_address()
    {
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        foreach (var language in new[] { "en", "ar" })
        {
            var tag = $"{language}{Guid.NewGuid():N}"[..12];
            var shared = $"alike.{tag}@both.example";
            await CreateUserAsync(adminA, shared, "Password-Of-A-2026");
            await CreateUserAsync(adminB, shared, "Password-Of-B-2026");
            var onlyB = $"alike.{tag}@{Env.TenantB.EmailDomain}";
            await CreateUserAsync(adminB, onlyB, "Password-Of-B-2026");
            var deactivated = $"gone.{tag}@{Env.TenantB.EmailDomain}";
            await CreateUserAsync(adminB, deactivated, "Password-Of-B-2026");
            await DeactivateAsync(adminB, deactivated);
            var addresses = new[]
            {
                ("an address no account has", $"nobody.{tag}@nowhere.example", "Password-Of-B-2026"),
                ("an address in tenant B only", onlyB, "Password-Of-B-2026"),
                ("an address in both tenants", shared, "Password-Of-B-2026"),
                ("a deactivated account", deactivated, "Password-Of-B-2026"),
                ("the gate's own user without access", Env.Email(Env.TenantA, "noaccess"), ErpTestEnvironment.Password),
            };
            // Each address from a client of its own, so each starts from nothing.
            var runs = new List<(string Label, List<string> Answers, List<int> Waits)>();
            var n = language == "en" ? 60 : 70;
            foreach (var (label, email, rightPassword) in addresses)
            {
                var client = $"203.0.113.{n++}";
                var answers = new List<string>();
                var waits = new List<int>();
                for (var i = 0; i < Attempts; i++)
                {
                    var (status, body) = await SignInAsync(client, email, $"Wrong-Password-{language}-{i}", language);
                    AssertRefusedInTurn(i, status, body);
                    answers.Add($"{(int)status}|{Answer(body)}");
                    waits.Add(status == HttpStatusCode.TooManyRequests ? body.GetProperty("retryAfterSeconds").GetInt32() : 0);
                }
                // The right password while paused: the same answer.
                var (pausedStatus, pausedBody) = await SignInAsync(client, email, rightPassword, language);
                Assert.Equal(HttpStatusCode.TooManyRequests, pausedStatus);
                answers.Add($"{(int)pausedStatus}|{Answer(pausedBody)}");
                waits.Add(pausedBody.GetProperty("retryAfterSeconds").GetInt32());
                runs.Add((label, answers, waits));
            }
            foreach (var (label, answers, waits) in runs.Skip(1))
            {
                Assert.True(answers.SequenceEqual(runs[0].Answers),
                    $"{language}: {label} answered differently from {runs[0].Label}:\n{string.Join("\n", answers)}\n---\n{string.Join("\n", runs[0].Answers)}");
                // The time left is the same rule for every address (a few seconds apart, as the runs were).
                for (var i = 0; i < waits.Count; i++)
                {
                    Assert.True(Math.Abs(waits[i] - runs[0].Waits[i]) <= 60, $"{language}: {label}, attempt {i + 1}: {waits[i]} s left against {runs[0].Waits[i]} s");
                }
            }
            // A failure before the pause states no policy (no number); the pause says it is one, in
            // the request's language, with the minutes left.
            var failure = runs[0].Answers[0];
            Assert.StartsWith("401|auth.signInFailed|", failure, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"[0-9٠-٩۰-۹]", failure["401|".Length..]);
            var pause = runs[0].Answers[^1];
            Assert.StartsWith("429|auth.signInPaused|", pause, StringComparison.Ordinal);
            Assert.Matches(language == "ar" ? @"\p{IsArabic}" : "paused", pause);
        }
    }

    [Fact]
    public async Task A_browser_that_signed_in_before_is_not_paused_by_failures_from_its_network_address()
    {
        // Critic p03 rounds 1-3: behind Docker every client arrives from the compose gateway, so one
        // person's failures paused the account for everyone. The owner's browser, which signed in
        // to the account before, now counts as a client of its own; everyone else behind the same
        // address (the attacker included) is still paused, and a device earned on one's own account
        // or a tampered cookie gives no fresh count on someone else's.
        var email = $"office.{Guid.NewGuid():N}@{Env.TenantA.EmailDomain}";
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        await CreateUserAsync(admin, email, "Owner-Password-2026");
        const string office = "203.0.113.50";
        using var owner = Env.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(owner, office, email, "Owner-Password-2026")).Status);

        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInAsync(office, email, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(office, email, "Owner-Password-2026")).Status);
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(owner, office, email, "Owner-Password-2026")).Status);

        // A device earned on the attacker's own account counts nothing on the owner's.
        using var attacker = Env.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(attacker, office, Env.Email(Env.TenantA, "viewer"), ErpTestEnvironment.Password)).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(attacker, office, email, "Owner-Password-2026")).Status);

        // A tampered cookie is ignored: still the office address, still paused.
        using var forger = Env.CreateClient(requestHeader: true);
        using var forged = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password = "Owner-Password-2026" }) };
        forged.Headers.Add("X-Forwarded-For", office);
        forged.Headers.Add("Cookie", "erp_device=W3siRSI6IkFBQUEiLCJEIjoiQkJCQiJ9XQ.bm90LWEtc2lnbmF0dXJl");
        using (var response = await forger.SendAsync(forged))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        // The owner's own failures still pause the owner's device.
        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInWithAsync(owner, office, email, $"Typo-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(owner, office, email, "Owner-Password-2026")).Status);
    }

    [Fact]
    public async Task A_set_up_code_still_signs_in_from_a_shared_address_another_client_paused_and_nothing_else_does()
    {
        // Critic p03 round 11: in the shipped deployment every client arrives from the compose
        // gateway, so an anonymous script's five wrong passwords kept a newly invited person (a
        // fresh browser: no device of the account) out for as long as it kept failing. From an
        // address many clients share, a valid set-up code now still signs in while that address
        // is paused. Nothing else gets past the pause: not a wrong code, not an expired code, not
        // a temporary password, not the person's new password from another browser, not the
        // attacker; the newcomer's success does not clear the attacker's failures; and from an
        // address of one client the pause holds for set-up codes too.
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var tag = Guid.NewGuid().ToString("N")[..10];
        var (newcomer, newcomerId, code) = await InviteAsync(admin, $"newcomer.{tag}@{Env.TenantA.EmailDomain}");
        const string gateway = "203.0.113.241";

        // An anonymous script behind the gateway fails until the gateway is paused on the account.
        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInAsync(gateway, newcomer, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        var (_, pausedBody) = await SignInAsync(gateway, newcomer, "Wrong-Password-99");
        var pausedAnswer = Answer(pausedBody);
        // Guessing set-up codes from the paused gateway: the same answer as any other attempt.
        foreach (var guess in new[] { "ABCD-EFGH-JKMN", code[..^1] + (code[^1] == 'A' ? 'B' : 'A'), code.ToLowerInvariant() + "x" })
        {
            var (status, body) = await SignInAsync(gateway, newcomer, guess);
            Assert.Equal(HttpStatusCode.TooManyRequests, status);
            Assert.Equal(pausedAnswer, Answer(body));
        }

        // The newcomer, a second client behind the same gateway with no device cookie, signs in
        // with the set-up code and chooses a password.
        using var browser = Env.CreateClient();
        var (first, firstBody) = await SignInWithAsync(browser, gateway, newcomer, code);
        Assert.Equal(HttpStatusCode.Conflict, first);
        Assert.Equal("auth.passwordChangeRequired", firstBody.GetProperty("code").GetString());
        const string chosen = "Newcomer-Chose-2026";
        var (signedIn, signedInBody) = await SignInWithAsync(browser, gateway, newcomer, code, chosen);
        Assert.True(signedIn == HttpStatusCode.OK, $"the set-up code from the shared gateway answered {(int)signedIn}: {signedInBody}");

        // Nothing else gets past the pause: the attacker is still paused (the newcomer's success
        // cleared none of its failures), and the new password from a browser that is not the
        // newcomer's is paused like any password.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(gateway, newcomer, "Wrong-Password-00")).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(gateway, newcomer, chosen)).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(gateway, newcomer, code)).Status);
        // The newcomer's browser is a known device of the account now.
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(browser, gateway, newcomer, chosen)).Status);

        // An expired code and a temporary password do not get past a pause on the gateway.
        var (late, lateId, lateCode) = await InviteAsync(admin, $"late.{tag}@{Env.TenantA.EmailDomain}");
        await using (var db = await Env.OpenAdminAsync())
        await using (var expire = new Npgsql.NpgsqlCommand("UPDATE identity.user_credentials SET expires_at = now() - interval '1 minute' WHERE id = @id", db))
        {
            expire.Parameters.AddWithValue("id", lateId);
            Assert.Equal(1, await expire.ExecuteNonQueryAsync());
        }
        var temporary = $"temporary.{tag}@{Env.TenantA.EmailDomain}";
        var created = await admin.PostAsJsonAsync("/api/identity/users",
            new { email = temporary, displayName = "Temporary", language = "en", password = "Temporary-Pass-2026", mustChangePassword = true, roleIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        foreach (var (email, right) in new[] { (late, lateCode), (temporary, "Temporary-Pass-2026") })
        {
            for (var i = 0; i < Attempts; i++)
            {
                var (status, body) = await SignInAsync(gateway, email, $"Wrong-Password-{i:D2}");
                AssertRefusedInTurn(i, status, body);
            }
            var (status2, body2) = await SignInAsync(gateway, email, right);
            Assert.Equal(HttpStatusCode.TooManyRequests, status2);
            Assert.Equal(pausedAnswer.Split('|')[0], Answer(body2).Split('|')[0]);
        }

        // From an address of one client (not shared), a paused client stays paused for set-up
        // codes as for passwords.
        var (own, _, ownCode) = await InviteAsync(admin, $"own.{tag}@{Env.TenantA.EmailDomain}");
        const string single = "198.51.100.77";
        for (var i = 0; i < Attempts; i++)
        {
            var (status, body) = await SignInAsync(single, own, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(single, own, ownCode)).Status);

        // The administrator can tell the attacker from the newcomer: the attempts name the gateway
        // as shared, the newcomer's success names its device, and the paused client is the gateway.
        var history = await admin.GetFromJsonAsync<JsonElement>($"/api/identity/users/{newcomerId}/sign-ins?take=100");
        var items = history.GetProperty("items").EnumerateArray().ToList();
        var failed = items.Where(a => a.GetProperty("outcome").GetString() == "failed").ToList();
        Assert.Equal(Threshold, failed.Count);
        Assert.All(failed, a =>
        {
            Assert.Equal(gateway, a.GetProperty("ipAddress").GetString());
            Assert.Equal("proxy", a.GetProperty("addressKind").GetString());
            Assert.False(a.TryGetProperty("device", out var device) && device.ValueKind == JsonValueKind.String);
        });
        var successes = items.Where(a => a.GetProperty("outcome").GetString() == "succeeded").ToList();
        Assert.Equal(2, successes.Count);
        var devices = successes.Select(a => a.GetProperty("device").GetString()).Distinct().ToList();
        Assert.Single(devices);
        Assert.False(string.IsNullOrEmpty(devices[0]));
        Assert.All(successes, a => Assert.Equal("proxy", a.GetProperty("addressKind").GetString()));
        var paused = Assert.Single(history.GetProperty("paused").EnumerateArray());
        Assert.Equal(gateway, paused.GetProperty("source").GetString());
        Assert.Equal("proxy", paused.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_device_let_in_signs_in_with_its_password_from_a_paused_shared_address_and_nothing_else_does()
    {
        // Critic p03 round 12: behind the shipped compose gateway an anonymous script's five wrong
        // passwords paused the account's owner on any new device (a new laptop, a fresh browser,
        // cleared cookies) with their right password, and the only way in was a new set-up code,
        // which throws the password away. Now the paused screen of such a browser shows a device
        // code; the owner (signed in elsewhere, recently) or an administrator enters it, and that
        // browser, and no other, signs in with its password. The attacker stays paused, other
        // fresh browsers stay paused, the code works only on the account it was entered for (not
        // the same address in another workspace), the approval is used up by the first sign-in,
        // and the device's own failures pause it like any client's.
        var email = $"owner.{Guid.NewGuid():N}@both.example";
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        // In A the owner keeps their own profile (identity.profile.update), as staff do.
        var role = await adminA.PostAsJsonAsync("/api/identity/roles",
            new { nameEn = $"Profile {email}", nameAr = $"الملف {email}", permissions = new[] { "identity.profile.update" } });
        Assert.Equal(HttpStatusCode.Created, role.StatusCode);
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var created = await adminA.PostAsJsonAsync("/api/identity/users",
            new { email, displayName = "Shared person", language = "en", password = "Password-Of-A-2026", mustChangePassword = false, roleIds = new[] { roleId } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await CreateUserAsync(adminB, email, "Password-Of-B-2026");
        var ownerId = await UserIdAsync(adminA, email);
        var ownerIdB = await UserIdAsync(adminB, email);
        const string gateway = "203.0.113.243";

        // An anonymous script behind the gateway pauses the gateway on the address.
        for (var i = 0; i < Threshold; i++)
        {
            var (status, body) = await SignInAsync(gateway, email, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }

        // The owner's new laptop, with the right password: paused, told the address is shared,
        // and given a device code that stays the same for this browser and differs for another.
        using var laptop = Env.CreateClient();
        var (paused, pausedBody) = await SignInWithAsync(laptop, gateway, email, "Password-Of-A-2026");
        Assert.Equal(HttpStatusCode.TooManyRequests, paused);
        Assert.Equal("auth.signInPaused", pausedBody.GetProperty("code").GetString());
        Assert.True(pausedBody.GetProperty("sharedAddress").GetBoolean());
        var code = pausedBody.GetProperty("deviceCode").GetString()!;
        Assert.Matches("^[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}$", code);
        Assert.DoesNotContain(code, pausedBody.GetProperty("title").GetString()!, StringComparison.Ordinal);
        Assert.Equal(code, (await SignInWithAsync(laptop, gateway, email, "Password-Of-A-2026")).Body.GetProperty("deviceCode").GetString());
        using var stranger = Env.CreateClient();
        var strangerCode = (await SignInWithAsync(stranger, gateway, email, "Password-Of-A-2026")).Body.GetProperty("deviceCode").GetString()!;
        Assert.NotEqual(code, strangerCode);
        // From an address of one client a paused answer carries no device code.
        const string single = "198.51.100.143";
        for (var i = 0; i < Threshold; i++)
        {
            await SignInAsync(single, email, $"Wrong-Password-{i:D2}");
        }
        var (_, singleBody) = await SignInAsync(single, email, "Password-Of-A-2026");
        Assert.Equal("auth.signInPaused", singleBody.GetProperty("code").GetString());
        Assert.False(singleBody.TryGetProperty("deviceCode", out _));

        // A code that is not one is refused, and approving is not done on oneself through the
        // administrators' endpoint.
        var bad = await adminA.PostAsJsonAsync($"/api/identity/users/{ownerId}/devices/approve", new { code = "K7QM-3XR" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var adminId = await UserIdAsync(adminA, Env.Email(Env.TenantA, "admin"));
        Assert.Equal(HttpStatusCode.Forbidden, (await adminA.PostAsJsonAsync($"/api/identity/users/{adminId}/devices/approve", new { code })).StatusCode);

        // The administrator lets the laptop in (the code typed in lower case, without the hyphen).
        var approved = await adminA.PostAsJsonAsync($"/api/identity/users/{ownerId}/devices/approve", new { code = code.Replace("-", "").ToLowerInvariant() });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var until = (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("until").GetDateTimeOffset();
        Assert.InRange(until, DateTimeOffset.UtcNow.AddMinutes(4), DateTimeOffset.UtcNow.AddDays(1));
        var waiting = await adminA.GetFromJsonAsync<JsonElement>($"/api/identity/users/{ownerId}/sign-ins?take=1");
        Assert.Equal(JsonValueKind.String, waiting.GetProperty("deviceApprovalUntil").ValueKind);

        // Nobody else gets in: the script, a fresh browser, the stranger with its own code.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(gateway, email, "Password-Of-A-2026")).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(stranger, gateway, email, "Password-Of-A-2026")).Status);
        // The same address in tenant B: the approval was made in A, so B's account stays paused
        // for the laptop too (its attempt is recorded there as paused, not checked).
        var (other, _) = await SignInWithAsync(laptop, gateway, email, "Password-Of-B-2026");
        Assert.NotEqual(HttpStatusCode.OK, other);
        var historyB = await adminB.GetFromJsonAsync<JsonElement>($"/api/identity/users/{ownerIdB}/sign-ins?take=1");
        Assert.Equal("throttled", historyB.GetProperty("items")[0].GetProperty("outcome").GetString());

        // The laptop signs in to A with its right password; the approval is used up and the
        // laptop is a known device from now on.
        var (signedIn, signedInBody) = await SignInWithAsync(laptop, gateway, email, "Password-Of-A-2026");
        Assert.True(signedIn == HttpStatusCode.OK, $"the device let in answered {(int)signedIn}: {signedInBody}");
        Assert.Equal(Env.TenantA.Code, signedInBody.GetProperty("tenant").GetProperty("code").GetString());
        var after = await adminA.GetFromJsonAsync<JsonElement>($"/api/identity/users/{ownerId}/sign-ins?take=5");
        Assert.True(after.GetProperty("deviceApprovalUntil").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        var success = after.GetProperty("items").EnumerateArray().First(a => a.GetProperty("outcome").GetString() == "succeeded");
        Assert.False(string.IsNullOrEmpty(success.GetProperty("device").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(laptop, gateway, email, "Password-Of-A-2026")).Status);
        // The gateway is still paused for everyone else, and the stranger's code was never let in.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(gateway, email, "Password-Of-A-2026")).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(stranger, gateway, email, "Password-Of-A-2026")).Status);

        // A device let in that keeps failing pauses itself, as any client does.
        using var tablet = Env.CreateClient();
        var tabletCode = (await SignInWithAsync(tablet, gateway, email, "Password-Of-A-2026")).Body.GetProperty("deviceCode").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await adminA.PostAsJsonAsync($"/api/identity/users/{ownerId}/devices/approve", new { code = tabletCode })).StatusCode);
        for (var i = 0; i < Threshold; i++)
        {
            var (status, body) = await SignInWithAsync(tablet, gateway, email, $"Wrong-Password-{i:D2}");
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(tablet, gateway, email, "Password-Of-A-2026")).Status);

        // The owner, signed in elsewhere and recently, lets a device of their own in (My account);
        // a session signed in long ago may not.
        using var phone = await Env.SignInAsync(email, "Password-Of-A-2026", Env.TenantA.Code);
        using var desktop = Env.CreateClient();
        var desktopCode = (await SignInWithAsync(desktop, gateway, email, "Password-Of-A-2026")).Body.GetProperty("deviceCode").GetString()!;
        await using (var db = await Env.OpenAdminAsync())
        await using (var age = new Npgsql.NpgsqlCommand(
            "UPDATE identity.sessions SET created_at = created_at - interval '2 hours' WHERE user_id = @id AND revoked_at IS NULL", db))
        {
            age.Parameters.AddWithValue("id", ownerId);
            Assert.True(await age.ExecuteNonQueryAsync() >= 1);
        }
        var stale = await phone.PostAsJsonAsync("/api/identity/me/devices/approve", new { code = desktopCode });
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        Assert.Equal("auth.recentSignInRequiredDevice", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInWithAsync(desktop, gateway, email, "Password-Of-A-2026")).Status);
        using var fresh = await Env.SignInAsync(email, "Password-Of-A-2026", Env.TenantA.Code);
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostAsJsonAsync("/api/identity/me/devices/approve", new { code = desktopCode })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInWithAsync(desktop, gateway, email, "Password-Of-A-2026")).Status);
    }

    /// <summary>
    /// Critic p03 round 15 (a release blocker): e-mail addresses are not unique across workspaces,
    /// and every sign-in attempt at an address wrote a 'failed' row, with its time, the client's
    /// address and browser, into every other workspace's account with the same e-mail. So tenant A
    /// added a user with an outsider's address (a plain invitation, no password) and watched each of
    /// that person's sign-ins to their own workspace B. Here B's user signs in, right and wrong,
    /// naming workspace B or from their own browser (one that signed in to B before), from a client
    /// of their own and from an address many share, until that client is paused, and once more while
    /// paused: tenant A's account with the same e-mail gains no sign-in row and no pause, nothing of
    /// B's browser appears in tenant A, A can still remove its user, and A's invitee still signs in
    /// with the set-up code. B's own history keeps B's sign-ins, and with the address in B alone B's
    /// failures are recorded as before. (A wrong password that names no workspace, from a client
    /// known on no account, carries nothing that tells whose attempt it was: it is recorded alike in
    /// every account with the address, so that A's view of its own user never depends on whether
    /// another workspace has the address; critic p03 round 16, the next test.)
    /// </summary>
    [Fact]
    public async Task A_sign_in_to_one_workspace_leaves_no_trace_in_another_workspaces_account_with_the_same_email()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var email = $"watched.{tag}@{Env.TenantB.EmailDomain}";
        var agent = $"VictimBrowser/9.9 (b-laptop-{tag})";
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        await CreateUserAsync(adminB, email, "Password-Of-B-2026");
        var idB = await UserIdAsync(adminB, email);

        // With the address in workspace B alone, B's history records B's failures as it always did.
        Assert.Equal(HttpStatusCode.Unauthorized, (await AttemptAsync("198.51.100.60", email, "Wrong-Password-00", null, agent)).Status);
        var before = await HistoryAsync(adminB, idB);
        Assert.Equal(1, before.GetProperty("total").GetInt32());
        Assert.Equal("failed", before.GetProperty("items")[0].GetProperty("outcome").GetString());

        // Tenant A adds a user with B's user's address: an invitation, nobody knows its code.
        var (_, idA, setupCode) = await InviteAsync(adminA, email);

        // B's user signs in to B: right and wrong, naming workspace B or not, from their own browser
        // (it signed in to B before: the second sign-in is already as its known device), from other
        // clients, and from an address many clients share, until a client is paused.
        var b = Env.TenantB.Code;
        using var browser = Env.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await AttemptWithAsync(browser, "198.51.100.61", email, "Password-Of-B-2026", null, agent)).Status);
        Assert.Equal(HttpStatusCode.OK, (await AttemptWithAsync(browser, "198.51.100.61", email, "Password-Of-B-2026", b, agent)).Status);
        Assert.Equal(HttpStatusCode.OK, (await AttemptAsync("198.51.100.61", email, "Password-Of-B-2026", null, agent)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AttemptAsync("198.51.100.61", email, "Wrong-Password-01", b, agent)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AttemptAsync("198.51.100.62", email, "Wrong-Password-02", b, agent)).Status);
        Assert.Equal(HttpStatusCode.OK, (await AttemptAsync("203.0.113.241", email, "Password-Of-B-2026", b, agent)).Status);
        for (var i = 0; i < Threshold; i++)
        {
            var (status, body) = await AttemptAsync("198.51.100.63", email, $"Wrong-Password-1{i}", b, agent);
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AttemptAsync("198.51.100.63", email, "Password-Of-B-2026", b, agent)).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AttemptAsync("198.51.100.63", email, "Password-Of-B-2026", null, agent)).Status);
        for (var i = 0; i < Threshold; i++)
        {
            var (status, body) = await AttemptWithAsync(browser, "198.51.100.64", email, $"Typo-Password-2{i}", null, agent);
            AssertRefusedInTurn(i, status, body);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AttemptWithAsync(browser, "198.51.100.64", email, "Password-Of-B-2026", null, agent)).Status);

        // Tenant A sees nothing of it: no row, no pause, through the API and in the database.
        var historyA = await HistoryAsync(adminA, idA);
        Assert.Equal(0, historyA.GetProperty("total").GetInt32());
        Assert.Empty(historyA.GetProperty("items").EnumerateArray());
        Assert.Empty(historyA.GetProperty("paused").EnumerateArray());
        await using (var db = await Env.OpenAdminAsync())
        await using (var count = new Npgsql.NpgsqlCommand(
            "SELECT count(*) FROM identity.sign_in_attempts WHERE tenant_id = @a AND (user_id = @u OR user_agent LIKE @marker)", db))
        {
            count.Parameters.AddWithValue("a", Env.TenantA.Id);
            count.Parameters.AddWithValue("u", idA);
            count.Parameters.AddWithValue("marker", $"%{tag}%");
            Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
        }

        // B's own history keeps B's sign-ins, the known browser's failures among them.
        var historyB = await HistoryAsync(adminB, idB);
        var items = historyB.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(4, items.Count(i => i.GetProperty("outcome").GetString() == "succeeded"));
        Assert.Contains(items, i => i.GetProperty("userAgent").GetString() == agent);
        Assert.Contains(items, i => i.GetProperty("outcome").GetString() == "failed" && i.GetProperty("device").ValueKind == JsonValueKind.String);
        Assert.Contains(items, i => i.GetProperty("outcome").GetString() == "failed" && i.GetProperty("ipAddress").GetString() == "198.51.100.63");

        // A's invitee is not paused anywhere by B's failures, and A can still remove its user.
        Assert.Equal(HttpStatusCode.Conflict, (await AttemptAsync("198.51.100.65", email, setupCode, Env.TenantA.Code, "Invitee/1.0")).Status);
        Assert.Equal(0, (await HistoryAsync(adminA, idA)).GetProperty("total").GetInt32());
        var removed = await adminA.DeleteAsync($"/api/identity/users/{idA}");
        Assert.True(removed.IsSuccessStatusCode, $"{(int)removed.StatusCode} {await removed.Content.ReadAsStringAsync()}");
    }

    /// <summary>
    /// Critic p03 round 16 (a release blocker): what a workspace sees of its own user whose e-mail is
    /// an outsider's must not depend on whether that address has an account in another workspace.
    /// Round 16 recorded a wrong password only when exactly one account had the address, so tenant A
    /// invited a user with any address, failed one sign-in and read from its own history whether the
    /// address existed anywhere else. Here A does the same to two outside addresses, one that no
    /// other workspace has and one that workspace B has (with a history of its own), and everything A
    /// can observe must be the same for both: every answer (status, code, words, Retry-After, the
    /// pause and its time left) to wrong passwords with no workspace, naming A, naming B, in Arabic,
    /// until paused, to the right set-up code while paused and afterwards; A's user's sign-in history
    /// (rows, outcomes, clients, kinds, the paused clients), the user record, its audit history and
    /// whether A may delete it; and the time a wrong password takes to be answered (the typed
    /// password is worked out under each account's salt, which took one more key derivation per
    /// further workspace when done one after another).
    /// </summary>
    [Fact]
    public async Task What_a_workspace_sees_of_its_user_with_an_outside_email_is_the_same_whether_or_not_another_workspace_has_the_address()
    {
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (nowhere, elsewhere) = await OutsideAddressesAsync(adminB, tag, "198.51.100.90");

        var seenNowhere = await ProbeOutsideAddressAsync(adminA, nowhere, "198.18.21");
        var seenElsewhere = await ProbeOutsideAddressAsync(adminA, elsewhere, "198.18.22");
        AssertSameView(seenNowhere, seenElsewhere);
        // Not blind: A's view holds the attempts it made at its own user.
        Assert.Contains(seenNowhere.View, line => line.StartsWith("history:failed|c1|", StringComparison.Ordinal));

        await AssertSameTimingAsync(nowhere, elsewhere, "198.18.23", "198.18.24");
    }

    /// <summary>The check above catches the round-16 function: a wrong password recorded only when
    /// exactly one account has the address (planted into this environment's sign-in function, then
    /// put back).</summary>
    [Fact]
    public async Task The_outside_address_check_catches_a_history_that_depends_on_how_many_workspaces_have_the_address()
    {
        using var adminA = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var adminB = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (nowhere, elsewhere) = await OutsideAddressesAsync(adminB, tag, "198.51.100.91");

        const string signature = "identity.verify_sign_in(text, text[], text, text, text, integer, integer, boolean, text, bytea, text)";
        const string reviewed = "ELSE true -- unattributed: every account with the address";
        await using var admin = await Env.OpenAdminAsync();
        string definition;
        await using (var read = new Npgsql.NpgsqlCommand($"SELECT pg_get_functiondef('{signature}'::regprocedure)", admin))
        {
            definition = (string)(await read.ExecuteScalarAsync())!;
        }
        Assert.Contains(reviewed, definition, StringComparison.Ordinal);
        await ReplaceFunctionAsync(admin, definition.Replace(reviewed, "ELSE cardinality(v_rec_t) = 1 -- planted: round 16", StringComparison.Ordinal));
        try
        {
            var seenNowhere = await ProbeOutsideAddressAsync(adminA, nowhere, "198.18.31");
            var seenElsewhere = await ProbeOutsideAddressAsync(adminA, elsewhere, "198.18.32");
            var caught = Record.Exception(() => AssertSameView(seenNowhere, seenElsewhere));
            Assert.NotNull(caught);
            Assert.StartsWith("tenant A's history", caught.Message, StringComparison.Ordinal);
            // Caught on the history itself: the planted rule leaves A's rows out only where B has the address.
            static List<string> History(OutsideView seen) => seen.View.Where(l => l.StartsWith("history", StringComparison.Ordinal)).ToList();
            Assert.False(History(seenNowhere).SequenceEqual(History(seenElsewhere)), "the planted rule changed nothing A sees in its history");
        }
        finally
        {
            await ReplaceFunctionAsync(admin, definition);
        }
    }

    /// <summary>Two outside addresses (on no workspace's domain): one no account has, and one workspace
    /// B has, whose user signed in from their own browser twice (a history and a known device of its own).</summary>
    private async Task<(string Nowhere, string Elsewhere)> OutsideAddressesAsync(HttpClient adminB, string tag, string bClient)
    {
        var nowhere = $"outside.{tag}.n@elsewhere.example";
        var elsewhere = $"outside.{tag}.e@elsewhere.example";
        await CreateUserAsync(adminB, elsewhere, "Password-Of-B-2026");
        using var browser = Env.CreateClient();
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await AttemptWithAsync(browser, bClient, elsewhere, "Password-Of-B-2026", null, "OutsiderBrowser/1.0")).Status);
        }
        return (nowhere, elsewhere);
    }

    private sealed record OutsideView(List<string> Answers, List<int> Waits, List<string> View);

    /// <summary>What tenant A sees when it invites a user with <paramref name="email"/> and signs in
    /// at it from clients <paramref name="net"/>.1 to .6 (each answer and A's own records afterwards,
    /// with the clients named c1 to c6 and nothing else that differs by address).</summary>
    private async Task<OutsideView> ProbeOutsideAddressAsync(HttpClient adminA, string email, string net)
    {
        var view = new List<string>();
        static string Keys(JsonElement body) =>
            body.ValueKind == JsonValueKind.Object ? string.Join(",", body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)) : body.ValueKind.ToString();
        async Task<JsonElement> ActAsync(string what, HttpResponseMessage response)
        {
            using (response)
            {
                var text = await response.Content.ReadAsStringAsync();
                var body = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
                view.Add($"{what} {(int)response.StatusCode} {Text(body, "code")} {Keys(body)}");
                return body;
            }
        }
        // Adding the user (an invitation): the same answer whether or not the address is elsewhere.
        var created = await ActAsync("create", await adminA.PostAsJsonAsync("/api/identity/users",
            new { email, displayName = "Invited person", language = "en", roleIds = Array.Empty<Guid>() }));
        var id = created.GetProperty("id").GetGuid();
        var code = created.GetProperty("setupCode").GetString()!;
        var found = await adminA.GetFromJsonAsync<JsonElement>($"/api/identity/users?search={Uri.EscapeDataString(email)}");
        view.Add($"search {found.GetProperty("total").GetInt32()}");
        const string agent = "Prober/1.0";
        var answers = new List<string>();
        var waits = new List<int>();
        async Task AskAsync(int client, string password, string? workspace, string language = "en")
        {
            using var http = Env.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password, workspace }) };
            request.Headers.Add("X-Forwarded-For", $"{net}.{client}");
            request.Headers.TryAddWithoutValidation("User-Agent", agent);
            request.Headers.AcceptLanguage.ParseAdd(language);
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var wait = body.TryGetProperty("retryAfterSeconds", out var seconds) ? seconds.GetInt32() : 0;
            answers.Add(string.Join("|", (int)response.StatusCode, Text(body, "code"), Text(body, "title"), Text(body, "language"),
                response.Headers.RetryAfter is null ? "-" : "retry-after", body.TryGetProperty("pausedUntil", out _) ? "until" : "-",
                string.Join(",", response.Headers.Select(h => h.Key.ToLowerInvariant()).Where(h => h is not ("date" or "traceparent" or "request-id")).Order(StringComparer.Ordinal))));
            waits.Add(wait);
        }
        await AskAsync(1, "Wrong-Password-1", null);
        await AskAsync(2, "Wrong-Password-2", Env.TenantA.Code);
        await AskAsync(3, "Wrong-Password-3", Env.TenantB.Code);
        await AskAsync(4, "Wrong-Password-4", null, "ar");
        for (var i = 0; i < Threshold; i++)
        {
            await AskAsync(5, $"Wrong-Password-5{i}", null);
        }
        await AskAsync(5, code, Env.TenantA.Code);
        await AskAsync(5, code, null);
        await AskAsync(6, code, null);

        // The administrator's own actions on the user: letting a device in (a code nobody issued),
        // allowing sign-in again, and a new set-up code.
        await ActAsync("approve", await adminA.PostAsJsonAsync($"/api/identity/users/{id}/devices/approve", new { code = "K7QM-3XRA" }));
        await ActAsync("unblock", await adminA.PostAsync($"/api/identity/users/{id}/unblock", null));
        await ActAsync("reset", await adminA.PostAsJsonAsync($"/api/identity/users/{id}/password", new { password = (string?)null, mustChangePassword = true }));

        string Client(string? address) => address is null ? "-" : address.StartsWith(net + ".", StringComparison.Ordinal) ? "c" + address[(net.Length + 1)..] : address;
        var history = await HistoryAsync(adminA, id);
        view.Add($"history total {history.GetProperty("total").GetInt32()}");
        view.AddRange(history.GetProperty("items").EnumerateArray().Select(i => string.Join("|", "history:" + Text(i, "outcome"), Client(Text(i, "ipAddress")),
            Text(i, "addressKind"), i.GetProperty("device").ValueKind == JsonValueKind.String ? "device" : "-", Text(i, "method"), Text(i, "userAgent"),
            i.GetProperty("sessionActive").GetBoolean())));
        view.AddRange(history.GetProperty("paused").EnumerateArray().Select(p => string.Join("|", "paused", Client(Text(p, "source")), Text(p, "kind"), p.GetProperty("failures").GetInt32())));
        view.Add($"approval {history.GetProperty("deviceApprovalUntil").ValueKind}");
        var user = await adminA.GetFromJsonAsync<JsonElement>($"/api/identity/users/{id}");
        // (The version is the row's transaction number, different for any two rows; only that it is there.)
        view.Add(string.Join("|", "user", Text(user, "isActive"), user.GetProperty("lastSignInAt").ValueKind, Text(user, "pendingSetup"), user.GetProperty("version").ValueKind));
        var audit = await adminA.GetFromJsonAsync<JsonElement>($"/api/audit/records/{id}?take=200");
        view.AddRange(audit.GetProperty("items").EnumerateArray().Select(e => string.Join("|", "audit", Text(e, "action"), Text(e, "actorKind"), Text(e, "table"),
            string.Join(",", e.GetProperty("changes").EnumerateArray().Select(c => Text(c, "field")).Order(StringComparer.Ordinal)))));
        await ActAsync("delete", await adminA.DeleteAsync($"/api/identity/users/{id}"));
        return new OutsideView(answers, waits, view);
    }

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value.ToString() : "-";

    private static void AssertSameView(OutsideView nowhere, OutsideView elsewhere)
    {
        Assert.True(nowhere.Answers.SequenceEqual(elsewhere.Answers),
            $"answers to sign-ins at the outside address differ by whether another workspace has it:\n{string.Join("\n", nowhere.Answers)}\n---\n{string.Join("\n", elsewhere.Answers)}");
        for (var i = 0; i < nowhere.Waits.Count; i++)
        {
            Assert.True(Math.Abs(nowhere.Waits[i] - elsewhere.Waits[i]) <= 60, $"attempt {i + 1}: {elsewhere.Waits[i]} s left against {nowhere.Waits[i]} s");
        }
        Assert.True(nowhere.View.SequenceEqual(elsewhere.View),
            $"tenant A's history, record or audit of its own user differs by whether another workspace has the address:\n{string.Join("\n", nowhere.View)}\n---\n{string.Join("\n", elsewhere.View)}");
    }

    /// <summary>A wrong password at each address, from a fresh client each time, in pairs whose order
    /// alternates: the answer to the address another workspace has must come no later than the gate's
    /// tolerance (a quarter of the typical answer, at least 15 ms) than the answer to the address no
    /// other workspace has. One more key derivation, the fault this catches, is about 50 ms on an idle
    /// machine and grows with load as the rest of the answer does.</summary>
    private async Task AssertSameTimingAsync(string nowhere, string elsewhere, string netNowhere, string netElsewhere)
    {
        const int warmUp = 3, pairs = 21;
        var times = new List<(double Nowhere, double Elsewhere)>();
        for (var i = 0; i < warmUp + pairs; i++)
        {
            double a, b;
            if (i % 2 == 0)
            {
                a = await TimedFailureAsync($"{netNowhere}.{i + 1}", nowhere);
                b = await TimedFailureAsync($"{netElsewhere}.{i + 1}", elsewhere);
            }
            else
            {
                b = await TimedFailureAsync($"{netElsewhere}.{i + 1}", elsewhere);
                a = await TimedFailureAsync($"{netNowhere}.{i + 1}", nowhere);
            }
            if (i >= warmUp)
            {
                times.Add((a, b));
            }
        }
        static double Median(IEnumerable<double> values)
        {
            var sorted = values.Order().ToArray();
            return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
        }
        var typical = Median(times.Select(t => t.Nowhere));
        var difference = Median(times.Select(t => t.Elsewhere - t.Nowhere));
        var tolerance = Math.Max(15, typical / 4);
        Assert.True(Math.Abs(difference) <= tolerance,
            $"a wrong password at an address another workspace has is answered {difference:F1} ms apart (median of {pairs} pairs; tolerance {tolerance:F1} ms, typical answer {typical:F1} ms):\n" +
            string.Join("\n", times.Select(t => $"{t.Nowhere:F1} / {t.Elsewhere:F1}")));
    }

    private async Task<double> TimedFailureAsync(string clientAddress, string email)
    {
        using var client = Env.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password = "Wrong-Password-Timed" }) };
        request.Headers.Add("X-Forwarded-For", clientAddress);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var response = await client.SendAsync(request);
        await response.Content.ReadAsByteArrayAsync();
        watch.Stop();
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        return watch.Elapsed.TotalMilliseconds;
    }

    /// <summary>Replaces the sign-in function in this environment's database with
    /// <paramref name="definition"/> (CREATE OR REPLACE, as its owner, the way its migrations do).</summary>
    private static async Task ReplaceFunctionAsync(Npgsql.NpgsqlConnection admin, string definition)
    {
        await using var tx = await admin.BeginTransactionAsync();
        await using (var command = new Npgsql.NpgsqlCommand(
            $"GRANT CREATE ON SCHEMA identity TO erp_auth; SET LOCAL ROLE erp_auth; {definition}; RESET ROLE; REVOKE CREATE ON SCHEMA identity FROM erp_auth;", admin, tx))
        {
            await command.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> AttemptAsync(string clientAddress, string email, string password, string? workspace, string userAgent)
    {
        using var client = Env.CreateClient();
        return await AttemptWithAsync(client, clientAddress, email, password, workspace, userAgent);
    }


    private static async Task<JsonElement> HistoryAsync(HttpClient admin, Guid id) =>
        await admin.GetFromJsonAsync<JsonElement>($"/api/identity/users/{id}/sign-ins?take=200");

    private static async Task<(HttpStatusCode Status, JsonElement Body)> AttemptWithAsync(HttpClient client, string clientAddress, string email, string password, string? workspace, string userAgent)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password, workspace }) };
        request.Headers.Add("X-Forwarded-For", clientAddress);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static async Task<Guid> UserIdAsync(HttpClient admin, string email)
    {
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/identity/users?search={Uri.EscapeDataString(email)}");
        return list.GetProperty("items").EnumerateArray().Single(u => u.GetProperty("email").GetString() == email).GetProperty("id").GetGuid();
    }

    /// <summary>Invite a user (no password): their address, id and one-time set-up code.</summary>
    private static async Task<(string Email, Guid Id, string Code)> InviteAsync(HttpClient admin, string email)
    {
        var response = await admin.PostAsJsonAsync("/api/identity/users", new { email, displayName = "Invited person", language = "en", roleIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (email, body.GetProperty("id").GetGuid(), body.GetProperty("setupCode").GetString()!);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SignInWithAsync(HttpClient client, string clientAddress, string email, string password, string? newPassword = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password, newPassword }) };
        request.Headers.Add("X-Forwarded-For", clientAddress);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    /// <summary>The failure limit the gate environment runs with (clamped as the sign-in function does).</summary>
    private int Threshold => Math.Clamp(int.Parse(Env.Factory.Services.GetRequiredService<IConfiguration>()["Erp:Auth:LockoutThreshold"] ?? "5",
        System.Globalization.CultureInfo.InvariantCulture), 3, 50);

    /// <summary>The (0-based) <paramref name="attempt"/>-th failure in a row from one client at one
    /// address: refused as a failure until the limit is reached, then (the attempt that reaches it
    /// included) paused, with the time it lifts.</summary>
    private void AssertRefusedInTurn(int attempt, HttpStatusCode status, JsonElement body)
    {
        if (attempt < Threshold - 1)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("auth.signInFailed", body.GetProperty("code").GetString());
            Assert.False(body.TryGetProperty("pausedUntil", out _));
            return;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, status);
        Assert.Equal("auth.signInPaused", body.GetProperty("code").GetString());
        var until = body.GetProperty("pausedUntil").GetDateTimeOffset();
        Assert.InRange(until, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        Assert.InRange(body.GetProperty("retryAfterSeconds").GetInt32(), 1, 86_400);
    }

    private static async Task DeactivateAsync(HttpClient admin, string email)
    {
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/identity/users?search={Uri.EscapeDataString(email)}");
        var id = list.GetProperty("items").EnumerateArray().Single(u => u.GetProperty("email").GetString() == email).GetProperty("id").GetGuid();
        var user = await admin.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>($"/api/identity/users/{id}") ?? [];
        user["isActive"] = false;
        var response = await admin.PutAsJsonAsync($"/api/identity/users/{id}", user);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Answer(JsonElement body) =>
        $"{body.GetProperty("code").GetString()}|{body.GetProperty("title").GetString()}";

    private async Task<(HttpStatusCode Status, JsonElement Body)> SignInAsync(string clientAddress, string email, string password, string language = "en")
    {
        using var client = Env.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in") { Content = JsonContent.Create(new { email, password }) };
        request.Headers.Add("X-Forwarded-For", clientAddress);
        request.Headers.AcceptLanguage.ParseAdd(language);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static async Task CreateUserAsync(HttpClient admin, string email, string password)
    {
        var response = await admin.PostAsJsonAsync("/api/identity/users",
            new { email, displayName = "Shared person", language = "en", password, mustChangePassword = false, roleIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
