using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// Self-test plant for <see cref="G2PersonalAddressTests"/> (gate backlog row 31, critic p07 round 10,
/// plant P11): an endpoint guarded by a permission that does not read people (<c>identity.roles.read</c>,
/// which the workspace administrator may grant, as P11 used <c>audit.log.read</c>) that, while
/// <see cref="Switch.On"/>, answers
/// the people it lists with their e-mail addresses, the way <c>/api/audit/actors</c> did under
/// <c>audit.log.read</c> with <c>var mayReadEmails = true;</c>. Off, it answers their names only. Hosted
/// only by the self-test's planted host.
/// </summary>
public sealed class PersonalAddressPlantModule : ErpModule
{
    public override string Name => "peopleplant";

    public const string Permission = "identity.roles.read";

    public override void Register(ModuleBuilder module)
    {
        module.Services.AddSingleton<Switch>();
        module.Endpoints(group =>
        {
            group.MapGet("/team", (Switch plant) => Results.Ok(new
            {
                items = plant.Addresses.Select((address, i) => plant.On
                    ? (object)new { name = $"Member {i + 1}", email = address }
                    : new { name = $"Member {i + 1}" }),
            })).WithName("peopleplant.team.list").WithSummary("The team (planted).").RequirePermission(Permission);
        });
    }

    public static Dictionary<string, string?> Settings(IReadOnlyDictionary<string, string?> baseSettings) =>
        new(baseSettings) { ["Erp:Testing:ExtraModules"] = typeof(PersonalAddressPlantModule).AssemblyQualifiedName };

    /// <summary>Whether the plant is on, and the addresses it holds.</summary>
    public sealed class Switch
    {
        public volatile bool On;

        public volatile string[] Addresses = [];
    }
}
