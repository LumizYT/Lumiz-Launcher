using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Clés API saisies par l'utilisateur (v0.9.8) : IGDB (Client ID +
/// Client Secret Twitch) et SteamGridDB (clé API). Jamais dans le
/// code, jamais dans GitHub, jamais dans un chat ni un journal :
/// saisie dans Paramètres, stockage local chiffré DPAPI
/// (CurrentUser, Windows) propre à chaque saveur, lecture de
/// compatibilité des anciens user secrets des DEUX saveurs (cause
/// réelle du 24/12 : clés enregistrées dans le coffre de l'autre
/// saveur, authentification refusée dans les deux versions).
/// </summary>
public sealed record ApiCredentials(
    string? IgdbClientId, string? IgdbClientSecret, string? SteamGridDbApiKey)
{
    public static readonly ApiCredentials Empty = new(null, null, null);

    public bool IsIgdbConfigured =>
        !string.IsNullOrWhiteSpace(IgdbClientId) &&
        !string.IsNullOrWhiteSpace(IgdbClientSecret);

    public bool IsSteamGridDbConfigured =>
        !string.IsNullOrWhiteSpace(SteamGridDbApiKey);

    /// <summary>Valeurs nettoyées (espaces/guillemets collés retirés).</summary>
    public ApiCredentials Cleaned() => new(
        CredentialCleaner.Clean(IgdbClientId),
        CredentialCleaner.Clean(IgdbClientSecret),
        CredentialCleaner.Clean(SteamGridDbApiKey));

    /// <summary>
    /// Complète les champs absents depuis un repli (anciens user
    /// secrets) : le stockage intégré gagne toujours, champ par champ.
    /// </summary>
    public ApiCredentials WithFallback(ApiCredentials? fallback) =>
        fallback is null ? this : new ApiCredentials(
            string.IsNullOrWhiteSpace(IgdbClientId)
                ? fallback.IgdbClientId : IgdbClientId,
            string.IsNullOrWhiteSpace(IgdbClientSecret)
                ? fallback.IgdbClientSecret : IgdbClientSecret,
            string.IsNullOrWhiteSpace(SteamGridDbApiKey)
                ? fallback.SteamGridDbApiKey : SteamGridDbApiKey);
}

/// <summary>
/// Nettoyage d'une clé collée depuis un navigateur/terminal :
/// espaces (y compris internes et insécables), guillemets droits,
/// courbes ou simples autour de la valeur, crochets, retours à la
/// ligne. Une vraie clé Twitch/SteamGridDB ne contient aucun de ces
/// caractères : les retirer ne peut pas abîmer une clé valide, et
/// corrige le collage « "abc…" » qui faisait refuser l'auth.
/// </summary>
public static class CredentialCleaner
{
    private static readonly char[] Wrappers =
        ['"', '\'', '“', '”', '‘', '’', '`', '<', '>', '[', ']', '(', ')'];

    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string value = raw.Trim();
        // Préfixe « Nom: » / « Nom = » collé avec la valeur, seulement
        // si le préfixe ressemble à un libellé (lettres, :, _), jamais
        // un morceau de clé : les clés ne contiennent ni ':' ni '='.
        for (int guard = 0; guard < 3; guard++)
        {
            int separator = value.IndexOfAny([':', '=']);
            if (separator <= 0 || separator >= 40 ||
                !value[..separator].All(c =>
                    char.IsLetterOrDigit(c) || c is '_' or ' ' or '-' or '.'))
                break;
            value = value[(separator + 1)..].Trim();
        }
        bool changed = true;
        while (changed && value.Length > 0)
        {
            changed = false;
            string trimmed = value.Trim();
            if (trimmed.Length != value.Length) changed = true;
            value = trimmed;
            if (value.Length >= 2 &&
                Wrappers.Contains(value[0]) && Wrappers.Contains(value[^1]))
            {
                value = value[1..^1];
                changed = true;
            }
        }
        // Aucun espace dans une vraie clé : retirer tous les blancs.
        value = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return value.Length == 0 ? null : value;
    }

    /// <summary>
    /// Contrôle de format avant tout appel réseau : longueur plausible
    /// et caractères d'une clé (lettres/chiffres/-/_). Retourne null si
    /// le format est plausible, sinon l'explication exacte à afficher.
    /// Ne révèle jamais la valeur.
    /// </summary>
    public static string? FormatProblem(string label, string? cleaned)
    {
        if (string.IsNullOrWhiteSpace(cleaned))
            return $"{label} : valeur absente.";
        if (cleaned.Length < 10)
            return $"{label} : valeur trop courte ({cleaned.Length} caractères) — " +
                   "copie incomplète probable, recolle la clé entière.";
        if (cleaned.Length > 200)
            return $"{label} : valeur trop longue ({cleaned.Length} caractères) — " +
                   "plusieurs valeurs collées ensemble probable.";
        if (cleaned.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
            return $"{label} : caractères inattendus dans la valeur — " +
                   "recolle uniquement la clé, sans texte autour.";
        return null;
    }
}

