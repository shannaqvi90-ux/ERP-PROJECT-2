using System.Data;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Erp.Kernel.Data;

/// <summary>The tenant and actor the current unit of work runs for.</summary>
public interface ITenantContext
{
    /// <summary>True once the unit of work is bound to a tenant.</summary>
    bool HasTenant { get; }

    /// <summary>The tenant. Throws when no tenant is bound (fail closed).</summary>
    Guid TenantId { get; }

    /// <summary>The signed-in user, or null for system work (seeding, jobs).</summary>
    Guid? ActorId { get; }
}

/// <summary>
/// A read every authenticated request makes right after the session is resolved, sent with the
/// tenant binding (<c>ErpDbSession.BeginAsync</c>'s <c>prefetch</c>)
/// to save a round trip each. The implementation keeps what it read for the unit of work only, and
/// its consumer falls back to reading for itself when nothing was prefetched.
/// </summary>
public interface ISessionPrefetch
{
    /// <summary>The statement, with its parameters, for this tenant and user; null when this request needs nothing read (the
    /// implementation then holds the answer already, and <see cref="ReadAsync"/> is not called).</summary>
    NpgsqlBatchCommand? Command(Guid tenantId, Guid userId);

    /// <summary>Read the statement's rows (the reader is positioned on its result).</summary>
    Task ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken);
}

/// <summary>
/// One PostgreSQL connection and one transaction per unit of work (an HTTP request, a job, a seed
/// step). Every module's DbContext in the scope shares it, so a request commits or rolls back as a
/// whole and audit rows are written in the same transaction. The tenant is set with
/// <c>set_config('app.tenant_id', …, true)</c> (transaction-local) together with
/// <c>app.tenant_tx</c>, the transaction's start time; row-level security reads the tenant only
/// inside that same transaction.
/// Nothing can query tenant data before <see cref="BeginAsync"/> has run: the command guard
/// refuses, and row-level security would return nothing anyway.
/// </summary>
public sealed class ErpDbSession : ITenantContext, ICompanyContext, IWorkspaceScope, ICompanyPermissionScope, IAsyncDisposable
{
    private Guid? _tenantId;
    private CompanyScopeState _companies = CompanyScopeState.Nothing;
    private bool _companiesBound;
    private IReadOnlySet<Guid> _branchLimitedCompanies = new HashSet<Guid>();
    private bool _branchLimitsSet;
    private readonly IHttpContextAccessor? _http;

    /// <param name="http">The request this unit of work serves, if any: inside a request to a
    /// permissioned endpoint only the signed-in user's tenant may be bound (see
    /// <see cref="TenantBinding"/>).</param>
    public ErpDbSession(NpgsqlDataSource dataSource, IHttpContextAccessor? http = null)
    {
        _connection = dataSource.CreateConnection();
        _http = http;
    }

    private NpgsqlConnection _connection;
    private bool _connectionHandedOut;

    /// <summary>The unit of work's connection. Every DbContext and command of the scope uses it.</summary>
    public NpgsqlConnection Connection
    {
        get
        {
            _connectionHandedOut = true;
            return _connection;
        }
    }

    /// <summary>
    /// Bulk work (seeding, imports): take the connection from the bulk pool instead, whose
    /// commands inherit a long timeout (<c>ErpDataSources.BuildBulk</c>). Only before the
    /// connection has been handed to anything (a DbContext or a command), so every statement of the
    /// unit of work runs on the same connection and in the same transaction.
    /// </summary>
    public async Task UseBulkConnectionAsync(NpgsqlDataSource bulkDataSource)
    {
        ArgumentNullException.ThrowIfNull(bulkDataSource);
        if (_connectionHandedOut || Transaction is not null || _connection.State != ConnectionState.Closed)
        {
            throw new InvalidOperationException("The bulk connection must be chosen before the unit of work uses its connection.");
        }
        await _connection.DisposeAsync();
        _connection = bulkDataSource.CreateConnection();
    }

    /// <summary>Seconds a command on this unit of work's connection may run (from its pool).</summary>
    public int CommandTimeoutSeconds => _connection.CommandTimeout;

    public NpgsqlTransaction? Transaction { get; private set; }

    public bool IsActive => Transaction is not null;

    public bool HasTenant => _tenantId.HasValue && IsActive;

    public Guid TenantId => _tenantId is { } id && IsActive
        ? id
        : throw new TenantContextMissingException();

