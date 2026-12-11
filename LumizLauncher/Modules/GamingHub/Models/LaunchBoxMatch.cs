namespace LumizLauncher.Modules.GamingHub.Models;

public class LaunchBoxMatch
{
    public string ApplicationId { get; set; } = string.Empty;

    public GameEntry Game { get; set; } = new();

    public double NameSimilarity { get; set; }

    public bool IsExactMatch { get; set; }
}