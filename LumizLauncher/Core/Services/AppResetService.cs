using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace LumizLauncher.Core.Services;

/// <summary>Résultat d'une réinitialisation des données locales.</summary>
/// <param name="DataDirectory">Dossier de données recréé, vide, comme à l'installation.</param>
/// <param name="BackupDirectory">
/// Ancien dossier renommé en sauvegarde datée (jamais supprimé),
/// ou null s'il n'existait aucune donnée à conserver.
/// </param>
public sealed record AppResetResult(string DataDirectory, string? BackupDirectory);

/// <summary>
/// Réinitialisation de l'app (bouton « Réinitialiser l'app », v0.7.2,
/// demande de Liam) : repartir comme si l'app venait d'être installée,
/// sans jamais supprimer définitivement les données.
///
/// Principe : l'ancien dossier de données
/// (%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher) est RENOMMÉ en
/// sauvegarde datée dans le même dossier parent, puis un dossier vide
/// est recréé à sa place. Au redémarrage, la base lumiz.db est recréée
/// proprement, aucun premier scan n'est marqué, les jeux/projets/notes/
/// réglages repartent à zéro et le premier enregistrement des jeux est
/// à refaire. Les clés IGDB et SteamGridDB vivent en user secrets, hors
/// de ce dossier : elles restent intactes.
///
/// Ce service est volontairement sans dépendance WPF : la confirmation
/// et le redémarrage du processus sont gérés par l'app, la logique de
/// renommage est testable isolément.
/// </summary>
public static class AppResetService
{
    public const string ConfirmationTitle = "Réinitialiser Lumiz Launcher ?";

    /// <summary>
    /// Texte de confirmation affiché avant toute action : ce qui repart
    /// à zéro, ce qui est conservé (sauvegarde datée, clés API), et
    /// l'annulation possible.
    /// </summary>
    public static string BuildConfirmationMessage(string dataDirectory, DateTime now)
    {
        string backupName = Path.GetFileName(
            BuildBackupDirectoryPath(dataDirectory, now));
        return
            "Lumiz Launcher va repartir comme s'il venait d'être installé :\n\n" +
            "• Jeux, projets, notes et réglages repartent à zéro.\n" +
            "• Le premier enregistrement des jeux sera à refaire.\n" +
            "• L'app redémarrera automatiquement.\n\n" +
            "Rien n'est supprimé définitivement : l'ancien dossier de données " +
            $"sera renommé en « {backupName} » à côté de l'actuel, " +
            "tu pourras le remettre en place à la main si besoin.\n\n" +
            "Tes clés IGDB et SteamGridDB (user secrets, hors du dossier " +
            "de données) restent intactes, pas besoin de les refaire.\n\n" +
            "Continuer ?";
    }

    /// <summary>
    /// Chemin de la sauvegarde datée pour un dossier de données, dans le
    /// même dossier parent (renommage sur le même volume, instantané).
    /// Si le nom est déjà pris (deux réinitialisations dans la même
    /// minute), un suffixe « (2) », « (3) »… est ajouté : une ancienne
    /// sauvegarde n'est jamais écrasée.
    /// </summary>
    public static string BuildBackupDirectoryPath(string dataDirectory, DateTime now)
    {
        string full = ValidateDataDirectory(dataDirectory);
        string parent = Path.GetDirectoryName(full)!;
        string name = Path.GetFileName(full);
        string stamp = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
            " à " + now.ToString("HH'h'mm", CultureInfo.InvariantCulture);
        string candidate = Path.Combine(
            parent, $"{name} (sauvegarde avant réinitialisation du {stamp})");
        for (int suffix = 2;
             Directory.Exists(candidate) || File.Exists(candidate);
             suffix++)
        {
            candidate = Path.Combine(
                parent,
                $"{name} (sauvegarde avant réinitialisation du {stamp}) ({suffix})");
        }
        return candidate;
    }

    /// <summary>
    /// Réinitialise le dossier de données si, et seulement si,
    /// l'utilisateur a confirmé. Sans confirmation, rien n'est touché
    /// et le résultat est null (annulation).
    ///
    /// <paramref name="releaseLocks"/> est appelé juste avant le
    /// renommage (et avant chaque nouvelle tentative) pour relâcher les
    /// verrous sur les fichiers : arrêt de la surveillance, fermeture
    /// des connexions SQLite en pool, etc. Le renommage est retenté
    /// quelques fois : un fichier encore ouvert par un traitement en
    /// cours de fermeture ne doit pas faire échouer la réinitialisation.
    /// En cas d'échec définitif, l'exception remonte et l'ancien
    /// dossier est intact (le renommage a eu lieu ou non, jamais à
    /// moitié sur le même volume).
    /// </summary>
    public static AppResetResult? TryReset(
        bool userConfirmed,
        string dataDirectory,
        DateTime? now = null,
        Action? releaseLocks = null,
        int maxAttempts = 10,
        TimeSpan? retryDelay = null,
        Action<TimeSpan>? sleep = null)
    {
        if (!userConfirmed) return null;

        string full = ValidateDataDirectory(dataDirectory);
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        string? backupDirectory = null;
        if (Directory.Exists(full))
        {
            backupDirectory = BuildBackupDirectoryPath(full, now ?? DateTime.Now);
            MoveWithRetries(full, backupDirectory, releaseLocks,
                maxAttempts, retryDelay ?? TimeSpan.FromMilliseconds(300),
                sleep ?? Thread.Sleep);
        }

        // Dossier recréé vide : au redémarrage, base recréée proprement,
        // aucun premier scan marqué, comme à l'installation.
        Directory.CreateDirectory(full);
        return new AppResetResult(full, backupDirectory);
    }

    private static void MoveWithRetries(
        string source, string destination, Action? releaseLocks,
        int maxAttempts, TimeSpan retryDelay, Action<TimeSpan> sleep)
    {
        for (int attempt = 1; ; attempt++)
        {
            // Relâcher les verrous avant chaque tentative : surveillance
            // arrêtée, pools SQLite vidés (lumiz.db, -wal, -shm fermés).
            releaseLocks?.Invoke();
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= maxAttempts) throw;
                sleep(retryDelay);
            }
        }
    }

    /// <summary>
    /// Informations de relance du processus après réinitialisation :
    /// même exécutable, fenêtre visible (pas d'argument --background,
    /// l'app repart comme à l'installation), dossier de travail = celui
    /// de l'exécutable. L'argument de passage de relais (v0.8.0) dit à
    /// la nouvelle instance d'attendre la libération du verrou
    /// d'instance unique par l'ancienne, au lieu de conclure qu'une
    /// instance tourne déjà et de quitter.
    /// </summary>
    public static ProcessStartInfo BuildRestartStartInfo(string exePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        return new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = SingleInstancePolicy.HandoverArgument,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true
        };
    }

    private static string ValidateDataDirectory(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        string full = Path.GetFullPath(dataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // Jamais la racine d'un volume ni un dossier sans parent :
        // on ne renomme que le dossier de données de l'app.
        if (Path.GetDirectoryName(full) is null ||
            string.IsNullOrEmpty(Path.GetFileName(full)))
            throw new ArgumentException(
                "Dossier de données invalide pour une réinitialisation.",
                nameof(dataDirectory));
        return full;
    }
}
