using System.Text.RegularExpressions;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Déduplication générale des jeux (v1.1, retour réel de Liam :
/// Stumble Guys, Aniimo et Meccha Chameleon en double sur les deux
/// saveurs, plaquettes complètes et incomplètes côte à côte).
///
/// Avant la v1.1, seule la famille Minecraft était dédupliquée et
/// l'identité reposait presque uniquement sur le chemin exact de
/// l'exécutable. Le même jeu découvert par Steam puis par le
/// registre, un raccourci, un dossier portable ou une autre boutique
/// — souvent avec un exe différent (lanceur du jeu contre exe du
/// jeu, protocole steam:// contre exe réel) — créait donc une
/// deuxième plaquette. En plus, l'appid boutique et l'id IGDB
/// partageaient le même champ et s'écrasaient selon la source.
///
/// Règle v1.1, pour tous les jeux et toutes les sources, avec le
/// registre caché des titres vus pendant l'indexation (idée de
/// Liam : noter les jeux/titres vus dans son coin, sans changer
/// l'indexation ; la deuxième copie du même titre est enlevée) :
/// - même titre canonique et aucun signal contradictoire = même
///   jeu, une seule plaquette, accès le plus fiable gardé ;
/// - homonymes prudents : année de sortie franchement différente,
///   éditeur/développeur sans aucun point commun, id IGDB
///   différent ou variante démo/bêta/VR différente = jeux distincts,
///   jamais fusionnés sur le seul titre ;
/// - éditions distinctes préservées : « Deluxe », « Remastered »,
///   « Definitive »… font partie du titre canonique, donc
///   « Jeu » et « Jeu Deluxe Edition » restent deux plaquettes,
///   sauf identité forte prouvée (même exe, même id boutique/IGDB) ;
/// - identité forte : même exe, même id IGDB, même appid Steam /
///   AppName Epic / id GOG / famille Microsoft Store, protocole
///   steam://rungameid ou Epic pointant sur le même id ;
/// - même dossier d'installation et titre compatible, jaquette
///   identique et titre identique, exe de même nom et titre
///   identique : signaux convergents de doublon.
/// </summary>
public static class DuplicateGameRules
{
    private static readonly HashSet<string> MinecraftAccessNames =
        new(StringComparer.Ordinal)
        {
            "minecraft",
            "minecraft launcher",
            "minecraft for windows",
            "minecraft windows 10 edition",
            "minecraft bedrock",
            "minecraft bedrock edition"
        };

    private static readonly HashSet<string> GenericTitles =
        new(StringComparer.Ordinal)
        {
            "chess", "solitaire", "pool", "poker", "sudoku", "mahjong",
            "pinball", "tetris", "snake", "minesweeper", "hearts",
            "spider", "freecell", "checkers", "backgammon", "launcher",
            "player", "game", "games", "demo", "beta", "test"
        };

    private static readonly string[] VariantTokens =
    {
        "demo", "beta", "alpha", "vr", "server", "dedicated",
        "playtest", "preview", "trial"
    };

    /// <summary>
    /// Clé de famille doublon historique (Minecraft), conservée pour
    /// compatibilité. La déduplication v1.1 est générale et passe
    /// par <see cref="AreDuplicates"/>.
    /// </summary>
    public static string? DuplicateFamilyKey(GameEntry game)
    {
        string normalized = GameRecognitionService.NormalizeName(game.Name);
        string cleaned = GameRecognitionService.NormalizeName(
            ExtendedDiscoveryRules.CleanCandidateName(game.Name));
        if (MinecraftAccessNames.Contains(normalized) ||
            MinecraftAccessNames.Contains(cleaned))
            return "minecraft";
        string path = (game.ExecutablePath + " " + game.InstallPath + " " +
                       (game.PlatformGameId ?? string.Empty))
            .ToLowerInvariant();
        if (path.Contains("minecraftuwp"))
            return "minecraft";
        return null;
    }

    /// <summary>
    /// Titre canonique du registre caché : nom nettoyé des suffixes
    /// d'accès/boutique/version, sans accents ni ponctuation. Les
    /// mots d'édition (Deluxe, Remastered…) sont conservés : ils
    /// distinguent des éditions différentes.
    /// </summary>
    public static string CanonicalTitle(GameEntry game)
    {
        string raw = !string.IsNullOrWhiteSpace(game.Name)
            ? game.Name
            : GameLibraryDiscoveryRules.WinFileNameWithoutExtension(
                game.ExecutablePath ?? string.Empty);
        return CanonicalTitle(raw);
    }

    public static string CanonicalTitle(string? name)
    {
        string cleaned = GameRecognitionService.CleanSearchName(
            (name ?? string.Empty).Trim());
        // Suffixes boutique entre parenthèses/crochets ou après tiret :
        // « Aniimo (Steam) », « Meccha Chameleon - Steam ».
        cleaned = Regex.Replace(cleaned,
            @"\s*[\(\[]\s*(steam|epic( games)?|gog|xbox|microsoft store|windows|pc)\s*[\)\]]\s*$",
            string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned,
            @"\s*[-–—]\s*(steam|epic( games)?|gog|xbox|microsoft store)\s*$",
            string.Empty, RegexOptions.IgnoreCase);
        string normalized = GameRecognitionService.NormalizeName(cleaned);
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        // Suffixes d'accès, jamais le titre : « X Launcher »,
        // « X Player », « X Client », « X for Windows ».
        while (tokens.Count > 1 &&
               tokens[^1] is "launcher" or "player" or "client")
            tokens.RemoveAt(tokens.Count - 1);
        if (tokens.Count > 2 && tokens[^2] == "for" && tokens[^1] == "windows")
            tokens.RemoveRange(tokens.Count - 2, 2);
        if (tokens.Count > 1 && tokens[0] == "the")
            tokens.RemoveAt(0);
        return string.Join(' ', tokens);
    }

    private static string Compact(string canonical) =>
        canonical.Replace(" ", string.Empty);

    /// <summary>Vrai si les deux entrées sont le même jeu en double.</summary>
    public static bool AreDuplicates(GameEntry first, GameEntry second)
    {
        if (ReferenceEquals(first, second))
            return true;

        string firstPath = LumizDatabase.NormalizePath(first.ExecutablePath);
        string secondPath = LumizDatabase.NormalizePath(second.ExecutablePath);
        if (firstPath.Length > 0 && firstPath == secondPath)
            return true;

        if (DuplicateFamilyKey(first) == "minecraft" &&
            DuplicateFamilyKey(second) == "minecraft")
            return true;

        // Identité forte : même id IGDB ou même id boutique/protocole.
        if (StrongIdentityKeys(first).Intersect(StrongIdentityKeys(second)).Any())
            return true;

        string firstTitle = CanonicalTitle(first);
        string secondTitle = CanonicalTitle(second);
        bool sameTitle = firstTitle.Length > 0 &&
            Compact(firstTitle) == Compact(secondTitle);

        // Id boutique hérité ambigu (avant v1.1, platform_game_id
        // pouvait contenir l'id IGDB) : ne vaut que titre identique.
        if (sameTitle &&
            WeakIdentityKeys(first).Intersect(WeakIdentityKeys(second)).Any())
            return true;

        if (HasIdentityConflict(first, second, firstTitle, secondTitle))
            return false;

        bool sameInstall = SameInstallRoot(first, second);
        bool sameExeName = SameExecutableName(first, second);
        bool sameCover = SameCover(first, second);

        if (sameTitle)
        {
            // Registre caché des titres vus : deuxième copie du même
            // titre = doublon, sauf titre générique sans aucun signal
            // convergent (homonymes prudents).
            if (IsDistinctiveTitle(firstTitle))
                return true;
            return sameInstall || sameExeName || sameCover ||
                   PublisherCompatible(first, second) ||
                   SameReleaseYear(first, second);
        }

        // Titres différents : variante de nom du même jeu seulement
        // si les titres sont compatibles (l'un contient l'autre ou
        // partagent un mot distinctif). Retour réel 25/12 22 h 08 :
        // une copie Aniimo sous le dossier parent Steam était
        // fusionnée avec Stumble Guys, Petit Planet avec Genshin
        // Impact et Among Us avec Fortnite — les DEUX plaquettes
        // disparaissaient. Un dossier parent de boutique et un nom
        // d'exe dérivé ne prouvent jamais, à eux seuls, un doublon
        // entre titres différents.
        bool titlesCompatible = TitlesCompatible(firstTitle, secondTitle);
        if (sameInstall && titlesCompatible &&
            (sameExeName || sameCover || OneTitleIsDerived(first, second)))
            return true;
        if (sameCover && sameExeName && titlesCompatible)
            return true;
        return false;
    }

    /// <summary>
    /// Signaux qui prouvent deux jeux distincts malgré un titre
    /// identique ou une même installation : homonymes et éditions.
    /// </summary>
    private static bool HasIdentityConflict(
        GameEntry first, GameEntry second, string firstTitle, string secondTitle)
    {
        // Id IGDB différents : deux fiches IGDB, deux jeux.
        string? firstIgdb = IgdbId(first);
        string? secondIgdb = IgdbId(second);
        if (firstIgdb is not null && secondIgdb is not null &&
            firstIgdb != secondIgdb)
            return true;

        // Même boutique, ids différents : deux produits distincts.
        foreach (string platform in new[] { "steam", "epic", "gog", "store" })
        {
            string? a = StrongIdentityKeys(first)
                .FirstOrDefault(k => k.StartsWith(platform + ":", StringComparison.Ordinal));
            string? b = StrongIdentityKeys(second)
                .FirstOrDefault(k => k.StartsWith(platform + ":", StringComparison.Ordinal));
            if (a is not null && b is not null && a != b)
                return true;
        }

        // Édition explicite d'un seul côté ou différente :
        // « Jeu » contre « Jeu Deluxe Edition » restent distincts.
        string firstEdition = EditionSignature(firstTitle);
        string secondEdition = EditionSignature(secondTitle);
        if (firstEdition != secondEdition)
            return true;

        // Variante démo/bêta/VR/serveur différente.
        if (VariantSignature(first) != VariantSignature(second))
            return true;

        // Années franchement différentes : remake/homonyme.
        // Un an d'écart reste toléré (sortie régionale/accès anticipé).
        if (first.ReleaseYear is { } firstYear &&
            second.ReleaseYear is { } secondYear &&
            Math.Abs(firstYear - secondYear) > 1)
            return true;

        // Éditeur/développeur connus des deux côtés sans aucun
        // point commun : homonymes prudents.
        var firstCompanies = CompanyTokens(first);
        var secondCompanies = CompanyTokens(second);
        if (firstCompanies.Count > 0 && secondCompanies.Count > 0 &&
            !firstCompanies.Intersect(secondCompanies).Any())
            return true;

        return false;
    }

    private static string EditionSignature(string canonicalTitle)
    {
        var editions = new[]
        {
            "deluxe", "ultimate", "complete", "definitive", "goty",
            "remastered", "remake", "enhanced", "anniversary",
            "collectors", "gold", "premium", "special", "extended",
            "directors", "royal", "legendary", "platinum"
        };
        var tokens = canonicalTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', editions.Where(e => tokens.Contains(e)));
    }

    private static string VariantSignature(GameEntry game)
    {
        string haystack = GameRecognitionService.NormalizeName(
            game.Name + " " +
            GameLibraryDiscoveryRules.WinFileNameWithoutExtension(
                game.ExecutablePath ?? string.Empty) + " " +
            GameLibraryDiscoveryRules.WinFileName(
                (game.InstallPath ?? string.Empty).TrimEnd('\\', '/')));
        var tokens = haystack.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', VariantTokens.Where(v => tokens.Contains(v)));
    }

    /// <summary>
    /// Titres différents mais compatibles : l'un contient l'autre
    /// (« genshin impact game » / « genshin impact ») ou ils
    /// partagent un mot distinctif. « Aniimo » et « Stumble Guys »
    /// ne sont jamais compatibles.
    /// </summary>
    private static bool TitlesCompatible(string firstTitle, string secondTitle)
    {
        string a = Compact(firstTitle);
        string b = Compact(secondTitle);
        if (a.Length == 0 || b.Length == 0)
            return false;
        if (a == b)
            return true;
        if (Math.Min(a.Length, b.Length) >= 4 &&
            (a.Contains(b) || b.Contains(a)))
            return true;
        var firstTokens = firstTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 4 && !GenericTitles.Contains(t));
        var secondTokens = secondTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 4 && !GenericTitles.Contains(t))
            .ToHashSet(StringComparer.Ordinal);
        return firstTokens.Any(secondTokens.Contains);
    }

    private static bool IsDistinctiveTitle(string canonicalTitle)
    {
        if (canonicalTitle.Length == 0)
            return false;
        var tokens = canonicalTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 2)
            return true;
        return tokens[0].Length >= 4 && !GenericTitles.Contains(tokens[0]);
    }

    // ---------- Identités ----------

    private static string? IgdbId(GameEntry game)
    {
        if (!string.IsNullOrWhiteSpace(game.IgdbGameId))
            return game.IgdbGameId.Trim();
        // Héritage avant v1.1 : l'id IGDB vivait dans
        // PlatformGameId quand la plateforme était IGDB/inconnue.
        string platform = GameRecognitionService.NormalizeName(game.Platform ?? string.Empty);
        if ((platform is "" or "igdb") &&
            string.Equals(game.VerificationSource, "IGDB",
                StringComparison.OrdinalIgnoreCase) &&
            IsNumericId(game.PlatformGameId))
            return game.PlatformGameId!.Trim();
        return null;
    }

    private static bool IsNumericId(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Trim().All(char.IsDigit);

    /// <summary>Clés d'identité prouvées (source boutique ou protocole).</summary>
    public static HashSet<string> StrongIdentityKeys(GameEntry game)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (IgdbId(game) is { } igdb)
            keys.Add("igdb:" + igdb);

        string path = (game.ExecutablePath ?? string.Empty).Trim();
        var steamProtocol = Regex.Match(path,
            @"steam://(?:rungameid|run)/(\d+)", RegexOptions.IgnoreCase);
        if (steamProtocol.Success)
            keys.Add("steam:" + steamProtocol.Groups[1].Value);
        var epicProtocol = Regex.Match(path,
            @"com\.epicgames\.launcher://apps/([^?\s]+)", RegexOptions.IgnoreCase);
        if (epicProtocol.Success)
            keys.Add("epic:" + Uri.UnescapeDataString(epicProtocol.Groups[1].Value));
        var storeProtocol = Regex.Match(path,
            @"shell:AppsFolder\\([^!\\]+)!App", RegexOptions.IgnoreCase);
        if (storeProtocol.Success)
            keys.Add("store:" + storeProtocol.Groups[1].Value);

        // Id boutique seulement si la source de découverte le prouve :
        // une entrée registre enrichie IGDB peut porter un id IGDB
        // hérité dans PlatformGameId, pas un appid.
        string source = GameRecognitionService.NormalizeName(
            game.DiscoverySource ?? string.Empty);
        string? id = string.IsNullOrWhiteSpace(game.PlatformGameId)
            ? null : game.PlatformGameId.Trim();
        if (id is not null)
        {
            if (source == "steam" && IsNumericId(id))
                keys.Add("steam:" + id);
            else if (source is "epic games" or "epic")
                keys.Add("epic:" + id);
            else if (source == "gog")
                keys.Add("gog:" + id);
            else if (source is "microsoft store" or "store" or "xbox")
                keys.Add("store:" + id);
        }
        return keys;
    }

    /// <summary>Clés héritées ambiguës, valables seulement à titre identique.</summary>
    private static HashSet<string> WeakIdentityKeys(GameEntry game)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string platform = GameRecognitionService.NormalizeName(game.Platform ?? string.Empty);
        string? id = string.IsNullOrWhiteSpace(game.PlatformGameId)
            ? null : game.PlatformGameId.Trim();
        if (id is null || platform is "" or "igdb")
            return keys;
        string family = platform switch
        {
            "steam" => "steam",
            "epic games" or "epic" => "epic",
            "gog" => "gog",
            "microsoft store" or "store" or "xbox" => "store",
            _ => platform
        };
        keys.Add(family + ":" + id);
        return keys;
    }

    // ---------- Installation / exe / jaquette ----------

    private static List<string> InstallRoots(GameEntry game)
    {
        var roots = new List<string>();
        void Add(string? path, bool isExecutable)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            string normalized = LumizDatabase.NormalizePath(path);
            if (normalized.Contains("://") ||
                normalized.StartsWith("shell:", StringComparison.Ordinal))
                return;
            if (isExecutable)
                normalized = GameLibraryDiscoveryRules.WinDirectoryName(normalized);
            normalized = CanonicalInstallRoot(normalized);
            if (normalized.Length > 0 && IsSpecificInstallPath(normalized) &&
                !roots.Contains(normalized))
                roots.Add(normalized);
        }
        Add(game.InstallPath, isExecutable: false);
        Add(game.ExecutablePath, isExecutable: true);
        return roots;
    }

    /// <summary>
    /// Racine d'installation canonique : les sous-dossiers binaires
    /// (Binaries\Win64, Win64, bin, Content Xbox) remontent au
    /// dossier du jeu. Aucune remontée arbitraire vers un dossier
    /// parent de boutique : Steam, HoYoPlay ou Epic Games contiennent
    /// plusieurs jeux distincts (bug réel 25/12 22 h 08).
    /// </summary>
    private static string CanonicalInstallRoot(string normalizedPath)
    {
        var segments = normalizedPath
            .Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (segments.Count > 2 &&
               segments[^1] is "binaries" or "win64" or "win32" or "bin" or "content")
            segments.RemoveAt(segments.Count - 1);
        return string.Join("\\", segments);
    }

    private static bool IsSpecificInstallPath(string normalizedPath)
    {
        var segments = normalizedPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return false;
        string last = segments[^1];
        // Dossiers conteneurs de plusieurs jeux : jamais une racine
        // d'installation d'un jeu précis. Le dossier parent d'une
        // boutique (Steam, HoYoPlay, Epic Games…) contient tous les
        // jeux de la boutique : le traiter comme racine fusionnait
        // des jeux distincts entre eux.
        return last is not ("games" or "jeux" or "common" or "steamapps"
            or "program files" or "program files (x86)" or "xboxgames"
            or "epic games" or "gog games" or "windowsapps" or "content"
            or "binaries" or "win64" or "win32" or "bin"
            or "steam" or "steamlibrary" or "hoyoplay" or "gog galaxy"
            or "riot games" or "ea games" or "ubisoft game launcher"
            or "battle.net" or "rockstar games" or "amazon games"
            or "itch" or "apps" or "users" or "appdata" or "local"
            or "roaming" or "desktop" or "downloads" or "documents"
            or "microsoft" or "windows" or "xbox");
    }

    private static bool SameInstallRoot(GameEntry first, GameEntry second)
    {
        // Égalité exacte de la racine canonique uniquement. Un
        // préfixe ancêtre/descendant (dossier boutique parent contre
        // dossier d'un jeu) ne prouve pas la même installation.
        foreach (string a in InstallRoots(first))
        foreach (string b in InstallRoots(second))
            if (a == b)
                return true;
        return false;
    }

    private static string ExecutableBaseName(GameEntry game)
    {
        string name = !string.IsNullOrWhiteSpace(game.ExecutableName)
            ? game.ExecutableName!
            : GameLibraryDiscoveryRules.WinFileName(game.ExecutablePath ?? string.Empty);
        return Compact(GameRecognitionService.NormalizeName(
            GameLibraryDiscoveryRules.WinFileNameWithoutExtension(name)));
    }

    private static bool SameExecutableName(GameEntry first, GameEntry second)
    {
        string a = ExecutableBaseName(first);
        string b = ExecutableBaseName(second);
        return a.Length >= 3 && a == b &&
               a is not ("launcher" or "game" or "player" or "start" or "main");
    }

    private static bool SameCover(GameEntry first, GameEntry second)
    {
        string? a = NormalizeCoverUrl(first.CoverImageUrl);
        string? b = NormalizeCoverUrl(second.CoverImageUrl);
        if (a is not null && a == b)
            return true;
        string firstPath = LumizDatabase.NormalizePath(first.CoverImagePath);
        string secondPath = LumizDatabase.NormalizePath(second.CoverImagePath);
        return firstPath.Length > 0 && firstPath == secondPath;
    }

    private static string? NormalizeCoverUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        string normalized = url.Trim().ToLowerInvariant()
            .Replace("t_thumb", "t_cover_big");
        int query = normalized.IndexOf('?');
        if (query > 0)
            normalized = normalized[..query];
        return normalized;
    }

    private static bool OneTitleIsDerived(GameEntry first, GameEntry second)
    {
        // Un titre qui n'est que le nom d'exe/dossier, face à un vrai
        // titre, dans la même installation : variante du même jeu.
        bool Derived(GameEntry game, string otherTitle)
        {
            string title = Compact(CanonicalTitle(game));
            return title.Length > 0 &&
                   (title == ExecutableBaseName(game) ||
                    title == Compact(GameRecognitionService.NormalizeName(
                        GameLibraryDiscoveryRules.WinFileName(
                            (game.InstallPath ?? string.Empty)
                                .TrimEnd('\\', '/'))))) &&
                   title != Compact(otherTitle);
        }
        return Derived(first, CanonicalTitle(second)) ||
               Derived(second, CanonicalTitle(first));
    }

    private static HashSet<string> CompanyTokens(GameEntry game)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal)
        {
            "pte", "ltd", "limited", "inc", "llc", "corporation", "corp",
            "company", "studio", "studios", "games", "game", "entertainment",
            "interactive", "software", "digital", "publishing", "publisher"
        };
        return GameRecognitionService.NormalizeName(
                string.Join(' ', game.Publisher, game.Developer,
                    game.InstalledPublisher))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 3 && !ignored.Contains(t))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool PublisherCompatible(GameEntry first, GameEntry second)
    {
        var a = CompanyTokens(first);
        var b = CompanyTokens(second);
        return a.Count > 0 && b.Count > 0 && a.Intersect(b).Any();
    }

    private static bool SameReleaseYear(GameEntry first, GameEntry second) =>
        first.ReleaseYear is { } a && second.ReleaseYear is { } b &&
        Math.Abs(a - b) <= 1;

    // ---------- Préférence et fusion ----------

    /// <summary>
    /// Score de l'accès à garder : exe réel d'une boutique installée
    /// d'abord, puis exe réel, protocole boutique, raccourci et
    /// accès Store en dernier. Complétude (jaquette, ids, manuel,
    /// épinglé) départage ensuite. Minecraft Launcher garde sa
    /// priorité historique sur l'accès Store Bedrock.
    /// </summary>
    public static int LaunchPreferenceScore(GameEntry game)
    {
        string path = (game.ExecutablePath ?? string.Empty)
            .Replace('/', '\\').ToLowerInvariant();
        string source = GameRecognitionService.NormalizeName(
            game.DiscoverySource ?? game.Platform ?? string.Empty);
        int score = 0;
        if (path.Contains("minecraft launcher") ||
            path.EndsWith("\\minecraftlauncher.exe"))
            score += 200;
        else if (path.EndsWith(".exe"))
            score += 100;
        else if (path.StartsWith("steam://") ||
                 path.StartsWith("com.epicgames.launcher://"))
            score += 70;
        else if (path.StartsWith("shell:appsfolder"))
            score += 30;
        else if (path.Contains("://") || path.Contains(':'))
            score += 40;

        if (source is "steam" or "epic games" or "epic" or "gog" or
            "hoyoplay" or "xbox" or "riot" or "ea" or "ubisoft" or
            "amazon games" or "itch io" or "itch.io")
            score += 60;
        else if (source is "dossier jeux" or "dossier portable")
            score += 25;
        else if (source is "microsoft store" or "store")
            score += 15;
        else if (source is "raccourci")
            score -= 20;

        string exeName = ExecutableBaseName(game);
        if (exeName is "launcher" or "setup" or "installer" or "updater" or
            "crashhandler" or "crashpad handler")
            score -= 35;
        if (game.IsInstalled)
            score += 20;
        if (game.IsManuallyAdded)
            score += 15;
        if (game.IsPinned)
            score += 8;
        if (!string.IsNullOrWhiteSpace(game.CoverImagePath))
            score += 10;
        else if (!string.IsNullOrWhiteSpace(game.CoverImageUrl))
            score += 6;
        if (!string.IsNullOrWhiteSpace(game.PlatformGameId))
            score += 6;
        if (IgdbId(game) is not null)
            score += 6;
        if (!string.IsNullOrWhiteSpace(game.Publisher) ||
            !string.IsNullOrWhiteSpace(game.Developer))
            score += 4;
        if (game.ReleaseYear is not null)
            score += 3;
        if (game.PlayTime > TimeSpan.Zero || game.LastPlayed is not null)
            score += 3;
        return score;
    }

    /// <summary>L'entrée à garder entre deux doublons (lancement correct).</summary>
    public static GameEntry Preferred(GameEntry first, GameEntry second) =>
        LaunchPreferenceScore(second) > LaunchPreferenceScore(first)
            ? second : first;

    /// <summary>
    /// Fusionne le doublon écarté dans l'entrée gardée : jaquette
    /// (locale d'abord), épinglage, statut manuel, ids boutique et
    /// IGDB, métadonnées manquantes. Le chemin de lancement reste
    /// celui de l'entrée préférée ; un nom manuel choisi par Liam
    /// ou un titre propre remplace un titre d'accès/boutique.
    /// </summary>
    public static void MergeInto(GameEntry kept, GameEntry duplicate)
    {
        bool keptWasManual = kept.IsManuallyAdded;
        if (string.IsNullOrWhiteSpace(kept.CoverImagePath) &&
            !string.IsNullOrWhiteSpace(duplicate.CoverImagePath))
            kept.CoverImagePath = duplicate.CoverImagePath;
        if (string.IsNullOrWhiteSpace(kept.CoverImageUrl) &&
            !string.IsNullOrWhiteSpace(duplicate.CoverImageUrl))
            kept.CoverImageUrl = duplicate.CoverImageUrl;
        if (duplicate.PlayTime > kept.PlayTime)
            kept.PlayTime = duplicate.PlayTime;
        if (duplicate.LastPlayed is { } played &&
            (kept.LastPlayed is null || played > kept.LastPlayed))
            kept.LastPlayed = played;
        kept.IsInstalled = kept.IsInstalled || duplicate.IsInstalled;
        kept.IsManuallyAdded = kept.IsManuallyAdded || duplicate.IsManuallyAdded;
        kept.IsPinned = kept.IsPinned || duplicate.IsPinned;
        kept.IgdbGameId ??= IgdbId(duplicate);
        if (string.IsNullOrWhiteSpace(kept.PlatformGameId) &&
            !string.IsNullOrWhiteSpace(duplicate.PlatformGameId) &&
            IgdbId(duplicate) != duplicate.PlatformGameId)
            kept.PlatformGameId = duplicate.PlatformGameId;
        if ((string.IsNullOrWhiteSpace(kept.Platform) ||
             string.Equals(kept.Platform, "IGDB", StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(duplicate.Platform) &&
            !string.Equals(duplicate.Platform, "IGDB", StringComparison.OrdinalIgnoreCase))
            kept.Platform = duplicate.Platform;
        kept.VerificationSource ??= duplicate.VerificationSource;
        kept.InstalledPublisher ??= duplicate.InstalledPublisher;
        kept.InstalledDisplayVersion ??= duplicate.InstalledDisplayVersion;
        kept.Description ??= duplicate.Description;
        kept.Developer ??= duplicate.Developer;
        kept.Publisher ??= duplicate.Publisher;
        kept.ReleaseDate ??= duplicate.ReleaseDate;
        kept.ReleaseYear ??= duplicate.ReleaseYear;
        kept.CommunityRating ??= duplicate.CommunityRating;
        kept.CommunityRatingCount ??= duplicate.CommunityRatingCount;
        kept.MaxPlayers ??= duplicate.MaxPlayers;
        kept.ReleaseType ??= duplicate.ReleaseType;
        kept.ESRB ??= duplicate.ESRB;
        kept.VideoUrl ??= duplicate.VideoUrl;
        kept.WebsiteUrl ??= duplicate.WebsiteUrl;
        kept.MetadataLastUpdated ??= duplicate.MetadataLastUpdated;
        if (kept.Genres.Count == 0 && duplicate.Genres.Count > 0)
            kept.Genres = new List<string>(duplicate.Genres);
        if (string.IsNullOrWhiteSpace(kept.InstallPath))
            kept.InstallPath = duplicate.InstallPath;
        if (string.IsNullOrWhiteSpace(kept.ExecutableName))
            kept.ExecutableName = duplicate.ExecutableName;

        if (DuplicateFamilyKey(kept) == "minecraft" ||
            DuplicateFamilyKey(duplicate) == "minecraft")
            kept.Name = "Minecraft";
        else if (duplicate.IsManuallyAdded && !keptWasManual &&
                 !string.IsNullOrWhiteSpace(duplicate.Name))
            kept.Name = duplicate.Name;
        else if (IsAccessTitle(kept.Name) && !IsAccessTitle(duplicate.Name) &&
                 !string.IsNullOrWhiteSpace(duplicate.Name))
            kept.Name = duplicate.Name;
    }

    private static bool IsAccessTitle(string? name)
    {
        string normalized = GameRecognitionService.NormalizeName(name ?? string.Empty);
        return normalized.Length == 0 ||
               normalized.EndsWith(" launcher", StringComparison.Ordinal) ||
               normalized.EndsWith(" player", StringComparison.Ordinal) ||
               normalized.Contains(" steam", StringComparison.Ordinal);
    }

    /// <summary>
    /// Regroupe une liste en grappes de doublons : chaque grappe =
    /// un seul jeu. Utilisé pour la bibliothèque existante, les
    /// candidats d'un scan et les sources découvertes.
    ///
    /// Anti-chaînage (bug réel 25/12 22 h 08) : pas d'union-find
    /// transitif. Une copie incomplète qui ressemblerait à deux jeux
    /// distincts ne doit pas les fusionner en une seule grappe dont
    /// une seule plaquette survivrait. Un jeu ne rejoint une grappe
    /// que s'il est doublon de son représentant (premier membre) et
    /// sans conflit d'identité avec aucun membre.
    /// </summary>
    public static List<List<GameEntry>> GroupDuplicates(
        IReadOnlyList<GameEntry> games)
    {
        var groups = new List<List<GameEntry>>();
        foreach (var game in games)
        {
            List<GameEntry>? target = null;
            foreach (var group in groups)
            {
                var representative = group[0];
                if (!AreDuplicates(representative, game))
                    continue;
                bool conflict = group.Any(member =>
                    HasIdentityConflict(member, game,
                        CanonicalTitle(member), CanonicalTitle(game)));
                if (conflict)
                    continue;
                // Titre différent du représentant sans identité forte
                // commune : variante admise seulement si elle est
                // doublon de chaque membre, jamais un pont entre
                // deux jeux distincts.
                bool sameTitleAsRepresentative =
                    Compact(CanonicalTitle(representative)) ==
                    Compact(CanonicalTitle(game));
                bool strongWithRepresentative = StrongIdentityKeys(representative)
                    .Intersect(StrongIdentityKeys(game)).Any();
                if (!sameTitleAsRepresentative && !strongWithRepresentative &&
                    !group.All(member => AreDuplicates(member, game)))
                    continue;
                target = group;
                break;
            }
            if (target is null)
                groups.Add(new List<GameEntry> { game });
            else
                target.Add(game);
        }
        return groups;
    }
}
