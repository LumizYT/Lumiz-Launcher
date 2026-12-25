using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LumizLauncher.Modules.NetworkMonitor.Models;

public sealed class NetworkAdapterItem : INotifyPropertyChanged
{
    private string _ipv4 = "—";
    private string _status = "Indisponible";
    private double _downloadMbps;
    private double _uploadMbps;

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string AdapterType { get; init; } = string.Empty;
    public long LinkSpeedMbps { get; init; }

    public string IPv4 { get => _ipv4; set => Set(ref _ipv4, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public double DownloadMbps { get => _downloadMbps; set => Set(ref _downloadMbps, value); }
    public double UploadMbps { get => _uploadMbps; set => Set(ref _uploadMbps, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
