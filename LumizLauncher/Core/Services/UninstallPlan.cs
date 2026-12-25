using System.IO;
using System.Text;

namespace LumizLauncher.Core.Services;

/// <summary>Une étape du plan de désinstallation, dans l'ordre d'exécution.</summary>
public enum UninstallStepKind
{
    /// <summary>Demander à l'app en cours de quitter proprement (tray compris) et attendre.</summary>
    StopRunningApp,

    /// <summary>Retirer la valeur de démarrage automatique (clé Run HKCU), si elle pointe sur nous.</summary>
    RemoveAutostart,

    /// <summary>Supprimer un raccourci Bureau / menu Démarrer pointant sur notre exécutable.</summary>
    RemoveShortcut,

    /// <summary>Supprimer le dossier des données locales (choix explicite de Liam uniquement).</summary>
    RemoveDataDirectory,

    /// <summary>Supprimer une sauvegarde datée de réinitialisation (même choix explicite).</summary>
    RemoveDataBackupDirectory,

    /// <summary>Supprimer les clés API en user secrets (même choix explicite).</summary>
    RemoveUserSecretsDirectory,

    /// <summary>Supprimer le dossier d'installation (exécutables et fichiers de l'app).</summary>
    RemoveInstallDirectory
}

/// <summary>Choix de Liam dans la confirmation du désinstallateur léger.</summary>
public enum UninstallConfirmationChoice
{
    /// <summary>Désinstaller en gardant les données (clés API comprises).</summary>
    KeepData,

    /// <summary>Désinstaller en supprimant aussi données, sauvegardes et clés API.</summary>
    DeleteData,

    /// <summary>Annuler : rien n'est supprimé.</summary>
    Cancel,

    /// <summary>Réponse non reconnue : redemander, rien n'est supprimé.</summary>
    Invalid
}

/// <param name="Kind">Nature de l'étape.</param>
/// <param name="Path">Chemin concerné (vide pour l'arrêt de l'app).</param>
/// <param name="Description">Description en français, affichée dans la confirmation.</param>
public sealed record UninstallStep(
    UninstallStepKind Kind, string Path, string Description);

/// <summary>Chemins connus du désinstallateur, injectés pour être testables.</summary>
public sealed record UninstallPaths(
    string InstallDirectory,
    string DataDirectory,
    string UserSecretsDirectory,
    string DesktopDirectory,
    string StartMenuProgramsDirectory);

/// <summary>
/// Plan pur de la désinstallation autonome (v0.8.0, demande de Liam).
///
/// Saveur Liam : pas d'intégration registre « Programmes et
/// fonctionnalités », désinstallateur autonome
/// (LumizLauncher.Uninstall.exe, petit projet console séparé sans
/// WPF réutilisant ce plan, ou LumizLauncher.exe --uninstall), qui
/// ne touche au registre que pour retirer notre valeur de démarrage
/// automatique dans la clé Run.
/// Saveur publique (v0.9.2) : installation Windows classique,
/// Uninstaller.exe installé à côté de Launcher.exe et entrée
/// « Applications installées » (HKCU/HKLM) gérée par
/// l'installateur/désinstallateur publics ; ce plan interne ne sert
/// alors que de repli si Uninstaller.exe est absent.
///
/// Garanties du plan :
/// - les jeux et projets de Liam ne sont jamais touchés : seuls le
///   dossier d'installation, nos raccourcis, notre valeur Run et —
///   uniquement sur choix explicite « supprimer mes données » — le
///   dossier de données de l'app, ses sauvegardes de réinitialisation
///   et les clés API en user secrets sont supprimés ;
/// - un raccourci n'est supprimé que s'il porte notre nom ET pointe
///   réellement sur notre exécutable ;
/// - la valeur Run n'est retirée que si elle pointe sur notre
///   exécutable (jamais une valeur étrangère) ;
/// - les dossiers dangereux (racine d'un volume, dossier de données
///   confondu avec le dossier d'installation, etc.) sont refusés.
/// </summary>
public static class UninstallPlan
{
    /// <summary>Argument qui lance le mode désinstallation de l'exécutable principal.</summary>
    public const string UninstallArgument = "--uninstall";

    /// <summary>Nom de l'exécutable désinstallateur autonome livré dans le zip.</summary>
    public const string UninstallerFileName =
#if PUBLIC_LAUNCHER
        "Uninstaller.exe";
#else
        "LumizLauncher.Uninstall.exe";
#endif

