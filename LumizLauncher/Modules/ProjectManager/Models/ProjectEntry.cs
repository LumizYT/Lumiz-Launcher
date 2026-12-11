using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LumizLauncher.Modules.ProjectManager.Models;

public enum ProjectStatus
{
    InProgress,
    Completed,
    Paused
}

public sealed class ProjectEntry : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _notes = string.Empty;
    private ProjectStatus _status = ProjectStatus.InProgress;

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

    public ProjectStatus Status
    {
        get => _status;
        set => SetField(ref _status, value);
    }

    public ObservableCollection<ProjectStep> Steps { get; set; } = new();

    public int Progress => Steps.Count == 0
        ? 0
        : (int)Math.Round(Steps.Count(step => step.IsCompleted) * 100d / Steps.Count);

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RefreshProgress()
    {
        OnPropertyChanged(nameof(Progress));
        UpdatedAt = DateTime.Now;
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        OnPropertyChanged(propertyName);
        UpdatedAt = DateTime.Now;
    }

    private void OnPropertyChanged(string? propertyName) =>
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
