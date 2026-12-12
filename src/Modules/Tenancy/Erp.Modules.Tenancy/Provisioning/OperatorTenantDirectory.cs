using Erp.Kernel.Data;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Erp.Modules.Tenancy.Provisioning;

/// <summary>Reads workspaces across tenants with the operator console's directory role (erp_operator: five columns of
/// tenancy.tenants, SELECT only), else the operator's database administrator connection (the command line has it). The web
/// application has neither.</summary>
internal sealed class OperatorTenantDirectory(IConfiguration configuration) : IOperatorTenantDirectory
{
    public async Task<Guid?> FindAsync(string code, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id FROM tenancy.tenants WHERE code = @code", connection);
        command.Parameters.AddWithValue("code", code);
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    public async Task<IReadOnlyList<(Guid Id, string Code, string NameEn)>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await ListWorkspacesAsync(cancellationToken)).Select(w => (w.Id, w.Code, w.NameEn))];

    public async Task<IReadOnlyList<OperatorWorkspace>> ListWorkspacesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, code, name_en, name_ar, status FROM tenancy.tenants ORDER BY code", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var found = new List<OperatorWorkspace>();
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(new OperatorWorkspace(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }
        return found;
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        // The console's own directory role first; the administrator connection only where no such role is configured (the command line).
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App));
        var connectionString = configuration.GetConnectionString(ConnectionNames.Operator) is { Length: > 0 } directory
            ? new NpgsqlConnectionStringBuilder(directory) { Database = app.Database }.ConnectionString
            : configuration.GetConnectionString(ConnectionNames.Admin) is { } admin
                ? new NpgsqlConnectionStringBuilder(admin) { Database = app.Database }.ConnectionString
                : throw new InvalidOperationException("needs ConnectionStrings:Operator (the operator console's directory role) or ConnectionStrings:Admin; run it through ./erp.");
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
