using LumizLauncher.Core.Data;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>Cache de métadonnées externe, stocké dans la base locale.</summary>
public interface IMetadataCache
{
    string? Get(string provider, string key);
    void Set(string provider, string key, string payloadJson, TimeSpan ttl);

    /// <summary>
    /// Invalide les réponses négatives (« [] » IGDB, « {} »
    /// SteamGridDB) d'un fournisseur (v0.9.8) : après un changement
    /// ou un test de clé réussi, les candidats/jaquettes manquantes
    /// sont retentés au lieu de rester bloqués 30 jours. Les
    /// réponses positives sont conservées.
    /// </summary>
    void ClearNegative(string provider);
}

public sealed class DatabaseMetadataCache : IMetadataCache
{
    private readonly LumizDatabase _database;
    public DatabaseMetadataCache(LumizDatabase database) => _database = database;
    public string? Get(string provider, string key) => _database.GetMetadataCache(provider, key);
    public void Set(string provider, string key, string payloadJson, TimeSpan ttl) =>
        _database.SetMetadataCache(provider, key, payloadJson, ttl);
    public void ClearNegative(string provider) =>
        _database.ClearNegativeMetadataCache(provider);
}

public sealed class NullMetadataCache : IMetadataCache
{
    public string? Get(string provider, string key) => null;
    public void Set(string provider, string key, string payloadJson, TimeSpan ttl) { }
    public void ClearNegative(string provider) { }
}
