using Erp.Kernel.Modules;
using Erp.Modules.Jobs.Contracts;

namespace Erp.Modules.Jobs.Engine;

/// <summary>A kind of job belongs to the module its key starts with (<c>module.kind</c>); for a tenant
/// that has the module off the kind does not exist: it cannot be started, scheduled or queued (p17).</summary>
internal static class JobTypeAvailability
{
    public static async Task<JobType?> FindOnAsync(this IJobTypes types, ModuleSwitchState switches, string key, CancellationToken cancellationToken)
    {
        var type = types.Find(key);
        return type is not null && await switches.IsOnAsync(type.Key.Split('.')[0], cancellationToken) ? type : null;
    }
}
