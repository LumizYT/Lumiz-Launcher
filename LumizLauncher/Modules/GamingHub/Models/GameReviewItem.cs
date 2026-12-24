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

/// <summary>
/// Cause exacte d'un IGDB injoignable (v0.9.7, bug réel 2026-12-24 :
/// 185 inspectées, 0 ajoutée, 173 « IGDB injoignable » sans cause
/// affichée). Chaque cause a son aide exacte ; dans tous les cas les
/// candidats sont conservés sans décision, retry au prochain scan.
/// </summary>
public enum IgdbFailureKind
{
    None,
    /// <summary>Igdb:ClientId / Igdb:ClientSecret absents des user secrets.</summary>
    MissingKeys,
    /// <summary>Twitch/IGDB a refusé les clés (ancien libellé v0.9.7, gardé).</summary>
    AuthenticationRejected,
    /// <summary>v0.9.8 : Twitch a refusé le jeton (id.twitch.tv, clés invalides).</summary>
    TwitchTokenRejected,
    /// <summary>v0.9.8 : jeton Twitch obtenu mais API IGDB refusée (401/403).</summary>
    IgdbApiRejected,
    /// <summary>v0.9.8 : HTTP 400 paramètres de requête, PAS une auth refusée.</summary>
    BadRequest,
    /// <summary>v0.9.8 : format de clé implausible, aucun appel réseau fait.</summary>
    InvalidFormat,
    /// <summary>Pas de connexion vers Twitch/IGDB (DNS, timeout, hors ligne).</summary>
    Network,
    /// <summary>Limite IGDB atteinte (HTTP 429).</summary>
    RateLimited,
    /// <summary>Erreur serveur Twitch/IGDB (HTTP 5xx ou réponse illisible).</summary>
    ServerError
}

public class GameRecognitionResult
{
    public GameRecognitionDecision Decision { get; set; }

    public double Confidence { get; set; }

    public string Reason { get; set; } = string.Empty;

    public GameEntry? MatchedGame { get; set; }

    /// <summary>Cause si Decision == Unavailable, sinon None.</summary>
    public IgdbFailureKind UnavailableKind { get; set; } = IgdbFailureKind.None;
}
