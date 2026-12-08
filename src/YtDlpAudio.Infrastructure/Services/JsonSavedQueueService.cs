using System.Text.Json;
using YtDlpAudio.Core.Models;
using YtDlpAudio.Core.Services;

namespace YtDlpAudio.Infrastructure.Services;

public class JsonSavedQueueService : ISavedQueueService
{
    private readonly IAppPathsService _appPaths;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public JsonSavedQueueService(IAppPathsService appPaths)
    {
        _appPaths = appPaths;
    }

    public async Task<SavedQueueSnapshot?> LoadAsync(CancellationToken ct = default)
    {
        string path = _appPaths.SavedQueueFilePath;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var snapshot = await JsonSerializer.DeserializeAsync<SavedQueueSnapshot>(stream, JsonOptions, ct);
            if (snapshot is null || snapshot.Items.Count == 0)
            {
                return null;
            }

            return snapshot;
        }
        catch
        {
            // Corrupt or unreadable file must never block startup.
            return null;
        }
    }

    public async Task SaveAsync(SavedQueueSnapshot snapshot, CancellationToken ct = default)
    {
        string path = _appPaths.SavedQueueFilePath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = path + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, ct);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        string path = _appPaths.SavedQueueFilePath;
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }
}