/// <summary>Chiffrement local des clés au repos (DPAPI sous Windows).</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);
    byte[] Unprotect(byte[] protectedBytes);
}

/// <summary>
/// DPAPI Windows (CryptProtectData, portée CurrentUser) via P/Invoke
/// crypt32 : seul le compte Windows de l'utilisateur peut relire les
/// clés, aucun package supplémentaire, aucune clé de chiffrement à
/// gérer. Entropie optionnelle = nom de saveur : le fichier d'une
/// saveur ne se relit pas comme celui de l'autre.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const int CryptProtectUiForbidden = 0x1;
    private readonly byte[] _entropy;

    public DpapiSecretProtector(string entropyScope) =>
        _entropy = Encoding.UTF8.GetBytes(
            "Launcher.ApiCredentials." + entropyScope);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, ref DataBlob optionalEntropy,
        IntPtr reserved, IntPtr promptStruct, int flags, ref DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, ref DataBlob optionalEntropy,
        IntPtr reserved, IntPtr promptStruct, int flags, ref DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public byte[] Protect(byte[] plain) => Transform(plain, protect: true);
    public byte[] Unprotect(byte[] protectedBytes) =>
        Transform(protectedBytes, protect: false);

    private byte[] Transform(byte[] input, bool protect)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "Le stockage chiffré des clés API demande Windows (DPAPI).");
        IntPtr inputPtr = Marshal.AllocHGlobal(input.Length);
        IntPtr entropyPtr = Marshal.AllocHGlobal(_entropy.Length);
        try
        {
            Marshal.Copy(input, 0, inputPtr, input.Length);
            Marshal.Copy(_entropy, 0, entropyPtr, _entropy.Length);
            var dataIn = new DataBlob { Size = input.Length, Data = inputPtr };
            var entropy = new DataBlob { Size = _entropy.Length, Data = entropyPtr };
            var dataOut = new DataBlob();
            bool ok = protect
                ? CryptProtectData(ref dataIn, "Launcher API credentials",
                    ref entropy, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, ref dataOut)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entropy,
                    IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden,
                    ref dataOut);
            if (!ok)
                throw new InvalidOperationException(
                    "DPAPI a refusé l'opération (erreur Windows " +
                    Marshal.GetLastWin32Error() + ").");
            try
            {
                byte[] result = new byte[dataOut.Size];
                Marshal.Copy(dataOut.Data, result, 0, dataOut.Size);
                return result;
            }
            finally { LocalFree(dataOut.Data); }
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);
            Marshal.FreeHGlobal(entropyPtr);
        }
    }
}

