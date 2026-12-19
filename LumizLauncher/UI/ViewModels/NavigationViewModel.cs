namespace LumizLauncher.UI.ViewModels;

/// <summary>
/// Navigation entre modules, extraite de MainView : la vue enregistre une
/// fabrique par identifiant de module, le ViewModel tient le module courant
/// et signale chaque navigation. Aucune dépendance WPF : le contenu est
/// opaque (object), MainView le convertit en UserControl.
/// CurrentModuleId est en lecture seule : binding OneWay uniquement.
/// </summary>
public sealed class NavigationViewModel : ViewModelBase
{
    private readonly Dictionary<string, Func<object>> _factories =
        new(StringComparer.OrdinalIgnoreCase);
    private string? _currentModuleId;

    public string? CurrentModuleId
    {
        get => _currentModuleId;
        private set => SetProperty(ref _currentModuleId, value);
    }

    public IReadOnlyCollection<string> ModuleIds => _factories.Keys;

    /// <summary>(identifiant du module, contenu créé par sa fabrique).</summary>
    public event Action<string, object>? NavigationRequested;

    public void Register(string moduleId, Func<object> factory)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
            throw new ArgumentException("Identifiant de module vide.", nameof(moduleId));
        ArgumentNullException.ThrowIfNull(factory);
        _factories[moduleId] = factory;
    }

    public bool IsRegistered(string moduleId) => _factories.ContainsKey(moduleId);

    /// <summary>Navigue vers un module enregistré. False si l'identifiant est inconnu.</summary>
    public bool TryNavigate(string moduleId)
    {
        if (!_factories.TryGetValue(moduleId, out var factory))
            return false;
        CurrentModuleId = moduleId;
        NavigationRequested?.Invoke(moduleId, factory());
        return true;
    }
}
