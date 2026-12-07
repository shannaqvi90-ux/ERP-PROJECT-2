using System.Security.Claims;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Localization;
using Erp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Platform.Operators;

/// <summary>Endpoint metadata of the operator console: the one operator permission the endpoint requires.</summary>
public sealed class OperatorPermissionAttribute(string permission) : Attribute
{
    public string Permission { get; } = permission;
}

/// <summary>Endpoint metadata of the operator console: reachable without an operator session, and why (signing in).</summary>
public sealed class OperatorAnonymousAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

/// <summary>
/// The platform operator console (p17): a web application of its own, started by <c>Erp.Host platform console</c> (the compose
/// service <c>operator</c>, on its own port), separate from every workspace. The workspaces' web application maps none of its
/// routes, so no workspace user can reach it there; here, every route needs an operator session (its own sign-in, cookie
/// <c>erp_operator</c>, operator accounts kept apart from every workspace's users) and one of the operator permissions, except
/// the reviewed sign-in. It holds the application role (each change is made bound to the one workspace it changes, under
/// row-level security, and lands in that workspace's audit trail) and the directory role erp_operator (the workspace list and
/// its own tables), never an owner or administrator connection. Every action is written to the operator log.
/// </summary>
public static class OperatorConsoleHost
{
    public const string CookieName = "erp_operator";

    /// <summary>Header that every unsafe request must carry (as on the workspaces' application): a page of another site cannot set it.</summary>
    public const string RequestHeader = "X-Erp-Request";

    private const string IdentityItem = "erp.operator";

