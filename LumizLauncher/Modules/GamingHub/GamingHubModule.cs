using LumizLauncher.Core.Interfaces;

namespace LumizLauncher.Modules.GamingHub;

public class GamingHubModule : ILumizModule
{
    public string Id => "gaming-hub";

    public string Name => "Gaming Hub";

    public string Description => "Gestion de ta bibliothèque de jeux";

    public string IconGlyph => "🎮";

    public int SortOrder => 10;

    /// <summary>Surveillance des nouveaux jeux en arrière-plan (après le premier scan).</summary>
    public bool SupportsBackground => true;
}
