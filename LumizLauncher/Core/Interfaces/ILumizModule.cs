namespace LumizLauncher.Core.Interfaces;

/// <summary>
/// Contrat d'un module Lumiz. Les membres ajoutés en v0.4.0 ont des
/// implémentations par défaut : un module existant qui ne fournit que
/// Id/Name/Description continue de compiler et de fonctionner.
/// </summary>
public interface ILumizModule
{
    string Id { get; }

    string Name { get; }

    string Description { get; }

    /// <summary>Glyphe affiché dans la navigation.</summary>
    string IconGlyph => "🧩";

    /// <summary>Ordre d'affichage dans la navigation (croissant).</summary>
    int SortOrder => 100;

    /// <summary>Vrai si le module a du travail d'arrière-plan (tray).</summary>
    bool SupportsBackground => false;

    /// <summary>Appelé quand l'utilisateur ouvre le module.</summary>
    void OnActivated()
    {
    }

    /// <summary>
    /// Travail d'arrière-plan périodique du module. Doit rester sobre
    /// (CPU quasi nul) et ne jamais planter l'application.
    /// Note v0.4.0 : la surveillance Gaming Hub est démarrée par App via
    /// BackgroundGameWatchService ; ce point d'extension est prêt pour
    /// les futurs modules mais n'est pas encore orchestré par ModuleManager.
    /// </summary>
    Task OnBackgroundTickAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
