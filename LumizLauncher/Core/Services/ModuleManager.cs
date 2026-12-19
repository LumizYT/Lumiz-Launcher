using LumizLauncher.Core.Interfaces;

namespace LumizLauncher.Core.Services;

public class ModuleManager
{
    private readonly List<ILumizModule> _modules = new();

    /// <summary>Modules triés pour l'affichage (SortOrder croissant).</summary>
    public IReadOnlyList<ILumizModule> Modules =>
        _modules.OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToList();

    /// <summary>Modules ayant du travail d'arrière-plan (tray).</summary>
    public IReadOnlyList<ILumizModule> BackgroundModules =>
        Modules.Where(m => m.SupportsBackground).ToList();

    public void RegisterModule(ILumizModule module)
    {
        if (_modules.Any(m => m.Id == module.Id))
        {
            throw new InvalidOperationException(
                $"Le module '{module.Id}' est déjà enregistré.");
        }

        _modules.Add(module);
    }

    public ILumizModule? GetModule(string id)
    {
        return _modules.FirstOrDefault(m => m.Id == id);
    }
}