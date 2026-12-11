namespace LumizLauncher.Modules.GamingHub.Models;

public enum GameUserDecision
{
    Add,
    Ignore,
    Later
}

public enum GameRecognitionDecision
{
    Game,
    NotGame,
    NeedsReview
}

public class GameRecognitionResult
{
    public GameRecognitionDecision Decision { get; set; }

    public double Confidence { get; set; }

    public string Reason { get; set; } = string.Empty;

    public GameEntry? MatchedGame { get; set; }
}