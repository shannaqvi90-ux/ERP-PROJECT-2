using Erp.Kernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Erp.Kernel.Data;

/// <summary>Connection strings the platform reads from configuration.</summary>
public static class ConnectionNames
{
    /// <summary>Application role (erp_app). The only one the running web app gets.</summary>
    public const string App = "App";

    /// <summary>Owner role (erp_owner). Migrations only.</summary>
    public const string Owner = "Owner";

    /// <summary>The job worker's lookup role (erp_worker). Only the worker process gets it, beside the application role's.</summary>
    public const string Worker = "Worker";

    /// <summary>The operator console's directory role (erp_operator). Only the operator console process and the operator's
    /// command line get it, beside the application role's; the web application never does.</summary>
    public const string Operator = "Operator";

    /// <summary>Superuser. Bootstrap only (create roles and the database).</summary>
    public const string Admin = "Admin";
}

/// <summary>
/// Creates the database roles and the database. Runs with a superuser connection and is
/// idempotent. Passwords are (re)set from configuration each run.
/// </summary>
public sealed class DatabaseBootstrap(IConfiguration configuration, ILogger<DatabaseBootstrap> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var admin = configuration.GetConnectionString(ConnectionNames.Admin)
                    ?? throw new InvalidOperationException("ConnectionStrings:Admin is required for bootstrap.");
        var owner = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.Owner)
                    ?? throw new InvalidOperationException("ConnectionStrings:Owner is required."));
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App)
                  ?? throw new InvalidOperationException("ConnectionStrings:App is required."));
        if (owner.Username != DatabaseRoles.Owner || app.Username != DatabaseRoles.App)
        {
            throw new InvalidOperationException($"Owner must connect as {DatabaseRoles.Owner} and the app as {DatabaseRoles.App}.");
        }
        var database = owner.Database ?? throw new InvalidOperationException("Owner connection string needs a Database.");
        if (database != app.Database)
        {
            throw new InvalidOperationException("Owner and app must use the same database.");
        }

        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync(cancellationToken);
            await Exec(connection, RoleSql(DatabaseRoles.Owner, "LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS INHERIT", owner.Password), cancellationToken);
            await Exec(connection, RoleSql(DatabaseRoles.App, "LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT", app.Password), cancellationToken);
            // The job worker's lookup role: it logs in only when a password is configured for it.
            var worker = configuration.GetConnectionString(ConnectionNames.Worker) is { Length: > 0 } workerString ? new NpgsqlConnectionStringBuilder(workerString) : null;
            if (worker is not null && (worker.Username != DatabaseRoles.Worker || worker.Database != database || string.IsNullOrEmpty(worker.Password)))
            {
                throw new InvalidOperationException($"The worker must connect as {DatabaseRoles.Worker}, with a password, to the same database.");
            }
            await Exec(connection, RoleSql(DatabaseRoles.Worker, worker is null ? "NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT" : "LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT", worker?.Password), cancellationToken);
            // The operator console's directory role (p17): it logs in only when a password is configured for it.
            var operatorRole = configuration.GetConnectionString(ConnectionNames.Operator) is { Length: > 0 } operatorString ? new NpgsqlConnectionStringBuilder(operatorString) : null;
            if (operatorRole is not null && (operatorRole.Username != DatabaseRoles.Operator || operatorRole.Database != database || string.IsNullOrEmpty(operatorRole.Password)))
            {
                throw new InvalidOperationException($"The operator console must connect as {DatabaseRoles.Operator}, with a password, to the same database.");
            }
            await Exec(connection, RoleSql(DatabaseRoles.Operator, operatorRole is null ? "NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT" : "LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT", operatorRole?.Password), cancellationToken);
            await Exec(connection, RoleSql(DatabaseRoles.AuthResolver, "NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT", null), cancellationToken);
            // The owner may hand function ownership to erp_auth but does not inherit its rights.
            await Exec(connection, $"GRANT {DatabaseRoles.AuthResolver} TO {DatabaseRoles.Owner} WITH INHERIT FALSE, SET TRUE", cancellationToken);

            await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
            exists.Parameters.AddWithValue("name", database);
            if (await exists.ExecuteScalarAsync(cancellationToken) is null)
            {
                logger.LogInformation("Creating database {Database}", database);
                await Exec(connection, $"CREATE DATABASE {TenantSql.Identifier(database)} OWNER {DatabaseRoles.Owner} ENCODING 'UTF8' TEMPLATE template0", cancellationToken);
            }
            await Exec(connection, $"ALTER DATABASE {TenantSql.Identifier(database)} OWNER TO {DatabaseRoles.Owner}", cancellationToken);
            await Exec(connection, $"REVOKE ALL ON DATABASE {TenantSql.Identifier(database)} FROM PUBLIC", cancellationToken);
            await Exec(connection, $"GRANT CONNECT, TEMPORARY ON DATABASE {TenantSql.Identifier(database)} TO {DatabaseRoles.App}", cancellationToken);
            await Exec(connection, $"GRANT CONNECT ON DATABASE {TenantSql.Identifier(database)} TO {DatabaseRoles.Worker}", cancellationToken);
            await Exec(connection, $"GRANT CONNECT ON DATABASE {TenantSql.Identifier(database)} TO {DatabaseRoles.Operator}", cancellationToken);
        }

        var inDatabase = new NpgsqlConnectionStringBuilder(admin) { Database = database };
        await using (var connection = new NpgsqlConnection(inDatabase.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await Exec(connection, "REVOKE ALL ON SCHEMA public FROM PUBLIC", cancellationToken);
            await Exec(connection, $"GRANT USAGE ON SCHEMA public TO {DatabaseRoles.Owner}, {DatabaseRoles.App}", cancellationToken);
            await Exec(connection, KernelSql.SearchLeakproof, cancellationToken);
            // Figures PostgreSQL keeps for whole tables, across every tenant (critic p00 round 8,
            // plant L3: a list total taken from the live row count of a table's statistics counted
            // every tenant's rows): see KernelSql.RevokeCrossTenantStatistics. The superuser keeps
            // them for operators. Gate: G1DatabaseIsolationTests.
            await Exec(connection, KernelSql.RevokeCrossTenantStatistics, cancellationToken);
        }
    }

    private static string RoleSql(string role, string attributes, string? password)
    {
        var pw = password is null ? "" : $" PASSWORD {Literal(password)}";
        return $"DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{role}') THEN CREATE ROLE {role}; END IF; END $$;" +
               $"ALTER ROLE {role} WITH {attributes}{pw};";
    }

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static async Task Exec(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>Applies the kernel's migrations, then every module's, as the owner role, then checks
/// the security invariants and refuses to continue if any table is unprotected.</summary>
public sealed class DatabaseMigrator(ModuleCatalog catalog, IConfiguration configuration, ILogger<DatabaseMigrator> logger)
{
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        var owner = configuration.GetConnectionString(ConnectionNames.Owner)
                    ?? throw new InvalidOperationException("ConnectionStrings:Owner is required for migrations.");
        // Migrations rebuild indexes and backfill columns of 100,000-row tables: they get the bulk
        // timeout, not Npgsql's 30-second default.
        var ownerBuilder = new NpgsqlConnectionStringBuilder(owner);
        ownerBuilder.CommandTimeout = Math.Max(ownerBuilder.CommandTimeout, ErpDataSources.BulkCommandTimeoutSeconds(configuration));
        owner = ownerBuilder.ConnectionString;
        var contexts = new List<(Type Type, string Schema)> { (typeof(KernelDbContext), KernelDbContext.SchemaName) };
        foreach (var module in catalog.Modules)
        {
            contexts.AddRange(module.DbContexts.Select(t => (t, module.Schema)));
        }
        foreach (var (type, schema) in contexts)
        {
            await using var context = CreateOwnerContext(type, owner, schema);
            PrepareDesignTimeModel(context);
            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            logger.LogInformation("Migrating {Context}: {Count} pending", type.Name, pending.Count);
            await context.Database.MigrateAsync(cancellationToken);
        }

        await using var connection = new NpgsqlConnection(owner);
        await connection.OpenAsync(cancellationToken);
        var problems = await SecurityInvariants.FindViolationsAsync(connection, cancellationToken);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("Security invariants violated after migration:\n" + string.Join("\n", problems));
        }
    }

    /// <summary>
    /// After seeding: VACUUM (ANALYZE) every table the owner role owns. A bulk seed (100,000 users)
    /// leaves the planner without statistics and the trigram indexes with a long pending list until
    /// autovacuum wakes up a minute later; until then a search the indexes answer in tens of
    /// milliseconds takes seconds. Doing it at the end of the seed step means the demo is fast from
    /// its first request. Skipped when no owner connection is configured.
    /// </summary>
    public async Task RefreshStatisticsAsync(CancellationToken cancellationToken = default)
    {
        if (configuration.GetConnectionString(ConnectionNames.Owner) is not { } owner)
        {
            return;
        }
        var builder = new NpgsqlConnectionStringBuilder(owner);
        builder.CommandTimeout = Math.Max(builder.CommandTimeout, ErpDataSources.BulkCommandTimeoutSeconds(configuration));
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        var started = System.Diagnostics.Stopwatch.StartNew();
        await using var command = new NpgsqlCommand("VACUUM (ANALYZE, SKIP_LOCKED)", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
        logger.LogInformation("Refreshed statistics and index lists in {Elapsed} ms", started.ElapsedMilliseconds);
    }

    /// <summary>
    /// Builds the relational model of the context's design-time model once, one thread at a time,
    /// before <c>MigrateAsync</c> reads it. The design-time model is cached and shared by every owner
    /// context of the type in the process, and EF Core 10 builds its relational model on first use
    /// without a guard: <c>GetRelationalModel</c> reads the built model (none yet), then the factory
    /// annotation, which a second thread may have just used and removed, and throws 'The model must
    /// be finalized and its runtime dependencies must be initialized before GetRelationalModel can be
    /// used'. Two test fixtures migrating at once in one test process met it (p10's first integration
    /// verify: both TenantExportFailureTests, in BrokenStorageFixture.InitializeAsync). Once built,
    /// the relational model is read without the factory, so later migrations need no lock.
    /// </summary>
    internal static void PrepareDesignTimeModel(DbContext context)
    {
        var model = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
        lock (DesignTimeModelLock)
        {
            _ = model.GetRelationalModel();
        }
    }

    // One lock for the first build of every context type's relational model (a few milliseconds
    // each, once per process): what it guards is EF Core's shared model, not state of this class.
    private static readonly Lock DesignTimeModelLock = new();

    internal static DbContext CreateOwnerContext(Type contextType, string connectionString, string schema)
    {
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        DataRegistration.ConfigureNpgsql(builder, connectionString, schema);
        return (DbContext)Activator.CreateInstance(contextType, builder.Options, null)!;
    }
}

