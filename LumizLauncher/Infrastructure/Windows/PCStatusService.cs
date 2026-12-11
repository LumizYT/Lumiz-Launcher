
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LumizLauncher.Infrastructure.Windows;

public sealed class PCStatusSnapshot
{
    public string Processor { get; init; } = "Inconnu";
    public string GraphicsCard { get; init; } = "Inconnue";
    public double TotalMemoryGb { get; init; }
    public double UsedMemoryGb { get; init; }
    public double MemoryUsagePercent { get; init; }
    public string SystemDrive { get; init; } = "C:";
    public double TotalStorageGb { get; init; }
    public double FreeStorageGb { get; init; }
}

public static class PCStatusService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatus>();
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto,
        SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(
        [In, Out] MemoryStatus buffer);

    public static PCStatusSnapshot GetSnapshot()
    {
        var memory = new MemoryStatus();

        if (!GlobalMemoryStatusEx(memory))
            throw new InvalidOperationException(
                "Impossible de lire la mémoire système.");

        double totalMemory = memory.TotalPhysical / 1024d / 1024d / 1024d;
        double freeMemory = memory.AvailablePhysical / 1024d / 1024d / 1024d;

        string systemDrive = Path.GetPathRoot(
            Environment.SystemDirectory) ?? "C:\\";

        var drive = new DriveInfo(systemDrive);

        return new PCStatusSnapshot
        {
            Processor = GetProcessorName(),
            GraphicsCard = GetGraphicsCardName(),
            TotalMemoryGb = Math.Round(totalMemory, 1),
            UsedMemoryGb = Math.Round(totalMemory - freeMemory, 1),
            MemoryUsagePercent = memory.MemoryLoad,
            SystemDrive = systemDrive,
            TotalStorageGb = Math.Round(
                drive.TotalSize / 1024d / 1024d / 1024d, 1),
            FreeStorageGb = Math.Round(
                drive.AvailableFreeSpace / 1024d / 1024d / 1024d, 1)
        };
    }

    private static string GetProcessorName()
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

        return key?.GetValue("ProcessorNameString")?.ToString()
            ?? "Processeur inconnu";
    }

    private static string GetGraphicsCardName()
    {
        const string path =
            @"SYSTEM\CurrentControlSet\Control\Class\" +
            "{4d36e968-e325-11ce-bfc1-08002be10318}";

        using var key = Registry.LocalMachine.OpenSubKey(path);

        if (key == null)
            return "Carte graphique inconnue";

        foreach (string subKeyName in key.GetSubKeyNames())
        {
            using var subKey = key.OpenSubKey(subKeyName);

            string? name = subKey?.GetValue("DriverDesc")?.ToString();

            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        return "Carte graphique inconnue";
    }
}