    public Guid? ActorId { get; private set; }

    /// <summary>Kind of actor recorded in the audit trail: user, seed, job, system, operator (a platform operator, p17).</summary>
    public string ActorKind { get; private set; } = "none";

    /// <summary>Correlation id recorded on audit rows (the request's trace identifier).</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Bind the unit of work to a tenant: opens the connection, begins the transaction and
    /// sets the transaction-local tenant and actor settings. Binding twice to the same tenant is a
    /// no-op; binding to a different tenant throws. The company scope starts as every company of the
    /// tenant for system work (seed, job, system) and as no company for a signed-in user, until
    /// <see cref="BindCompaniesAsync(IReadOnlyCollection{Guid}, CancellationToken)"/> narrows or sets it.
    /// With <paramref name="prefetch"/> (a signed-in user only) the reads every authenticated request
    /// makes next go to the server in the same round trip as the tenant settings. A batch runs its
    /// statements in order, so each read runs under the bound tenant, in the same transaction and
    /// under the same row-level security as if sent on its own; nothing is kept beyond this unit of
    /// work, so a revoked role or a changed company scope is read afresh by the next request. When
    /// the unit of work is already bound nothing is sent and each consumer reads for itself.</summary>
    public async Task BeginAsync(Guid tenantId, Guid? actorId, string actorKind, CancellationToken cancellationToken = default, IReadOnlyList<ISessionPrefetch>? prefetch = null)
    {
        prefetch ??= [];
        if (prefetch.Count > 0 && actorId is null)
        {
            throw new ArgumentException("Session reads need the signed-in user.", nameof(prefetch));
        }
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant id is empty.", nameof(tenantId));
        }
        using var bindActivity = TenantBinding.StartBind(tenantId, actorKind);
        TenantBinding.Check(_http?.HttpContext, tenantId);
        if (Transaction is not null)
        {
            if (_tenantId == tenantId && ActorId == actorId)
            {
                return;
            }
            throw new InvalidOperationException("This unit of work is already bound to another tenant or actor.");
        }
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }
        Transaction = await _connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        // A request that only reads (GET, HEAD, ReadOnlyOperation): PostgreSQL refuses every write
        // in this transaction, so a read permission can never change data. The read-only mode and
        // the tenant settings go to the server in one round trip (a batch runs its statements in
        // order, so the transaction is read-only before anything else runs in it).
        var readOnly = _http?.HttpContext is { } request && Http.ReadOnlyRequests.Applies(request);
        using var readOnlyActivity = readOnly ? TenantBinding.StartReadOnly() : null;
        await using (var batch = new NpgsqlBatch(_connection, Transaction))
        {
            if (readOnly)
            {
                batch.BatchCommands.Add(ReadOnlyCommand());
            }
            var bind = new NpgsqlBatchCommand(
                "SELECT set_config('app.tenant_id', @tenant, true), set_config('app.tenant_tx', extract(epoch from now())::text, true), " +
                "set_config('app.actor_id', @actor, true), " +
                "set_config('app.actor_kind', @kind, true), set_config('app.correlation_id', @correlation, true), " +
                "set_config('app.company_scope', @scope, true), set_config('app.company_ids', '', true), " +
                "set_config('app.company_tx', extract(epoch from now())::text, true), set_config('app.write_scope', '', true)");
            bind.Parameters.AddWithValue("tenant", tenantId.ToString());
            bind.Parameters.AddWithValue("actor", actorId?.ToString() ?? string.Empty);
            bind.Parameters.AddWithValue("kind", actorKind);
            bind.Parameters.AddWithValue("correlation", CorrelationId ?? string.Empty);
            bind.Parameters.AddWithValue("scope", actorKind == UserActorKind ? "none" : "all");
            batch.BatchCommands.Add(bind);
            if (prefetch.Count == 0)
            {
                await batch.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                var sent = new List<ISessionPrefetch>(prefetch.Count);
                foreach (var read in prefetch)
                {
                    if (read.Command(tenantId, actorId!.Value) is { } command)
                    {
                        batch.BatchCommands.Add(command);
                        sent.Add(read);
                    }
                }
                prefetch = sent;
                await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
                // The reader opens on the first statement that returns rows (the read-only mode
                // statement returns none), which is the settings statement; the reads follow it.
                if (!await reader.NextResultAsync(cancellationToken))
                {
                    throw new InvalidOperationException("The tenant binding returned no result.");
                }
                for (var i = 0; i < prefetch.Count; i++)
                {
                    if (i > 0 && !await reader.NextResultAsync(cancellationToken))
                    {
                        throw new InvalidOperationException("A session read returned no result.");
                    }
                    await prefetch[i].ReadAsync(reader, cancellationToken);
                }
            }
        }
        _tenantId = tenantId;
        ActorId = actorId;
        ActorKind = actorKind;
        _companies = actorKind == UserActorKind ? CompanyScopeState.Nothing : CompanyScopeState.Everything;
        _companiesBound = false;
        _branchLimitedCompanies = new HashSet<Guid>();
        _branchLimitsSet = false;
        _holdsWorkspace = false;
        _workspaceSet = false;
        _permissionCompanies = null;
        _permissionSet = false;
    }

    /// <summary>Actor kind of a signed-in user; such a unit of work starts with no company.</summary>
    public const string UserActorKind = "user";

    /// <summary>
    /// Set the companies this unit of work may touch, once, after the tenant is bound. Row-level
    /// security (<c>company_scope</c> policies) and the company query filter then show only rows of
    /// these companies. A second call throws, so code running later in the request cannot widen
    /// what the session allowed.
    /// </summary>
    public async Task BindCompaniesAsync(IReadOnlyCollection<Guid> companyIds, CancellationToken cancellationToken = default)
    {
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_companiesBound)
        {
            throw new InvalidOperationException("The company scope of this unit of work is already bound.");
        }
        var ids = companyIds.Distinct().ToArray();
        await SetCompanySettingsAsync(ids, cancellationToken);
        _companies = new CompanyScopeState(false, ids, null, null, []);
        _companiesBound = true;
    }

    /// <summary>
    /// <see cref="BindCompaniesAsync(IReadOnlyCollection{Guid}, CancellationToken)"/>, then one
    /// query inside the new company scope, in the same round trip: the settings statement runs
    /// first, so the query already sees only the bound companies. <paramref name="read"/> reads
    /// the query's rows.
    /// </summary>
    public async Task BindCompaniesAsync(IReadOnlyCollection<Guid> companyIds, NpgsqlBatchCommand then,
        Func<NpgsqlDataReader, CancellationToken, Task> read, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(then);
        ArgumentNullException.ThrowIfNull(read);
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_companiesBound)
        {
            throw new InvalidOperationException("The company scope of this unit of work is already bound.");
        }
        var ids = companyIds.Distinct().ToArray();
        await using (var batch = new NpgsqlBatch(_connection, Transaction))
        {
            batch.BatchCommands.Add(CompanySettings(ids));
            batch.BatchCommands.Add(then);
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
            // The settings statement's own row, then the query's.
            if (!await reader.NextResultAsync(cancellationToken))
            {
                throw new InvalidOperationException("The query after the company binding returned no result.");
            }
            await read(reader, cancellationToken);
        }
        _companies = new CompanyScopeState(false, ids, null, null, []);
        _companiesBound = true;
    }

    /// <summary>Record the company and branch the user is working in, and the branches they may
    /// work in (all within the bound companies). Informational for modules: the default company
    /// of new records and lists. Security comes from <see cref="BindCompaniesAsync(IReadOnlyCollection{Guid}, CancellationToken)"/>.</summary>
    public void SetWorkplace(Guid? activeCompanyId, Guid? activeBranchId, IReadOnlyCollection<Guid> branchIds)
    {
        if (activeCompanyId is { } active && !AllowsCompany(active))
        {
            throw new ArgumentException("The working company must be in the company scope.", nameof(activeCompanyId));
        }
        _companies = _companies with { ActiveCompanyId = activeCompanyId, ActiveBranchId = activeBranchId, BranchIds = branchIds.Distinct().ToArray() };
    }

    /// <summary>
    /// Add one company to a user's scope: the company this unit of work has just created (its
    /// creator works in it from then on). Only a brand-new id is acceptable here; callers must
    /// create the company in the same transaction.
    /// </summary>
    public async Task IncludeNewCompanyAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_companies.All || _companies.CompanyIds.Contains(companyId))
        {
            return;
        }
        var ids = _companies.CompanyIds.Append(companyId).ToArray();
        await SetCompanySettingsAsync(ids, cancellationToken);
        _companies = _companies with { CompanyIds = ids };
    }

    private async Task SetCompanySettingsAsync(Guid[] ids, CancellationToken cancellationToken)
    {
        await using var batch = new NpgsqlBatch(Connection, Transaction);
        batch.BatchCommands.Add(CompanySettings(ids));
        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlBatchCommand CompanySettings(Guid[] ids)
    {
        var command = new NpgsqlBatchCommand(
            "SELECT set_config('app.company_scope', 'list', true), set_config('app.company_ids', @ids, true), " +
            "set_config('app.company_tx', extract(epoch from now())::text, true)");
        command.Parameters.AddWithValue("ids", string.Join(',', ids));
        return command;
    }

    private bool _customPlans;

    /// <summary>Plan every statement of this unit of work for its own values (<c>plan_cache_mode =
    /// force_custom_plan</c>, transaction-local). Npgsql prepares a statement that is run again (a list walk
    /// reads page after page) and after five runs PostgreSQL may switch it to a generic plan made without the
    /// values; for a filter on a custom field it then thinks the matching set is small and joins it by a nested
    /// loop that rescans it for every row (a page took 5 s instead of 0.1 s on 100,006 contacts). Used by a
    /// list whose workspace defines custom fields; everything else keeps the server's choice
    /// (docs/decisions/p09-custom-fields-round2-print-sort-required.md).</summary>
    public async Task UseCustomPlansAsync(CancellationToken cancellationToken = default)
    {
        if (_customPlans || Transaction is null)
        {
            return;
        }
        _customPlans = true;
        await using var batch = new NpgsqlBatch(Connection, Transaction);
        batch.BatchCommands.Add(new NpgsqlBatchCommand("SELECT set_config('plan_cache_mode', 'force_custom_plan', true)"));
        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    public bool AllCompanies => HasTenant && _companies.All;

    public IReadOnlyList<Guid> CompanyIds => HasTenant ? _companies.CompanyIds : [];

    public Guid? ActiveCompanyId => HasTenant ? _companies.ActiveCompanyId : null;

    public Guid? ActiveBranchId => HasTenant ? _companies.ActiveBranchId : null;

    public IReadOnlyList<Guid> BranchIds => HasTenant ? _companies.BranchIds : [];

    public bool AllowsCompany(Guid companyId) => HasTenant && (_companies.All || _companies.CompanyIds.Contains(companyId));

    /// <summary>
    /// Record the companies of the scope where the user may work in only some branches, once, after
    /// <see cref="BindCompaniesAsync(IReadOnlyCollection{Guid}, CancellationToken)"/>. In those companies the user reads the records every branch
    /// shares (<see cref="ICompanyWide"/>) but never writes them. A second call throws, so code
    /// running later in the request cannot lift the limits.
    /// </summary>
    public void SetBranchLimits(IEnumerable<Guid> branchLimitedCompanyIds)
    {
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_branchLimitsSet)
        {
            throw new InvalidOperationException("The branch limits of this unit of work are already set.");
        }
        _branchLimitedCompanies = branchLimitedCompanyIds.ToHashSet();
        _branchLimitsSet = true;
    }

    public bool HoldsEveryBranch(Guid companyId) => AllowsCompany(companyId) && (_companies.All || !_branchLimitedCompanies.Contains(companyId));

    /// <summary>
    /// Record, once, whether the user works in every company of the workspace and every branch of
    /// each (worked out when the company scope is bound). Only such a user writes the records every
    /// company shares (<see cref="IWorkspaceWide"/>). A second call throws, so code running later in
    /// the request cannot lift the limit.
    /// </summary>
    public void SetWorkspaceHolder(bool holdsWholeWorkspace)
    {
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_workspaceSet)
        {
            throw new InvalidOperationException("Whether this unit of work holds the whole workspace is already set.");
        }
        _holdsWorkspace = holdsWholeWorkspace;
        _workspaceSet = true;
    }

    /// <inheritdoc />
    public bool HoldsWholeWorkspace => HasTenant && (_companies.All || (_holdsWorkspace && _permissionCompanies is null));

    private IReadOnlySet<Guid>? _permissionCompanies;
    private bool _permissionSet;

    /// <summary>
    /// Limit the unit of work to the companies where the request's permission is held, once, after
    /// the company scope is bound: <paramref name="companies"/> null when it is held in every
    /// company (a workspace-wide role), otherwise the companies whose roles grant it. From then on
    /// <see cref="ModuleDbContext"/> refuses to add, change or delete a company-owned row of any
    /// other company (<see cref="CompanyPermissionWriteException"/>, answered 403), the database
    /// refuses such a write whatever statement makes it (the <c>company_write_*</c> policies), and the records
    /// every company shares (<see cref="IWorkspaceWide"/>) are written only with a workspace-wide
    /// grant. With <paramref name="narrowScope"/> (a request that only reads) the company scope
    /// itself is narrowed to those companies: row-level security and the company query filter
    /// then show no other company's rows. Narrowing never widens: the scope becomes the companies
    /// both bound and given. A second call throws.
    /// </summary>
    public async Task LimitToPermissionAsync(IReadOnlyCollection<Guid>? companies, bool narrowScope, CancellationToken cancellationToken = default)
    {
        if (!HasTenant)
        {
            throw new TenantContextMissingException();
        }
        if (_permissionSet)
        {
            throw new InvalidOperationException("The permission's companies of this unit of work are already set.");
        }
        _permissionSet = true;
        if (companies is null)
        {
            return;
        }
        _permissionCompanies = companies.ToHashSet();
        // The database refuses the same writes, whatever statement makes them (a set-based
        // ExecuteUpdate or ExecuteDelete never reaches ModuleDbContext's check: critic p02 rounds 12
        // and 13): the company_write_* policies (KernelSql.CompanyWrite).
        await using (var batch = new NpgsqlBatch(Connection, Transaction))
        {
            var limit = new NpgsqlBatchCommand(
                "SELECT set_config('app.write_scope', 'list', true), set_config('app.write_ids', @ids, true), " +
                "set_config('app.write_tx', extract(epoch from now())::text, true)");
            limit.Parameters.AddWithValue("ids", string.Join(',', _companies.All ? _permissionCompanies : _permissionCompanies.Where(AllowsCompany)));
            batch.BatchCommands.Add(limit);
            await batch.ExecuteNonQueryAsync(cancellationToken);
        }
        if (narrowScope && !_companies.All)
        {
            var ids = _companies.CompanyIds.Where(_permissionCompanies.Contains).ToArray();
            if (ids.Length != _companies.CompanyIds.Count)
            {
                await SetCompanySettingsAsync(ids, cancellationToken);
                var active = _companies.ActiveCompanyId is { } working && ids.Contains(working) ? working : (Guid?)null;
                _companies = _companies with
                {
                    CompanyIds = ids,
                    ActiveCompanyId = active,
                    ActiveBranchId = active is null ? null : _companies.ActiveBranchId,
                };
            }
        }
    }

    /// <inheritdoc />
    public bool PermitsCompany(Guid companyId) => AllowsCompany(companyId) && (_permissionCompanies is null || _permissionCompanies.Contains(companyId));

    /// <inheritdoc />
    public bool PermissionEverywhere => HasTenant && _permissionCompanies is null;

    private bool _holdsWorkspace;
    private bool _workspaceSet;

    private sealed record CompanyScopeState(bool All, IReadOnlyList<Guid> CompanyIds, Guid? ActiveCompanyId, Guid? ActiveBranchId, IReadOnlyList<Guid> BranchIds)
    {
        public static readonly CompanyScopeState Nothing = new(false, [], null, null, []);
        public static readonly CompanyScopeState Everything = new(true, [], null, null, []);
    }

    /// <summary>Open the connection without binding a tenant, for the few reviewed
    /// security-definer lookups that resolve a tenant (sign-in, session). Tenant tables return
    /// nothing on this connection.</summary>
    public async Task<NpgsqlConnection> OpenUnboundAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is not null)
        {
            throw new InvalidOperationException("The unit of work is already bound to a tenant.");
        }
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }
        _connectionHandedOut = true;
        return _connection;
    }

    /// <summary>Make the current transaction read-only: PostgreSQL then refuses every write until
    /// it ends. Requests that only read (GET, HEAD and endpoints marked read-only) run this way, so
    /// a read permission can never change data.</summary>
    public async Task MakeReadOnlyAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is null)
        {
            return;
        }
        using var activity = TenantBinding.StartReadOnly();
        await using var batch = new NpgsqlBatch(_connection, Transaction);
        batch.BatchCommands.Add(ReadOnlyCommand());
        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlBatchCommand ReadOnlyCommand() => new("SET TRANSACTION READ ONLY");

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is null)
        {
            return;
        }
        await Transaction.CommitAsync(cancellationToken);
        await Transaction.DisposeAsync();
        Transaction = null;
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is null)
        {
            return;
        }
        try
        {
            await Transaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await Transaction.DisposeAsync();
            Transaction = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Transaction is not null)
        {
            try
            {
                await Transaction.RollbackAsync();
            }
            catch (Exception) when (_connection.State != ConnectionState.Open)
            {
                // Connection already broken; nothing to roll back.
            }
            await Transaction.DisposeAsync();
            Transaction = null;
        }
        await _connection.DisposeAsync();
    }
}

