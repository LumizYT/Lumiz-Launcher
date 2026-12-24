using System.IO;
using Microsoft.Win32;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;

namespace LumizLauncher.Infrastructure.Windows;

/// <summary>
/// Démarrage avec Windows via la clé Run de l'utilisateur courant (HKCU,
/// aucun droit administrateur). La commande lance l'app réduite dans le
/// tray grâce à l'argument --background. La préférence vit dans lumiz.db ;
/// ce service ne fait que refléter cette préférence dans le registre,
/// et uniquement après le premier scan des jeux.
/// </summary>
public static class AutostartService
{
    /// <summary>Vrai si la valeur Run pointe bien sur cet exécutable en mode --background.</summary>
    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutostartCommand.RunKeyPath);
        string? current = key?.GetValue(AutostartCommand.ValueName) as string;
        string? exePath = Environment.ProcessPath;
        return !string.IsNullOrWhiteSpace(current) &&
               !string.IsNullOrWhiteSpace(exePath) &&
               string.Equals(current, AutostartCommand.BuildRunCommand(exePath),
                   StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Applique la préférence persistée : écrit la clé Run si le premier
    /// scan est terminé et le démarrage automatique activé, la retire sinon
    /// (mais seulement si elle pointe sur nous, jamais une valeur étrangère).
    /// </summary>
    /// <returns>true si le registre reflète la préférence, false si inapplicable
    /// (ex. lancement via dotnet run pendant le développement).</returns>
    public static bool ApplyPreference(LumizDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) ||
            !Path.GetFileNameWithoutExtension(exePath)
                .Contains(AppIdentity.AssemblyBaseName,
                    StringComparison.OrdinalIgnoreCase))
        {
            // Lancement de développement (dotnet.exe…) : ne jamais écrire
            // une commande Run qui ne relancerait pas l'app.
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AutostartCommand.RunKeyPath);
            if (BackgroundPreferences.ShouldApplyAutostart(database))
            {
                key.SetValue(AutostartCommand.ValueName,
                    AutostartCommand.BuildRunCommand(exePath));
            }
            else
            {
                string? current = key.GetValue(AutostartCommand.ValueName) as string;
                if (current is not null &&
                    current.Contains(exePath, StringComparison.OrdinalIgnoreCase))
                    key.DeleteValue(AutostartCommand.ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception)
        {
            // Registre inaccessible : l'app continue sans démarrage automatique.
            return false;
        }
    }
}