/// <summary>
/// Anciens user secrets .NET (compatibilité v0.9.8) : lecture directe
/// des secrets.json des deux saveurs, saveur courante d'abord, autre
/// saveur en repli champ par champ. C'est le correctif racine de la
/// confusion de coffres : une clé enregistrée sous l'identifiant de
/// l'autre version est retrouvée au lieu d'être « refusée ».
/// Aucune écriture ici : la saisie Paramètres écrit en DPAPI.
/// </summary>
public static class LegacyUserSecrets
{
    // Identifiants user secrets historiques des deux saveurs
    // (LumizLauncher.csproj, propriété UserSecretsId par saveur).
    public const string LiamUserSecretsId =
        "971992a4-7e6a-44c4-b568-7336591d5983";
    public const string PublicUserSecretsId =
        "29da673b-0b05-46ca-896d-05aa1aa58d1a";

    /// <summary>Ordre de lecture : saveur courante, puis l'autre.</summary>
    public static IReadOnlyList<string> VaultIdsInOrder =>
        AppIdentity.IsPublicFlavor
            ? [PublicUserSecretsId, LiamUserSecretsId]
            : [LiamUserSecretsId, PublicUserSecretsId];

    public static string SecretsFilePath(string appData, string vaultId) =>
        Path.Combine(appData, "Microsoft", "UserSecrets", vaultId,
            "secrets.json");

    /// <summary>Lit les deux coffres sous %AppData% (repli fusionné).</summary>
    public static ApiCredentials Load(string? appData = null)
    {
        appData ??= Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData);
        var merged = ApiCredentials.Empty;
        foreach (string vaultId in VaultIdsInOrder)
        {
            try
            {
                string path = SecretsFilePath(appData, vaultId);
                if (!File.Exists(path)) continue;
                merged = merged.WithFallback(
                    ParseSecretsJson(File.ReadAllText(path)));
            }
            catch (Exception)
            {
                // Coffre illisible : ignoré, l'autre coffre et le
                // stockage intégré restent utilisables.
            }
        }
        return merged.Cleaned();
    }

    /// <summary>
    /// Parse un secrets.json .NET : clés plates « Igdb:ClientId »
    /// ou imbriquées { "Igdb": { "ClientId": … } }, casse libre.
    /// Valeurs nettoyées comme une saisie collée.
    /// </summary>
    public static ApiCredentials ParseSecretsJson(string json)
    {
        var flat = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            Flatten(doc.RootElement, prefix: string.Empty, flat);
        }
        catch (JsonException)
        {
            return ApiCredentials.Empty;
        }
        string? Get(params string[] names)
        {
            foreach (string name in names)
                if (flat.TryGetValue(name, out string? value))
                    return value;
            return null;
        }
        return new ApiCredentials(
            Get("Igdb:ClientId", "IgdbClientId", "Twitch:ClientId"),
            Get("Igdb:ClientSecret", "IgdbClientSecret",
                "Twitch:ClientSecret"),
            Get("SteamGridDb:ApiKey", "SteamGridDbApiKey",
                "SteamGridDB:ApiKey")).Cleaned();
    }

    private static void Flatten(
        JsonElement element, string prefix,
        Dictionary<string, string> flat)
    {
        if (element.ValueKind != JsonValueKind.Object) return;
        foreach (var property in element.EnumerateObject())
        {
            string key = prefix.Length == 0
                ? property.Name
                : prefix + ":" + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Object)
                Flatten(property.Value, key, flat);
            else if (property.Value.ValueKind == JsonValueKind.String)
                flat[key] = property.Value.GetString() ?? string.Empty;
        }
    }
}

/// <summary>
/// Stockage intégré des clés (v0.9.8) : fichier
/// api-credentials.dpapi.json dans le dossier de données de LA
/// saveur (personnelle et publique séparées), chaque valeur chiffrée
/// DPAPI CurrentUser puis base64. Lecture fusionnée : intégré
/// d'abord, anciens user secrets en repli. Cache mémoire invalidé
/// par l'horodatage du fichier : une sauvegarde Paramètres est
/// appliquée sans redémarrage, y compris par la surveillance
/// d'arrière-plan déjà démarrée.
/// </summary>
public sealed class ApiCredentialsStore
{
    public const string FileName = "api-credentials.dpapi.json";

