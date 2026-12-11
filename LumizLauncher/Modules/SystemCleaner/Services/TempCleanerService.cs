using System.IO;

namespace LumizLauncher.Modules.SystemCleaner.Services;

public sealed class TempCleanerService
{
    private readonly string _temporaryDirectory = Path.GetTempPath();
    private static readonly TimeSpan MinimumAge = TimeSpan.FromDays(7);

    public (int Count, long Bytes) Preview()
    {
        int count = 0;
        long bytes = 0;
        foreach (var file in EnumerateCandidates())
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || DateTime.UtcNow - info.LastWriteTimeUtc < MinimumAge)
                    continue;
                count++;
                bytes += info.Length;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return (count, bytes);
    }

    public (int Deleted, int Skipped, long BytesFreed) Clean()
    {
        int deleted = 0;
        int skipped = 0;
        long freed = 0;

        foreach (var file in EnumerateCandidates())
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || DateTime.UtcNow - info.LastWriteTimeUtc < MinimumAge)
                    continue;

                long size = info.Length;
                File.Delete(file);
                if (!File.Exists(file))
                {
                    deleted++;
                    freed += size;
                }
                else skipped++;
            }
            catch (IOException) { skipped++; }
            catch (UnauthorizedAccessException) { skipped++; }
        }

        return (deleted, skipped, freed);
    }

    private IEnumerable<string> EnumerateCandidates()
    {
        if (!Directory.Exists(_temporaryDirectory))
            return Array.Empty<string>();

        try
        {
            return Directory.EnumerateFiles(_temporaryDirectory, "*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
