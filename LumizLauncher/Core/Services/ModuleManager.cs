using LumizLauncher.Core.Interfaces;

namespace LumizLauncher.Core.Services;

public class ModuleManager
{
    private readonly List<ILumizModule> _modules = new();

    public IReadOnlyList<ILumizModule> Modules => _modules;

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