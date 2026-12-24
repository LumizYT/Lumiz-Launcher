namespace InstallLauncher;

/// <summary>
/// Installateur public en ligne, super léger : il ne contient pas
/// l'application, il la télécharge (manifeste HTTPS configurable,
/// payload zip vérifié par SHA-256, signature de manifeste
/// optionnelle), l'extrait dans le dossier choisi, crée les
/// raccourcis et installe le désinstallateur.
/// Aucune marque du laboratoire dans cette version publique.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }
}
