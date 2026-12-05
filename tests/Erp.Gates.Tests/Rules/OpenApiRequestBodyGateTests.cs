using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.Rules;

/// <summary>
/// Every JSON request body is documented as itself: the OpenAPI request schema of each operation has exactly the
/// fields of the body type its handler binds. The document names a schema after the type's short name, so two body
/// types of the same name in two modules (p13 round 2: Notifications' and Identity's <c>UpdatePreferencesRequest</c>)
/// were documented as one: <c>PUT /api/notifications/preferences</c> was described with the shell's
/// <c>language</c> and <c>numerals</c>, every gate that builds bodies from the document (the G1 HTTP attack's own
/// writes, the G2 write sets) sent the wrong fields, and a client generated from the document could not call it.
/// </summary>
public sealed class OpenApiRequestBodyGateTests(GateFixture fixture)
{
    [Fact]
    public async Task Each_operation_documents_the_fields_of_the_body_its_handler_binds()
    {
        using var client = fixture.Env.CreateClient();
        var document = await OpenApiDocument.LoadAsync(client);
        var problems = new List<string>();
        var matched = 0;
        foreach (var endpoint in fixture.Env.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = "/" + (endpoint.RoutePattern.RawText ?? "").TrimStart('/');
            if (!pattern.StartsWith("/api/", StringComparison.Ordinal) || pattern.StartsWith("/api/openapi/", StringComparison.Ordinal) ||
                endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()?.ExcludeFromDescription == true)
            {
                continue;
            }
            var accepts = endpoint.Metadata.GetMetadata<IAcceptsMetadata>();
            if (accepts?.RequestType is not { } bodyType || !accepts.ContentTypes.Contains("application/json", StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }
            var fields = JsonFields(bodyType);
            if (fields is null)
            {
                continue;
            }
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
            {
                var where = $"{method} {pattern} ({bodyType.Name})";
                if (document.RequestSchema(method, pattern) is not { } schema)
                {
                    problems.Add($"{where}: binds a JSON body the document does not describe");
                    continue;
                }
                var documented = DocumentedFields(document, schema);
                var missing = fields.Where(f => !documented.Contains(f)).Order(StringComparer.Ordinal).ToList();
                var foreign = documented.Where(f => !fields.Contains(f)).Order(StringComparer.Ordinal).ToList();
                if (missing.Count > 0 || foreign.Count > 0)
                {
                    problems.Add($"{where}: documented as another type: fields not documented [{string.Join(", ", missing)}], documented fields the body does not have [{string.Join(", ", foreign)}] (two body types of one name? give the type a name of its own)");
                    continue;
                }
                matched++;
            }
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{matched} JSON request bodies match their documented schema");
        Assert.True(problems.Count == 0, "Request bodies documented as another type:\n" + string.Join("\n", problems));
        Assert.True(matched >= Ratchet.Min("rules.openApiRequestBodiesMatched"), $"{matched} JSON request bodies matched their documented schema; ratchet minimum {Ratchet.Min("rules.openApiRequestBodiesMatched")}");
    }

    /// <summary>The fields a schema documents: its own properties, or those of the branches of an optional body
    /// (<c>anyOf</c>/<c>oneOf</c> of the type and null) or of a composed one (<c>allOf</c>).</summary>
    private static HashSet<string> DocumentedFields(OpenApiDocument document, JsonElement schema)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        schema = document.Resolve(schema);
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return fields;
        }
        if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        {
            fields.UnionWith(properties.EnumerateObject().Select(p => p.Name));
        }
        foreach (var composition in new[] { "anyOf", "oneOf", "allOf" })
        {
            if (schema.TryGetProperty(composition, out var branches) && branches.ValueKind == JsonValueKind.Array)
            {
                foreach (var branch in branches.EnumerateArray())
                {
                    fields.UnionWith(DocumentedFields(document, branch));
                }
            }
        }
        return fields;
    }

    /// <summary>The JSON field names of an object body (camelCase, as the API writes them), or null for a body that is
    /// not an object with fields (a list, a string, a dictionary).</summary>
    private static HashSet<string>? JsonFields(Type type)
    {
        if (type.IsPrimitive || type == typeof(string) || type.IsArray || typeof(System.Collections.IEnumerable).IsAssignableFrom(type) || type == typeof(JsonElement))
        {
            return null;
        }
        var names = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetMethod is not null && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always })
            .Where(p => p.GetCustomAttribute<JsonExtensionDataAttribute>() is null)
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .ToHashSet(StringComparer.Ordinal);
        return names.Count == 0 ? null : names;
    }
}
