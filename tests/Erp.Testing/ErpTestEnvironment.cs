using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Erp.Kernel.Data;
using Erp.Kernel.Seeding;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Erp.Testing;

/// <summary>
/// A real PostgreSQL (Testcontainers) bootstrapped, migrated and seeded exactly like production:
/// roles created by the bootstrap, migrations applied as the owner role, seed data written by the
/// application role through row-level security. The web app runs in memory and connects only as
/// the application role.
/// <para>
/// Each environment has a database of its own on one PostgreSQL server per test process
/// (<see cref="TestDatabaseServer"/>), not a server of its own: starting a container per test
/// class made the suite spend most of its time starting servers and migrating. Gate environments
/// (<see cref="StartGateAsync"/>) are copied from a template database that the same bootstrap,
/// migrations and seeding produced once per process and settings (PostgreSQL
/// <c>CREATE DATABASE … TEMPLATE</c>); every copy then runs the bootstrap and the migrator again
/// (database privileges, no pending migration, the security invariants) before it is used.
/// Environments of an explicit <see cref="SeedPlan"/> (<see cref="StartAsync"/>) are seeded in
/// their own database as before.
/// </para>
/// </summary>
public sealed class ErpTestEnvironment : IAsyncDisposable
{
    public const string Password = "Gate-Pass-2026!";

    private ErpTestEnvironment(TestDatabaseServer server, string database, ErpAppFactory factory, SeedPlan plan, string admin, string owner, string app)
    {
        Server = server;
        DatabaseName = database;
        Factory = factory;
        Plan = plan;
        AdminConnectionString = admin;
        OwnerConnectionString = owner;
        AppConnectionString = app;
    }

    private TestDatabaseServer Server { get; }

    /// <summary>The PostgreSQL server (shared by every environment of this test process).</summary>
    public PostgreSqlContainer Container => Server.Container;

    /// <summary>The port the environment connects to the server on.</summary>
    public int DatabasePort => Server.Port;

    /// <summary>This environment's database on <see cref="Container"/>.</summary>
    public string DatabaseName { get; }

    public ErpAppFactory Factory { get; }
    public SeedPlan Plan { get; }

    /// <summary>The configuration the app was started with (connection strings, test settings).</summary>
    public IReadOnlyDictionary<string, string?> Settings => Factory.Settings;

    /// <summary>
    /// A second, independent app process over the same database: its own service provider,
    /// singletons, static-free caches and endpoint closures, none of which any other caller has
    /// touched. (Static fields are shared with <see cref="Factory"/>, as both run in this test
    /// process.) The caller disposes it.
    /// </summary>
    public ErpAppFactory StartFreshProcess() => new(new Dictionary<string, string?>(Factory.Settings));

    /// <summary>Superuser on the ERP database (bypasses row-level security). For inspection only.</summary>
    public string AdminConnectionString { get; }
    public string OwnerConnectionString { get; }
    public string AppConnectionString { get; }

    public SeedTenant TenantA => Plan.Tenants[0];
    public SeedTenant TenantB => Plan.Tenants[1];

    /// <summary>The gate profile: tenant A (attacker) and tenant B (victim, full of canaries),
    /// copied from this process's gate template for <paramref name="settings"/>.</summary>
    public static async Task<ErpTestEnvironment> StartGateAsync(IDictionary<string, string?>? settings = null)
    {
        settings = WithGateDefaults(settings);
        var server = await TestDatabaseServer.GetAsync();
        var template = await server.GateTemplateAsync(settings, async templateDatabase =>
        {
            var plan = SeedPlan.Gate(NewCanary(), Password);
            return (await SeedAsync(server, templateDatabase, plan, settings), plan);
        });
        var database = server.NewDatabaseName();
        await server.CopyAsync(template.Database, database);
        var factory = new ErpAppFactory(server.Configuration(database, settings));
        try
        {
            // The copy is checked like a fresh database: privileges on the database itself (not
            // copied by PostgreSQL), no pending migration and the security invariants.
            await server.BootstrapAsync(factory);
            await factory.Services.GetRequiredService<DatabaseMigrator>().MigrateAsync();
        }
        catch
        {
            await factory.DisposeAsync();
            await server.DropAsync(database);
            throw;
        }
        return server.Environment(database, factory, template.Plan);
    }

