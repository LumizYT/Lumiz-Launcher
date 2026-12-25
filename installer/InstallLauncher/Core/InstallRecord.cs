using System.Text;
using System.Text.Json;

namespace InstallLauncher.Core;

/// <summary>
/// Trace d'installation écrite par l'installateur dans le dossier
/// d'installation (install-record.json). Le désinstallateur s'en sert
/// pour ne supprimer que ce qui a réellement été installé : fichiers
/// du payload, raccourcis créés, dossier de données associé. Sans
/// cette trace, il retombe sur les noms par défaut et reste prudent.
/// </summary>
public sealed record InstallRecord(
    string AppName,
    string Version,
    string ExeName,
    string UninstallerFileName,
    string DataDirectoryName,
    string InstallDirectory,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Shortcuts,
    DateTimeOffset InstalledAtUtc,
    // Portée v0.9.2 : "perUser" (HKCU) ou "machine" (HKLM). Les
    // traces v0.9.0/v0.9.1 n'ont pas ce champ : défaut perUser, le
    // désinstallateur reclasse aussi d'après le dossier.
    string Scope = InstallScopeNames.PerUser)
{
    public const string FileName = "install-record.json";

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("appName", AppName);
            writer.WriteString("version", Version);
            writer.WriteString("exeName", ExeName);
            writer.WriteString("uninstallerFileName", UninstallerFileName);
            writer.WriteString("dataDirectoryName", DataDirectoryName);
            writer.WriteString("installDirectory", InstallDirectory);
            writer.WriteStartArray("files");
            foreach (string file in Files)
                writer.WriteStringValue(file);
            writer.WriteEndArray();
            writer.WriteStartArray("shortcuts");
            foreach (string shortcut in Shortcuts)
                writer.WriteStringValue(shortcut);
            writer.WriteEndArray();
            writer.WriteString("installedAtUtc", InstalledAtUtc.ToString("O"));
            writer.WriteString("scope", Scope);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static InstallRecord? TryParse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            string? Get(string name) =>
                root.TryGetProperty(name, out JsonElement el)
                && el.ValueKind == JsonValueKind.String
                    ? el.GetString()
                    : null;
            List<string> GetList(string name)
            {
                var list = new List<string>();
                if (root.TryGetProperty(name, out JsonElement el)
                    && el.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in el.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String
                            && item.GetString() is { } value)
                            list.Add(value);
                    }
                }
                return list;
            }

            string? appName = Get("appName");
            string? exeName = Get("exeName");
            if (string.IsNullOrWhiteSpace(appName) || string.IsNullOrWhiteSpace(exeName))
                return null;

            DateTimeOffset installedAt = DateTimeOffset.UtcNow;
            if (Get("installedAtUtc") is { } rawDate)
                DateTimeOffset.TryParse(rawDate, out installedAt);

            return new InstallRecord(
                appName,
                Get("version") ?? string.Empty,
                exeName,
                Get("uninstallerFileName") ?? ManifestParser.DefaultUninstallerFileName,
                Get("dataDirectoryName") ?? appName,
                Get("installDirectory") ?? string.Empty,
                GetList("files"),
                GetList("shortcuts"),
                installedAt,
                Get("scope") ?? InstallScopeNames.PerUser);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static InstallRecord? TryLoadFromDirectory(string directory)
    {
        try
        {
            string path = Path.Combine(directory, FileName);
            return File.Exists(path)
                ? TryParse(File.ReadAllText(path, Encoding.UTF8))
                : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// Sécurité d'extraction zip : une entrée ne doit jamais écrire hors
/// du dossier de destination (attaque « zip slip »), ni écraser un
/// chemin absolu.
/// </summary>
public static class ZipSafety
{
    /// <summary>
    /// Chemin de destination sûr pour une entrée zip, ou null si
    /// l'entrée doit être refusée (chemin absolu, « .. », lecteur).
    /// </summary>
    public static string? SafeDestinationPath(string destinationDirectory, string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName))
            return null;
        string entry = entryName.Replace('\\', '/');
        if (entry.StartsWith('/') || entry.Contains(':'))
            return null;

        string destFull = Path.GetFullPath(destinationDirectory);
        string combined = Path.GetFullPath(
            Path.Combine(destFull, entry.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = destFull.TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(combined, destFull, StringComparison.OrdinalIgnoreCase)
            ? combined
            : null;
    }
}