    /// <summary>Nom de l'exécutable principal.</summary>
    public const string MainExecutableFileName =
#if PUBLIC_LAUNCHER
        "Launcher.exe";
#else
        "LumizLauncher.exe";
#endif

    /// <summary>Argument interne : cette copie tourne depuis le dossier temporaire.</summary>
    public const string StagedArgument = "--desinstallation-confirmee";

    /// <summary>Argument interne : dossier d'installation à supprimer (copie temporaire).</summary>
    public const string InstallDirectoryArgument = "--dossier-installation";

    /// <summary>Argument interne : Liam a choisi de supprimer aussi ses données.</summary>
    public const string DeleteDataArgument = "--supprimer-donnees";

    /// <summary>Argument interne : Liam a choisi de garder ses données.</summary>
    public const string KeepDataArgument = "--garder-donnees";

    /// <summary>
    /// Identifiant user secrets de l'app (doit rester identique au
    /// &lt;UserSecretsId&gt; de LumizLauncher.csproj ; un test le
    /// vérifie). Le désinstallateur léger ne référence ni WPF ni la
    /// base SQLite : il reconstruit les chemins depuis ces constantes.
    /// </summary>
    public const string UserSecretsId =
#if PUBLIC_LAUNCHER
        "29da673b-0b05-46ca-896d-05aa1aa58d1a";
#else
        "971992a4-7e6a-44c4-b568-7336591d5983";
#endif

    // Nom affiché de la saveur (autonome : fichier lié par le
    // désinstallateur léger, sans dépendance AppIdentity).
    private const string DisplayName =
#if PUBLIC_LAUNCHER
        "Launcher";
#else
        "Lumiz Launcher";
#endif

    private const string AssemblyBaseName =
#if PUBLIC_LAUNCHER
        "Launcher";
#else
        "LumizLauncher";
#endif

    /// <summary>
    /// Dossier de données par défaut, à partir de %LocalAppData% :
    /// « Laboratoire Lumiz\Lumiz Launcher » (même chemin que
    /// LumizDatabase.DefaultRootDirectory, sans dépendance SQLite).
    /// </summary>
    public static string DefaultDataDirectory(string localApplicationData) =>
#if PUBLIC_LAUNCHER
        Path.Combine(localApplicationData, "Launcher");
#else
        Path.Combine(localApplicationData, "Laboratoire Lumiz", "Lumiz Launcher");
#endif

    /// <summary>Dossier des clés API user secrets, à partir de %AppData%.</summary>
    public static string DefaultUserSecretsDirectory(string applicationData) =>
        Path.Combine(applicationData, "Microsoft", "UserSecrets", UserSecretsId);

    /// <summary>Noms de raccourcis reconnus comme les nôtres (Bureau et menu Démarrer).</summary>
    public static readonly string[] ShortcutFileNames =
#if PUBLIC_LAUNCHER
        ["Launcher.lnk"];
#else
        ["Lumiz Launcher.lnk", "LumizLauncher.lnk"];
#endif

    /// <summary>
    /// Fichiers de l'app livrés dans le zip (exécutable autonome +
    /// désinstallateur + certificat + bibliothèques natives). Le
    /// désinstallateur ne supprime QUE ces fichiers dans le dossier
    /// d'installation, puis le dossier lui-même seulement s'il est
    /// devenu vide : si Liam a extrait le zip sur son Bureau ou y a
    /// rangé d'autres fichiers, ils ne sont jamais emportés.
    /// </summary>
    public static readonly string[] AppFileNames =
    [
        MainExecutableFileName,
        UninstallerFileName,
        AssemblyBaseName + ".dll",
        AssemblyBaseName + ".deps.json",
        AssemblyBaseName + ".runtimeconfig.json",
        AssemblyBaseName + ".pdb",
#if !PUBLIC_LAUNCHER
        "Lumiz.cer",
#endif
        "D3DCompiler_47_cor3.dll",
        "PenImc_cor3.dll",
        "PresentationNative_cor3.dll",
        "e_sqlite3.dll",
        "vcruntime140_cor3.dll",
        "wpfgfx_cor3.dll"
    ];

