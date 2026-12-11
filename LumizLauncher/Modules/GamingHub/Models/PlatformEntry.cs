
namespace LumizLauncher.Modules.GamingHub.Models;

public class PlatformEntry
{
    public string Name { get; set; } = string.Empty;
    public bool? Emulated { get; set; }
    public DateTime? ReleaseDate { get; set; }

    public string? Developer { get; set; }
    public string? Manufacturer { get; set; }
    public string? Cpu { get; set; }
    public string? Memory { get; set; }
    public string? Graphics { get; set; }
    public string? Sound { get; set; }
    public string? Display { get; set; }
    public string? Media { get; set; }
    public string? MaxControllers { get; set; }
    public string? Category { get; set; }
    public string? Notes { get; set; }
}
