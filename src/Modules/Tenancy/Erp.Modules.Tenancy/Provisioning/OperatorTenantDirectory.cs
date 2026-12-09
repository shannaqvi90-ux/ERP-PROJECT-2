using Erp.Kernel.Data;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Erp.Modules.Tenancy.Provisioning;

/// <summary>Reads workspaces across tenants with the operator's database administrator connection (the command line has
/// it; the web application never does).</summary>
internal sealed class OperatorTenantDirectory(IConfiguration configuration) : IOperatorTenantDirectory
{
    public async Task<Guid?> FindAsync(string code, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id FROM tenancy.tenants WHERE code = @code", connection);
        command.Parameters.AddWithValue("code", code);
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    public async Task<IReadOnlyList<(Guid Id, string Code, string NameEn)>> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, code, name_en FROM tenancy.tenants ORDER BY code", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var found = new List<(Guid, string, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
        }
        return found;
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var admin = configuration.GetConnectionString(ConnectionNames.Admin)
                    ?? throw new InvalidOperationException("needs ConnectionStrings:Admin (the database administrator connection); run it through ./erp.");
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App));
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(admin) { Database = app.Database }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
