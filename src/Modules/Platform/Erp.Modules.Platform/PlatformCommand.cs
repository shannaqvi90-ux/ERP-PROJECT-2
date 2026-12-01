using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Erp.Kernel.Data;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Modules.Platform.Contracts;
using Erp.Modules.Platform.Licences;
using Erp.Modules.Platform.Plans;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Modules.Platform;

/// <summary>
/// Platform operator commands (<c>Erp.Host platform …</c>, or <c>./erp platform …</c>) beside <c>tenant</c>:
/// who has which modules and plan, turning a module on or off for a workspace, changing its plan, suspending,
/// reactivating and closing it, and applying a signed licence file. Every change is made as the application
/// role bound to the workspace, so row-level security applies and the audit trail names the operator
/// (<c>operator:&lt;name&gt;:platform-&lt;action&gt;</c>). A refusal prints its reason in English and Arabic.
/// </summary>
internal static partial class PlatformCommand
{
    public static readonly ModuleCommand Definition = new(
        "platform",
        "platform list | platform show --code <code> | platform set-plan --code <code> --plan <plan> | platform module-on|module-off --code <code> --module <module> | " +
        "platform suspend|reactivate --code <code> | platform close --code <code> [--retention-days <days>] | platform licence-apply --code <code> --file <file> | " +
        "platform licence-sign --key <private.pem> --holder <code> --id <id> --modules <a,b> --valid-until <yyyy-mm-dd> --grace-days <n> [--max-users <n>] [--max-storage-bytes <n>] [--out <file>] | " +
        "platform licence-test-key --out <folder>   (each change takes [--operator <name>])",
        RunAsync);

    private static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var verb = args.Count > 0 ? args[0] : "";
        try
        {
            var options = Options(args.Skip(1).ToList());
            return verb switch
            {
                "list" => await ListAsync(services, cancellationToken),
                "show" => await ChangeAsync(services, options, "show", (plan, _) => ShowAsync(plan, cancellationToken), cancellationToken),
                "set-plan" => await ChangeAsync(services, options, "set-plan", async (plan, _) => { await plan.SetPlanAsync(Required(options, "plan"), cancellationToken); return "plan changed."; }, cancellationToken),
                "module-on" => await ChangeAsync(services, options, "module-on", async (plan, _) => { await plan.SetModuleAsync(Required(options, "module"), true, cancellationToken); return "module turned on."; }, cancellationToken),
                "module-off" => await ChangeAsync(services, options, "module-off", async (plan, _) => { await plan.SetModuleAsync(Required(options, "module"), false, cancellationToken); return "module turned off (its data is kept)."; }, cancellationToken),
                "suspend" => await ChangeAsync(services, options, "suspend", async (plan, _) => { await plan.SuspendAsync(cancellationToken); return "workspace suspended."; }, cancellationToken),
                "reactivate" => await ChangeAsync(services, options, "reactivate", async (plan, _) => { await plan.ReactivateAsync(cancellationToken); return "workspace active."; }, cancellationToken),
                "close" => await ChangeAsync(services, options, "close", async (plan, config) => { await plan.CloseAsync(Retention(options, config), cancellationToken); return "workspace closed: sign-ins and jobs stopped; its data is kept for the retention period."; }, cancellationToken),
                "licence-apply" => await ChangeAsync(services, options, "licence-apply", async (plan, _) =>
                {
                    var path = Required(options, "file");
                    await plan.ApplyLicenceAsync(await File.ReadAllTextAsync(path, cancellationToken), cancellationToken);
                    return "licence applied.";
                }, cancellationToken),
                "licence-sign" => await SignAsync(options, cancellationToken),
                "licence-test-key" => await TestKeyAsync(options, cancellationToken),
                _ => Usage(),
            };
        }
        catch (CommandException error)
        {
            await Console.Error.WriteLineAsync($"platform {verb}: {error.Message}");
            return 2;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: " + Definition.Usage);
        return 2;
    }

    private static int Retention(IReadOnlyDictionary<string, string> options, IConfiguration configuration)
    {
        // The retention period is a statutory question (UAE tax records and data protection law) that the owner
        // decides (needs-human): the product never picks one.
        var given = options.GetValueOrDefault("retention-days") ?? configuration["Erp:Platform:RetentionDays"];
        return int.TryParse(given, out var days)
            ? days
            : throw new CommandException("the retention period is not set: pass --retention-days or set Erp:Platform:RetentionDays (the owner decides the period).");
    }

