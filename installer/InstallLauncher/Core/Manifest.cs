using System.Security.Cryptography;
using System.Text.Json;

namespace InstallLauncher.Core;

/// <summary>
/// Manifeste public de distribution, téléchargé en HTTPS depuis une
/// URL configurable. Il décrit le payload (zip de l'application) sans
/// que l'installateur contienne le payload : l'installateur reste
/// léger et la même version peut installer toutes les versions de
/// l'application.
///
/// Exemple :
/// {
///   "appName": "Launcher",
///   "version": "1.0.0",
///   "exeName": "Launcher.exe",
///   "payloadUrl": "https://…/launcher-payload-1.0.0.zip",
///   "sha256": "…64 caractères hexadécimaux…",
///   "sizeBytes": 12345678,
///   "uninstallerFileName": "Uninstaller.exe",
///   "uninstallerUrl": "https://…/Uninstaller.exe",
///   "uninstallerSha256": "…",
///   "dataDirectoryName": "Launcher"
/// }
///
/// Les URL relatives sont résolues par rapport à l'URL du manifeste.
/// </summary>
public sealed record DistributionManifest(
    string AppName,
    string Version,
    string ExeName,
    Uri PayloadUrl,
    string Sha256,
    long SizeBytes,
    string UninstallerFileName,
    Uri? UninstallerUrl,
    string? UninstallerSha256,
    string DataDirectoryName);

public static class ManifestParser
{
    /// <summary>
    /// Nom exact du désinstallateur installé (v0.9.2). Un manifeste
    /// plus ancien déclarant « Uninstall Launcher.exe » reste lu,
    /// mais le fichier est toujours installé sous ce nom actuel.
    /// </summary>
    public const string DefaultUninstallerFileName = UninstallerNames.Current;

    public static DistributionManifest Parse(ReadOnlySpan<byte> utf8Json, Uri manifestUrl)
    {
        using JsonDocument doc = JsonDocument.Parse(utf8Json.ToArray());
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Manifeste invalide : objet JSON attendu.");

        string appName = GetString(root, "appName") ?? DestinationPolicy.DefaultAppName;
        string version = GetString(root, "version")
            ?? throw new InvalidDataException("Manifeste invalide : version manquante.");
        string exeName = GetString(root, "exeName") ?? (appName + ".exe");
        string payload = GetString(root, "payloadUrl")
            ?? throw new InvalidDataException("Manifeste invalide : payloadUrl manquant.");
        string sha256 = GetString(root, "sha256")
            ?? throw new InvalidDataException("Manifeste invalide : sha256 manquant.");
        long size = root.TryGetProperty("sizeBytes", out JsonElement sizeEl)
            && sizeEl.TryGetInt64(out long parsedSize)
            ? parsedSize
            : 0;
        string uninstallerFileName =
            GetString(root, "uninstallerFileName") ?? DefaultUninstallerFileName;
        string? uninstallerUrl = GetString(root, "uninstallerUrl");
        string? uninstallerSha = GetString(root, "uninstallerSha256");
        string dataDirectoryName = GetString(root, "dataDirectoryName") ?? appName;

        ValidateFileName(exeName, "exeName");
        ValidateFileName(uninstallerFileName, "uninstallerFileName");
        ValidateSha256(sha256, "sha256");
        if (uninstallerSha is not null)
            ValidateSha256(uninstallerSha, "uninstallerSha256");
        if (dataDirectoryName.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0
            || dataDirectoryName is "." or "..")
            throw new InvalidDataException("Manifeste invalide : dataDirectoryName incorrect.");

        return new DistributionManifest(
            appName,
            version,
            exeName,
            ResolveUrl(manifestUrl, payload, "payloadUrl"),
            sha256.ToLowerInvariant(),
            size,
            uninstallerFileName,
            uninstallerUrl is null ? null : ResolveUrl(manifestUrl, uninstallerUrl, "uninstallerUrl"),
            uninstallerSha?.ToLowerInvariant(),
            dataDirectoryName);
    }

    /// <summary>
    /// HTTPS obligatoire, sauf boucle locale (tests locaux). Un
    /// manifeste ou un payload en HTTP public serait modifiable en
    /// chemin : refusé même si le hash suivait, car le hash vient du
    /// même canal.
    /// </summary>
    public static void EnsureSecureUrl(Uri url, string what)
    {
        if (url.Scheme == Uri.UriSchemeHttps)
            return;
        if (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)
            return;
        throw new InvalidDataException(
            $"{what} doit utiliser HTTPS (reçu : {url.Scheme}). Installation refusée.");
    }

    private static Uri ResolveUrl(Uri baseUrl, string value, string what)
    {
        if (!Uri.TryCreate(baseUrl, value, out Uri? resolved))
            throw new InvalidDataException($"Manifeste invalide : {what} illisible.");
        EnsureSecureUrl(resolved, what);
        return resolved;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static void ValidateFileName(string name, string what)
    {
        if (string.IsNullOrWhiteSpace(name)
            || name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0
            || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Manifeste invalide : {what} incorrect.");
    }

    private static void ValidateSha256(string value, string what)
    {
        if (value.Length != 64 || value.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException(
                $"Manifeste invalide : {what} doit être un SHA-256 hexadécimal de 64 caractères.");
    }
}

/// <summary>
/// Vérification d'intégrité : SHA-256 du payload, et signature ECDSA
/// P-256 optionnelle du manifeste (signature détachée, encodée DER,
/// sur les octets exacts du fichier manifeste).
///
/// Si une clé publique est configurée dans l'installateur, la
/// signature est obligatoire : un manifeste non signé ou mal signé
/// est refusé même en HTTPS. Sans clé configurée, l'installateur
/// s'appuie sur HTTPS + SHA-256 et le signale dans son journal.
/// La clé privée de signature ne doit jamais être publiée ni livrée
/// dans l'installateur : seule la clé publique y est embarquée.
/// </summary>
public static class Integrity
{
    public static string Sha256Hex(ReadOnlySpan<byte> data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static async Task<string> Sha256HexAsync(
        Stream stream, CancellationToken cancellationToken = default)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = await sha.ComputeHashAsync(stream, cancellationToken)
            .ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool HashMatches(string actualHex, string expectedHex) =>
        string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Vérifie la signature ECDSA P-256 (SHA-256, format DER) du
    /// manifeste. <paramref name="publicKeyPem"/> est la clé publique
    /// au format PEM (SubjectPublicKeyInfo).
    /// </summary>
    public static bool VerifyManifestSignature(
        ReadOnlySpan<byte> manifestBytes, byte[] signatureDer, string publicKeyPem)
    {
        using ECDsa ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicKeyPem);
        return ecdsa.VerifyData(
            manifestBytes,
            signatureDer,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
    }
}
