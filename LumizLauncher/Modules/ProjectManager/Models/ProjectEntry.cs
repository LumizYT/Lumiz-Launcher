using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LumizLauncher.Modules.ProjectManager.Models;

public enum ProjectStatus
{
    InProgress,
    Completed,
    Paused
}

/// <summary>
/// Projet (v0.7.0, retours de Liam) : l'état est automatique, plus de
/// choix manuel. En cours par défaut, Terminé quand toutes les étapes
/// sont cochées (au moins une), retour En cours dès qu'une étape est
/// décochée ou ajoutée. La pause est le seul état manuel (bouton
/// pause/reprendre) : un projet en pause ne passe pas Terminé tout
/// seul, même si toutes ses étapes sont cochées ; à la reprise, l'état
/// automatique est recalculé (Terminé si tout est coché, sinon En cours).
/// Le pourcentage et l'état se rafraîchissent dès qu'une étape change,
/// sans attendre la fin d'édition d'une cellule de grille.
/// </summary>
public sealed class ProjectEntry : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _notes = string.Empty;
    private ProjectStatus _status = ProjectStatus.InProgress;
    private ObservableCollection<ProjectStep> _steps = new();

    public ProjectEntry() => HookSteps(_steps);

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string Description
    {
        get => _description;
        set => SetField(ref _description, value);
    }

    public string Notes
    {
        get => _notes;
        set => SetField(ref _notes, value);
    }

    /// <summary>
    /// État persisté. Poser Paused met en pause ; poser autre chose
    /// reprend et laisse l'état automatique décider (les anciennes
    /// valeurs manuelles Completed/InProgress sont recalculées depuis
    /// les étapes au chargement).
    /// </summary>
    public ProjectStatus Status
    {
        get => _status;
        set
        {
            if (value == ProjectStatus.Paused)
                SetStatus(ProjectStatus.Paused);
            else
            {
                // Reprise (ou chargement) : l'automatique tranche.
                if (_status == ProjectStatus.Paused)
                    SetStatus(ProjectStatus.InProgress);
                RecomputeAutomaticStatus();
            }
        }
    }

    public bool IsPaused => _status == ProjectStatus.Paused;

    public string StatusLabel => _status switch
    {
        ProjectStatus.Completed => "Terminé",
        ProjectStatus.Paused => "En pause",
        _ => "En cours"
    };

    /// <summary>Icône du bouton pause/reprendre : ▶ pour reprendre, ⏸ pour mettre en pause.</summary>
    public string PauseButtonLabel => IsPaused ? "▶" : "⏸";

    public ObservableCollection<ProjectStep> Steps
    {
        get => _steps;
        set
        {
            if (ReferenceEquals(_steps, value)) return;
            UnhookSteps(_steps);
            _steps = value ?? new ObservableCollection<ProjectStep>();
            HookSteps(_steps);
            OnPropertyChanged();
            RefreshProgress();
        }
    }

    public int Progress => Steps.Count == 0
        ? 0
        : (int)Math.Round(Steps.Count(step => step.IsCompleted) * 100d / Steps.Count);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Bascule pause/reprendre (seul état manuel, persisté via Status).</summary>
    public void TogglePause()
    {
        if (IsPaused)
        {
            SetStatus(ProjectStatus.InProgress);
            RecomputeAutomaticStatus();
        }
        else
        {
            SetStatus(ProjectStatus.Paused);
        }
        UpdatedAt = DateTime.Now;
    }

    public void RefreshProgress()
    {
        OnPropertyChanged(nameof(Progress));
        RecomputeAutomaticStatus();
        UpdatedAt = DateTime.Now;
    }

    private void RecomputeAutomaticStatus()
    {
        if (IsPaused) return; // en pause : jamais Terminé tout seul
        var automatic = Steps.Count > 0 && Steps.All(step => step.IsCompleted)
            ? ProjectStatus.Completed
            : ProjectStatus.InProgress;
        SetStatus(automatic);
    }

    private void SetStatus(ProjectStatus value)
    {
        if (_status == value) return;
        _status = value;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PauseButtonLabel));
    }

    private void HookSteps(ObservableCollection<ProjectStep> steps)
    {
        steps.CollectionChanged += Steps_CollectionChanged;
        foreach (var step in steps)
            step.PropertyChanged += Step_PropertyChanged;
    }

    private void UnhookSteps(ObservableCollection<ProjectStep> steps)
    {
        steps.CollectionChanged -= Steps_CollectionChanged;
        foreach (var step in steps)
            step.PropertyChanged -= Step_PropertyChanged;
    }

    private void Steps_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (ProjectStep step in e.OldItems)
                step.PropertyChanged -= Step_PropertyChanged;
        if (e.NewItems is not null)
            foreach (ProjectStep step in e.NewItems)
                step.PropertyChanged += Step_PropertyChanged;
        RefreshProgress();
    }

    private void Step_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Cocher/décocher une étape met à jour pourcentage et état
        // immédiatement (cause du bug v0.6 : rien n'écoutait l'étape).
        if (e.PropertyName == nameof(ProjectStep.IsCompleted))
            RefreshProgress();
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        OnPropertyChanged(propertyName);
        UpdatedAt = DateTime.Now;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class ProjectStep : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private bool _isCompleted;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnPropertyChanged();
        }
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted == value) return;
            _isCompleted = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
