using Erp.Kernel.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Operators;

/// <summary>
/// Runs a platform operator's work on one workspace (the operator console and the <c>platform</c> command): system work bound
/// to that workspace's id and nothing else, as the application role, so row-level security applies to every statement and
/// the audit trail records the change with the operator in its correlation (<c>operator:&lt;name&gt;:platform-&lt;action&gt;</c>).
/// </summary>
internal static class OperatorWork
{
    /// <summary>The audit trail's actor kind of a platform operator's change.</summary>
    public const string ActorKind = "operator";

    /// <summary>The audit correlation of an operator's change: at most 100 characters.</summary>
    public static string Correlation(string operatorName, string action)
    {
        var name = operatorName.Length > 60 ? operatorName[..60] : operatorName;
        var value = $"operator:{name}:platform-{action}";
        return value.Length > 100 ? value[..100] : value;
    }

    /// <summary>Runs <paramref name="work"/> bound to workspace <paramref name="tenantId"/>; committed when
    /// <paramref name="commit"/>, else rolled back (a read).</summary>
    public static async Task<T> InWorkspaceAsync<T>(IServiceProvider services, Guid tenantId, string correlation, bool commit,
        Func<IServiceProvider, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ErpDbSession>();
        session.CorrelationId = correlation;
        // Recorded as the platform operator (actor kind "operator"; the audit log shows "Platform operator"), the operator's name in
        // the correlation.
        await session.BeginAsync(tenantId, null, ActorKind, cancellationToken);
        try
        {
            var result = await work(scope.ServiceProvider);
            if (commit)
            {
                await session.CommitAsync(cancellationToken);
            }
            else
            {
                await session.RollbackAsync(CancellationToken.None);
            }
            return result;
        }
        catch
        {
            await session.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
