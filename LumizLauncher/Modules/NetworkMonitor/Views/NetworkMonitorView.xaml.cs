using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LumizLauncher.Modules.NetworkMonitor.Models;

namespace LumizLauncher.Modules.NetworkMonitor.Views;

public partial class NetworkMonitorView : UserControl
{
    private readonly ObservableCollection<NetworkAdapterItem> _adapters = new();
    private readonly Dictionary<string, (long Received, long Sent)> _previousCounters = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _lastSample = DateTime.MinValue;

    public NetworkMonitorView()
    {
        InitializeComponent();
        AdaptersList.ItemsSource = _adapters;
        _timer.Tick += (_, _) => RefreshAdapters();
        Loaded += (_, _) =>
        {
            RefreshAdapters();
            _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void RefreshAdapters()
    {
        double elapsed = _lastSample == DateTime.MinValue
            ? 1
            : Math.Max(0.1, (DateTime.Now - _lastSample).TotalSeconds);
        _lastSample = DateTime.Now;

        var active = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                              adapter.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
            .ToList();

        foreach (var adapter in active)
        {
            var item = _adapters.FirstOrDefault(x => x.Id == adapter.Id);
            if (item is null)
            {
                item = new NetworkAdapterItem
                {
                    Id = adapter.Id,
                    Name = adapter.Name,
                    Description = adapter.Description,
                    AdapterType = $"{adapter.NetworkInterfaceType} · {adapter.Speed / 1_000_000d:F0} Mb/s",
                    LinkSpeedMbps = Math.Max(0, adapter.Speed / 1_000_000)
                };
                _adapters.Add(item);
            }

            item.Status = adapter.OperationalStatus == OperationalStatus.Up
                ? "Connecté" : adapter.OperationalStatus.ToString();

            item.IPv4 = adapter.GetIPProperties().UnicastAddresses
                .FirstOrDefault(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
                ?.Address.ToString() ?? "Aucune adresse IPv4";

            try
            {
                var stats = adapter.GetIPStatistics();
                if (_previousCounters.TryGetValue(adapter.Id, out var previous))
                {
                    item.DownloadMbps = Math.Max(0, (stats.BytesReceived - previous.Received) * 8d / elapsed / 1_000_000d);
                    item.UploadMbps = Math.Max(0, (stats.BytesSent - previous.Sent) * 8d / elapsed / 1_000_000d);
                }
                else
                {
                    item.DownloadMbps = 0;
                    item.UploadMbps = 0;
                }

                _previousCounters[adapter.Id] = (stats.BytesReceived, stats.BytesSent);
            }
            catch (NetworkInformationException)
            {
                item.DownloadMbps = 0;
                item.UploadMbps = 0;
            }
        }

        var removed = _adapters.Where(item => active.All(adapter => adapter.Id != item.Id)).ToList();
        foreach (var item in removed)
            _adapters.Remove(item);

        RefreshStatusText.Text = $"Actualisé à {DateTime.Now:HH:mm:ss} · {_adapters.Count} interface(s)";
    }
}
