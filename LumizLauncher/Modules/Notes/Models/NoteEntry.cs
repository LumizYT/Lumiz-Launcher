using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LumizLauncher.Modules.Notes.Models;

/// <summary>
/// Note nommable (v0.7.0) : le titre est éditable dans l'éditeur,
/// persisté en base (colonne notes.title, déjà présente, aucune
/// migration destructive) et la liste se met à jour en direct
/// pendant la frappe grâce à INotifyPropertyChanged.
/// </summary>
public sealed class NoteEntry : INotifyPropertyChanged
{
    private string _title = "Nouvelle note";
    private string _content = string.Empty;
    private DateTime _modifiedAt = DateTime.Now;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value ?? string.Empty);
    }

    public string Content
    {
        get => _content;
        set => SetField(ref _content, value ?? string.Empty);
    }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime ModifiedAt
    {
        get => _modifiedAt;
        set => SetField(ref _modifiedAt, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
