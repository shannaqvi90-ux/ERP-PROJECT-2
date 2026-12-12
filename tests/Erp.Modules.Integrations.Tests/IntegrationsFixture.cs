using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Modules.Jobs.Engine;
using Erp.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Erp.Modules.Integrations.Tests;

/// <summary>The gate seed (tenant A attacks, tenant B carries its canary) with webhook addresses allowed to reach this
/// machine, so deliveries go to a local receiver and never to a real service.</summary>
public sealed class IntegrationsFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() =>
        Env = await ErpTestEnvironment.StartGateAsync(new Dictionary<string, string?> { ["Erp:Integrations:AllowPrivateAddresses"] = "true" });

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();

    public Task<HttpClient> AdminAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "admin"));

    public Task<HttpClient> ViewerAsync() => Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));

    public Task<HttpClient> AdminBAsync() => Env.SignInAsync(Env.Email(Env.TenantB, "admin"));

    /// <summary>A client that authenticates with a bearer token only (no cookie, no request header).</summary>
    public HttpClient Bearer(string token)
    {
        var client = Env.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Run every job that is due, as the worker would.</summary>
    public async Task RunJobsAsync()
    {
        var runner = Env.Factory.Services.GetRequiredService<JobRunner>();
        for (var i = 0; i < 6 && await runner.RunOnceAsync(100) > 0; i++)
        {
        }
    }

    /// <summary>Make jobs that wait for a back-off due now (the test does not wait a minute).</summary>
    public async Task MakeRetriesDueAsync()
    {
        await using var admin = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand("UPDATE jobs.jobs SET run_at = now() - interval '1 second' WHERE status = 'queued' AND type = 'integrations.deliverWebhook'", admin);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var admin = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, admin);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        var scalar = (await command.ExecuteScalarAsync())!;
        return scalar is DateTime moment && typeof(T) == typeof(DateTimeOffset) ? (T)(object)new DateTimeOffset(DateTime.SpecifyKind(moment, DateTimeKind.Utc)) : (T)scalar;
    }

    /// <summary>The tables the audit trail shows changed in a workspace since a moment, sorted.</summary>
    public async Task<IReadOnlyList<string>> TablesWrittenAsync(Guid tenant, DateTimeOffset since)
    {
        await using var admin = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand("SELECT DISTINCT table_schema || '.' || table_name FROM audit.entries WHERE tenant_id = @t AND occurred_at > @since ORDER BY 1", admin);
        command.Parameters.AddWithValue("t", tenant);
        command.Parameters.AddWithValue("since", since);
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }
        return tables;
    }

    public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var admin = await Env.OpenAdminAsync();
        await using var command = new NpgsqlCommand(sql, admin);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationsCollection : ICollectionFixture<IntegrationsFixture>
{
    public const string Name = "integrations";
}

/// <summary>A local HTTP receiver for webhook tests: records each request and answers with the status the test sets.</summary>
public sealed class WebhookReceiver : IAsyncDisposable
{
    private readonly WebApplication _app;

    public sealed record Received(string Path, string Body, IReadOnlyDictionary<string, string> Headers);

    public List<Received> Requests { get; } = [];

    public int Status { get; set; } = 200;

    public string Answer { get; set; } = "ok";

    public string Url { get; private set; } = "";

    private WebhookReceiver(WebApplication app) => _app = app;

    public static async Task<WebhookReceiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.None);
        var app = builder.Build();
        var receiver = new WebhookReceiver(app);
        app.MapPost("/{**path}", async (HttpContext context) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            lock (receiver.Requests)
            {
                receiver.Requests.Add(new Received(context.Request.Path, body, context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase)));
            }
            context.Response.StatusCode = receiver.Status;
            await context.Response.WriteAsync(receiver.Answer);
        });
        await app.StartAsync();
        receiver.Url = app.Urls.First().TrimEnd('/');
        return receiver;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
