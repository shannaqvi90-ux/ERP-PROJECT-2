using System.Text.Json.Nodes;
using Erp.Kernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Erp.Kernel.Hosting;

/// <summary>An example value for a request or response property, shown in the API description
/// (<c>example</c>). Give one wherever a field has a format a client cannot guess (codes, patterns),
/// so the documented example is a valid value.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class ApiExampleAttribute(string value) : Attribute
{
    public string Value { get; } = value;
}

/// <summary>An example for each item of a list property (for example one event key in a list of event keys), so the documented
/// example request holds a valid item.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class ApiItemExampleAttribute(string value) : Attribute
{
    public string Value { get; } = value;
}

/// <summary>Marks the property that carries a record's tenant-defined custom field values as
/// properties named by the field's key (a JSON extension-data property): the API document describes
/// what such a property holds, though the keys are per tenant and so not in the document (p15 reads
/// the fields of a workspace from <c>GET /api/customfields/fields</c>).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class)]
public sealed class CustomFieldValuesAttribute : Attribute;

internal static class OpenApiSetup
{
    /// <summary>OpenAPI document generated from the running app: every endpoint, its permission
    /// (<c>x-erp-permission</c>) or anonymous reason (<c>x-erp-anonymous</c>), decimals as strings.</summary>
    public static IServiceCollection AddErpOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(OpenApiDocumentCache.DocumentName, options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "ERP platform API",
                    Version = "v1",
                    Description = "Every action the screens perform. Sign in with POST /api/auth/sign-in " +
                                  "(cookie, or set issueToken for a bearer token). Unsafe requests made with the " +
                                  "cookie must send the header X-Erp-Request: 1. Each operation lists the permission " +
                                  "it requires in x-erp-permission. Decimal values are JSON strings.",
                };
                // No server URLs: clients resolve the paths against the address they fetched the
                // description from (the OpenAPI default, a server "/"). The framework would put the
                // request's Host header here, so the description would echo whatever a caller sent
                // and differ from caller to caller; without it, it is the same for everyone and is
                // generated once per process (OpenApiDocumentCache).
                document.Servers?.Clear();
                document.Components ??= new OpenApiComponents();
                document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
                document.Components.Schemas[ApiDocumentation.ProblemSchema] = ApiDocumentation.ProblemDocument();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["session"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = SessionAuthenticationDefaults.CookieName,
                    Description = "Session cookie set by POST /api/auth/sign-in.",
                };
                document.Components.SecuritySchemes["bearer"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    Description = "A session token (POST /api/auth/sign-in with issueToken: true) or an API token made under Integrations > API tokens. An API token holds only the permissions it was made with.",
                };
                return Task.CompletedTask;
            });

            options.AddSchemaTransformer((schema, context, _) =>
            {
                var type = context.JsonTypeInfo.Type;
                if (context.JsonPropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(ApiExampleAttribute), true)
                        .OfType<ApiExampleAttribute>().FirstOrDefault() is { } example)
                {
                    schema.Examples = [JsonValue.Create(example.Value)];
                }
                if (context.JsonPropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(ApiItemExampleAttribute), true)
                        .OfType<ApiItemExampleAttribute>().FirstOrDefault() is { } itemExample && schema.Items is OpenApiSchema items)
                {
                    items.Examples = [JsonValue.Create(itemExample.Value)];
                }
                if (context.JsonPropertyInfo is null && type.GetCustomAttributes(typeof(CustomFieldValuesAttribute), true).Length > 0)
                {
                    schema.Description = "The workspace's custom fields of this kind of record, one property per field named by the field's key (for example cfCustomerSegment); only fields that hold a value. Keys are per workspace: GET /api/customfields/fields lists them with their kind, labels in English and Arabic, decimals and options.";
                    // The hook a client (p15) follows to learn this workspace's fields: where to read them and how a key looks.
                    schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                    schema.Extensions["x-erp-custom-fields"] = new JsonNodeExtension(new JsonObject
                    {
                        ["definitions"] = "/api/customfields/fields",
                        ["recordTypeFilter"] = "recordType eq '<kind of record>' and isActive eq true",
                        ["keyPattern"] = "^cf[A-Za-z0-9]{1,38}$",
                    });
                    schema.AdditionalProperties = new OpenApiSchema
                    {
                        Description = "The value, by the field's kind: text and single select as a string (a select's option value), a number as a decimal string with the field's decimals, a date as yyyy-mm-dd, yes/no as a boolean, a lookup as a record id (its record's names follow as <key>Name and <key>NameAr).",
                    };
                }
                if (type == typeof(decimal) || type == typeof(decimal?))
                {
                    schema.Type = type == typeof(decimal?) ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
                    schema.Format = "decimal";
                    schema.Pattern = "^-?[0-9]+(\\.[0-9]+)?$";
                }
                if (context.JsonPropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(Erp.Kernel.Http.AllowedTextValuesAttribute), true)
                        .OfType<Erp.Kernel.Http.AllowedTextValuesAttribute>().FirstOrDefault() is { } allowed)
                {
                    // A field that may be left out (null) keeps null among its values.
                    var values = allowed.Values.Select(v => (JsonNode?)JsonValue.Create(v)).ToList();
                    if (schema.Type is { } t && t.HasFlag(JsonSchemaType.Null))
                    {
                        values.Add(null);
                    }
                    schema.Enum = values!;
                }
                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                var permission = metadata.OfType<RequiresPermissionAttribute>().FirstOrDefault();
                var anonymous = metadata.OfType<AnonymousReasonAttribute>().FirstOrDefault();
                operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                if (permission is not null)
                {
                    operation.Extensions["x-erp-permission"] = new JsonNodeExtension(JsonValue.Create(permission.Permission));
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("session", context.Document)] = [],
                        [new OpenApiSecuritySchemeReference("bearer", context.Document)] = [],
                    });
                }
                if (anonymous is not null)
                {
                    operation.Extensions["x-erp-anonymous"] = new JsonNodeExtension(JsonValue.Create(anonymous.Reason));
                }
                ApiDocumentation.Describe(operation, context, permission?.Permission, anonymous?.Reason);
                return Task.CompletedTask;
            });

            // After every operation and schema is built: an example request and response body for each
            // operation, made from the schemas (ApiExample values first), so a client sees a valid call.
            options.AddDocumentTransformer((document, _, _) =>
            {
                ApiDocumentation.AddExamples(document);
                return Task.CompletedTask;
            });
        });
        services.AddSingleton<OpenApiDocumentCache>();
        return services;
    }
}

