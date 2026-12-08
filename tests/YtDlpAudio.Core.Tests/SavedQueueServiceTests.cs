using YtDlpAudio.Core.Models;
using YtDlpAudio.Core.Services;
using YtDlpAudio.Infrastructure.Services;
using Xunit;

namespace YtDlpAudio.Core.Tests;

public class SavedQueueServiceTests : IDisposable
{
    private readonly string _tempDirectory;

    public SavedQueueServiceTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "ytdlpaudio-queue-tests-" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup only.
        }
    }

    private sealed class TempAppPaths : IAppPathsService
    {
        private readonly string _directory;

        public TempAppPaths(string directory) => _directory = directory;

        public bool IsPortable => false;
        public string BaseDataDirectory => _directory;
        public string BinDirectory => Path.Combine(_directory, "bin");
        public string AuthDirectory => Path.Combine(_directory, "auth");
        public string LogsDirectory => Path.Combine(_directory, "logs");
        public string SettingsFilePath => Path.Combine(_directory, "settings.json");
        public string SavedQueueFilePath => Path.Combine(_directory, "saved-queue.json");
        public string DefaultDownloadsDirectory => Path.Combine(_directory, "Downloads");

        public void EnsureDirectories() => Directory.CreateDirectory(_directory);
    }

    private JsonSavedQueueService CreateService() => new(new TempAppPaths(_tempDirectory));

    private static SavedQueueSnapshot CreateSnapshot() => new(
        new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero),
        [
            new SavedQueueItem(
                "id-1",
                "Song One",
                "Artist One",
                "https://www.youtube.com/watch?v=one",
                IsPlaylist: false,
                IsSelected: true,
                "Artist One",
                TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(21),
                "https://example.com/thumb1.jpg",
                DownloadState.Completed,
                ErrorMessage: null),
            new SavedQueueItem(
                "id-2",
                "Some Playlist",
                string.Empty,
                "https://www.youtube.com/playlist?list=x",
                IsPlaylist: true,
                IsSelected: false,
                string.Empty,
                null,
                null,
                DownloadState.Failed,
                "ffmpeg missing")
        ]);

    [Fact]
    public async Task SaveThenLoad_RoundTripsAllFields()
    {
        var service = CreateService();

        await service.SaveAsync(CreateSnapshot());
        var loaded = await service.LoadAsync();

        Assert.NotNull(loaded);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero), loaded.SavedAt);
        Assert.Equal(2, loaded.Items.Count);

        var first = loaded.Items[0];
        Assert.Equal("id-1", first.Id);
        Assert.Equal("Song One", first.Title);
        Assert.Equal("Artist One", first.Artist);
        Assert.Equal("https://www.youtube.com/watch?v=one", first.Url);
        Assert.False(first.IsPlaylist);
        Assert.True(first.IsSelected);
        Assert.Equal("Artist One", first.OutputFolderName);
        Assert.Equal(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(21), first.Duration);
        Assert.Equal("https://example.com/thumb1.jpg", first.ThumbnailUrl);
        Assert.Equal(DownloadState.Completed, first.State);
        Assert.Null(first.ErrorMessage);

        var second = loaded.Items[1];
        Assert.True(second.IsPlaylist);
        Assert.False(second.IsSelected);
        Assert.Null(second.Duration);
        Assert.Null(second.ThumbnailUrl);
        Assert.Equal(DownloadState.Failed, second.State);
        Assert.Equal("ffmpeg missing", second.ErrorMessage);
    }

    [Fact]
    public async Task Save_DoesNotLeaveTempFileBehind()
    {
        var service = CreateService();

        await service.SaveAsync(CreateSnapshot());

        Assert.False(File.Exists(Path.Combine(_tempDirectory, "saved-queue.json.tmp")));
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "saved-queue.json")));
    }

    [Fact]
    public async Task Load_WhenFileMissing_ReturnsNull()
    {
        var service = CreateService();

        Assert.Null(await service.LoadAsync());
    }

    [Fact]
    public async Task Load_WhenFileCorrupt_ReturnsNull()
    {
        var service = CreateService();
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(Path.Combine(_tempDirectory, "saved-queue.json"), "{ not json !!!");

        Assert.Null(await service.LoadAsync());
    }

    [Fact]
    public async Task Load_WhenItemsEmpty_ReturnsNull()
    {
        var service = CreateService();
        await service.SaveAsync(new SavedQueueSnapshot(DateTimeOffset.UtcNow, []));

        Assert.Null(await service.LoadAsync());
    }

    [Fact]
    public async Task Clear_RemovesSavedFile()
    {
        var service = CreateService();
        await service.SaveAsync(CreateSnapshot());

        await service.ClearAsync();

        Assert.False(File.Exists(Path.Combine(_tempDirectory, "saved-queue.json")));
        Assert.Null(await service.LoadAsync());
    }

    [Fact]
    public async Task Clear_WhenNothingSaved_DoesNotThrow()
    {
        var service = CreateService();

        await service.ClearAsync();
    }
}