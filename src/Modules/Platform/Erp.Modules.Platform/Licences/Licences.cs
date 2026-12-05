using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace Erp.Modules.Platform.Licences;

/// <summary>What a signed licence file says: who it is for, the plan, the modules, the limits and an end date (p17).</summary>
public sealed record LicencePayload(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("modules")] string[] Modules,
    [property: JsonPropertyName("maxUsers")] int? MaxUsers,
    [property: JsonPropertyName("maxStorageBytes")] long? MaxStorageBytes,
    [property: JsonPropertyName("issuedAt")] DateTimeOffset IssuedAt,
    [property: JsonPropertyName("validUntil")] DateTimeOffset ValidUntil,
    [property: JsonPropertyName("graceDays")] int GraceDays);

/// <summary>The licence file as written: the payload's exact bytes and ECDSA P-256 / SHA-256 signature over them (both base64).</summary>
public sealed record LicenceFile(
    [property: JsonPropertyName("payload")] string Payload,
    [property: JsonPropertyName("signature")] string Signature);

/// <summary>Why a licence is refused. Each has a message in English and Arabic (<c>problem.platform.licence.*</c>).</summary>
public static class LicenceProblem
{
    public const string NoKey = "licence.noKey";
    public const string Malformed = "licence.malformed";
    public const string Altered = "licence.altered";
    public const string Expired = "licence.expired";
    public const string Foreign = "licence.foreign";
    public const string UnknownModule = "licence.unknownModule";
}

/// <summary>
/// Checks a licence file offline with the publisher's public key built into the product (the
/// configuration <c>Erp:Licence:PublicKey</c>, a base64 SubjectPublicKeyInfo). The product holds only
/// the public key; the signing key never enters the repository (tests make a throwaway pair).
/// </summary>
public sealed class LicenceVerifier(IConfiguration configuration)
{
    /// <summary>The licence file's JSON settings: a new set per call (licences are read and made rarely), so no process-wide mutable state.</summary>
    public static JsonSerializerOptions Json => new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>The payload when the file is genuine; otherwise the problem code. Does not look at dates or holder.</summary>
    public (LicencePayload? Payload, string? Problem) Verify(string text)
    {
        if (configuration["Erp:Licence:PublicKey"] is not { Length: > 0 } key)
        {
            return (null, LicenceProblem.NoKey);
        }
        LicenceFile? file;
        byte[] payloadBytes;
        byte[] signature;
        try
        {
            file = JsonSerializer.Deserialize<LicenceFile>(text, Json);
            if (file is null || string.IsNullOrEmpty(file.Payload) || string.IsNullOrEmpty(file.Signature))
            {
                return (null, LicenceProblem.Malformed);
            }
            payloadBytes = Convert.FromBase64String(file.Payload);
            signature = Convert.FromBase64String(file.Signature);
        }
        catch (Exception error) when (error is JsonException or FormatException)
        {
            return (null, LicenceProblem.Malformed);
        }
        using var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
        }
        catch (Exception error) when (error is FormatException or CryptographicException)
        {
            return (null, LicenceProblem.NoKey);
        }
        bool genuine;
        try
        {
            genuine = ecdsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            genuine = false;
        }
        if (!genuine)
        {
            return (null, LicenceProblem.Altered);
        }
        try
        {
            var payload = JsonSerializer.Deserialize<LicencePayload>(payloadBytes, Json);
            return payload is null || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(payload.Holder) || payload.Modules is null || payload.GraceDays < 0
                ? (null, LicenceProblem.Malformed)
                : (payload, null);
        }
        catch (JsonException)
        {
            return (null, LicenceProblem.Malformed);
        }
    }
}

/// <summary>Writes licence files. Used by the publisher's tooling and by tests with a throwaway key; the product's
/// own start-up never signs.</summary>
public static class LicenceSigner
{
    public static string Sign(LicencePayload payload, ECDsa privateKey)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, LicenceVerifier.Json);
        var signature = privateKey.SignData(bytes, HashAlgorithmName.SHA256);
        return JsonSerializer.Serialize(new LicenceFile(Convert.ToBase64String(bytes), Convert.ToBase64String(signature)), LicenceVerifier.Json);
    }

    /// <summary>A throwaway key pair: the private key as PKCS#8 PEM and the public key as base64 SubjectPublicKeyInfo.</summary>
    public static (string PrivatePem, string PublicBase64) NewTestKeyPair()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    public static ECDsa LoadPrivate(string pem)
    {
        var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return key;
    }
}
