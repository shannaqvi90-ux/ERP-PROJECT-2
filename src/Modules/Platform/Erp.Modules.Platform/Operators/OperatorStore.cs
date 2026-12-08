using Erp.Kernel.Data;
using Erp.Kernel.Security;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Erp.Modules.Platform.Operators;

/// <summary>The two permissions of the platform operator console. They belong to operator accounts only: no module registers
/// them, so no workspace role can grant them and no workspace session ever holds them.</summary>
public static class OperatorPermissions
{
    /// <summary>See every workspace with its plan, modules, use and state, the operator log and the deletion records.</summary>
    public const string Read = "operator.console.read";

    /// <summary>Create, suspend, reactivate and close workspaces, change their plan and modules, take a closing workspace's full export.</summary>
    public const string Manage = "operator.console.manage";

    public static readonly IReadOnlyList<string> All = [Read, Manage];
}

/// <summary>A signed-in platform operator.</summary>
public sealed record OperatorIdentity(Guid Id, string Email, string DisplayName, string Language, IReadOnlyList<string> Permissions)
{
    public bool Holds(string permission) => Permissions.Contains(permission);
}

/// <summary>One line of the operator log.</summary>
public sealed record OperatorEvent(Guid Id, DateTimeOffset OccurredAt, string OperatorEmail, string Action, Guid? WorkspaceId, Guid? DeletionId, string Outcome, string? Detail);

/// <summary>The record of one deleted workspace: when, how much, by whom. It holds no workspace data: the workspace is named
/// only by the SHA-256 of its id, so an operator who kept the id can show it was deleted.</summary>
public sealed record DeletionRecord(Guid Id, DateTimeOffset DeletedAt, DateTimeOffset? ClosedAt, DateTimeOffset RetentionUntil, string WorkspaceSha256,
    int Tables, long Rows, int Files, long FileBytes, string OperatorName);

/// <summary>
/// The operator console's own tables (accounts, sessions, the operator log, the deletion records), read and written with
/// the console's login role erp_operator (<c>ConnectionStrings:Operator</c>), which the web application never has. The
/// role may only read accounts and update their sign-in counters and password, start and end sessions, and add log lines.
/// Each call opens its own short connection on that string (Npgsql pools them per string); the store builds no pool of its
/// own, since only the platform's reviewed places build application pools (BulkTimeoutGateTests).
/// </summary>
public sealed class OperatorStore
{
    /// <summary>An operator session lasts this long from sign-in, then a new sign-in is needed.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    /// <summary>Wrong passwords in a row before the account is paused.</summary>
    public const int FailuresBeforePause = 5;

    /// <summary>How long a paused account refuses every sign-in.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);

    private readonly string _connectionString;
    private readonly TimeProvider _clock;

    public OperatorStore(IConfiguration configuration, TimeProvider clock)
    {
        _clock = clock;
        var operatorString = configuration.GetConnectionString(ConnectionNames.Operator);
        if (string.IsNullOrWhiteSpace(operatorString))
        {
            throw new InvalidOperationException("The operator console needs ConnectionStrings:Operator (the erp_operator login role).");
        }
        var builder = new NpgsqlConnectionStringBuilder(operatorString);
        if (builder.Username != DatabaseRoles.Operator)
        {
            throw new InvalidOperationException($"The operator console connects as {DatabaseRoles.Operator} only.");
        }
        _connectionString = builder.ConnectionString;
    }

    /// <summary>An open connection as erp_operator, for one call.</summary>
    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>A password hash of a random password, checked when no account has the address so the answer takes as long.</summary>
    private readonly string _decoy = PasswordHasher.Hash(SessionTokens.Generate());

