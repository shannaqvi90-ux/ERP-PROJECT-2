using System.Security.Cryptography;
using Erp.Kernel.Data;
using Erp.Kernel.Http;
using Erp.Kernel.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Modules.Platform.Operators;

/// <summary>
/// Platform operator accounts, kept by the operator's command line only (<c>./erp platform operator-add|operator-disable|
/// operator-password|operator-list</c>, the database administrator connection): the console can never make or widen an account.
/// A new account always holds <see cref="OperatorPermissions.Read"/>, and <see cref="OperatorPermissions.Manage"/> only with
/// <c>--manage</c>. Its password is random and shown once (or <c>ERP_OPERATOR_PASSWORD</c>, for the demo).
/// </summary>
internal static class OperatorAccounts
{
    public const string PasswordVariable = "ERP_OPERATOR_PASSWORD";

    public static async Task<int> AddAsync(IServiceProvider services, IReadOnlyDictionary<string, string> options, string operatorName, CancellationToken cancellationToken)
    {
        var email = Value(options, "email").Trim();
        var name = Value(options, "name").Trim();
        var language = options.GetValueOrDefault("language", "en");
        if (!Validator.IsEmail(email) || email.Length > 254) return Refuse("operator-add", "--email: not a valid e-mail address.");
        if (name.Length is 0 or > 200) return Refuse("operator-add", "--name: 1 to 200 characters.");
        if (language is not ("en" or "ar")) return Refuse("operator-add", "--language: en or ar.");
        var manage = options.ContainsKey("manage");
        var password = Environment.GetEnvironmentVariable(PasswordVariable);
        var generated = string.IsNullOrEmpty(password);
        if (generated)
        {
            password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)).Replace('+', '-').Replace('/', '_');
        }
        if (password!.Length is < PasswordHasher.MinLength or > PasswordHasher.MaxLength)
        {
            return Refuse("operator-add", $"{PasswordVariable}: {PasswordHasher.MinLength} to {PasswordHasher.MaxLength} characters.");
        }
        await using var connection = await OpenAsync(services, cancellationToken);
        await using (var exists = new NpgsqlCommand("SELECT 1 FROM platform.operators WHERE email_normalized = @e", connection))
        {
            exists.Parameters.AddWithValue("e", email.ToLowerInvariant());
            if (await exists.ExecuteScalarAsync(cancellationToken) is not null)
            {
                if (options.ContainsKey("if-missing"))
                {
                    Console.WriteLine($"Operator {email} already exists.");
                    return 0;
                }
                return Refuse("operator-add", $"an operator with the e-mail address {email} already exists.");
            }
        }
        var hash = services.GetRequiredService<PasswordHashing>().Hash(password);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO platform.operators (id, email, email_normalized, display_name, language, password_hash, permissions, created_by, updated_by)
            VALUES (@id, @email, @normalized, @name, @language, @hash, @permissions, @by, @by)
            """, connection))
        {
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("email", email);
            insert.Parameters.AddWithValue("normalized", email.ToLowerInvariant());
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("language", language);
            insert.Parameters.AddWithValue("hash", hash);
            insert.Parameters.AddWithValue("permissions", manage ? new[] { OperatorPermissions.Read, OperatorPermissions.Manage } : new[] { OperatorPermissions.Read });
            insert.Parameters.AddWithValue("by", operatorName);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        Console.WriteLine($"Operator {email} added ({(manage ? "may look and change" : "may look only")}).");
        if (generated)
        {
            Console.WriteLine($"Password (shown once): {password}");
        }
        return 0;
    }

    public static async Task<int> DisableAsync(IServiceProvider services, string email, string operatorName, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(services, cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE platform.operators SET is_active = false, updated_at = now(), updated_by = @by WHERE email_normalized = @e;
            UPDATE platform.operator_sessions SET revoked_at = now() WHERE revoked_at IS NULL AND operator_id IN (SELECT id FROM platform.operators WHERE email_normalized = @e);
            """, connection);
        command.Parameters.AddWithValue("e", email.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue("by", operatorName);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            return Refuse("operator-disable", $"no operator has the e-mail address {email}.");
        }
        Console.WriteLine($"Operator {email} disabled; their sessions have ended.");
        return 0;
    }

    public static async Task<int> NewPasswordAsync(IServiceProvider services, string email, string operatorName, CancellationToken cancellationToken)
    {
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)).Replace('+', '-').Replace('/', '_');
        await using var connection = await OpenAsync(services, cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE platform.operators SET password_hash = @hash, failed_count = 0, locked_until = NULL, updated_at = now(), updated_by = @by WHERE email_normalized = @e;
            UPDATE platform.operator_sessions SET revoked_at = now() WHERE revoked_at IS NULL AND operator_id IN (SELECT id FROM platform.operators WHERE email_normalized = @e);
            """, connection);
        command.Parameters.AddWithValue("e", email.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue("hash", services.GetRequiredService<PasswordHashing>().Hash(password));
        command.Parameters.AddWithValue("by", operatorName);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            return Refuse("operator-password", $"no operator has the e-mail address {email}.");
        }
        Console.WriteLine($"New password for {email} (shown once): {password}");
        return 0;
    }

    public static async Task<int> ListAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(services, cancellationToken);
        await using var command = new NpgsqlCommand("SELECT email, display_name, is_active, array_to_string(permissions, ','), last_sign_in_at FROM platform.operators ORDER BY email_normalized", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Console.WriteLine("email\tname\tactive\tpermissions\tlast sign-in");
        while (await reader.ReadAsync(cancellationToken))
        {
            Console.WriteLine($"{reader.GetString(0)}\t{reader.GetString(1)}\t{(reader.GetBoolean(2) ? "yes" : "no")}\t{reader.GetString(3)}\t{(reader.IsDBNull(4) ? "never" : reader.GetFieldValue<DateTimeOffset>(4).ToString("yyyy-MM-dd HH:mm 'UTC'"))}");
        }
        return 0;
    }

    private static string Value(IReadOnlyDictionary<string, string> options, string name) => options.TryGetValue(name, out var value) ? value : "";

    private static int Refuse(string verb, string message)
    {
        Console.Error.WriteLine($"platform {verb}: {message}");
        return 2;
    }

    private static async Task<NpgsqlConnection> OpenAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var admin = configuration.GetConnectionString(ConnectionNames.Admin)
                    ?? throw new InvalidOperationException("Operator accounts are kept with ConnectionStrings:Admin (the database administrator connection); run it through ./erp platform.");
        var app = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionNames.App));
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(admin) { Database = app.Database }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