/// <summary>
/// The companies the current unit of work may touch. Companies divide a tenant's data: a row that
/// belongs to a company carries <c>company_id</c> and is visible only inside this scope (row-level
/// security, plus the query filter of <see cref="ICompanyOwned"/> entities). A signed-in user's
/// scope is the companies they were given access to; system work (seeding, jobs, operator
/// commands) sees every company of its tenant.
/// </summary>
public interface ICompanyContext
{
    /// <summary>True for system work that sees every company of the tenant.</summary>
    bool AllCompanies { get; }

    /// <summary>The companies a user may work in (empty for system work, see <see cref="AllCompanies"/>).</summary>
    IReadOnlyList<Guid> CompanyIds { get; }

    /// <summary>The company the user is working in now: the default for new records and lists.</summary>
    Guid? ActiveCompanyId { get; }

    /// <summary>The branch the user is working in now.</summary>
    Guid? ActiveBranchId { get; }

    /// <summary>The branches the user may work in (of the allowed companies).</summary>
    IReadOnlyList<Guid> BranchIds { get; }

    bool AllowsCompany(Guid companyId);

    /// <summary>True when the company is in the scope and the user may work in every branch of it
    /// (always, for system work). Records every branch shares (<see cref="ICompanyWide"/>) are
    /// written only where this holds.</summary>
    bool HoldsEveryBranch(Guid companyId);
}