    /// <summary>Vrai si ce nom de fichier fait partie de l'application livrée.</summary>
    public static bool IsKnownAppFile(string fileName) =>
        AppFileNames.Contains(Path.GetFileName(fileName),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Vrai si ce lancement est une désinstallation : argument
    /// --uninstall, ou double-clic sur LumizLauncher.Uninstall.exe.
    /// </summary>
    public static bool IsUninstallLaunch(
        IEnumerable<string> args, string? executableFileName) =>
        args.Any(arg => string.Equals(arg, UninstallArgument,
            StringComparison.OrdinalIgnoreCase)) ||
        string.Equals(executableFileName, UninstallerFileName,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Vrai si cette copie est la copie temporaire déjà confirmée.</summary>
    public static bool IsStagedLaunch(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg, StagedArgument,
            StringComparison.OrdinalIgnoreCase));

    /// <summary>Choix données transmis à la copie temporaire (null si absent).</summary>
    public static bool? ParseDeleteDataChoice(IEnumerable<string> args)
    {
        var list = args.ToList();
        if (list.Any(arg => string.Equals(arg, DeleteDataArgument,
                StringComparison.OrdinalIgnoreCase)))
            return true;
        if (list.Any(arg => string.Equals(arg, KeepDataArgument,
                StringComparison.OrdinalIgnoreCase)))
            return false;
        return null;
    }

    /// <summary>Dossier d'installation transmis à la copie temporaire (null si absent).</summary>
    public static string? ParseInstallDirectory(IEnumerable<string> args)
    {
        string? previous = null;
        foreach (string arg in args)
        {
            if (string.Equals(previous, InstallDirectoryArgument,
                    StringComparison.OrdinalIgnoreCase))
                return arg;
            previous = arg;
        }
        return null;
    }

    /// <summary>
    /// Arguments de la copie temporaire lancée après confirmation :
    /// elle sait quoi supprimer et ne redemande rien.
    /// </summary>
    public static string[] BuildStagedArguments(
        string installDirectory, bool deleteData) =>
    [
        StagedArgument,
        InstallDirectoryArgument, installDirectory,
        deleteData ? DeleteDataArgument : KeepDataArgument
    ];

    /// <summary>
    /// Arguments de la copie temporaire du désinstallateur léger
    /// (LumizLauncher.Uninstall.exe) : elle connaît le dossier
    /// d'installation, mais la confirmation (garder/supprimer les
    /// données, ou annuler) se fait dans la copie temporaire, pas
    /// avant la relance.
    /// </summary>
    public static string[] BuildTempCopyArguments(string installDirectory) =>
        [InstallDirectoryArgument, installDirectory];

    /// <summary>
    /// Vrai si le désinstallateur léger doit d'abord se recopier dans
    /// %TEMP% et se relancer de là : lancé depuis le dossier
    /// d'installation, il ne pourrait pas supprimer son propre
    /// fichier d'origine. La copie temporaire porte l'argument
    /// dossier d'installation et ne se relance pas une seconde fois.
    /// </summary>
    public static bool ShouldRelocateToTemp(
        string? processPath, string installDirectory, IEnumerable<string> args)
    {
        if (string.IsNullOrWhiteSpace(processPath)) return false;
        if (ParseInstallDirectory(args) is not null) return false;
        string? processDirectory = Path.GetDirectoryName(processPath);
        if (string.IsNullOrEmpty(processDirectory)) return false;
        return string.Equals(Normalize(processDirectory),
            Normalize(installDirectory), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Vrai si le dossier d'installation est un dossier personnel ou
    /// système protégé (profil, Bureau, Documents, Program Files…) :
    /// désinstallation refusée, pour ne jamais supprimer autre chose
    /// que l'app. La liste des dossiers protégés est fournie par
    /// l'appelant (chemins réels de la machine).
    /// </summary>
    public static bool IsProtectedInstallDirectory(
        string installDirectory, IEnumerable<string> protectedDirectories)
    {
        string install = Normalize(installDirectory);
        return protectedDirectories.Any(dir =>
            !string.IsNullOrWhiteSpace(dir) &&
            string.Equals(install, Normalize(dir),
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Lit le choix tapé dans la confirmation console du
    /// désinstallateur léger. Entrée vide ou fin d'entrée (null) =
    /// annuler : la réponse sûre par défaut, rien n'est supprimé.
    /// </summary>
    public static UninstallConfirmationChoice ParseConfirmationChoice(
        string? answer)
    {
        string value = (answer ?? string.Empty).Trim();
        if (value.Length == 0) return UninstallConfirmationChoice.Cancel;
        if (value is "1" ||
            value.Equals("garder", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("g", StringComparison.OrdinalIgnoreCase))
            return UninstallConfirmationChoice.KeepData;
        if (value is "2" ||
            value.Equals("supprimer", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("s", StringComparison.OrdinalIgnoreCase))
            return UninstallConfirmationChoice.DeleteData;
        if (value is "3" ||
            value.Equals("annuler", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("a", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("non", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("n", StringComparison.OrdinalIgnoreCase))
            return UninstallConfirmationChoice.Cancel;
        return UninstallConfirmationChoice.Invalid;
    }

    /// <summary>
    /// Construit le plan ordonné. <paramref name="existingShortcutPaths"/>
    /// et <paramref name="existingDataBackupDirectories"/> sont les
    /// chemins réellement présents sur le disque (filtrés par
    /// l'appelant) ; le plan ne supprime que ce qui lui est donné,
    /// après validation.
    /// </summary>
    public static IReadOnlyList<UninstallStep> Build(
        UninstallPaths paths,
        bool deleteData,
        IEnumerable<string> existingShortcutPaths,
        IEnumerable<string> existingDataBackupDirectories)
    {
        string install = ValidateInstallDirectory(
            paths.InstallDirectory, paths.DataDirectory);
        string data = Normalize(paths.DataDirectory);

        var steps = new List<UninstallStep>
        {
            new(UninstallStepKind.StopRunningApp, string.Empty,
                $"Fermer {DisplayName} proprement (fenêtre et icône tray)"),
            new(UninstallStepKind.RemoveAutostart, AutostartCommand.RunKeyPath,
                "Retirer le démarrage automatique avec Windows")
        };

        foreach (string shortcut in existingShortcutPaths)
        {
            string full = Normalize(shortcut);
            if (!ShortcutFileNames.Contains(Path.GetFileName(full),
                    StringComparer.OrdinalIgnoreCase))
                continue;
            steps.Add(new UninstallStep(UninstallStepKind.RemoveShortcut, full,
                $"Supprimer le raccourci « {Path.GetFileName(full)} »"));
        }

        if (deleteData)
        {
            steps.Add(new UninstallStep(UninstallStepKind.RemoveDataDirectory, data,
                $"Supprimer tes données {DisplayName} (jeux enregistrés, " +
                "projets, notes, réglages)"));
            foreach (string backup in existingDataBackupDirectories)
            {
                string full = Normalize(backup);
                // Uniquement les sauvegardes datées de réinitialisation,
                // sœurs du dossier de données : jamais un dossier quelconque.
                if (!IsDataBackupDirectory(full, data)) continue;
                steps.Add(new UninstallStep(
                    UninstallStepKind.RemoveDataBackupDirectory, full,
                    $"Supprimer la sauvegarde « {Path.GetFileName(full)} »"));
            }
            if (!string.IsNullOrWhiteSpace(paths.UserSecretsDirectory))
                steps.Add(new UninstallStep(
                    UninstallStepKind.RemoveUserSecretsDirectory,
                    Normalize(paths.UserSecretsDirectory),
                    "Supprimer tes clés API IGDB et SteamGridDB (user secrets)"));
        }

        steps.Add(new UninstallStep(UninstallStepKind.RemoveInstallDirectory, install,
            "Supprimer l'application (dossier d'installation)"));
        return steps;
    }

    /// <summary>
    /// Texte de confirmation en français : exactement ce qui sera
    /// supprimé, ce qui ne le sera jamais (jeux et projets de Liam),
    /// et le choix garder/supprimer les données.
    /// </summary>
    public static string BuildConfirmationMessage(
        UninstallPaths paths, int shortcutCount, int dataBackupCount)
    {
        string install = Normalize(paths.InstallDirectory);
        string data = Normalize(paths.DataDirectory);
        var text = new StringBuilder();
        text.AppendLine($"Désinstaller {DisplayName} ?");
        text.AppendLine();
        text.AppendLine("Seront supprimés :");
        text.AppendLine($"• L'application : {install}");
        text.AppendLine("• Le démarrage automatique avec Windows");
        if (shortcutCount > 0)
            text.AppendLine($"• {shortcutCount} raccourci(s) (Bureau / menu Démarrer)");
        text.AppendLine();
        text.AppendLine("Ne seront JAMAIS touchés : tes jeux et tes projets, " +
                        "où qu'ils soient sur ton PC.");
        text.AppendLine();
        text.AppendLine($"Tes données {DisplayName} (jeux enregistrés, projets, " +
                        $"notes, réglages) vivent dans :\n{data}");
        if (dataBackupCount > 0)
            text.AppendLine($"ainsi que {dataBackupCount} sauvegarde(s) de réinitialisation à côté.");
        text.AppendLine();
        text.AppendLine("« Garder mes données » : tu pourras réinstaller plus tard " +
                        "et tout retrouver (clés API comprises).");
        text.AppendLine("« Supprimer mes données » : données, sauvegardes de " +
                        "réinitialisation et clés API IGDB/SteamGridDB sont " +
                        "supprimées définitivement.");
        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// La valeur Run ne doit être retirée que si elle lance bien notre
    /// exécutable depuis le dossier d'installation désinstallé.
    /// </summary>
    public static bool ShouldRemoveAutostartValue(
        string? runValue, string installDirectory)
    {
        if (string.IsNullOrWhiteSpace(runValue)) return false;
        string exe = Path.Combine(Normalize(installDirectory),
            MainExecutableFileName);
        return runValue.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Un raccourci .lnk n'est le nôtre que si son contenu référence
    /// notre exécutable (chemin en UTF-16LE ou ASCII dans le fichier).
    /// Un raccourci du même nom pointant ailleurs est conservé.
    /// </summary>
    public static bool ShortcutPointsToExecutable(
        byte[] shortcutContent, string executablePath)
    {
        if (shortcutContent.Length == 0 ||
            string.IsNullOrWhiteSpace(executablePath))
            return false;
        return ContainsBytes(shortcutContent,
                   Encoding.Unicode.GetBytes(executablePath)) ||
               ContainsBytes(shortcutContent,
                   Encoding.ASCII.GetBytes(executablePath));
    }

    /// <summary>
    /// Vrai pour une sauvegarde datée de réinitialisation : dossier
    /// sœur du dossier de données, nommé « Lumiz Launcher
    /// (sauvegarde avant réinitialisation du …) » (voir AppResetService).
    /// </summary>
    public static bool IsDataBackupDirectory(string candidate, string dataDirectory)
    {
        string full = Normalize(candidate);
        string data = Normalize(dataDirectory);
        string? parent = Path.GetDirectoryName(full);
        string? dataParent = Path.GetDirectoryName(data);
        if (parent is null || dataParent is null ||
            !string.Equals(parent, dataParent, StringComparison.OrdinalIgnoreCase))
            return false;
        string name = Path.GetFileName(full);
        string dataName = Path.GetFileName(data);
        return name.StartsWith(
            dataName + " (sauvegarde avant réinitialisation du ",
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Refuse les dossiers d'installation dangereux : racine d'un
    /// volume, dossier sans parent, dossier de données lui-même ou
    /// son parent (supprimer l'app ne doit jamais emporter les
    /// données sans le choix explicite, ni l'inverse).
    /// </summary>
    public static string ValidateInstallDirectory(
        string installDirectory, string dataDirectory)
    {
        string install = Normalize(installDirectory);
        string data = Normalize(dataDirectory);
        if (Path.GetDirectoryName(install) is null ||
            string.IsNullOrEmpty(Path.GetFileName(install)))
            throw new ArgumentException(
                "Dossier d'installation invalide pour une désinstallation.",
                nameof(installDirectory));
        if (string.Equals(install, data, StringComparison.OrdinalIgnoreCase) ||
            IsParentOf(install, data) || IsParentOf(data, install))
            throw new ArgumentException(
                "Le dossier d'installation et le dossier de données se " +
                "recouvrent : désinstallation refusée par sécurité.",
                nameof(installDirectory));
        return install;
    }

    private static bool IsParentOf(string parent, string child) =>
        child.StartsWith(parent + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase) ||
        child.StartsWith(parent + Path.AltDirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.GetFullPath(path.Trim().Trim('"'))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || needle.Length > haystack.Length) return false;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                // Comparaison insensible à la casse pour l'ASCII des
                // chemins Windows (les octets nuls UTF-16 restent égaux).
                if (LowerAscii(haystack[i + j]) != LowerAscii(needle[j]))
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
    }

    private static byte LowerAscii(byte b) =>
        b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
}
