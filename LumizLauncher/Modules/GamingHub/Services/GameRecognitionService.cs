
using System.Globalization;
using System.Text;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services.LaunchBox;
using System.IO;

namespace LumizLauncher.Modules.GamingHub.Services;

public class GameRecognitionService
{
    private readonly LaunchBoxDatabaseService _databaseService;
    private readonly LaunchBoxGameCatalogService _catalogService;

    public GameRecognitionService(
        LaunchBoxDatabaseService databaseService,
        LaunchBoxGameCatalogService catalogService)
    {
        _databaseService = databaseService;
        _catalogService = catalogService;
    }

    public async Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeApplicationsAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default)
    {
        var databaseUpdated =
            await _databaseService.UpdateDatabaseIfNeededAsync(
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(_databaseService.MetadataPath))
        {
            throw new FileNotFoundException(
                "La base LaunchBox est introuvable.",
                _databaseService.MetadataPath);
        }

        var matches = await _catalogService.FindMatchesAsync(
            _databaseService.MetadataPath,
            applications,
            cancellationToken);

        var results =
            new List<(GameEntry Application, GameRecognitionResult Recognition)>();

        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = matches
    .Where(match =>
        match.ApplicationId == application.Id)
    .Where(match =>
        !string.IsNullOrWhiteSpace(match.Game.Name))
    .ToList();

            var bestMatch = candidates
                .OrderByDescending(match => match.NameSimilarity)
                .ThenByDescending(match =>
                    CalculatePublisherSimilarity(
                        application.InstalledPublisher,
                        match.Game.Publisher))
                .FirstOrDefault();

            if (bestMatch is null || bestMatch.NameSimilarity < 0.30)
            {
                results.Add((
                    application,
                    new GameRecognitionResult
                    {
                        Decision = GameRecognitionDecision.NeedsReview,
                        Confidence = 0,
                        Reason = databaseUpdated
                            ? "Aucune correspondance suffisamment fiable trouvée dans LaunchBox."
                            : "Aucune correspondance suffisamment fiable trouvée dans l'ancienne base LaunchBox."
                    }));

                continue;
            }

            var publisherSimilarity = CalculatePublisherSimilarity(
                application.InstalledPublisher,
                bestMatch.Game.Publisher);

            var matchedGame = MergeApplicationData(
                bestMatch.Game,
                application);

            var exactMatch = bestMatch.IsExactMatch;
            var publisherCompatible = publisherSimilarity > 0;

            var confirmed = exactMatch && publisherCompatible;

            results.Add((
                application,
                new GameRecognitionResult
                {
                    Decision = confirmed
                        ? GameRecognitionDecision.Game
                        : GameRecognitionDecision.NeedsReview,

                    Confidence = exactMatch
                        ? publisherCompatible ? 0.98 : 0.75
                        : bestMatch.NameSimilarity * 0.75,

                    Reason = confirmed
                        ? "Nom identique et éditeur compatible avec LaunchBox."
                        : exactMatch
                            ? "Nom identique, mais éditeur insuffisant ou différent."
                            : $"Correspondance approximative avec {bestMatch.Game.Name} ({bestMatch.NameSimilarity:P0}). Confirmation nécessaire.",

                    MatchedGame = matchedGame
                }));
        }

        return results;
    }

    private static GameEntry MergeApplicationData(
        GameEntry metadata,
        GameEntry application)
    {
        metadata.Id = application.Id;
        metadata.ExecutablePath = application.ExecutablePath;
        metadata.InstallPath = application.InstallPath;
        metadata.ExecutableName = application.ExecutableName;
        metadata.IsInstalled = application.IsInstalled;
        metadata.InstalledPublisher = application.InstalledPublisher;
        metadata.InstalledDisplayVersion = application.InstalledDisplayVersion;

        return metadata;
    }

    private static double CalculatePublisherSimilarity(
        string? installedPublisher,
        string? databasePublisher)
    {
        var first = GetMeaningfulTokens(installedPublisher ?? string.Empty);
        var second = GetMeaningfulTokens(databasePublisher ?? string.Empty);

        if (first.Count == 0 || second.Count == 0)
            return 0;

        var common = first.Intersect(second).Count();

        return (double)common / Math.Max(first.Count, second.Count);
    }

    private static HashSet<string> GetMeaningfulTokens(string value)
    {
        var ignoredWords = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            "pte", "ltd", "limited", "inc", "llc",
            "corporation", "corp", "company", "studio",
            "studios", "games", "game"
        };

        return NormalizeName(value)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 3 && !ignoredWords.Contains(token))
            .ToHashSet();
    }

    private static string NormalizeName(string name)
    {
        var normalized = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();

        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character)
                == UnicodeCategory.NonSpacingMark)
                continue;

            builder.Append(char.IsLetterOrDigit(character)
                ? char.ToLowerInvariant(character)
                : ' ');
        }

        return string.Join(
            ' ',
            builder.ToString().Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries));
    }
}
