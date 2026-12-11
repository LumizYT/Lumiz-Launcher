namespace LumizLauncher.Modules.GameTracker.Models;

public enum GameProgressStatus
{
    ToDiscover,
    InProgress,
    Completed
}

public sealed class TrackedGame
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public GameProgressStatus Status { get; set; } = GameProgressStatus.ToDiscover;
    public string StatusLabel => Status switch
    {
        GameProgressStatus.InProgress => "En cours",
        GameProgressStatus.Completed => "Terminé",
        _ => "À découvrir"
    };
    public string Notes { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
