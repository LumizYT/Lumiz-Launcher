
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

public class GameRecognitionBatchService
{
    private readonly GameRecognitionService _recognitionService;

    public GameRecognitionBatchService(
        GameRecognitionService recognitionService)
    {
        _recognitionService = recognitionService;
    }

    public async Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeApplicationsAsync(
            IReadOnlyList<GameEntry> applications,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default)
    {
        progress?.Report(
            $"Préparation de l'analyse de {applications.Count} applications...");

        var results = await _recognitionService.RecognizeApplicationsAsync(
            applications,
            cancellationToken,
            progress);

        cancellationToken.ThrowIfCancellationRequested();

        progress?.Report(
            $"Analyse IGDB terminée : {results.Count} applications analysées.");

        return results;
    }
}
