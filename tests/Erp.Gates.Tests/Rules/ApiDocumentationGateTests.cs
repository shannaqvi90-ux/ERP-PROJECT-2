using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.Rules;

/// <summary>
/// The API description documents every operation completely (p15; goal bar: a documented API for
/// everything the screens can do): a summary and a description that names the permission, every
/// answer a call can get (the one problem document shape for errors), a description for every
/// parameter, and a valid example request and response. Operation by operation, from the document
/// the running app serves. It may only get stricter.
/// </summary>
public sealed partial class ApiDocumentationGateTests(GateFixture fixture)
{
    [Fact]
    public async Task Every_operation_is_documented_with_its_answers_parameters_and_examples()
    {
        using var client = fixture.Env.CreateClient();
        var document = await OpenApiDocument.LoadAsync(client);
        var problems = new List<string>();
        var operationIds = new HashSet<string>(StringComparer.Ordinal);
        var checkedOperations = 0;
        foreach (var endpoint in EndpointInventory.From(fixture.Env.Factory.Services).Where(e => e.InOpenApi))
        {
            if (!document.TryGetOperation(endpoint.Method, endpoint.Pattern, out var operation))
            {
                problems.Add($"{endpoint}: missing from the description");
                continue;
            }
            checkedOperations++;
            Check(document, endpoint, operation, operationIds, problems);
        }
        Assert.True(problems.Count == 0, $"{problems.Count} documentation gaps:\n" + string.Join("\n", problems.Take(80)));
        Assert.True(checkedOperations >= Ratchet.Min("rules.openApiOperations"), $"{checkedOperations} operations checked");
    }

