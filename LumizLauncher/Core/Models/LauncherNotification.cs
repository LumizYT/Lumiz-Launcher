using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LumizLauncher.Core.Models;

/// <summary>
/// Notification affichée dans la zone notifications en haut de l'app.
/// Toujours persistée dans lumiz.db (table notifications, bienvenue
/// comprise depuis la v0.8.1) ; lue ou effacée, elle disparaît de
/// l'écran et de la base affichée, sans jamais revenir.
/// </summary>
public sealed class LauncherNotification : INotifyPropertyChanged
{
    private bool _isRead;

    /// <summary>Identifiant en base, 0 si non persistée.</summary>
    public long Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>Clé anti-doublon éventuelle (ex. "game-review:C:\..."), null si aucune.</summary>
    public string? DedupeKey { get; set; }

    public bool IsRead
    {
        get => _isRead;
        set
        {
            if (_isRead == value) return;
            _isRead = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
