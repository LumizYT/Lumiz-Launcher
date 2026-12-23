namespace LumizLauncher.Modules.GamingHub.Models;

/// <summary>Réponse de l'utilisateur à une demande de vérification.</summary>
public enum GameUserDecision
{
    /// <summary>Oui : c'est un jeu, à ajouter à la bibliothèque.</summary>
    Add,
    /// <summary>Non : ce n'est pas un jeu, ne plus jamais le proposer.</summary>
    Reject,
    /// <summary>Ignorer : ne plus le proposer, sans trancher.</summary>
    Ignore,
    /// <summary>Reporter : décider plus tard depuis le Gaming Hub.</summary>
    Later
}

/// <summary>
/// Décision durable enregistrée en base pour un exécutable (v0.5.0).
/// Une fois enregistrée, elle n'est jamais reposée automatiquement :
/// ni au scan incrémental, ni en arrière-plan, ni après redémarrage.
/// </summary>
public enum GameDecisionKind
{
    /// <summary>Reconnu certain ou confirmé par l'utilisateur (oui).</summary>
    Confirmed,
    /// <summary>Refusé par l'utilisateur (non) : jamais reproposé.</summary>
    Rejected,
    /// <summary>Ignoré (utilisateur ou reconnaissance « pas un jeu »).</summary>
    Ignored,
    /// <summary>Reporté : consultable dans « À vérifier », jamais re-notifié.</summary>
    Deferred
}

/// <summary>Décision durable telle que stockée dans la table game_decisions.</summary>
public sealed class GameDecisionRecord
{
    public string ExecutablePath { get; set; } = string.Empty;
    public GameDecisionKind Decision { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DisplayName { get; set; }

    /// <summary>Nom affiché dans « À vérifier » (repli : nom du fichier).</summary>
    public string DisplayLabel => !string.IsNullOrWhiteSpace(DisplayName)
        ? DisplayName!
        : System.IO.Path.GetFileNameWithoutExtension(ExecutablePath);
}

public enum GameRecognitionDecision
{
    /// <summary>Correspondance IGDB certaine : ajout automatique.</summary>
    Game,
    /// <summary>IGDB ne trouve rien, ou lanceur/plateforme : skip silencieux.</summary>
    NotGame,
    /// <summary>Doute réel seulement : question « À vérifier », une seule fois.</summary>
    NeedsReview,
    /// <summary>
    /// IGDB injoignable (v0.8.2) : ce n'est pas une réponse, rien n'est
    /// enregistré et aucune question n'est posée ; le prochain scan retente.
    /// </summary>
    Unavailable
}

public class GameRecognitionResult
{
    public GameRecognitionDecision Decision { get; set; }

    public double Confidence { get; set; }

    public string Reason { get; set; } = string.Empty;

    public GameEntry? MatchedGame { get; set; }
}