    private static async Task<int> ChangeAsync(IServiceProvider services, IReadOnlyDictionary<string, string> options, string action,
        Func<PlanService, IConfiguration, Task<string>> change, CancellationToken cancellationToken)
    {
        var code = Required(options, "code").Trim().ToLowerInvariant();
        var operatorName = Operator(options);
        var id = await FindAsync(services, code, cancellationToken) ?? throw new CommandException($"no workspace with code '{code}'.");
        await using var scope = services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ErpDbSession>();
        session.CorrelationId = $"operator:{operatorName}:platform-{action}";
        await session.BeginAsync(id, null, "system", cancellationToken);
        try
        {
            var message = await change(scope.ServiceProvider.GetRequiredService<PlanService>(), scope.ServiceProvider.GetRequiredService<IConfiguration>());
            await session.CommitAsync(cancellationToken);
            Console.WriteLine($"Workspace '{code}': {message}");
            return 0;
        }
        catch (PlatformException refusal)
        {
            await session.RollbackAsync(CancellationToken.None);
            var strings = services.GetRequiredService<StringCatalog>();
            await Console.Error.WriteLineAsync($"platform {action}: {strings.Get("problem.platform." + refusal.Code, Languages.English, refusal.Args)}");
            await Console.Error.WriteLineAsync($"platform {action}: {strings.Get("problem.platform." + refusal.Code, Languages.Arabic, refusal.Args)}");
            return 1;
        }
        catch
        {
            await session.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task<string> ShowAsync(PlanService plans, CancellationToken cancellationToken)
    {
        var plan = await plans.GetAsync(cancellationToken);
        return $"plan {plan.PlanKey} ({plan.Source}), state {plan.State}, modules [{string.Join(", ", plan.Modules)}], max users {plan.MaxUsers?.ToString() ?? "none"}, " +
               $"max storage bytes {plan.MaxStorageBytes?.ToString() ?? "none"}" +
               (plan.LicenceId is null ? "" : $", licence {plan.LicenceId} valid until {plan.LicenceValidUntil:yyyy-MM-dd} (+{plan.LicenceGraceDays} days)") +
               (plan.RetentionUntil is null ? "" : $", data kept until {plan.RetentionUntil:yyyy-MM-dd}");
    }

    private static async Task<int> ListAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var tenants = await services.GetRequiredService<IOperatorTenantDirectory>().ListAsync(cancellationToken);
        var plans = new Dictionary<Guid, (string State, string Plan, string Modules)>();
        await using (var connection = await OpenAdminAsync(services, cancellationToken))
        await using (var command = new NpgsqlCommand("SELECT tenant_id, state, plan_key, array_to_string(modules, ',') FROM platform.tenant_plans", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                plans[reader.GetGuid(0)] = (reader.GetString(1), reader.GetString(2), reader.GetString(3));
            }
        }
        Console.WriteLine("code\tstate\tplan\tmodules");
        foreach (var (id, code, _) in tenants)
        {
            var (state, plan, modules) = plans.GetValueOrDefault(id, ("active", "none", ""));
            Console.WriteLine($"{code}\t{state}\t{plan}\t{modules}");
        }
        return 0;
    }

    private static async Task<int> SignAsync(IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken)
    {
        var modules = Required(options, "modules").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!DateTimeOffset.TryParse(Required(options, "valid-until"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var validUntil))
        {
            throw new CommandException("--valid-until: a date (yyyy-mm-dd).");
        }
        if (!int.TryParse(Required(options, "grace-days"), out var grace) || grace < 0)
        {
            throw new CommandException("--grace-days: a whole number of days, 0 or more.");
        }
        int? maxUsers = options.TryGetValue("max-users", out var users) && int.TryParse(users, out var u) ? u : null;
        long? maxStorage = options.TryGetValue("max-storage-bytes", out var storage) && long.TryParse(storage, out var s) ? s : null;
        using var key = LicenceSigner.LoadPrivate(await File.ReadAllTextAsync(Required(options, "key"), cancellationToken));
        var file = LicenceSigner.Sign(new LicencePayload(Required(options, "id"), Required(options, "holder"), modules, maxUsers, maxStorage, DateTimeOffset.UtcNow, validUntil, grace), key);
        if (options.TryGetValue("out", out var path))
        {
            await File.WriteAllTextAsync(path, file, cancellationToken);
            Console.WriteLine($"Licence written to {path}.");
        }
        else
        {
            Console.WriteLine(file);
        }
        return 0;
    }

    private static async Task<int> TestKeyAsync(IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken)
    {
        // A throwaway pair for demos and tests, written outside the repository. The real signing key is the publisher's and never enters it.
        var folder = Required(options, "out");
        Directory.CreateDirectory(folder);
        var (privatePem, publicKey) = LicenceSigner.NewTestKeyPair();
        await File.WriteAllTextAsync(Path.Combine(folder, "licence-test-private.pem"), privatePem, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "licence-test-public.txt"), publicKey, cancellationToken);
        Console.WriteLine($"Test key pair written to {folder}. Give the product the public key: Erp:Licence:PublicKey={publicKey}");
        return 0;
    }

    private static Task<Guid?> FindAsync(IServiceProvider services, string code, CancellationToken cancellationToken) =>
        services.GetRequiredService<IOperatorTenantDirectory>().FindAsync(code, cancellationToken);

    private static async Task<NpgsqlConnection> OpenAdminAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var admin = configuration.GetConnectionString(ConnectionNames.Admin)
                    ?? throw new CommandException("needs ConnectionStrings:Admin (the database administrator connection); run it through ./erp platform.");
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App));
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(admin) { Database = app.Database }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static string Operator(IReadOnlyDictionary<string, string> options)
    {
        var name = options.TryGetValue("operator", out var given) ? given.Trim()
            : Environment.GetEnvironmentVariable("ERP_OPERATOR") is { Length: > 0 } variable ? variable.Trim()
            : $"{Environment.UserName}@{Environment.MachineName}";
        return OperatorRegex().IsMatch(name) ? name : throw new CommandException("--operator (or ERP_OPERATOR): 1 to 60 letters, digits or . _ @ - (no spaces).");
    }

    private static string Required(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new CommandException($"--{name} is required.");

    private static IReadOnlyDictionary<string, string> Options(IReadOnlyList<string> args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                throw new CommandException($"unexpected argument '{args[i]}'.");
            }
            var name = args[i][2..];
            var equals = name.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                options[name[..equals]] = name[(equals + 1)..];
            }
            else if (i + 1 < args.Count)
            {
                options[name] = args[++i];
            }
            else
            {
                throw new CommandException($"--{name} needs a value.");
            }
        }
        return options;
    }

    [GeneratedRegex(@"^[\p{L}\p{Nd}._@-]{1,60}$")]
    private static partial Regex OperatorRegex();

    private sealed class CommandException(string message) : Exception(message);
}