/// <summary>
/// Where the request's permission lets it write: the companies of the scope where the endpoint's
/// permission is held (a role held only in company X grants nothing on company Y's records, critic
/// p02 round 11). System work, and a permission held through a workspace-wide role, permit every
/// company of the scope.
/// </summary>
public interface ICompanyPermissionScope
{
    /// <summary>True when a company-owned row of <paramref name="companyId"/> may be written.</summary>
    bool PermitsCompany(Guid companyId);

    /// <summary>True when the request's permission is held in every company (or no limit was set).</summary>
    bool PermissionEverywhere { get; }
}

/// <summary>A row that belongs to one company of its tenant (column <c>company_id</c>).</summary>
public interface ICompanyOwned : ITenantOwned
{
    Guid CompanyId { get; set; }
}

/// <summary>
/// A row every branch of its company shares: the company's own record, and later its settings,
/// chart of accounts or price lists. A user who may work in only some branches of the company reads
/// it but never adds, changes or deletes it: <see cref="ModuleDbContext"/> refuses the write
/// (<see cref="CrossBranchWriteException"/>, answered 403) whatever the endpoint checked, and the
/// G1 branch attack attacks every table of such rows.
/// </summary>
public interface ICompanyWide : ICompanyOwned
{
}

/// <summary>
/// Whether the unit of work may write the records every company of the workspace shares
/// (<see cref="IWorkspaceWide"/>): system work always, a user only when they work in every company
/// of the workspace and in every branch of each.
/// </summary>
public interface IWorkspaceScope
{
    bool HoldsWholeWorkspace { get; }
}

/// <summary>
/// A row every company of its workspace shares: the workspace's own record (its name, default
/// language, time zone, week start), and later workspace-wide settings. A user who may work in only
/// some companies, or only some branches of one, reads it but never adds, changes or deletes it:
/// <see cref="ModuleDbContext"/> refuses the write (<see cref="CrossBranchWriteException"/> with
/// <see cref="CrossBranchWriteException.WorkspaceCode"/>, answered 403) whatever the endpoint
/// checked, and the G1 company and branch attacks attack every table of such rows.
/// </summary>
public interface IWorkspaceWide : ITenantOwned
{
}

public sealed class TenantContextMissingException()
    : InvalidOperationException("Tenant data was accessed outside a tenant-bound unit of work.");