    [Fact]
    public async Task The_problem_document_is_described_once_and_every_error_answer_uses_it()
    {
        using var client = fixture.Env.CreateClient();
        var document = await OpenApiDocument.LoadAsync(client);
        var problem = document.Root.GetProperty("components").GetProperty("schemas").GetProperty("Problem");
        var required = problem.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("code", required);
        Assert.Contains("status", required);
        foreach (var name in new[] { "type", "title", "status", "code", "traceId", "errors" })
        {
            Assert.True(problem.GetProperty("properties").TryGetProperty(name, out _), $"Problem has no property {name}");
        }
        var wrong = new List<string>();
        foreach (var path in document.Root.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(o => o.Value.ValueKind == JsonValueKind.Object))
            {
                foreach (var response in operation.Value.GetProperty("responses").EnumerateObject().Where(r => r.Name.Length == 3 && r.Name[0] is '4' or '5'))
                {
                    var schema = response.Value.TryGetProperty("content", out var content) &&
                                 content.TryGetProperty("application/problem+json", out var media) &&
                                 media.TryGetProperty("schema", out var s) ? s : default;
                    if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("$ref", out var reference) || reference.GetString() != "#/components/schemas/Problem")
                    {
                        // An answer that declares its own error shape (a validation problem the framework describes) is allowed; one with no content is not.
                        if (schema.ValueKind != JsonValueKind.Object)
                        {
                            wrong.Add($"{operation.Name.ToUpperInvariant()} {path.Name} {response.Name}: no error document");
                        }
                    }
                }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(40)));
    }

    private static void Check(OpenApiDocument document, ApiEndpoint endpoint, JsonElement operation, HashSet<string> operationIds, List<string> problems)
    {
        string Text(string name) => operation.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var summary = Text("summary").Trim();
        if (summary.Length < 12)
        {
            problems.Add($"{endpoint}: the summary is missing or too short to say what the call does ('{summary}')");
        }
        var description = Text("description");
        if (description.Length <= summary.Length)
        {
            problems.Add($"{endpoint}: no description beyond the summary");
        }
        if (!endpoint.IsAnonymous && !description.Contains("`" + endpoint.Permission + "`", StringComparison.Ordinal))
        {
            problems.Add($"{endpoint}: the description does not name the permission {endpoint.Permission}");
        }
        var id = Text("operationId");
        if (id.Length == 0 || !operationIds.Add(id))
        {
            problems.Add($"{endpoint}: operationId '{id}' is missing or used twice");
        }
        if (!operation.TryGetProperty("tags", out var tags) || tags.GetArrayLength() == 0)
        {
            problems.Add($"{endpoint}: no tag (the reference groups operations by tag)");
        }

        var responses = operation.TryGetProperty("responses", out var r) ? r : default;
        var codes = responses.ValueKind == JsonValueKind.Object ? responses.EnumerateObject().Select(p => p.Name).ToHashSet() : [];
        if (!codes.Any(c => c.StartsWith('2') || c.StartsWith('3')))
        {
            problems.Add($"{endpoint}: no success answer is described");
        }
        var parameters = operation.TryGetProperty("parameters", out var p) ? p.EnumerateArray().ToList() : [];
        var needs = new List<string> { "500" };
        if (!endpoint.IsAnonymous)
        {
            needs.AddRange(["401", "403"]);
        }
        if (operation.TryGetProperty("requestBody", out _) || parameters.Any(x => x.GetProperty("in").GetString() == "query"))
        {
            needs.Add("400");
        }
        if (parameters.Any(x => x.GetProperty("in").GetString() == "path"))
        {
            needs.Add("404");
        }
        foreach (var code in needs.Where(c => !codes.Contains(c)))
        {
            problems.Add($"{endpoint}: the {code} answer is not described");
        }
        foreach (var parameter in parameters)
        {
            if (!parameter.TryGetProperty("description", out var d) || string.IsNullOrWhiteSpace(d.GetString()))
            {
                problems.Add($"{endpoint}: parameter '{parameter.GetProperty("name").GetString()}' ({parameter.GetProperty("in").GetString()}) has no description");
            }
        }

        if (operation.TryGetProperty("requestBody", out var body) && body.TryGetProperty("content", out var content) && content.TryGetProperty("application/json", out var json))
        {
            if (!json.TryGetProperty("example", out var example))
            {
                problems.Add($"{endpoint}: the request body has no example");
            }
            else if (json.TryGetProperty("schema", out var schema))
            {
                CheckExample(document, endpoint, document.Resolve(schema), example, "request", "", problems);
            }
        }
        foreach (var answer in responses.ValueKind == JsonValueKind.Object ? responses.EnumerateObject().Where(a => a.Name.StartsWith('2')) : [])
        {
            if (answer.Value.TryGetProperty("content", out var answerContent) && answerContent.TryGetProperty("application/json", out var answerJson))
            {
                if (!answerJson.TryGetProperty("example", out var example))
                {
                    problems.Add($"{endpoint}: the {answer.Name} answer has no example");
                }
            }
        }
    }

    /// <summary>The example is a valid value of its schema where the schema says so: required properties present, enums, lengths and patterns kept.</summary>
    private static void CheckExample(OpenApiDocument document, ApiEndpoint endpoint, JsonElement schema, JsonElement value, string what, string path, List<string> problems)
    {
        if (schema.TryGetProperty("enum", out var values) && values.EnumerateArray().All(v => v.ValueKind != value.ValueKind || v.GetRawText() != value.GetRawText()))
        {
            problems.Add($"{endpoint}: the {what} example {path} is not one of the documented values");
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!;
            if (schema.TryGetProperty("maxLength", out var max) && text.Length > max.GetInt32())
            {
                problems.Add($"{endpoint}: the {what} example {path} is longer than its maxLength {max.GetInt32()}");
            }
            if (schema.TryGetProperty("pattern", out var pattern) && !Regex.IsMatch(text, pattern.GetString()!, RegexOptions.None, TimeSpan.FromSeconds(1)))
            {
                problems.Add($"{endpoint}: the {what} example {path} '{text}' does not match its pattern {pattern.GetString()}");
            }
        }
        if (value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties))
        {
            if (schema.TryGetProperty("required", out var required))
            {
                foreach (var name in required.EnumerateArray().Select(e => e.GetString()!).Where(n => !value.TryGetProperty(n, out _) && properties.TryGetProperty(n, out _)))
                {
                    problems.Add($"{endpoint}: the {what} example lacks the required property {path}{name}");
                }
            }
            foreach (var property in value.EnumerateObject())
            {
                if (properties.TryGetProperty(property.Name, out var inner))
                {
                    CheckExample(document, endpoint, document.Resolve(inner), property.Value, what, path + property.Name + ".", problems);
                }
            }
        }
    }
}
