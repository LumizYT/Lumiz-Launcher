namespace LumizLauncher.Modules.Toolbox.Models;

public sealed class ToolShortcut
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Icon { get; init; } = "⚙";
    public string Command { get; init; } = string.Empty;
    public string? Arguments { get; init; }
}
