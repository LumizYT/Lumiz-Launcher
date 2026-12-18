using System.IO;
using Microsoft.Extensions.Configuration;
using LumizLauncher.Core.Data;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>
/// Fabrique des services de métadonnées. Les clés viennent uniquement des
/// user secrets : Igdb:ClientId, Igdb:ClientSecret, SteamGridDb:ApiKey.
/// </summary>
public static class GameMetadataServices
{
    public static GameRecognitionService CreateRecognitionService()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddUserSecrets<IgdbApiService>()
            .Build();
        var cache = new DatabaseMetadataCache(LumizDatabase.Shared);
        var igdb = new IgdbApiService(
            new IgdbOptions(configuration["Igdb:ClientId"], configuration["Igdb:ClientSecret"]),
            cache: cache);
        string covers = Path.Combine(LumizDatabase.DefaultRootDirectory, "GamingHub", "Covers");
        var steamGridDb = new SteamGridDbApiService(
            new SteamGridDbOptions(configuration["SteamGridDb:ApiKey"]),
            covers, cache: cache);
        return new GameRecognitionService(igdb, steamGridDb);
    }
}
