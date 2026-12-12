using Erp.Kernel.Data;
using Erp.Kernel.Seeding;
using Erp.Modules.Platform.Licences;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Modules.Platform.Tests;

/// <summary>The gate pair: workspace A has every module on (the full plan), workspace B none (asked for with Erp:Seed:GateSecondPlan). A throwaway licence key
/// pair is made for the run (its public half is the product's key; the private half never leaves memory).</summary>
public sealed class PlatformFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public string PrivatePem { get; private set; } = "";

    public string PublicKey { get; private set; } = "";

    public SeedTenant A => Env.TenantA;

    public SeedTenant B => Env.TenantB;

    public async ValueTask InitializeAsync()
    {
        (PrivatePem, PublicKey) = LicenceSigner.NewTestKeyPair();
        Env = await ErpTestEnvironment.StartGateAsync(new Dictionary<string, string?> { ["Erp:Licence:PublicKey"] = PublicKey, ["Erp:Seed:GateSecondPlan"] = "starter" });
    }

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();

    /// <summary>Runs <paramref name="work"/> as an operator would: bound to the workspace as system work, committed on success.</summary>
    public Task OperateAsync(SeedTenant tenant, Func<IServiceProvider, Task> work) => OperateAsync(tenant.Id, work);

    public async Task OperateAsync(Guid tenantId, Func<IServiceProvider, Task> work)
    {
        await using var scope = Env.Factory.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ErpDbSession>();
        session.CorrelationId = "operator:tests:platform";
        await session.BeginAsync(tenantId, null, "system");
        try
        {
            await work(scope.ServiceProvider);
            await session.CommitAsync();
        }
        catch
        {
            await session.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public async Task<object?> ScalarOrNullAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        var found = await command.ExecuteScalarAsync();
        return found is DBNull ? null : found;
    }

    public async Task SqlAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync();
    }

    public string Email(SeedTenant tenant, string local = "admin") => Env.Email(tenant, local);
}

[CollectionDefinition(Name)]
public sealed class PlatformCollection : ICollectionFixture<PlatformFixture>
{
    public const string Name = "platform";
}
