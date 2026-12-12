using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Testing;

namespace Erp.Modules.Approvals.Tests;

/// <summary>One environment (one database, one application) for the module's test classes.</summary>
public sealed class ApprovalsFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();

    public Task<HttpClient> MariamAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "admin"));

    public Task<HttpClient> FatimaAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "admin.ar"));

    public Task<HttpClient> ViewerAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));

    public Task<HttpClient> NoAccessAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "noaccess"));

    public static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<JsonElement> Ok(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>A demo purchase request of <paramref name="amount"/> AED made by <paramref name="client"/>.</summary>
    public static async Task<Guid> NewDemoAsync(HttpClient client, decimal amount, string title = "Test purchase")
    {
        var created = await Ok(await client.PostAsJsonAsync("/api/approvals/demo", new { title, amount, currency = "AED" }), HttpStatusCode.Created);
        return created.GetProperty("id").GetGuid();
    }

    public static async Task<JsonElement> SubmitAsync(HttpClient client, Guid demoId, string? comment = null) =>
        await Ok(await client.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demoId, comment }), HttpStatusCode.Created);

    public static async Task<JsonElement> RequestAsync(HttpClient client, Guid id) => await Ok(await client.GetAsync($"/api/approvals/requests/{id}"));

    public static async Task<JsonElement> DemoAsync(HttpClient client, Guid id) => await Ok(await client.GetAsync($"/api/approvals/demo/{id}"));

    public static async Task<string> ProblemCodeAsync(HttpResponseMessage response)
    {
        var body = await Json(response);
        return body.TryGetProperty("code", out var code) ? code.GetString() ?? "" : body.GetRawText();
    }

    public static async Task<List<JsonElement>> Rows(HttpClient client, string path)
    {
        var body = await Ok(await client.GetAsync(path));
        return [.. body.GetProperty("items").EnumerateArray()];
    }
}

[CollectionDefinition(Name)]
public sealed class ApprovalsCollection : ICollectionFixture<ApprovalsFixture>
{
    public const string Name = "approvals";
}