    public static string NewCanary() => "CNRY" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5));

    /// <summary>A database of its own, bootstrapped, migrated and seeded with <paramref name="plan"/>.</summary>
    public static async Task<ErpTestEnvironment> StartAsync(SeedPlan plan, IDictionary<string, string?>? settings = null)
    {
        var server = await TestDatabaseServer.GetAsync();
        // A copy of this process's migrated template for these settings (round 24): the database is
        // still the environment's own and seeded here with its own plan, only the migrations are not
        // run again for it. The copy goes through the bootstrap and the migrator like any gate copy.
        var template = await server.MigratedTemplateAsync(settings, async templateDatabase =>
        {
            var host = new ErpAppFactory(server.Configuration(templateDatabase, settings));
            try
            {
                await server.BootstrapAsync(host);
                await host.Services.GetRequiredService<DatabaseMigrator>().MigrateAsync();
                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        });
        var database = server.NewDatabaseName();
        await server.CopyAsync(template, database);
        var factory = await SeedAsync(server, database, plan, settings);
        return server.Environment(database, factory, plan);
    }

    /// <summary>Bootstrap, migrate and seed <paramref name="database"/> through a new app host.</summary>
    private static async Task<ErpAppFactory> SeedAsync(TestDatabaseServer server, string database, SeedPlan plan, IDictionary<string, string?>? settings)
    {
        var factory = new ErpAppFactory(server.Configuration(database, settings));
        try
        {
            var services = factory.Services;
            await server.BootstrapAsync(factory);
            await services.GetRequiredService<DatabaseMigrator>().MigrateAsync();
            await services.GetRequiredService<SeedRunner>().RunAsync(plan);
            return factory;
        }
        catch
        {
            await factory.DisposeAsync();
            await server.DropAsync(database);
            throw;
        }
    }

    /// <summary>Settings a test project gives every gate environment it starts, under each test's
    /// own (set once by the project's module initializer; the gate project's own lets a session add a
    /// passkey for an hour after signing in, so tenant B's own writes in a gate that runs for half an
    /// hour still add their passkeys). Empty for every other project.</summary>
    public static IReadOnlyDictionary<string, string?> ProjectGateSettings { get; set; } = new Dictionary<string, string?>();

    private static Dictionary<string, string?> WithGateDefaults(IDictionary<string, string?>? settings)
    {
        var merged = new Dictionary<string, string?>(ProjectGateSettings);
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            merged[key] = value;
        }
        return merged;
    }

    internal static ErpTestEnvironment Create(TestDatabaseServer server, string database, ErpAppFactory factory, SeedPlan plan, string admin, string owner, string app) =>
        new(server, database, factory, plan, admin, owner, app);

    /// <summary>Run the product's bootstrap (roles, database, privileges) for this environment
    /// again. The roles are shared by every environment of the server, so bootstraps take turns.</summary>
    public Task BootstrapAsync() => Server.BootstrapAsync(Factory);

    /// <summary>An unauthenticated client that sends the X-Erp-Request header.</summary>
    public HttpClient CreateClient(bool requestHeader = true)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        if (requestHeader)
        {
            client.DefaultRequestHeaders.Add("X-Erp-Request", "1");
        }
        return client;
    }

    /// <summary>A client signed in with the session cookie.</summary>
    public async Task<HttpClient> SignInAsync(string email, string password = Password, string? workspace = null)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/sign-in", new { email, password, workspace });
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Sign-in as {email} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}" +
                $" | account: {await SignInDiagnosisAsync(email)}");
        }
        return client;
    }

    /// <summary>Why an account's sign-in may fail (a failed test says it): whether the account is
    /// active and its latest recorded attempts, read as the database superuser.</summary>
    private async Task<string> SignInDiagnosisAsync(string email)
    {
        try
        {
            await using var connection = new NpgsqlConnection(AdminConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                SELECT u.is_active::text || ' | ' || coalesce(string_agg(a.outcome || '@' || to_char(a.occurred_at, 'HH24:MI:SS.MS') || ' ' || a.source, ', ' ORDER BY a.occurred_at DESC), 'no attempts')
                  FROM identity.users u
                  LEFT JOIN LATERAL (SELECT * FROM identity.sign_in_attempts x WHERE x.user_id = u.id ORDER BY x.occurred_at DESC LIMIT 12) a ON true
                 WHERE u.email_normalized = lower(@email)
                 GROUP BY u.id, u.is_active
                """, connection);
            command.Parameters.AddWithValue("email", email);
            return (await command.ExecuteScalarAsync()) as string ?? "no such user";
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
        {
            return "not read: " + exception.Message;
        }
    }

    /// <summary>A client authenticated with a bearer token (no cookie, no request header).</summary>
    public async Task<HttpClient> SignInWithTokenAsync(string email, string password = Password)
    {
        using var anonymous = CreateClient();
        var response = await anonymous.PostAsJsonAsync("/api/auth/sign-in", new { email, password, issueToken = true });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<TokenBody>();
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", body!.Token);
        return client;
    }

    private sealed record TokenBody(string Token);

    /// <summary>
    /// One sign-in of <paramref name="email"/> (on <paramref name="factory"/>, this environment's
    /// host by default), presented through every session carrier the kernel reads
    /// (<see cref="Erp.Kernel.Security.SessionTokenCarriers.All"/>): one client per carrier, each
    /// sending the token that way only. The permissions gate runs its matrices over each.
    /// </summary>
    /// <param name="origin">Where the sign-in and every request of the clients come from
    /// (<see cref="ClientOrigin"/>); the in-memory server's own when null.</param>
    public async Task<IReadOnlyList<CarrierClient>> SignInPerCarrierAsync(string email, ErpAppFactory? factory = null, string password = Password, ClientOrigin? origin = null)
    {
        var (token, _) = await SignInForTokenAsync(email, factory, password, origin);
        return Erp.Kernel.Security.SessionTokenCarriers.All.Select(c => new CarrierClient(c.Name, ClientCarrying(c.Name, token, factory, origin))).ToList();
    }

    /// <summary>One sign-in of <paramref name="email"/> (on <paramref name="factory"/>, this
    /// environment's host by default): the session token it issued and the signed-in user's id.</summary>
    public async Task<(string Token, Guid UserId)> SignInForTokenAsync(string email, ErpAppFactory? factory = null, string password = Password, ClientOrigin? origin = null)
    {
        factory ??= Factory;
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        anonymous.DefaultRequestHeaders.Add("X-Erp-Request", "1");
        origin?.Apply(anonymous);
        var response = await anonymous.PostAsJsonAsync("/api/auth/sign-in", new { email, password, issueToken = true });
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Sign-in as {email} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}" +
                $" | account: {await SignInDiagnosisAsync(email)}");
        }
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return (body.GetProperty("token").GetString()!, body.GetProperty("user").GetProperty("id").GetGuid());
    }

    /// <summary>
    /// A client that sends <paramref name="token"/> through the named carrier only, the way its real
    /// callers do: the browser app sends the cookie and the X-Erp-Request header; an API client sends
    /// the Authorization header and nothing else. A carrier the kernel reads but this method does not
    /// know fails here, so no carrier escapes the permissions gate.
    /// </summary>
    /// <param name="origin">Where every request of the client comes from (<see cref="ClientOrigin"/>);
    /// the in-memory server's own when null.</param>
    public HttpClient ClientCarrying(string carrier, string token, ErpAppFactory? factory = null, ClientOrigin? origin = null)
    {
        factory ??= Factory;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        origin?.Apply(client);
        switch (carrier)
        {
            case Erp.Kernel.Security.SessionTokenCarriers.CookieName:
                client.DefaultRequestHeaders.Add("Cookie", $"{Erp.Kernel.Security.SessionAuthenticationDefaults.CookieName}={token}");
                client.DefaultRequestHeaders.Add("X-Erp-Request", "1");
                break;
            case Erp.Kernel.Security.SessionTokenCarriers.BearerName:
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                break;
            default:
                client.Dispose();
                throw new InvalidOperationException(
                    $"The kernel reads session tokens from the carrier '{carrier}', which the tests have no client for: add it to ErpTestEnvironment.ClientCarrying so the permissions gate (G2) checks it.");
        }
        return client;
    }

    public string Email(SeedTenant tenant, string local) => $"{local}@{tenant.EmailDomain}";

    public async Task<NpgsqlConnection> OpenAdminAsync()
    {
        var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task<NpgsqlConnection> OpenAppAsync()
    {
        var connection = new NpgsqlConnection(AppConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    /// <summary>Whether disposing drops the database (false for a view over another host).</summary>
    private bool OwnsDatabase { get; init; } = true;

    /// <summary>
    /// This environment's database, seed plan and connections served by another app host, started
    /// with this environment's settings plus <paramref name="extraSettings"/> (for example a planted
    /// test module a self-test needs). Disposing the view stops that host only; the database stays
    /// this environment's.
    /// </summary>
    public ErpTestEnvironment OverHost(IDictionary<string, string?> extraSettings)
    {
        var settings = new Dictionary<string, string?>(Factory.Settings);
        foreach (var (key, value) in extraSettings)
        {
            settings[key] = value;
        }
        return new ErpTestEnvironment(Server, DatabaseName, new ErpAppFactory(settings), Plan, AdminConnectionString, OwnerConnectionString, AppConnectionString)
        {
            OwnsDatabase = false,
        };
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        if (OwnsDatabase)
        {
            await Server.DropAsync(DatabaseName);
        }
        // The process's work so far, for the verify's efficiency lines (round 29); written again when
        // the process ends.
        VerifyWork.Flush();
    }
}

/// <summary>Hosts the real <c>Program</c> with test connection strings.</summary>
public sealed class ErpAppFactory(IDictionary<string, string?> settings) : WebApplicationFactory<Program>
{
    /// <summary>The settings this host was started with.</summary>
    public IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>(settings);

    /// <summary>Errors the app logged (to explain a 5xx answer by its trace id).</summary>
    public ServerErrorLog ErrorLog { get; } = new();

    private IReadOnlyList<ServiceDescriptor>? _descriptors;

    /// <summary>Every service registration of the running app (for the process-wide state gate).</summary>
    public IReadOnlyList<ServiceDescriptor> ServiceDescriptors
    {
        get
        {
            _ = Services;
            return _descriptors ?? [];
        }
    }

    /// <summary>The password hashing cost the test hosts of this process use, from
    /// <c>ERP_TEST_PASSWORD_ITERATIONS</c> (set by the .NET test stage of ./erp verify), handed to
    /// these Testing hosts only: a host a test builds in another environment (to check what the
    /// product refuses at start-up) never sees it (Erp.Kernel.Security.PasswordHashing).</summary>
    public const string PasswordIterationsVariable = "ERP_TEST_PASSWORD_ITERATIONS";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Erp.Kernel.Security.PasswordHashing.TestingEnvironment);
        var all = new Dictionary<string, string?>(settings);
        if (Environment.GetEnvironmentVariable(PasswordIterationsVariable) is { Length: > 0 } iterations
            && !all.ContainsKey(Erp.Kernel.Security.PasswordHashing.IterationsSetting))
        {
            all[Erp.Kernel.Security.PasswordHashing.IterationsSetting] = iterations;
        }
        foreach (var (key, value) in all)
        {
            builder.UseSetting(key, value);
        }
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(all));
        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning).AddProvider(ErrorLog));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<RequestInputRecorder>();
            services.AddSingleton<IDataSourceObserver, StatementCapture.Observer>();
            // First: the request's peer address (ClientOrigin), before anything reads the request.
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ClientOrigin.StartupFilter>();
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, RequestInputRecorder.StartupFilter>();
            _descriptors = services.ToList();
        });
    }
}

/// <summary>A signed-in client that presents its session through one carrier.</summary>
public sealed record CarrierClient(string Carrier, HttpClient Client) : IDisposable
{
    public void Dispose() => Client.Dispose();
}
