using System.IO;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>
/// Fabrique des services de métadonnées (v0.9.8). Clés : configuration
/// intégrée Paramètres (DPAPI CurrentUser, dossier de la saveur)
/// d'abord, anciens user secrets des deux saveurs en repli — la
/// confusion de coffres du 24/12 ne bloque plus la reconnaissance.
/// Les services relisent le magasin partagé à chaque usage : une
/// sauvegarde Paramètres s'applique sans redémarrage, surveillance
/// d'arrière-plan comprise.
/// </summary>
public static class GameMetadataServices
{
    private static readonly Lazy<ApiCredentialsStore> SharedStore = new(() =>
        new ApiCredentialsStore(LumizDatabase.DefaultRootDirectory));

    /// <summary>Magasin partagé des clés (Paramètres + scans).</summary>
    public static ApiCredentialsStore CredentialsStore => SharedStore.Value;

    /// <summary>Clés effectives actuelles (intégré + repli user secrets).</summary>
    public static ApiCredentials CurrentCredentials() =>
        CredentialsStore.Load();

    /// <summary>
    /// Enregistre les clés saisies dans Paramètres (nettoyées,
    /// chiffrées DPAPI) et invalide les caches négatifs IGDB et
    /// SteamGridDB : candidats conservés et jaquettes manquantes
    /// seront retentés au prochain scan, sans redémarrage.
    /// </summary>
    public static ApiCredentials SaveCredentials(ApiCredentials credentials)
    {
        ApiCredentials saved = CredentialsStore.Save(credentials);
        InvalidateNegativeCaches();
        return saved;
    }

    /// <summary>Invalidation des réponses négatives en cache.</summary>
    public static void InvalidateNegativeCaches()
    {
        try
        {
            var cache = new DatabaseMetadataCache(LumizDatabase.Shared);
            cache.ClearNegative("igdb");
            cache.ClearNegative("steamgriddb");
        }
        catch (Exception)
        {
            // Base indisponible : les clés sont quand même sauvées,
            // le cache négatif expirera de lui-même.
        }
    }

    public static IgdbApiService CreateIgdbService() =>
        new(() =>
        {
            ApiCredentials c = CurrentCredentials();
            return new IgdbOptions(c.IgdbClientId, c.IgdbClientSecret);
        }, cache: new DatabaseMetadataCache(LumizDatabase.Shared));

    public static SteamGridDbApiService CreateSteamGridDbService()
    {
        string covers = Path.Combine(
            LumizDatabase.DefaultRootDirectory, "GamingHub", "Covers");
        return new SteamGridDbApiService(
            () => new SteamGridDbOptions(
                CurrentCredentials().SteamGridDbApiKey),
            covers,
            cache: new DatabaseMetadataCache(LumizDatabase.Shared));
    }

    /// <summary>Dossier des jaquettes locales (Covers).</summary>
    public static string CoversDirectory => Path.Combine(
        LumizDatabase.DefaultRootDirectory, "GamingHub", "Covers");

    /// <summary>Cache jaquettes IGDB → SteamGridDB (recherche auto v0.9.9).</summary>
    public static CoverCacheService CreateCoverCacheService() =>
        new(CoversDirectory, CreateSteamGridDbService());

    public static GameRecognitionService CreateRecognitionService()
    {
        var igdb = CreateIgdbService();
        var steamGridDb = CreateSteamGridDbService();
        string covers = Path.Combine(
            LumizDatabase.DefaultRootDirectory, "GamingHub", "Covers");
        // Jaquette IGDB d'abord, repli SteamGridDB (v0.8.3).
        var coverCache = new CoverCacheService(covers, steamGridDb);
        return new GameRecognitionService(igdb, steamGridDb, coverCache);
    }
}
