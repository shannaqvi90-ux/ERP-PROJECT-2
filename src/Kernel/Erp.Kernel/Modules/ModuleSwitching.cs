using Erp.Kernel.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Kernel.Modules;

/// <summary>
/// What a tenant's plan lets it do, read from the platform module: which switchable modules are on,
/// whether its writes are stopped (a licence past its grace period). Implemented by the platform
/// module; the kernel asks only through this.
/// </summary>
public interface ITenantPlanSource
{
    /// <summary>The plan of the tenant the request or job is bound to. Cached for the scope.</summary>
    Task<TenantPlanState> GetAsync(CancellationToken cancellationToken);
}

/// <param name="ModulesOn">Names of the switchable modules that are on.</param>
/// <param name="WritesStopped">True when new writes are refused (an expired licence past its grace period).</param>
/// <param name="Active">False once the tenant is suspended or closed through the platform: no sign-in and no job runs.</param>
/// <param name="Closing">True while the tenant is closed and its data is kept for the retention period.</param>
public sealed record TenantPlanState(IReadOnlySet<string> ModulesOn, bool WritesStopped, bool Active = true, bool Closing = false);

/// <summary>Marks every endpoint of a module's route group with the module that owns it.</summary>
public sealed record ModuleOwnerMetadata(string Module);

/// <summary>
/// The one place that decides whether a module is on for the tenant of the request. A module that
/// is off is gone for that tenant: its endpoints answer 404 exactly as an unknown route does, its
/// permissions are removed from the session (so its menu entries, screens and commands never show),
/// and roles cannot grant them. Core modules are always on and cost nothing here.
/// </summary>
public sealed class ModuleSwitchState(ModuleCatalog catalog, IServiceProvider services)
{
    private TenantPlanState? _state;

    /// <summary>True when any registered module can be switched; otherwise nothing is asked.</summary>
    public bool Applies => catalog.SwitchableModules.Any();

    private async Task<TenantPlanState?> StateAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }
        var source = services.GetService<ITenantPlanSource>();
        return source is null ? null : _state = await source.GetAsync(cancellationToken);
    }

    public async Task<bool> IsOnAsync(string module, CancellationToken cancellationToken)
    {
        if (!catalog.IsSwitchable(module))
        {
            return true;
        }
        return await StateAsync(cancellationToken) is { } state && state.ModulesOn.Contains(module);
    }

    /// <summary>True when the permission belongs to a module that is on (or to a core module).</summary>
    public async Task<bool> IsPermissionAvailableAsync(string permission, CancellationToken cancellationToken) =>
        catalog.ModuleOfPermission(permission) is not { } module || await IsOnAsync(module, cancellationToken);

    public async Task<IReadOnlyCollection<string>> AvailableAsync(IReadOnlyCollection<string> permissions, CancellationToken cancellationToken)
    {
        if (!Applies)
        {
            return permissions;
        }
        var kept = new List<string>(permissions.Count);
        foreach (var permission in permissions)
        {
            if (await IsPermissionAvailableAsync(permission, cancellationToken))
            {
                kept.Add(permission);
            }
        }
        return kept;
    }

    /// <summary>Names of the switchable modules that are off for the tenant (a job of one never runs).</summary>
    public async Task<IReadOnlyList<string>> OffModulesAsync(CancellationToken cancellationToken)
    {
        if (!Applies || await StateAsync(cancellationToken) is not { } state)
        {
            return Applies ? [.. catalog.SwitchableModules.Select(m => m.Name)] : [];
        }
        return [.. catalog.SwitchableModules.Select(m => m.Name).Where(n => !state.ModulesOn.Contains(n))];
    }

    /// <summary>False when the tenant is suspended or closed through the platform.</summary>
    public async Task<bool> ActiveAsync(CancellationToken cancellationToken) =>
        !Applies || await StateAsync(cancellationToken) is not { Active: false };

    public async Task<bool> WritesStoppedAsync(CancellationToken cancellationToken) =>
        Applies && await StateAsync(cancellationToken) is { WritesStopped: true };
}

/// <summary>Runs after authentication and before authorisation: refuses every request of a workspace the platform suspended
/// or is closing, refuses a request to an endpoint of a module the tenant has off with the answer an unknown route gets, and
/// refuses writes of a tenant whose licence is past its grace period, except exports (signing out stays possible).</summary>
internal sealed class ModuleSwitchMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true && context.GetEndpoint() is { } endpoint)
        {
            var state = context.RequestServices.GetRequiredService<ModuleSwitchState>();
            if (state.Applies)
            {
                // A workspace the platform suspended or is closing answers like a session that has ended, whatever its sign-in
                // status says (a second layer: the session resolver already refuses a suspended workspace). Signing out stays possible.
                if (context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/api/auth/sign-out") &&
                    !await state.ActiveAsync(context.RequestAborted))
                {
                    await Problems.Write(context, StatusCodes.Status401Unauthorized, "auth.required");
                    return;
                }
                if (endpoint.Metadata.GetMetadata<ModuleOwnerMetadata>() is { } owner &&
                    !await state.IsOnAsync(owner.Module, context.RequestAborted))
                {
                    await Problems.NotFound(context).ExecuteAsync(context);
                    return;
                }
                if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method) &&
                    context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/api/auth") &&
                    // An export (the full workspace export, a list's export) only reads: the data stays exportable after the licence ends.
                    endpoint.Metadata.GetMetadata<Security.SurfaceKindAttribute>() is not { Kind: Security.SurfaceKind.Export } &&
                    await state.WritesStoppedAsync(context.RequestAborted))
                {
                    await Problems.Write(context, StatusCodes.Status403Forbidden, "plan.writesStopped");
                    return;
                }
            }
        }
        await next(context);
    }
}