    /// <summary>The operator when the address and password are right and the account is active and not paused; else the reason.</summary>
    public async Task<(OperatorIdentity? Operator, string? Refusal)> SignInAsync(string email, string password, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToLowerInvariant();
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var find = new NpgsqlCommand(
            "SELECT id, email, display_name, language, password_hash, permissions, is_active, failed_count, locked_until FROM platform.operators WHERE email_normalized = @email FOR UPDATE",
            connection, transaction);
        find.Parameters.AddWithValue("email", normalized);
        Guid id;
        string storedEmail, name, language, hash;
        string[] permissions;
        bool active;
        int failed;
        DateTimeOffset? lockedUntil;
        await using (var reader = await find.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                await reader.DisposeAsync();
                PasswordHasher.Verify(password, _decoy, out _);
                return (null, "operator.signIn.failed");
            }
            id = reader.GetGuid(0);
            storedEmail = reader.GetString(1);
            name = reader.GetString(2);
            language = reader.GetString(3);
            hash = reader.GetString(4);
            permissions = reader.GetFieldValue<string[]>(5);
            active = reader.GetBoolean(6);
            failed = reader.GetInt32(7);
            lockedUntil = reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8);
        }
        var now = _clock.GetUtcNow();
        if (lockedUntil is { } until && until > now)
        {
            await transaction.CommitAsync(cancellationToken);
            return (null, "operator.signIn.paused");
        }
        if (!PasswordHasher.Verify(password, hash, out _) || !active)
        {
            failed++;
            await using var miss = new NpgsqlCommand("UPDATE platform.operators SET failed_count = @failed, locked_until = @until WHERE id = @id", connection, transaction);
            miss.Parameters.AddWithValue("failed", failed >= FailuresBeforePause ? 0 : failed);
            miss.Parameters.AddWithValue("until", failed >= FailuresBeforePause ? now + Pause : (object)DBNull.Value);
            miss.Parameters.AddWithValue("id", id);
            await miss.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (null, failed >= FailuresBeforePause ? "operator.signIn.paused" : "operator.signIn.failed");
        }
        await using (var hit = new NpgsqlCommand("UPDATE platform.operators SET failed_count = 0, locked_until = NULL, last_sign_in_at = @now WHERE id = @id", connection, transaction))
        {
            hit.Parameters.AddWithValue("now", now);
            hit.Parameters.AddWithValue("id", id);
            await hit.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return (new OperatorIdentity(id, storedEmail, name, language, [.. permissions.Where(OperatorPermissions.All.Contains)]), null);
    }

    /// <summary>Starts a session; returns its token (only its SHA-256 is stored).</summary>
    public async Task<string> StartSessionAsync(Guid operatorId, CancellationToken cancellationToken)
    {
        var token = SessionTokens.Generate();
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText: "INSERT INTO platform.operator_sessions (token_hash, operator_id, created_at, expires_at) VALUES (@hash, @id, @now, @expires)");
        var now = _clock.GetUtcNow();
        command.Parameters.AddWithValue("hash", SessionTokens.Hash(token));
        command.Parameters.AddWithValue("id", operatorId);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("expires", now + SessionLifetime);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return token;
    }

    /// <summary>The operator of an unexpired, unrevoked session of an active account, or null.</summary>
    public async Task<OperatorIdentity?> ResolveAsync(string? token, CancellationToken cancellationToken)
    {
        if (!SessionTokens.LooksValid(token))
        {
            return null;
        }
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText: """
            SELECT o.id, o.email, o.display_name, o.language, o.permissions
              FROM platform.operator_sessions s JOIN platform.operators o ON o.id = s.operator_id
             WHERE s.token_hash = @hash AND s.revoked_at IS NULL AND s.expires_at > @now AND o.is_active
            """);
        command.Parameters.AddWithValue("hash", SessionTokens.Hash(token!));
        command.Parameters.AddWithValue("now", _clock.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        return new OperatorIdentity(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            [.. reader.GetFieldValue<string[]>(4).Where(OperatorPermissions.All.Contains)]);
    }

    public async Task EndSessionAsync(string? token, CancellationToken cancellationToken)
    {
        if (!SessionTokens.LooksValid(token))
        {
            return;
        }
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText: "UPDATE platform.operator_sessions SET revoked_at = @now WHERE token_hash = @hash AND revoked_at IS NULL");
        command.Parameters.AddWithValue("now", _clock.GetUtcNow());
        command.Parameters.AddWithValue("hash", SessionTokens.Hash(token!));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Adds a line to the operator log.</summary>
    public async Task LogAsync(OperatorIdentity? actor, string email, string action, Guid? workspaceId, string outcome, string? detail, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText:
            "INSERT INTO platform.operator_events (id, occurred_at, operator_id, operator_email, action, workspace_id, outcome, detail) VALUES (@id, @at, @operator, @email, @action, @workspace, @outcome, @detail)");
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("at", _clock.GetUtcNow());
        command.Parameters.AddWithValue("operator", actor?.Id is { } operatorId ? operatorId : DBNull.Value);
        command.Parameters.AddWithValue("email", Clip(actor?.Email ?? email, 254));
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("workspace", workspaceId is { } w ? w : DBNull.Value);
        command.Parameters.AddWithValue("outcome", outcome);
        command.Parameters.AddWithValue("detail", detail is null ? DBNull.Value : Clip(detail, 400));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The latest lines of the operator log, newest first; of one workspace when <paramref name="workspaceId"/> is given.</summary>
    public async Task<IReadOnlyList<OperatorEvent>> EventsAsync(Guid? workspaceId, int take, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText:
            "SELECT id, occurred_at, operator_email, action, workspace_id, deletion_id, outcome, detail FROM platform.operator_events " +
            "WHERE (@workspace::uuid IS NULL OR workspace_id = @workspace) ORDER BY occurred_at DESC, id DESC LIMIT @take");
        command.Parameters.Add(new NpgsqlParameter("workspace", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = workspaceId is { } w ? w : DBNull.Value });
        command.Parameters.AddWithValue("take", Math.Clamp(take, 1, 500));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<OperatorEvent>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(new OperatorEvent(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.IsDBNull(5) ? null : reader.GetGuid(5), reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7)));
        }
        return events;
    }

    public async Task<IReadOnlyList<DeletionRecord>> DeletionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(connection: connection, cmdText:
            "SELECT id, deleted_at, closed_at, retention_until, workspace_sha256, tables, rows, files, file_bytes, operator_name FROM platform.tenant_deletions ORDER BY deleted_at DESC, id DESC LIMIT 500");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var records = new List<DeletionRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(new DeletionRecord(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetString(4), reader.GetInt32(5), reader.GetInt64(6), reader.GetInt32(7), reader.GetInt64(8), reader.GetString(9)));
        }
        return records;
    }

    private static string Clip(string value, int length) => value.Length > length ? value[..length] : value;
}