    /// <summary>Builds the console on <paramref name="root"/> (the product's services: modules, catalogue, strings).
    /// <paramref name="configure"/> lets tests host it in memory.</summary>
    public static WebApplication Build(IServiceProvider root, Action<WebApplicationBuilder>? configure = null, string? webRootFolder = null)
    {
        var configuration = root.GetRequiredService<IConfiguration>();
        var webRoot = webRootFolder ?? (configuration["Erp:Operator:WebRoot"] is { Length: > 0 } configured ? configured : Path.Combine(AppContext.BaseDirectory, "operator-root"));
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = root.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().EnvironmentName,
        });
        builder.WebHost.UseUrls(configuration["Erp:Operator:Urls"] is { Length: > 0 } urls ? urls : "http://+:8080");
        builder.Logging.ClearProviders();
        foreach (var provider in root.GetServices<ILoggerProvider>())
        {
            builder.Logging.AddProvider(provider);
        }
        builder.Services.AddRouting();
        builder.Services.ConfigureHttpJsonOptions(options => ErpPlatform.ConfigureJson(options.SerializerOptions));
        builder.Services.AddSingleton(new OperatorConsole(root));
        builder.Services.AddSingleton(root.GetRequiredService<StringCatalog>());
        builder.Services.AddSingleton(_ => new OperatorStore(configuration, root.GetRequiredService<TimeProvider>()));
        configure?.Invoke(builder);

        var app = builder.Build();
        app.Use(SecurityHeaders);
        if (Directory.Exists(webRoot))
        {
            var files = new PhysicalFileProvider(webRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files, DefaultFileNames = ["operator.html"] });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        }
        app.UseRouting();
        app.Use(AuthenticateAsync);
        app.Use(AuthorizeAsync);
        var api = app.MapGroup("/api/operator");
        OperatorEndpoints.Map(api);
        app.Map("/api/{**rest}", (HttpContext context) => Problems.NotFound(context))
            .WithMetadata(new OperatorAnonymousAttribute("Unknown API paths answer 404."));
        if (Directory.Exists(webRoot))
        {
            app.MapFallbackToFile("operator.html", new StaticFileOptions { FileProvider = new PhysicalFileProvider(webRoot) })
                .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]))
                .WithMetadata(new OperatorAnonymousAttribute("The console's page shell (static HTML, no data)."));
        }
        Validate(app);
        return app;
    }

    /// <summary>Every console endpoint declares exactly one operator permission, or a reviewed reason to be reachable without
    /// a session. The console refuses to start otherwise.</summary>
    public static IReadOnlyList<RouteEndpoint> Endpoints(WebApplication app) =>
        [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];

    private static void Validate(WebApplication app)
    {
        var problems = AuthorisationProblems(Endpoints(app));
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("Operator console authorisation is incomplete:\n" + string.Join("\n", problems));
        }
    }

    /// <summary>What is wrong with the console's endpoints' declarations: each needs exactly one operator permission or a reviewed
    /// reason to be reachable without a session; a read (GET) needs the read permission at least, a change the manage permission.</summary>
    public static IReadOnlyList<string> AuthorisationProblems(IEnumerable<RouteEndpoint> endpoints)
    {
        var problems = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var permissions = endpoint.Metadata.GetOrderedMetadata<OperatorPermissionAttribute>();
            var anonymous = endpoint.Metadata.GetMetadata<OperatorAnonymousAttribute>();
            var name = endpoint.DisplayName ?? endpoint.RoutePattern.RawText;
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            if (permissions.Count + (anonymous is null ? 0 : 1) != 1)
            {
                problems.Add($"{name}: declares {permissions.Count} operator permissions and {(anonymous is null ? "no" : "an")} anonymous reason; exactly one of them is needed");
            }
            else if (anonymous is not null && string.IsNullOrWhiteSpace(anonymous.Reason))
            {
                problems.Add($"{name}: reachable without a session but gives no reason");
            }
            else if (permissions.Count == 1 && !OperatorPermissions.All.Contains(permissions[0].Permission))
            {
                problems.Add($"{name}: '{permissions[0].Permission}' is not an operator permission");
            }
            else if (permissions.Count == 1 && permissions[0].Permission != OperatorPermissions.Manage && (methods.Count == 0 || methods.Any(m => m is not ("GET" or "HEAD"))))
            {
                problems.Add($"{name}: a change ({string.Join(", ", methods)}) needs {OperatorPermissions.Manage}, not {permissions[0].Permission}");
            }
        }
        return problems;
    }

    /// <summary>The signed-in operator of the request, or null.</summary>
    public static OperatorIdentity? Operator(HttpContext context) => context.Items[IdentityItem] as OperatorIdentity;

    private static async Task AuthenticateAsync(HttpContext context, Func<Task> next)
    {
        if (context.Request.Path.StartsWithSegments("/api") && context.Request.Cookies[CookieName] is { } token)
        {
            var store = context.RequestServices.GetRequiredService<OperatorStore>();
            if (await store.ResolveAsync(token, context.RequestAborted) is { } signedIn)
            {
                context.Items[IdentityItem] = signedIn;
                // The operator's language picks the language of every message (Languages.ForRequest).
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ErpClaims.Language, signedIn.Language), new Claim(ErpClaims.Email, signedIn.Email), new Claim(ErpClaims.DisplayName, signedIn.DisplayName)],
                    "operator"));
            }
        }
        await next();
    }

    private static async Task AuthorizeAsync(HttpContext context, Func<Task> next)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is null)
        {
            await next();
            return;
        }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method) &&
            !context.Request.Headers.ContainsKey(RequestHeader))
        {
            await Problems.Write(context, StatusCodes.Status400BadRequest, "request.missingRequestHeader");
            return;
        }
        if (endpoint.Metadata.GetMetadata<OperatorAnonymousAttribute>() is not null)
        {
            await next();
            return;
        }
        // Anything not declared is refused (Validate refuses to start such a console, this is the second layer).
        var required = endpoint.Metadata.GetMetadata<OperatorPermissionAttribute>();
        var signedIn = Operator(context);
        if (signedIn is null || required is null)
        {
            await Problems.Write(context, StatusCodes.Status401Unauthorized, "operator.signInRequired");
            return;
        }
        if (!signedIn.Holds(required.Permission))
        {
            await Problems.Write(context, StatusCodes.Status403Forbidden, "operator.forbidden");
            return;
        }
        await next();
    }

    private static async Task SecurityHeaders(HttpContext context, Func<Task> next)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
            "font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
        }
        await next();
    }
}

/// <summary>The product's services as the console's handlers see them (the console's own container holds only its few services).</summary>
public sealed class OperatorConsole(IServiceProvider root)
{
    public IServiceProvider Root { get; } = root;
}
