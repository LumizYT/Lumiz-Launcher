using System.Text;
using InstallLauncher.Core;

namespace InstallLauncher;

/// <summary>
/// Installateur public en ligne : il ne contient pas l'application,
/// il la télécharge (manifeste HTTPS configurable, payload zip
/// vérifié par SHA-256, signature de manifeste optionnelle),
/// l'extrait dans le dossier choisi, crée les raccourcis et installe
/// le désinstallateur. Aucune marque du laboratoire dans cette
/// version publique.
///
/// v0.9.4 — plus jamais de fermeture silencieuse au double-clic :
/// la fenêtre s'ouvre immédiatement (aucun réseau, aucun manifeste
/// lu avant le clic « Installer »), toute exception inattendue est
/// affichée dans le dialogue propre violet-cyan et journalisée dans
/// %LocalAppData%\Launcher\installer-error.log (sans information
/// personnelle : profil et nom d'utilisateur sont masqués).
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Filets de sécurité globaux, installés AVANT toute fenêtre :
        // une exception ne doit plus jamais fermer l'installateur
        // sans message (bug v0.9.3 : double-clic sans fenêtre).
        Application.SetUnhandledExceptionMode(
            UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            ReportFatal(e.Exception, keepRunning: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ReportFatal(
                e.ExceptionObject as Exception
                    ?? new InvalidOperationException(
                        "Erreur inconnue : " + e.ExceptionObject),
                keepRunning: false);

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm(args));
        }
        catch (Exception ex)
        {
            // Échec dès la construction de la fenêtre : dialogue
            // propre + journal, jamais un silence.
            ReportFatal(ex, keepRunning: false);
        }
    }

    private static int _reporting;

    private static void ReportFatal(Exception ex, bool keepRunning)
    {
        string logPath = WriteErrorLog(ex);
        if (Interlocked.Exchange(ref _reporting, 1) == 1)
            return;
        try
        {
            LauncherDialog.Show(
                "Install Launcher",
                "Une erreur inattendue s'est produite :\n\n"
                + ex.Message
                + "\n\nDétails journalisés dans :\n" + logPath
                + (keepRunning
                    ? "\n\nL'installateur reste ouvert : tu peux "
                      + "corriger et réessayer, ou le fermer."
                    : "\n\nL'installateur va se fermer. Relance-le ; "
                      + "si le problème persiste, joins ce journal "
                      + "à ton rapport de bug."),
                error: true);
        }
        catch
        {
            // Même le dialogue a échoué : le journal reste la trace.
        }
        finally
        {
            Interlocked.Exchange(ref _reporting, 0);
        }
    }

    /// <summary>
    /// Journal d'erreur local, sans information personnelle : le
    /// chemin du profil et le nom d'utilisateur sont remplacés par
    /// des marqueurs avant écriture. N'échoue jamais.
    /// </summary>
    internal static string WriteErrorLog(Exception ex)
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "Launcher");
        string logPath = Path.Combine(directory, "installer-error.log");
        try
        {
            Directory.CreateDirectory(directory);
            var entry = new StringBuilder()
                .AppendLine("---- " + DateTimeOffset.Now.ToString("o"))
                .AppendLine("Version : " + (typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?"))
                .AppendLine(Scrub(ex.ToString()))
                .AppendLine();
            File.AppendAllText(logPath, entry.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Journal impossible (disque plein, droits…) : on ne
            // masque pas l'erreur d'origine pour autant.
        }
        return logPath;
    }

    private static string Scrub(string text)
    {
        string profile = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            text = text.Replace(
                profile, "%UserProfile%", StringComparison.OrdinalIgnoreCase);
        string user = Environment.UserName;
        if (!string.IsNullOrEmpty(user))
            text = text.Replace(
                user, "<utilisateur>", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
