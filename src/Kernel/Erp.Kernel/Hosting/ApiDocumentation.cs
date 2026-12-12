using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Erp.Kernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Erp.Kernel.Hosting;

/// <summary>
/// What every operation of the API description says beyond its own summary (p15): the permission
/// and the way to sign in, the error answers every call can get (the one problem document shape),
/// a description for each parameter, and an example request and response made from the schemas.
/// Done once for all operations here, so a new endpoint is documented the day it is mapped, and the
/// documentation gate (<c>ApiDocumentationGateTests</c>) checks the result operation by operation.
/// </summary>
internal static class ApiDocumentation
{
    public const string ProblemSchema = "Problem";
    public const string ProblemContentType = "application/problem+json";

    /// <summary>The error document every non-success answer carries (RFC 9457 plus the platform's code and trace id).</summary>
    public static OpenApiSchema ProblemDocument() => new()
    {
        Type = JsonSchemaType.Object,
        Description = "An error, as an RFC 9457 problem document. Read code, not title: the code is stable, the title is in the caller's language.",
        Required = new HashSet<string> { "status", "code" },
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "urn:erp:problem:<code>.", Examples = [JsonValue.Create("urn:erp:problem:notFound")!] },
            ["title"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "What went wrong, in the request's language.", Examples = [JsonValue.Create("Not found")!] },
            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32", Description = "The HTTP status.", Examples = [JsonValue.Create(404)!] },
            ["code"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "A stable machine code (letters, digits, dots) to map in a client.", Examples = [JsonValue.Create("notFound")!] },
            ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Quote this to support: the id of the failed request.", Examples = [JsonValue.Create("4bf92f3577b34da6a3ce929d0e0e4736")!] },
            ["errors"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Validation only: for each JSON property that was refused, its errors.",
                AdditionalProperties = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "code", "message" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["code"] = new OpenApiSchema { Type = JsonSchemaType.String, Examples = [JsonValue.Create("required")!] },
                            ["message"] = new OpenApiSchema { Type = JsonSchemaType.String, Examples = [JsonValue.Create("This field is required.")!] },
                        },
                    },
                },
            },
        },
    };

    private static readonly System.Collections.Frozen.FrozenDictionary<string, string> ParameterTexts = new Dictionary<string, string>
    {
        ["id"] = "The record's id (a GUID).",
        ["search"] = "Words to look for: every word must be found, in any order, in the list's search columns.",
        ["filter"] = "A filter over the list's columns, for example: status eq 'active' and createdAt ge 2026-01-01.",
        ["sort"] = "A column key, a minus sign in front for descending, several separated by commas.",
        ["skip"] = "How many rows to leave out before the page (offset paging).",
        ["take"] = "How many rows the page holds.",
        ["after"] = "Continue after this row: the next-page cursor of the last answer (keyset paging).",
        ["groupBy"] = "A groupable column key: rows come back with a total for each of its values.",
        ["cursor"] = "Continue after this row: the next-page cursor of the last answer.",
        ["format"] = "The answer's format.",
        ["language"] = "The language of the printed text: en or ar.",
        ["fields"] = "Which fields to return.",
        ["removePasskeys"] = "True: also remove every passkey of the user (a lost or stolen device).",
        ["passkeyId"] = "Remove only this passkey (its id, a GUID); left out: every passkey of the user.",
        ["version"] = "The version of the record read; the change is refused with 409 when the record has moved on.",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Description, standard error answers and parameter texts of one operation.</summary>
    public static void Describe(OpenApiOperation operation, OpenApiOperationTransformerContext context, string? permission, string? anonymousReason)
    {
        var how = permission is null
            ? $"Needs no sign-in: {anonymousReason}"
            : $"Requires the permission `{permission}`. Sign in with a session cookie (send the header `X-Erp-Request: 1` on every change) or with `Authorization: Bearer <token>`, a session token or an API token that holds this permission.";
        var summary = operation.Summary?.Trim();
        operation.Description ??= string.IsNullOrEmpty(summary) ? how : $"{summary}\n\n{how}\n\nErrors are problem documents (see the Problem schema); read the code, not the title.";

        // Which answers and parameter texts the operation needs is settled once every operation has its
        // own transformers' parameters and bodies (Complete, a document transformer).
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>().Any())
        {
            operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            operation.Extensions[RateLimitedMarker] = new JsonNodeExtension(JsonValue.Create(true));
        }
    }

    private const string RateLimitedMarker = "x-erp-rate-limited";

    /// <summary>The standard error answers and the parameter texts, once every operation is complete.</summary>
    private static void Complete(OpenApiDocument document, OpenApiOperation operation)
    {
        operation.Responses ??= [];
        var permission = operation.Extensions is { } ext && ext.TryGetValue("x-erp-permission", out var p) && p is JsonNodeExtension { Node: { } node } ? node.GetValue<string>() : null;
        var hasBody = operation.RequestBody is not null;
        var hasQuery = operation.Parameters?.Any(p => p.In == ParameterLocation.Query) == true;
        var hasPath = operation.Parameters?.Any(p => p.In == ParameterLocation.Path) == true;
        if (permission is not null)
        {
            Add(document, operation, "401", "Not signed in, or the session or token has expired or was revoked.");
            Add(document, operation, "403", $"Signed in, but without the permission `{permission}` (also: a record of a company where the caller does not hold it).");
        }
        if (hasBody || hasQuery)
        {
            Add(document, operation, "400", "The request is not valid: a value is missing, malformed or outside what is allowed. errors names each JSON property.");
        }
        if (hasPath)
        {
            Add(document, operation, "404", "No such record in the caller's workspace (a record of another workspace is not found, never forbidden).");
        }
        if (operation.Extensions?.Remove(RateLimitedMarker) == true)
        {
            Add(document, operation, "429", "Too many requests from this client: wait a minute.");
        }
        Add(document, operation, "500", "The server failed; the traceId identifies the request to support.");

        foreach (var parameter in operation.Parameters ?? [])
        {
            if (parameter is OpenApiParameter { Description: null or "" } plain && parameter.Name is { } name)
            {
                plain.Description = ParameterTexts.TryGetValue(name, out var text) ? text
                    : name.EndsWith("Id", StringComparison.Ordinal) && parameter.In == ParameterLocation.Path ? "The id of the record (a GUID)."
                    : null;
            }
        }
    }

    private static void Add(OpenApiDocument document, OpenApiOperation operation, string status, string description)
    {
        operation.Responses ??= [];
        if (operation.Responses.ContainsKey(status))
        {
            return;
        }
        operation.Responses[status] = new OpenApiResponse
        {
            Description = description,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                [ProblemContentType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(ProblemSchema, document) },
            },
        };
    }

    /// <summary>An example for each request and success answer that has a JSON body and no example yet.</summary>
    public static void AddExamples(OpenApiDocument document)
    {
        if (document.Paths is null)
        {
            return;
        }
        foreach (var item in document.Paths.Values)
        {
            foreach (var operation in item.Operations is { } ops ? ops.Values : Enumerable.Empty<OpenApiOperation>())
            {
                Complete(document, operation);
                if (operation.RequestBody?.Content is { } requestContent)
                {
                    AddExample(document, requestContent);
                }
                foreach (var (status, response) in operation.Responses is { } responses ? responses.AsEnumerable() : Enumerable.Empty<KeyValuePair<string, IOpenApiResponse>>())
                {
                    if (status.StartsWith('2') && response.Content is { } content)
                    {
                        AddExample(document, content);
                    }
                }
            }
        }
    }

    private static void AddExample(OpenApiDocument document, IDictionary<string, OpenApiMediaType> content)
    {
        if (content.TryGetValue("application/json", out var media) && media.Schema is { } schema && media.Example is null && media.Examples is null or { Count: 0 })
        {
            media.Example = Example(document, schema, 0);
        }
    }

    private static IOpenApiSchema Resolve(OpenApiDocument document, IOpenApiSchema schema) =>
        schema is OpenApiSchemaReference reference && reference.Reference.Id is { } id && document.Components?.Schemas is { } all && all.TryGetValue(id, out var target)
            ? target
            : schema;

    /// <summary>A valid sample value for a schema: its own example, else a value made from its type, format and limits (null when none can be made).</summary>
    public static JsonNode? Example(OpenApiDocument document, IOpenApiSchema schema, int depth)
    {
        if (depth > 5)
        {
            return null;
        }
        schema = Resolve(document, schema);
        if (schema.Examples is { Count: > 0 } examples && examples[0] is { } given)
        {
            return given.DeepClone();
        }
        if (schema.Enum is { Count: > 0 } values && values.FirstOrDefault(v => v is not null) is { } first)
        {
            return first.DeepClone();
        }
        if (schema.AllOf is { Count: > 0 } all)
        {
            var merged = new JsonObject();
            foreach (var part in all)
            {
                if (Example(document, part, depth + 1) is JsonObject piece)
                {
                    foreach (var (key, value) in piece)
                    {
                        merged[key] = value?.DeepClone();
                    }
                }
            }
            return merged;
        }
        foreach (var choices in new[] { schema.OneOf, schema.AnyOf })
        {
            if (choices is { Count: > 0 })
            {
                foreach (var choice in choices)
                {
                    var resolved = Resolve(document, choice);
                    if (resolved.Type is { } t && t == JsonSchemaType.Null)
                    {
                        continue;
                    }
                    return Example(document, choice, depth + 1);
                }
            }
        }
        var type = (schema.Type ?? JsonSchemaType.Null) & ~JsonSchemaType.Null;
        if (type.HasFlag(JsonSchemaType.Object) || (type == 0 && schema.Properties is { Count: > 0 }))
        {
            var result = new JsonObject();
            foreach (var (name, property) in schema.Properties ?? new Dictionary<string, IOpenApiSchema>())
            {
                var value = Example(document, property, depth + 1);
                if (value is not null)
                {
                    result[name] = value;
                }
            }
            return result;
        }
        if (type.HasFlag(JsonSchemaType.Array))
        {
            var item = schema.Items is null ? null : Example(document, schema.Items, depth + 1);
            return item is null ? new JsonArray() : new JsonArray(item);
        }
        if (type.HasFlag(JsonSchemaType.Boolean))
        {
            return JsonValue.Create(true);
        }
        if (type.HasFlag(JsonSchemaType.Integer))
        {
            var minimum = decimal.TryParse(schema.Minimum, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 1m;
            return JsonValue.Create((long)Math.Max(1m, minimum));
        }
        if (type.HasFlag(JsonSchemaType.Number))
        {
            return JsonValue.Create(1.5);
        }
        if (type.HasFlag(JsonSchemaType.String))
        {
            return StringExample(schema);
        }
        return null;
    }

    private static JsonNode? StringExample(IOpenApiSchema schema)
    {
        var text = schema.Format switch
        {
            "uuid" or "guid" => "0198f3a2-6c1e-7d4b-9a53-2f8e1c4b7a90",
            "date-time" => "2026-03-15T09:30:00+04:00",
            "date" => "2026-03-15",
            "time" => "09:30:00",
            "decimal" => "1250.00",
            "uri" or "url" => "https://example.com/hooks/erp",
            "email" => "name@example.com",
            "byte" or "binary" => null,
            _ => null,
        };
        if (text is null && schema.Pattern is not null)
        {
            // A pattern we cannot make a value for: leave the property out of the example rather than show a value it would refuse.
            return null;
        }
        text ??= "text";
        if (schema.Format == "decimal" && schema.Pattern is null)
        {
            return JsonValue.Create(text);
        }
        if (schema.MaxLength is { } max && text.Length > max)
        {
            text = text[..(int)max];
        }
        if (schema.MinLength is { } min && text.Length < min)
        {
            text = text.PadRight((int)min, 'x');
        }
        return JsonValue.Create(text);
    }
}
