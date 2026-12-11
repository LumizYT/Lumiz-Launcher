using LumizLauncher.Core.Interfaces;

namespace LumizLauncher.Modules.GamingHub;

public class GamingHubModule : ILumizModule
{
    public string Id => "gaming-hub";

    public string Name => "Gaming Hub";

    public string Description => "Gestion de ta bibliothèque de jeux";
}