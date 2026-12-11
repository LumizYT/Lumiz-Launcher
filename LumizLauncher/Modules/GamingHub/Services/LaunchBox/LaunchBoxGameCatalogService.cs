
using System.Globalization;
using System.Text;
using LumizLauncher.Modules.GamingHub.Models;
using System.IO;

namespace LumizLauncher.Modules.GamingHub.Services.LaunchBox;

public class LaunchBoxGameCatalogService
{
    private readonly LaunchBoxXmlReader _reader = new();

    public Task<List<LaunchBoxMatch>> FindMatchesAsync(
        string metadataPath,
        IEnumerable<GameEntry> applications,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var candidates = applications
                .Where(app => !string.IsNullOrWhiteSpace(app.Name))
                .Select(app => new
                {
                    Application = app,
                    NormalizedName = Normalize(app.Name)
                })
                .Where(item => item.NormalizedName.Length > 0)
                .ToList();

            var bestMatches = candidates.ToDictionary(
                candidate => candidate.Application.Id,
                _ => new List<LaunchBoxMatch>());

            var gamesRead = 0;

            foreach (var game in _reader.ReadGames(
                metadataPath,
                cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                gamesRead++;

                var normalizedGameName = Normalize(game.Name);

                if (normalizedGameName.Length == 0)
                    continue;

                foreach (var candidate in candidates)
                {
                    var score = CalculateSimilarity(
                        candidate.NormalizedName,
                        normalizedGameName);

                    if (score < 0.30)
                        continue;

                    var list = bestMatches[candidate.Application.Id];

                    list.Add(new LaunchBoxMatch
                    {
                        ApplicationId = candidate.Application.Id,
                        Game = game,
                        NameSimilarity = score,
                        IsExactMatch = candidate.NormalizedName == normalizedGameName
                    });

                    list.Sort((a, b) =>
                        b.NameSimilarity.CompareTo(a.NameSimilarity));

                    if (list.Count > 5)
                        list.RemoveAt(5);
                }
            }

            var report = new StringBuilder();

            report.AppendLine("=== DIAGNOSTIC LAUNCHBOX ===");
            report.AppendLine($"Date : {DateTime.Now}");
            report.AppendLine($"Jeux extraits : {gamesRead}");
            report.AppendLine($"Applications : {candidates.Count}");

            foreach (var candidate in candidates)
            {
                report.AppendLine();
                report.AppendLine($"=== {candidate.Application.Name} ===");

                foreach (var match in bestMatches[candidate.Application.Id])
                {
                    report.AppendLine(
                        $"{match.NameSimilarity:P1} | " +
                        $"{match.Game.Name} | " +
                        $"Plateforme : {match.Game.Platform} | " +
                        $"Éditeur : {match.Game.Publisher}");
                }
            }

            var reportPath = Path.Combine(
                Path.GetTempPath(),
                "Lumiz-LaunchBox-Diagnostic.txt");

            File.WriteAllText(reportPath, report.ToString());

            return bestMatches.Values
                .SelectMany(matches => matches)
                .ToList();

        }, cancellationToken);
    }

    private static double CalculateSimilarity(
        string first,
        string second)
    {
        var firstTokens = first.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet();

        var secondTokens = second.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet();

        var common = firstTokens.Intersect(secondTokens).Count();
        var total = firstTokens.Union(secondTokens).Count();

        return total == 0 ? 0 : (double)common / total;
    }

    private static string Normalize(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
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
