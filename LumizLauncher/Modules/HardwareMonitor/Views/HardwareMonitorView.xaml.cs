using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LumizLauncher.Infrastructure.Windows;

namespace LumizLauncher.Modules.HardwareMonitor.Views;

public partial class HardwareMonitorView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };

    public HardwareMonitorView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => RefreshSnapshot();
        Loaded += (_, _) =>
        {
            RefreshSnapshot();
            _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void RefreshSnapshot()
    {
        try
        {
            var snapshot = PCStatusService.GetSnapshot();
            ProcessorText.Text = snapshot.Processor;
            GraphicsText.Text = snapshot.GraphicsCard;

            MemoryText.Text = $"{snapshot.MemoryUsagePercent}%";
            MemoryBar.Value = Math.Clamp(snapshot.MemoryUsagePercent, 0, 100);
            MemoryDetailText.Text = $"{snapshot.UsedMemoryGb:F1} Go utilisés sur {snapshot.TotalMemoryGb:F1} Go";

            double usedStorage = Math.Max(0, snapshot.TotalStorageGb - snapshot.FreeStorageGb);
            double storagePercent = snapshot.TotalStorageGb <= 0
                ? 0 : usedStorage / snapshot.TotalStorageGb * 100;
            StorageText.Text = $"{storagePercent:F0}% utilisé";
            StorageBar.Value = Math.Clamp(storagePercent, 0, 100);
            StorageDetailText.Text = $"{snapshot.FreeStorageGb:F1} Go libres sur {snapshot.TotalStorageGb:F1} Go · {snapshot.SystemDrive}";

            RefreshText.Text = $"Actualisé à {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            RefreshText.Text = "Lecture indisponible";
            ProcessorText.Text = ex.Message;
        }
    }
}
