using System.Text.RegularExpressions;
using Erp.Kernel.Http;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Modules.ImportExport.Contracts;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Platform.Plans;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Operators;

public sealed record OperatorSignIn(string? Email, string? Password);

/// <summary>The signed-in operator: who, in which language, with which operator permissions.</summary>
public sealed record OperatorSessionDto(string Email, string DisplayName, string Language, IReadOnlyList<string> Permissions);

/// <summary>One workspace as the operator console lists it: names, state, plan, modules on, use against the plan's limits and, for a
/// closing workspace, until when its data is kept and whether that time has passed (its deletion is due).</summary>
public sealed record WorkspaceRow(
    string Code, string NameEn, string NameAr, string State, string PlanKey, string PlanNameEn, string PlanNameAr, string Source,
    IReadOnlyList<string> Modules, IReadOnlyList<LimitRow> Limits, DateTimeOffset? ClosedAt, DateTimeOffset? RetentionUntil, bool DeletionDue,
    DateTimeOffset? LicenceValidUntil);

public sealed record WorkspacesResponse(IReadOnlyList<WorkspaceRow> Workspaces, int? DefaultRetentionDays);

/// <summary>One line of the operator log as the console shows it: the workspace by code while it exists.</summary>
public sealed record OperatorEventRow(Guid Id, DateTimeOffset OccurredAt, string OperatorEmail, string Action, string? WorkspaceCode, bool WorkspaceDeleted, string Outcome, string? Detail);

public sealed record WorkspaceDetail(WorkspaceRow Workspace, IReadOnlyList<ModuleRow> Modules, IReadOnlyList<OperatorEventRow> Events);

public sealed record PlanRow(string Key, string NameEn, string NameAr, IReadOnlyList<string> Modules, int? MaxUsers, long? MaxStorageBytes);

public sealed record PlansResponse(IReadOnlyList<PlanRow> Plans, IReadOnlyList<ModuleRow> Modules);

public sealed record EventsResponse(IReadOnlyList<OperatorEventRow> Events);

public sealed record DeletionsResponse(IReadOnlyList<DeletionRecord> Deletions);

public sealed record NewWorkspaceRequest(string? Code, string? NameEn, string? NameAr, string? AdminEmail, string? AdminName, string? Language, string? Plan);

public sealed record CreatedWorkspaceResponse(string Code, string AdminEmail, string InitialPassword);

public sealed record PlanChange(string? Plan);

public sealed record ModuleChange(string? Module, bool? On);

public sealed record CloseRequest(int? RetentionDays);

public sealed record ExportRequest(string? Format);