/// <summary>
/// Structural checks the migrator runs after every migration (a second guard; the gate suite has
/// its own independent and stricter checks): every table with a <c>tenant_id</c> column has
/// row-level security enabled and forced, every company table carries the company write-permission
/// policies, and the application role cannot bypass it.
/// </summary>
public static class SecurityInvariants
{
    public static async Task<List<string>> FindViolationsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        const string tables = """
            SELECT n.nspname, c.relname, c.relrowsecurity, c.relforcerowsecurity,
                   (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid AND p.polname = 'tenant_isolation')
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
            WHERE c.relkind IN ('r', 'p') AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            """;
        await using (var command = new NpgsqlCommand(tables, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var name = $"{reader.GetString(0)}.{reader.GetString(1)}";
                if (!reader.GetBoolean(2)) problems.Add($"{name}: row-level security not enabled");
                if (!reader.GetBoolean(3)) problems.Add($"{name}: row-level security not forced");
                if (reader.GetInt64(4) != 1) problems.Add($"{name}: no tenant_isolation policy");
            }
        }
        // A company table (one with the company_scope policy) also carries the company
        // write-permission policies (TenantSql.ProtectCompanyWrites): without them a request whose
        // permission is held only in some companies could write the others' rows with a statement
        // the kernel's SaveChanges check never sees.
        const string companyWrites = """
            SELECT n.nspname || '.' || c.relname,
                   (SELECT count(*) FROM pg_policy w WHERE w.polrelid = c.oid AND NOT w.polpermissive
                       AND (w.polname, w.polcmd::text) IN (('company_write_insert', 'a'), ('company_write_update', 'w'), ('company_write_delete', 'd')))
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid AND p.polname = 'company_scope')
            """;
        await using (var command = new NpgsqlCommand(companyWrites, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetInt64(1) != 3) problems.Add($"{reader.GetString(0)}: company table without the three company_write policies (migrationBuilder.ProtectCompanyWrites)");
            }
        }
        const string role = "SELECT rolsuper, rolbypassrls FROM pg_roles WHERE rolname = @role";
        await using (var command = new NpgsqlCommand(role, connection))
        {
            command.Parameters.AddWithValue("role", DatabaseRoles.App);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                problems.Add($"role {DatabaseRoles.App} missing");
            }
            else if (reader.GetBoolean(0) || reader.GetBoolean(1))
            {
                problems.Add($"role {DatabaseRoles.App} is superuser or has BYPASSRLS");
            }
        }
        return problems;
    }
}
