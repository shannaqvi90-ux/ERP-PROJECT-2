using System.Security.Cryptography;
using System.Text;
using Erp.Kernel.Data;
using Erp.Modules.Attachments.Contracts;
using Erp.Modules.Platform.Plans;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Erp.Modules.Platform.Operators;

/// <summary>What a workspace deletion removed (also kept, with no workspace data, in platform.tenant_deletions).</summary>
public sealed record PurgeResult(Guid DeletionId, int Tables, long Rows, int Files, long FileBytes);

/// <summary>
/// Deletes a closed workspace's data everywhere once its retention period has ended (p17): every row of every table that carries
/// its tenant_id (the records, their audit trail, search entries, sessions, jobs, exports and the workspace itself) in one
/// transaction, then its stored files; and keeps a record of the deletion that holds no workspace data (when, how much, by whom,
/// and the SHA-256 of the workspace's id). Refused for a workspace that is not closing or whose retention period is still running.
/// Run only by the operator's command line (<c>./erp platform purge-due</c>) with the database administrator connection: the
/// audit trail and other append-only tables refuse deletes to every other role, by design.
/// </summary>
public sealed class WorkspacePurge(IConfiguration configuration, IAttachmentPurge files, TimeProvider clock)
{
    /// <summary>Workspaces whose retention period has ended: (id, code, retention end).</summary>
    public async Task<IReadOnlyList<(Guid Id, string Code, DateTimeOffset RetentionUntil)>> DueAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT p.tenant_id, t.code, p.retention_until FROM platform.tenant_plans p JOIN tenancy.tenants t ON t.id = p.tenant_id
             WHERE p.state = 'closing' AND p.retention_until <= @now ORDER BY p.retention_until, t.code
            """, connection);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var due = new List<(Guid, string, DateTimeOffset)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            due.Add((reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }
        return due;
    }

    /// <summary>Deletes the workspace's data; throws <see cref="PlatformException"/> (notClosing, retentionRunning) and deletes nothing
    /// when it may not.</summary>
    public async Task<PurgeResult> PurgeAsync(Guid tenantId, string operatorName, CancellationToken cancellationToken)
    {
        var deletionId = Guid.CreateVersion7();
        int tables = 0;
        long rows = 0;
        await using (var connection = await OpenAsync(cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            DateTimeOffset? closedAt;
            DateTimeOffset retentionUntil;
            await using (var plan = new NpgsqlCommand("SELECT state, closed_at, retention_until FROM platform.tenant_plans WHERE tenant_id = @t FOR UPDATE", connection, transaction))
            {
                plan.Parameters.AddWithValue("t", tenantId);
                await using var reader = await plan.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != PlanState.Closing || reader.IsDBNull(2))
                {
                    throw new PlatformException("notClosing");
                }
                closedAt = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1);
                retentionUntil = reader.GetFieldValue<DateTimeOffset>(2);
            }
            if (retentionUntil > clock.GetUtcNow())
            {
                throw new PlatformException("retentionRunning", retentionUntil.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            }
            // The append-only tables' and the audit trail's own triggers refuse deletes by design; for this one transaction they and the
            // foreign keys' triggers stand aside (every row of the workspace goes, so no reference is left behind).
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(cancellationToken);
            }
            var targets = new List<string>();
            await using (var list = new NpgsqlCommand($"""
                SELECT quote_ident(n.nspname) || '.' || quote_ident(c.relname)
                  FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                  JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
                 WHERE c.relkind IN ('r', 'p') AND NOT c.relispartition AND n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_%'
                   AND NOT (n.nspname = 'tenancy' AND c.relname = 'tenants')
                 ORDER BY 1
                """, connection, transaction))
            await using (var reader = await list.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    targets.Add(reader.GetString(0));
                }
            }
            foreach (var table in targets.Append("tenancy.tenants"))
            {
                await using var delete = new NpgsqlCommand($"DELETE FROM {table} WHERE tenant_id = @t", connection, transaction);
                delete.Parameters.AddWithValue("t", tenantId);
                var removed = await delete.ExecuteNonQueryAsync(cancellationToken);
                if (removed > 0)
                {
                    tables++;
                    rows += removed;
                }
            }
            await using (var record = new NpgsqlCommand("""
                INSERT INTO platform.tenant_deletions (id, deleted_at, closed_at, retention_until, workspace_sha256, tables, rows, files, file_bytes, operator_name)
                VALUES (@id, @now, @closed, @retention, @hash, @tables, @rows, 0, 0, @operator);
                UPDATE platform.operator_events SET workspace_id = NULL, deletion_id = @id WHERE workspace_id = @t;
                """, connection, transaction))
            {
                record.Parameters.AddWithValue("id", deletionId);
                record.Parameters.AddWithValue("now", clock.GetUtcNow());
                record.Parameters.AddWithValue("closed", closedAt is { } c ? c : DBNull.Value);
                record.Parameters.AddWithValue("retention", retentionUntil);
                record.Parameters.AddWithValue("hash", WorkspaceHash(tenantId));
                record.Parameters.AddWithValue("tables", tables);
                record.Parameters.AddWithValue("rows", rows);
                record.Parameters.AddWithValue("operator", operatorName);
                record.Parameters.AddWithValue("t", tenantId);
                await record.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }
        // The rows are gone; now the files (a failure here leaves files of a workspace that no longer exists, reported to the operator).
        var (fileCount, bytes) = await files.DeleteWorkspaceAsync(tenantId, cancellationToken);
        await using (var connection = await OpenAsync(cancellationToken))
        await using (var update = new NpgsqlCommand("UPDATE platform.tenant_deletions SET files = @files, file_bytes = @bytes WHERE id = @id", connection))
        {
            update.Parameters.AddWithValue("files", fileCount);
            update.Parameters.AddWithValue("bytes", bytes);
            update.Parameters.AddWithValue("id", deletionId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        return new PurgeResult(deletionId, tables, rows, fileCount, bytes);
    }

    /// <summary>The SHA-256 of the workspace's id (lower-case hex of its canonical text): names the workspace in the deletion record
    /// without holding anything of it.</summary>
    public static string WorkspaceHash(Guid tenantId) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(tenantId.ToString("D"))));

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var admin = configuration.GetConnectionString(ConnectionNames.Admin)
                    ?? throw new InvalidOperationException("Deleting a workspace needs ConnectionStrings:Admin (the database administrator connection); run it through ./erp platform purge-due.");
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App));
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(admin) { Database = app.Database }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