/// <summary>
/// The API description, generated once per process the first time it is asked for and served as
/// the same bytes afterwards (decision p03-identity-openapi-generated-once). The document is a
/// function of the code alone (routes, request and response types, permissions, anonymous
/// reasons): it is generated without a request, so it names no server and holds nothing a caller
/// sent, and it is identical for every tenant and every caller. Generating it took about 160 ms of
/// processor time per request (measured), and the isolation gates request it hundreds of times
/// per run like any other anonymous endpoint.
/// </summary>
internal sealed class OpenApiDocumentCache(IServiceProvider services, IOptionsMonitor<OpenApiOptions> options)
{
    public const string DocumentName = "v1";

    private readonly Lazy<Task<byte[]>> _json = new(() => GenerateAsync(services, options), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The document as UTF-8 JSON, in the OpenAPI version the options name.</summary>
    public Task<byte[]> JsonAsync() => _json.Value;

    private static async Task<byte[]> GenerateAsync(IServiceProvider services, IOptionsMonitor<OpenApiOptions> options)
    {
        var provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentName);
        var document = await provider.GetOpenApiDocumentAsync(CancellationToken.None);
        await using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        await document.SerializeAsync(new OpenApiJsonWriter(text), options.Get(DocumentName).OpenApiVersion, CancellationToken.None);
        return System.Text.Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>GET /api/openapi/v1.json.</summary>
    public static async Task Serve(HttpContext context, OpenApiDocumentCache cache)
    {
        var json = await cache.JsonAsync();
        context.Response.ContentType = "application/json;charset=utf-8";
        context.Response.ContentLength = json.Length;
        await context.Response.Body.WriteAsync(json, context.RequestAborted);
    }
}
