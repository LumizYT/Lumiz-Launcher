using LumizLauncher.Core.Data;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>Cache de métadonnées externe, stocké dans lumiz.db.</summary>
public interface IMetadataCache
{
    string? Get(string provider, string key);
    void Set(string provider, string key, string payloadJson, TimeSpan ttl);
}

public sealed class DatabaseMetadataCache : IMetadataCache
{
    private readonly LumizDatabase _database;
    public DatabaseMetadataCache(LumizDatabase database) => _database = database;
    public string? Get(string provider, string key) => _database.GetMetadataCache(provider, key);
    public void Set(string provider, string key, string payloadJson, TimeSpan ttl) =>
        _database.SetMetadataCache(provider, key, payloadJson, ttl);
}

public sealed class NullMetadataCache : IMetadataCache
{
    public string? Get(string provider, string key) => null;
    public void Set(string provider, string key, string payloadJson, TimeSpan ttl) { }
}