    private readonly string _directory;
    private readonly ISecretProtector _protector;
    private readonly Func<ApiCredentials> _legacyLoader;
    private readonly object _gate = new();
    private ApiCredentials? _cached;
    private DateTime _cachedWriteUtc;
    private long _cachedLength = -1;

    public ApiCredentialsStore(
        string directory,
        ISecretProtector? protector = null,
        Func<ApiCredentials>? legacyLoader = null)
    {
        _directory = directory;
        _protector = protector ?? new DpapiSecretProtector(
            AppIdentity.FlavorName);
        _legacyLoader = legacyLoader ?? (() => LegacyUserSecrets.Load());
    }

    public string FilePath => Path.Combine(_directory, FileName);

    /// <summary>Clés effectives : intégré, complété par les anciens coffres.</summary>
    public ApiCredentials Load()
    {
        lock (_gate)
        {
            var info = new FileInfo(FilePath);
            DateTime writeUtc = info.Exists
                ? info.LastWriteTimeUtc : DateTime.MinValue;
            long length = info.Exists ? info.Length : -1;
            if (_cached is not null &&
                writeUtc == _cachedWriteUtc && length == _cachedLength)
                return _cached;
            ApiCredentials loaded = LoadStored().WithFallback(
                SafeLegacy()).Cleaned();
            _cached = loaded;
            _cachedWriteUtc = writeUtc;
            _cachedLength = length;
            return loaded;
        }
    }

    /// <summary>Clés du seul stockage intégré (sans repli user secrets).</summary>
    public ApiCredentials LoadStored()
    {
        try
        {
            if (!File.Exists(FilePath)) return ApiCredentials.Empty;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = doc.RootElement;
            return new ApiCredentials(
                UnprotectField(root, "igdbClientId"),
                UnprotectField(root, "igdbClientSecret"),
                UnprotectField(root, "steamGridDbApiKey")).Cleaned();
        }
        catch (Exception)
        {
            // Fichier corrompu ou autre compte Windows : traité comme
            // absent, le repli user secrets et une nouvelle saisie
            // Paramètres restent possibles. Jamais de crash au scan.
            return ApiCredentials.Empty;
        }
    }

    /// <summary>
    /// Enregistre les clés nettoyées, chiffrées DPAPI. Un champ vide
    /// efface la valeur intégrée de ce champ (le repli user secrets
    /// peut alors reprendre la main, affiché dans Paramètres).
    /// Écriture atomique (temporaire + remplacement).
    /// </summary>
    public ApiCredentials Save(ApiCredentials credentials)
    {
        ApiCredentials cleaned = credentials.Cleaned();
        Directory.CreateDirectory(_directory);
        var payload = new Dictionary<string, object?>
        {
            ["version"] = 1,
            ["igdbClientId"] = ProtectField(cleaned.IgdbClientId),
            ["igdbClientSecret"] = ProtectField(cleaned.IgdbClientSecret),
            ["steamGridDbApiKey"] = ProtectField(cleaned.SteamGridDbApiKey)
        };
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp,
            JsonSerializer.Serialize(payload,
                new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);
        File.Move(temp, FilePath, overwrite: true);
        lock (_gate) { _cached = null; _cachedLength = -1; }
        return Load();
    }

    private ApiCredentials SafeLegacy()
    {
        try { return _legacyLoader(); }
        catch (Exception) { return ApiCredentials.Empty; }
    }

    private string? ProtectField(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : Convert.ToBase64String(
                _protector.Protect(Encoding.UTF8.GetBytes(value)));

    private string? UnprotectField(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) ||
            element.ValueKind != JsonValueKind.String)
            return null;
        string? encoded = element.GetString();
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        return Encoding.UTF8.GetString(
            _protector.Unprotect(Convert.FromBase64String(encoded)));
    }
}