/// <summary>
/// The operator console's API (<c>/api/operator</c>). Reads need <see cref="OperatorPermissions.Read"/>, changes
/// <see cref="OperatorPermissions.Manage"/>. Each change is made bound to the one workspace it changes (row-level security, the
/// workspace's audit trail naming the operator in its correlation) and written to the operator log, refused or done.
/// </summary>
internal static partial class OperatorEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/session", SignInAsync).WithName("operator.session.signIn")
            .WithMetadata(new OperatorAnonymousAttribute("Operator sign-in: checks the e-mail address and password of an operator account; answers the same refusal for an unknown address."));
        group.MapPost("/session/sign-out", SignOutAsync).WithName("operator.session.signOut")
            .WithMetadata(new OperatorAnonymousAttribute("Ends the caller's own operator session, if any; reads and returns nothing."));
        group.MapGet("/session", Session).WithName("operator.session.get").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
        group.MapGet("/workspaces", ListAsync).WithName("operator.workspaces.list").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
        group.MapGet("/workspaces/{code}", GetAsync).WithName("operator.workspaces.get").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
        group.MapPost("/workspaces", CreateAsync).WithName("operator.workspaces.create").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/plan", SetPlanAsync).WithName("operator.workspaces.plan").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/modules", SetModuleAsync).WithName("operator.workspaces.module").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/suspend", SuspendAsync).WithName("operator.workspaces.suspend").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/reactivate", ReactivateAsync).WithName("operator.workspaces.reactivate").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/close", CloseAsync).WithName("operator.workspaces.close").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapPost("/workspaces/{code}/export", ExportAsync).WithName("operator.workspaces.export").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Manage));
        group.MapGet("/plans", Plans).WithName("operator.plans.list").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
        group.MapGet("/events", EventsAsync).WithName("operator.events.list").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
        group.MapGet("/deletions", DeletionsAsync).WithName("operator.deletions.list").WithMetadata(new OperatorPermissionAttribute(OperatorPermissions.Read));
    }

    private static CookieOptions Cookie(HttpContext http) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = OperatorStore.SessionLifetime,
    };

    private static async Task<Results<Ok<OperatorSessionDto>, ProblemHttpResult>> SignInAsync(OperatorSignIn body, HttpContext http, OperatorStore store, CancellationToken cancellationToken)
    {
        var email = body.Email?.Trim() ?? "";
        if (email.Length is 0 or > 254 || string.IsNullOrEmpty(body.Password) || body.Password.Length > 128)
        {
            return Problems.Result(http, StatusCodes.Status401Unauthorized, "operator.signIn.failed");
        }
        var (signedIn, refusal) = await store.SignInAsync(email, body.Password, cancellationToken);
        if (signedIn is null)
        {
            await store.LogAsync(null, email, "signIn", null, "refused", refusal, CancellationToken.None);
            return Problems.Result(http, refusal == "operator.signIn.paused" ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized, refusal!);
        }
        var token = await store.StartSessionAsync(signedIn.Id, cancellationToken);
        http.Response.Cookies.Append(OperatorConsoleHost.CookieName, token, Cookie(http));
        await store.LogAsync(signedIn, signedIn.Email, "signIn", null, "done", null, CancellationToken.None);
        return TypedResults.Ok(new OperatorSessionDto(signedIn.Email, signedIn.DisplayName, signedIn.Language, signedIn.Permissions));
    }

    private static async Task<NoContent> SignOutAsync(HttpContext http, OperatorStore store, CancellationToken cancellationToken)
    {
        var token = http.Request.Cookies[OperatorConsoleHost.CookieName];
        if (OperatorConsoleHost.Operator(http) is { } signedIn)
        {
            await store.LogAsync(signedIn, signedIn.Email, "signOut", null, "done", null, CancellationToken.None);
        }
        await store.EndSessionAsync(token, cancellationToken);
        http.Response.Cookies.Delete(OperatorConsoleHost.CookieName, Cookie(http));
        return TypedResults.NoContent();
    }

    private static Ok<OperatorSessionDto> Session(HttpContext http)
    {
        var signedIn = OperatorConsoleHost.Operator(http)!;
        return TypedResults.Ok(new OperatorSessionDto(signedIn.Email, signedIn.DisplayName, signedIn.Language, signedIn.Permissions));
    }

    /// <summary>The retention period configured by the owner (<c>Erp:Platform:RetentionDays</c>), or null: the product never picks one.</summary>
    private static int? DefaultRetention(IServiceProvider root) =>
        int.TryParse(root.GetRequiredService<IConfiguration>()["Erp:Platform:RetentionDays"], out var days) ? days : null;

    private static async Task<WorkspaceRow> RowAsync(IServiceProvider root, OperatorWorkspace workspace, CancellationToken cancellationToken) =>
        await OperatorWork.InWorkspaceAsync(root, workspace.Id, "operator:console:read", commit: false, async scope =>
        {
            var plans = scope.GetRequiredService<PlanCatalog>();
            var plan = await scope.GetRequiredService<PlanService>().GetAsync(cancellationToken);
            var usage = scope.GetRequiredService<IPlanUsageReader>();
            var limits = new List<LimitRow>();
            foreach (var limit in Contracts.PlanLimit.All)
            {
                limits.Add(new LimitRow(limit, PlanLimits.MaxOf(plan, limit), await usage.UsedAsync(limit, cancellationToken)));
            }
            var definition = plans.Find(plan.PlanKey);
            var strings = scope.GetRequiredService<StringCatalog>();
            var now = scope.GetRequiredService<TimeProvider>().GetUtcNow();
            return new WorkspaceRow(workspace.Code, workspace.NameEn, workspace.NameAr, plan.State, plan.PlanKey,
                definition?.NameEn ?? strings.Get("platform.plan." + plan.PlanKey, Languages.English),
                definition?.NameAr ?? strings.Get("platform.plan." + plan.PlanKey, Languages.Arabic), plan.Source, plan.Modules, limits,
                plan.ClosedAt, plan.RetentionUntil, plan.State == PlanState.Closing && plan.RetentionUntil <= now, plan.LicenceValidUntil);
        }, cancellationToken);

    private static async Task<Ok<WorkspacesResponse>> ListAsync(OperatorConsole console, CancellationToken cancellationToken)
    {
        var directory = console.Root.GetRequiredService<IOperatorTenantDirectory>();
        var rows = new List<WorkspaceRow>();
        foreach (var workspace in await directory.ListWorkspacesAsync(cancellationToken))
        {
            rows.Add(await RowAsync(console.Root, workspace, cancellationToken));
        }
        return TypedResults.Ok(new WorkspacesResponse(rows, DefaultRetention(console.Root)));
    }

    private static async Task<OperatorWorkspace?> FindAsync(OperatorConsole console, string code, CancellationToken cancellationToken)
    {
        var normalized = (code ?? "").Trim().ToLowerInvariant();
        if (!CodeRegex().IsMatch(normalized))
        {
            return null;
        }
        return (await console.Root.GetRequiredService<IOperatorTenantDirectory>().ListWorkspacesAsync(cancellationToken)).FirstOrDefault(w => w.Code == normalized);
    }

    private static async Task<IReadOnlyList<OperatorEventRow>> EventRowsAsync(OperatorConsole console, OperatorStore store, Guid? workspaceId, int take, CancellationToken cancellationToken)
    {
        var events = await store.EventsAsync(workspaceId, take, cancellationToken);
        var codes = (await console.Root.GetRequiredService<IOperatorTenantDirectory>().ListWorkspacesAsync(cancellationToken)).ToDictionary(w => w.Id, w => w.Code);
        return [.. events.Select(e => new OperatorEventRow(e.Id, e.OccurredAt, e.OperatorEmail, e.Action,
            e.WorkspaceId is { } id && codes.TryGetValue(id, out var code) ? code : null, e.DeletionId is not null, e.Outcome, e.Detail))];
    }

    private static async Task<Results<Ok<WorkspaceDetail>, ProblemHttpResult>> GetAsync(string code, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken)
    {
        if (await FindAsync(console, code, cancellationToken) is not { } workspace)
        {
            return Problems.Result(http, StatusCodes.Status404NotFound, "operator.workspaceUnknown", null, code);
        }
        var row = await RowAsync(console.Root, workspace, cancellationToken);
        var catalog = console.Root.GetRequiredService<ModuleCatalog>();
        var strings = console.Root.GetRequiredService<StringCatalog>();
        var on = row.Modules.ToHashSet(StringComparer.Ordinal);
        var modules = catalog.Modules.Select(m => m.Module.Switchable
            ? new ModuleRow(m.Name, m.Module.NameEn, m.Module.NameAr, false, on.Contains(m.Name), m.Module.Requires)
            : new ModuleRow(m.Name, PlatformMessages.ModuleName(strings, catalog, m.Name, Languages.English), PlatformMessages.ModuleName(strings, catalog, m.Name, Languages.Arabic), true, true, [])).ToList();
        return TypedResults.Ok(new WorkspaceDetail(row, modules, await EventRowsAsync(console, store, workspace.Id, 50, cancellationToken)));
    }

    private static Ok<PlansResponse> Plans(OperatorConsole console)
    {
        var plans = console.Root.GetRequiredService<PlanCatalog>();
        var catalog = console.Root.GetRequiredService<ModuleCatalog>();
        return TypedResults.Ok(new PlansResponse(
            [.. plans.All.Select(p => new PlanRow(p.Key, p.NameEn, p.NameAr, p.Modules, p.MaxUsers, p.MaxStorageBytes))],
            [.. catalog.SwitchableModules.Select(m => new ModuleRow(m.Name, m.Module.NameEn, m.Module.NameAr, false, false, m.Module.Requires))]));
    }

    private static async Task<Ok<EventsResponse>> EventsAsync(OperatorConsole console, OperatorStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(new EventsResponse(await EventRowsAsync(console, store, null, 200, cancellationToken)));

    private static async Task<Ok<DeletionsResponse>> DeletionsAsync(OperatorStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(new DeletionsResponse(await store.DeletionsAsync(cancellationToken)));

    /// <summary>Runs one change of the plan service on the workspace: done, logged and answered with the workspace as it is now; or
    /// refused with the reason in the operator's language, logged as refused, nothing written.</summary>
    private static async Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> ChangeAsync(string code, string action, string? detail, HttpContext http, OperatorConsole console, OperatorStore store,
        Func<PlanService, IServiceProvider, Task> change, CancellationToken cancellationToken)
    {
        var signedIn = OperatorConsoleHost.Operator(http)!;
        if (await FindAsync(console, code, cancellationToken) is not { } workspace)
        {
            return Problems.Result(http, StatusCodes.Status404NotFound, "operator.workspaceUnknown", null, code);
        }
        try
        {
            await OperatorWork.InWorkspaceAsync(console.Root, workspace.Id, OperatorWork.Correlation(signedIn.Email, action), commit: true, async scope =>
            {
                await change(scope.GetRequiredService<PlanService>(), scope);
                return true;
            }, cancellationToken);
        }
        catch (PlatformException refusal)
        {
            await store.LogAsync(signedIn, signedIn.Email, action, workspace.Id, "refused", Clip($"{detail} ({refusal.Code})"), CancellationToken.None);
            var strings = console.Root.GetRequiredService<StringCatalog>();
            var catalog = console.Root.GetRequiredService<ModuleCatalog>();
            // problem.platform.<code>: every code PlanService refuses with has its text in both languages (PlatformMessages).
            var problem = "platform." + refusal.Code;
            return Problems.Result(http, StatusCodes.Status409Conflict, problem, null,
                PlatformMessages.Arguments(strings, catalog, refusal.Code, refusal.Args, Languages.ForRequest(http)));
        }
        await store.LogAsync(signedIn, signedIn.Email, action, workspace.Id, "done", detail, CancellationToken.None);
        return TypedResults.Ok(await RowAsync(console.Root, workspace, cancellationToken));
    }

    private static string? Clip(string? text) => text is { Length: > 400 } ? text[..400] : text;

    private static Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> SetPlanAsync(string code, PlanChange body, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken) =>
        ChangeAsync(code, "plan", $"plan {body.Plan}", http, console, store, (plans, _) => plans.SetPlanAsync(body.Plan?.Trim() ?? "", cancellationToken), cancellationToken);

    private static async Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> SetModuleAsync(string code, ModuleChange body, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body.Module) || body.On is null)
        {
            return Problems.Result(http, StatusCodes.Status400BadRequest, "operator.invalid");
        }
        return await ChangeAsync(code, body.On.Value ? "moduleOn" : "moduleOff", $"module {body.Module}", http, console, store,
            (plans, _) => plans.SetModuleAsync(body.Module.Trim(), body.On.Value, cancellationToken), cancellationToken);
    }

    private static Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> SuspendAsync(string code, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken) =>
        ChangeAsync(code, "suspend", null, http, console, store, (plans, _) => plans.SuspendAsync(cancellationToken), cancellationToken);

    private static Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> ReactivateAsync(string code, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken) =>
        ChangeAsync(code, "reactivate", null, http, console, store, (plans, _) => plans.ReactivateAsync(cancellationToken), cancellationToken);

    private static Task<Results<Ok<WorkspaceRow>, ProblemHttpResult>> CloseAsync(string code, CloseRequest body, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken)
    {
        var days = body.RetentionDays ?? DefaultRetention(console.Root);
        return ChangeAsync(code, "close", days is { } d ? $"retention {d} days" : null, http, console, store, (plans, _) =>
            days is { } given ? plans.CloseAsync(given, cancellationToken) : throw new PlatformException("retentionNotSet"), cancellationToken);
    }

    private static async Task<Results<Created<CreatedWorkspaceResponse>, ProblemHttpResult>> CreateAsync(NewWorkspaceRequest body, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken)
    {
        var signedIn = OperatorConsoleHost.Operator(http)!;
        var plans = console.Root.GetRequiredService<PlanCatalog>();
        var planKey = string.IsNullOrWhiteSpace(body.Plan) ? PlanCatalog.Starter : body.Plan.Trim();
        if (plans.Find(planKey) is null)
        {
            return Problems.Result(http, StatusCodes.Status400BadRequest, "platform.planUnknown", null, planKey, string.Join(", ", plans.All.Select(p => p.Key)));
        }
        CreatedWorkspace created;
        try
        {
            await using var scope = console.Root.CreateAsyncScope();
            created = await scope.ServiceProvider.GetRequiredService<IWorkspaceProvisioning>().CreateAsync(
                new NewWorkspace(body.Code ?? "", body.NameEn ?? "", body.NameAr ?? "", body.AdminEmail ?? "", body.AdminName ?? "", body.Language ?? "en"),
                OperatorWork.Correlation(signedIn.Email, "create"), cancellationToken);
        }
        catch (WorkspaceRefusedException refusal)
        {
            await store.LogAsync(signedIn, signedIn.Email, "create", null, "refused", refusal.Code, CancellationToken.None);
            var field = refusal.Code == "codeTaken" ? "code" : refusal.Code;
            var message = console.Root.GetRequiredService<StringCatalog>().Get("problem.tenancy.provision." + refusal.Code, Languages.ForRequest(http), refusal.Args);
            // problem.tenancy.provision.<code>: the tenancy module's texts for each refusal of IWorkspaceProvisioning.
            var problem = "tenancy.provision." + refusal.Code;
            return Problems.Result(http, refusal.Code == "codeTaken" ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, problem,
                new Dictionary<string, FieldError[]> { [field] = [new FieldError(problem, message)] }, refusal.Args);
        }
        if (planKey != PlanCatalog.Starter)
        {
            await OperatorWork.InWorkspaceAsync(console.Root, created.Id, OperatorWork.Correlation(signedIn.Email, "plan"), commit: true, async scope =>
            {
                await scope.GetRequiredService<PlanService>().SetPlanAsync(planKey, cancellationToken);
                return true;
            }, cancellationToken);
        }
        await store.LogAsync(signedIn, signedIn.Email, "create", created.Id, "done", $"plan {planKey}", CancellationToken.None);
        return TypedResults.Created($"/api/operator/workspaces/{created.Code}", new CreatedWorkspaceResponse(created.Code, created.AdminEmail, created.InitialPassword));
    }

    /// <summary>The full export (p14) of a closing workspace, written at once and handed to the operator to pass to the customer during
    /// the retention period: a closing workspace has no sign-in and runs no job, so it cannot take its own.</summary>
    private static async Task<IResult> ExportAsync(string code, ExportRequest body, HttpContext http, OperatorConsole console, OperatorStore store, CancellationToken cancellationToken)
    {
        var signedIn = OperatorConsoleHost.Operator(http)!;
        var format = string.IsNullOrWhiteSpace(body.Format) ? "csv" : body.Format.Trim();
        if (format is not ("csv" or "json"))
        {
            return Problems.Result(http, StatusCodes.Status400BadRequest, "operator.invalid");
        }
        if (await FindAsync(console, code, cancellationToken) is not { } workspace)
        {
            return Problems.Result(http, StatusCodes.Status404NotFound, "operator.workspaceUnknown", null, code);
        }
        using var file = new MemoryStream();
        string? refusal = null;
        await OperatorWork.InWorkspaceAsync(console.Root, workspace.Id, OperatorWork.Correlation(signedIn.Email, "export"), commit: false, async scope =>
        {
            var plan = await scope.GetRequiredService<PlanService>().GetAsync(cancellationToken);
            if (plan.State != PlanState.Closing)
            {
                refusal = "operator.exportNotClosing";
                return false;
            }
            try
            {
                await scope.GetRequiredService<ITenantExports>().WriteAsync(format, file, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                refusal = "operator.exportTooLarge";
            }
            return true;
        }, cancellationToken);
        if (refusal is not null)
        {
            await store.LogAsync(signedIn, signedIn.Email, "export", workspace.Id, "refused", refusal, CancellationToken.None);
            return Problems.Result(http, StatusCodes.Status409Conflict, refusal);
        }
        await store.LogAsync(signedIn, signedIn.Email, "export", workspace.Id, "done", $"{format}, {file.Length} bytes", CancellationToken.None);
        var name = $"{workspace.Code}-full-export-{console.Root.GetRequiredService<TimeProvider>().GetUtcNow():yyyyMMdd}.zip";
        return TypedResults.File(file.ToArray(), "application/zip", name);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")]
    private static partial Regex CodeRegex();
}
