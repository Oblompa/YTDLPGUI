using System.Text.Json;
using Xunit;
using YtDlpAudio.Core.Models;
using YtDlpAudio.Core.Services;
using YtDlpAudio.Infrastructure.Process;
using YtDlpAudio.UI.ViewModels;

namespace YtDlpAudio.Core.Tests;

public class MainViewModelQueueTests
{
    private sealed class TestDependencyManager : IDependencyManager
    {
        public string BinDirectory => Path.GetTempPath();
        public string YtDlpPath => Path.Combine(BinDirectory, "yt-dlp.exe");
        public string FFmpegPath => Path.Combine(BinDirectory, "ffmpeg.exe");
        public string FFprobePath => Path.Combine(BinDirectory, "ffprobe.exe");
        public string DenoPath => Path.Combine(BinDirectory, "deno.exe");

        public Task<DependencyStatus> CheckStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new DependencyStatus(true, "test", true, "test", true, "deno 2.9.7"));

        public Task<bool> ProvisionAllAsync(
            IProgress<ProvisioningProgress>? progress = null,
            CancellationToken ct = default) => Task.FromResult(true);

        public int UpdateCallCount { get; private set; }

        public Task<bool> UpdateYtDlpAsync(
            IProgress<ProvisioningProgress>? progress = null,
            CancellationToken ct = default)
        {
            UpdateCallCount++;
            return Task.FromResult(true);
        }

        public Task<bool> EnsureDenoAsync(
            IProgress<ProvisioningProgress>? progress = null,
            CancellationToken ct = default) => Task.FromResult(true);

        public Task<string?> GetYtDlpVersionAsync(CancellationToken ct = default) =>
            Task.FromResult<string?>("test");

        public YtDlpUpdateCheck? UpdateCheckResult { get; set; }

        public Task<YtDlpUpdateCheck?> CheckYtDlpUpdateAsync(CancellationToken ct = default) =>
            Task.FromResult(UpdateCheckResult);
    }

    private sealed class TestAuthManager : IAuthManager
    {
        public Task<AuthStatus> GetCurrentAuthStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new AuthStatus(false, false, null, DateTimeOffset.UtcNow));

        public Task<string> ExportCookiesToTempFileAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("A guest test should not export cookies.");

        public Task<bool> ValidatePremiumStatusAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task ClearSessionAsync(CancellationToken ct = default) => Task.CompletedTask;
        public string GetWebView2UserDataFolder() => Path.GetTempPath();
    }

    private sealed class TestSearchService : ISearchService
    {
        public int SearchCallCount { get; private set; }
        public string? LastQuery { get; private set; }
        public IReadOnlyList<SearchResultItem> SearchResults { get; set; } = Array.Empty<SearchResultItem>();

        public Task<IReadOnlyList<SearchResultItem>> SearchAsync(
            string query,
            SearchFilterType filter = SearchFilterType.Tracks,
            int maxResults = 20,
            CancellationToken ct = default)
        {
            SearchCallCount++;
            LastQuery = query;
            return Task.FromResult(SearchResults);
        }

        public Task<IReadOnlyList<SearchResultItem>> BrowseAccountPlaylistsAsync(
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SearchResultItem>>(Array.Empty<SearchResultItem>());

        public Task<IReadOnlyList<SearchResultItem>> BrowseYouTubeMusicPlaylistsAsync(
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SearchResultItem>>(Array.Empty<SearchResultItem>());
    }

    private sealed class TestSettingsService : ISettingsService
    {
        public Task<UserSettings> LoadSettingsAsync(CancellationToken ct = default) =>
            Task.FromResult(new UserSettings());

        public Task SaveSettingsAsync(UserSettings settings, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class BlockingRunner : IYtDlpRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<YtDlpResult> ExecuteAsync(
            string arguments,
            IProgress<DownloadProgressUpdate>? progress = null,
            CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new YtDlpResult(false, 1, string.Empty, "Unexpected completion.");
        }

        public Task<JsonElement> QueryMetadataAsync(
            string url,
            string? cookiesFilePath = null,
            bool isFlatPlaylist = true,
            CancellationToken ct = default,
            int? playlistEnd = null) =>
            throw new NotSupportedException();
    }

    private sealed class TestSavedQueueService : ISavedQueueService
    {
        public SavedQueueSnapshot? SnapshotToReturn { get; set; }
        public SavedQueueSnapshot? LastSaved { get; private set; }
        public int SaveCallCount { get; private set; }
        public int ClearCallCount { get; private set; }

        public Task<SavedQueueSnapshot?> LoadAsync(CancellationToken ct = default) =>
            Task.FromResult(SnapshotToReturn);

        public Task SaveAsync(SavedQueueSnapshot snapshot, CancellationToken ct = default)
        {
            LastSaved = snapshot;
            SaveCallCount++;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken ct = default)
        {
            ClearCallCount++;
            return Task.CompletedTask;
        }
    }

    private static MainViewModel CreateViewModel(
        IYtDlpRunner runner,
        TestSearchService? search = null,
        ISavedQueueService? savedQueue = null)
    {
        var dependencies = new TestDependencyManager();
        var auth = new TestAuthManager();
        return new MainViewModel(
            dependencies,
            auth,
            runner,
            search ?? new TestSearchService(),
            new MetadataCleaner(),
            new AudioDownloadService(runner, dependencies),
            new TestSettingsService(),
            savedQueue);
    }

    private static MainViewModel CreateViewModelWithDependencies(TestDependencyManager dependencies) => new(
        dependencies,
        new TestAuthManager(),
        new MockYtDlpRunner(),
        new TestSearchService(),
        new MetadataCleaner(),
        new AudioDownloadService(new MockYtDlpRunner(), dependencies),
        new TestSettingsService());

    [Fact]
    public async Task InitializeAsync_WhenYtDlpUpdateAvailable_UpdatesYtDlpInBackground()
    {
        var dependencies = new TestDependencyManager
        {
            UpdateCheckResult = new YtDlpUpdateCheck(true, "2026.08.19", "2026.12.06")
        };
        var viewModel = CreateViewModelWithDependencies(dependencies);

        await viewModel.InitializeCommand.ExecuteAsync(null);
        await viewModel.StartupUpdateCheckTask;

        Assert.Equal(1, dependencies.UpdateCallCount);
        Assert.Contains("updated", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InitializeAsync_WhenYtDlpUpToDate_DoesNotUpdate()
    {
        var dependencies = new TestDependencyManager
        {
            UpdateCheckResult = new YtDlpUpdateCheck(false, "2026.12.06", "2026.12.06")
        };
        var viewModel = CreateViewModelWithDependencies(dependencies);

        await viewModel.InitializeCommand.ExecuteAsync(null);
        await viewModel.StartupUpdateCheckTask;

        Assert.Equal(0, dependencies.UpdateCallCount);
    }

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static TrackItemViewModel CreateTrack(string title, bool selectedForDownload) => new()
    {
        Title = title,
        Url = "https://www.youtube.com/watch?v=test",
        IsSelected = selectedForDownload,
        State = DownloadState.Queued
    };

    [Fact]
    public void RemoveSelectedQueueTracks_RemovesRowsWithoutChangingDownloadCheckboxes()
    {
        var viewModel = CreateViewModel(new MockYtDlpRunner());
        var selectedRow = CreateTrack("Not selected for download", selectedForDownload: false);
        var remainingRow = CreateTrack("Selected for download", selectedForDownload: true);
        viewModel.QueueTracks.Add(selectedRow);
        viewModel.QueueTracks.Add(remainingRow);

        viewModel.SetSelectedQueueTracks([selectedRow]);
        viewModel.RemoveSelectedQueueTracks();

        Assert.DoesNotContain(selectedRow, viewModel.QueueTracks);
        Assert.Contains(remainingRow, viewModel.QueueTracks);
        Assert.True(remainingRow.IsSelected);
        Assert.False(selectedRow.IsSelected);
        Assert.Empty(viewModel.SelectedQueueTracks);
    }

    [Fact]
    public async Task ClearQueueAsync_RequiresConfirmationAndPreservesQueueWhenDeclined()
    {
        var viewModel = CreateViewModel(new MockYtDlpRunner());
        viewModel.QueueTracks.Add(CreateTrack("First", selectedForDownload: true));
        viewModel.QueueTracks.Add(CreateTrack("Second", selectedForDownload: false));
        int requestedCount = 0;
        bool confirm = false;
        viewModel.RequestClearQueueConfirmation += count =>
        {
            requestedCount = count;
            return Task.FromResult(confirm);
        };

        await viewModel.ClearQueueAsync();
        Assert.Equal(2, requestedCount);
        Assert.Equal(2, viewModel.QueueTracks.Count);

        confirm = true;
        await viewModel.ClearQueueAsync();
        Assert.Empty(viewModel.QueueTracks);
    }

    [Fact]
    public void ClearCompletedQueueTracks_RemovesOnlyCompletedRows()
    {
        var viewModel = CreateViewModel(new MockYtDlpRunner());
        var completed = CreateTrack("Completed", selectedForDownload: true);
        completed.State = DownloadState.Completed;
        var failed = CreateTrack("Failed", selectedForDownload: true);
        failed.State = DownloadState.Failed;
        var queued = CreateTrack("Queued", selectedForDownload: false);
        viewModel.QueueTracks.Add(completed);
        viewModel.QueueTracks.Add(failed);
        viewModel.QueueTracks.Add(queued);
        viewModel.SetSelectedQueueTracks([completed, failed]);

        viewModel.ClearCompletedQueueTracks();

        Assert.DoesNotContain(completed, viewModel.QueueTracks);
        Assert.Contains(failed, viewModel.QueueTracks);
        Assert.Contains(queued, viewModel.QueueTracks);
        Assert.DoesNotContain(completed, viewModel.SelectedQueueTracks);
        Assert.Contains("Cleared 1 completed", viewModel.StatusMessage);
    }

    [Fact]
    public async Task SubmitInputAsync_SearchesNonUrlInput()
    {
        var searchService = new TestSearchService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), searchService);
        viewModel.InputText = "  Iron Maiden  ";

        await viewModel.SubmitInputAsync();

        Assert.Equal(1, searchService.SearchCallCount);
        Assert.Equal("Iron Maiden", searchService.LastQuery);
        Assert.Equal(0, viewModel.SelectedTabIndex);
    }

    [Fact]
    public async Task DownloadSelectedAsync_AppendsTimingSummaryAfterProcessingQueue()
    {
        var viewModel = CreateViewModel(new MockYtDlpRunner());
        string outputDirectory = Path.Combine(Path.GetTempPath(), $"ytdlp_timing_test_{Guid.NewGuid():N}");
        viewModel.OutputDirectory = outputDirectory;
        viewModel.QueueTracks.Add(CreateTrack("Timing test", selectedForDownload: true));

        try
        {
            await viewModel.DownloadSelectedAsync();

            Assert.Contains("Time:", viewModel.StatusMessage);
            Assert.Contains("transfer", viewModel.StatusMessage);
            Assert.Equal(DownloadState.Completed, Assert.Single(viewModel.QueueTracks).State);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RemoveSelectedQueueTracks_RequiresCancelBeforeChangingQueueDuringDownload()
    {
        var runner = new BlockingRunner();
        var viewModel = CreateViewModel(runner);
        string outputDirectory = Path.Combine(Path.GetTempPath(), $"ytdlp_queue_test_{Guid.NewGuid():N}");
        viewModel.OutputDirectory = outputDirectory;
        var track = CreateTrack("Active track", selectedForDownload: true);
        viewModel.QueueTracks.Add(track);

        try
        {
            Task downloadTask = viewModel.DownloadSelectedAsync();
            await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            viewModel.SetSelectedQueueTracks([track]);

            viewModel.RemoveSelectedQueueTracks();

            Assert.Contains(track, viewModel.QueueTracks);
            Assert.Contains("Cancel the current download batch", viewModel.StatusMessage);

            viewModel.CancelDownloads();
            await downloadTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(DownloadState.Cancelled, track.State);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SearchPlaylistTracks_AreLoadedOnlyAfterExpandingThatPlaylist()
    {
        var requestedUrls = new List<string>();
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (url, _, _, _) =>
            {
                requestedUrls.Add(url);
                return Task.FromResult(ParseJson("""
                    {
                      "entries": [
                        { "id": "available", "title": "Available Song", "uploader": "Artist" },
                        { "id": "missing", "title": "Video unavailable", "is_unavailable": true }
                      ]
                    }
                    """));
            }
        };
        var viewModel = CreateViewModel(runner);
        var selectedPlaylist = new SearchResultItemViewModel(new SearchResultItem(
            "playlist-1", "First Playlist", "Owner", null, 2, null,
            "https://www.youtube.com/playlist?list=playlist-1", SearchResultType.Playlist));
        viewModel.SearchResults.Add(selectedPlaylist);
        viewModel.SearchResults.Add(new SearchResultItemViewModel(new SearchResultItem(
            "playlist-2", "Second Playlist", "Owner", null, 2, null,
            "https://www.youtube.com/playlist?list=playlist-2", SearchResultType.Playlist)));

        Assert.Empty(requestedUrls);
        Assert.Empty(selectedPlaylist.PlaylistTracks);

        await viewModel.ToggleSearchResultPlaylistExpansionAsync(selectedPlaylist);

        Assert.Equal(new[] { "https://www.youtube.com/playlist?list=playlist-1" }, requestedUrls);
        var track = Assert.Single(selectedPlaylist.PlaylistTracks);
        Assert.Equal("available", track.Id);
        Assert.Equal("Loaded 1 available track(s).", selectedPlaylist.PlaylistTracksStatus);
    }

    [Fact]
    public async Task ExpandPlaylistAsync_PreservesQueueRowWhenMetadataFetchFails()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) =>
                throw new InvalidOperationException("Playlist metadata unavailable.")
        };
        var viewModel = CreateViewModel(runner);
        var playlist = CreateTrack("Unavailable playlist", selectedForDownload: true);
        playlist.IsPlaylist = true;
        viewModel.QueueTracks.Add(playlist);

        await viewModel.ExpandPlaylistAsync(playlist);

        Assert.Same(playlist, Assert.Single(viewModel.QueueTracks));
        Assert.Contains("Failed to expand playlist", viewModel.StatusMessage);
    }

    [Fact]
    public async Task ExpandPlaylistAsync_AssignsPlaylistNameAsDownloadFolder()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
                {
                  "entries": [
                    { "id": "track-id", "title": "Song", "uploader": "Artist" }
                  ]
                }
                """))
        };
        var viewModel = CreateViewModel(runner);
        var playlist = CreateTrack("My Playlist", selectedForDownload: true);
        playlist.IsPlaylist = true;
        viewModel.QueueTracks.Add(playlist);

        await viewModel.ExpandPlaylistAsync(playlist);

        var track = Assert.Single(viewModel.QueueTracks);
        Assert.Equal("track-id", track.Id);
        Assert.Equal("My Playlist", track.OutputFolderName);
    }

    [Fact]
    public async Task AddSearchResultToQueueAsync_SkipsUnavailablePlaylistEntries()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
                {
                  "entries": [
                    { "id": "available", "title": "Available Song", "uploader": "Artist" },
                    { "id": "missing", "title": "Video unavailable", "is_unavailable": true },
                    { "title": "Missing ID" }
                  ],
                  "title": "Selected Playlist"
                }
                """))
        };
        var viewModel = CreateViewModel(runner);
        var playlist = new SearchResultItemViewModel(new SearchResultItem(
            "playlist", "Playlist", "Owner", null, 3, null,
            "https://www.youtube.com/playlist?list=playlist", SearchResultType.Playlist));

        await viewModel.AddSearchResultToQueueAsync(playlist);

        var queuedTrack = Assert.Single(viewModel.QueueTracks);
        Assert.Equal("available", queuedTrack.Id);
        Assert.Equal("Available Song", queuedTrack.Title);
        Assert.Equal("Selected Playlist", queuedTrack.OutputFolderName);
    }

    [Fact]
    public async Task AddSearchResultToQueueAsync_NormalizesEntryUrlsToYouTubeMusic()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
                {
                  "entries": [
                    { "id": "track1", "title": "Track One", "uploader": "Artist One",
                      "url": "https://www.youtube.com/watch?v=track1" },
                    { "id": "track2", "title": "Track Two", "uploader": "Artist Two" }
                  ],
                  "title": "Mixed Playlist"
                }
                """))
        };
        var viewModel = CreateViewModel(runner);
        var playlist = new SearchResultItemViewModel(new SearchResultItem(
            "playlist", "Playlist", "Owner", null, 2, null,
            "https://www.youtube.com/playlist?list=playlist", SearchResultType.Playlist));

        await viewModel.AddSearchResultToQueueAsync(playlist);

        Assert.Equal(2, viewModel.QueueTracks.Count);
        Assert.Equal("https://music.youtube.com/watch?v=track1", viewModel.QueueTracks[0].Url);
        Assert.Equal("https://music.youtube.com/watch?v=track2", viewModel.QueueTracks[1].Url);
    }

    [Fact]
    public async Task SubmitInputAsync_QueuesSingleTrackMetadataForYouTubeMusicUrl()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
                { "id": "video-id", "title": "Single Song", "uploader": "Artist" }
                """))
        };
        var viewModel = CreateViewModel(runner);
        viewModel.InputText = "https://music.youtube.com/watch?v=video-id";

        await viewModel.SubmitInputAsync();

        var track = Assert.Single(viewModel.QueueTracks);
        Assert.Equal("video-id", track.Id);
        Assert.Equal("Single Song", track.Title);
        Assert.Equal("Artist", track.OutputFolderName);
    }

    private static SavedQueueSnapshot CreateSavedSnapshot(params SavedQueueItem[] items) =>
        new(DateTimeOffset.UtcNow, items);

    private static SavedQueueItem CreateSavedItem(
        string id,
        DownloadState state,
        bool isSelected = true,
        string title = "Saved Song") => new(
        id,
        title,
        "Saved Artist",
        $"https://www.youtube.com/watch?v={id}",
        IsPlaylist: false,
        IsSelected: isSelected,
        "Saved Artist",
        TimeSpan.FromSeconds(90),
        null,
        state,
        null);

    [Fact]
    public async Task InitializeAsync_WithSavedQueue_RestoresRowsPreservingStates()
    {
        var savedQueue = new TestSavedQueueService
        {
            SnapshotToReturn = CreateSavedSnapshot(
                CreateSavedItem("a", DownloadState.Queued),
                CreateSavedItem("b", DownloadState.Completed),
                CreateSavedItem("c", DownloadState.Failed, isSelected: false))
        };
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);

        await viewModel.InitializeCommand.ExecuteAsync(null);

        Assert.Equal(3, viewModel.QueueTracks.Count);
        Assert.Equal(DownloadState.Queued, viewModel.QueueTracks[0].State);
        Assert.Equal(DownloadState.Completed, viewModel.QueueTracks[1].State);
        Assert.Equal(DownloadState.Failed, viewModel.QueueTracks[2].State);
        Assert.False(viewModel.QueueTracks[2].IsSelected);
        Assert.Equal("Saved Song", viewModel.QueueTracks[0].Title);
        Assert.Contains("Restored", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
        // Restoring must not immediately trigger an autosave of the same data.
        Assert.Equal(0, savedQueue.SaveCallCount);
    }

    [Fact]
    public async Task InitializeAsync_WithoutSavedQueue_KeepsQueueEmpty()
    {
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: new TestSavedQueueService());

        await viewModel.InitializeCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.QueueTracks);
    }

    [Fact]
    public async Task PrepareForCloseAsync_WhenQueueEmpty_ClearsSavedSnapshotAndAllowsClose()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.True(proceed);
        Assert.Equal(1, savedQueue.ClearCallCount);
        Assert.Null(savedQueue.LastSaved);
    }

    [Fact]
    public async Task PrepareForCloseAsync_WhenAllCompleted_ClearsSavedSnapshotAndAllowsClose()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);
        var completedTrack = CreateTrack("Done one", selectedForDownload: true);
        completedTrack.State = DownloadState.Completed;
        viewModel.QueueTracks.Add(completedTrack);

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.True(proceed);
        Assert.Equal(1, savedQueue.ClearCallCount);
    }

    [Fact]
    public async Task PrepareForCloseAsync_WithoutPromptHandler_SavesSnapshotByDefault()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);
        viewModel.QueueTracks.Add(CreateTrack("Pending", selectedForDownload: true));

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.True(proceed);
        Assert.NotNull(savedQueue.LastSaved);
        Assert.Single(savedQueue.LastSaved.Items);
        Assert.Equal(0, savedQueue.ClearCallCount);
    }

    [Fact]
    public async Task PrepareForCloseAsync_UserCancels_DoesNotSaveAndBlocksClose()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);
        viewModel.QueueTracks.Add(CreateTrack("Pending", selectedForDownload: true));
        viewModel.RequestQueueSaveOnCloseConfirmation += (_, _) =>
            Task.FromResult(QueueSavePromptResult.Cancel);

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.False(proceed);
        Assert.Null(savedQueue.LastSaved);
        Assert.Equal(0, savedQueue.ClearCallCount);
    }

    [Fact]
    public async Task PrepareForCloseAsync_UserDiscards_ClearsSnapshot()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);
        viewModel.QueueTracks.Add(CreateTrack("Pending", selectedForDownload: true));
        viewModel.RequestQueueSaveOnCloseConfirmation += (_, _) =>
            Task.FromResult(QueueSavePromptResult.Discard);

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.True(proceed);
        Assert.Equal(1, savedQueue.ClearCallCount);
        Assert.Null(savedQueue.LastSaved);
    }

    [Fact]
    public async Task PrepareForCloseAsync_SavesSnapshotWithPromptCountsAndActiveStatesNormalized()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);
        viewModel.QueueTracks.Add(CreateTrack("Pending", selectedForDownload: true));
        viewModel.QueueTracks.Add(new TrackItemViewModel
        {
            Title = "Busy",
            Url = "https://www.youtube.com/watch?v=busy",
            State = DownloadState.Downloading
        });

        int? askedUnfinishedCount = null;
        viewModel.RequestQueueSaveOnCloseConfirmation += (count, _) =>
        {
            askedUnfinishedCount = count;
            return Task.FromResult(QueueSavePromptResult.Save);
        };

        bool proceed = await viewModel.PrepareForCloseAsync();

        Assert.True(proceed);
        Assert.Equal(2, askedUnfinishedCount);
        Assert.NotNull(savedQueue.LastSaved);
        Assert.Equal(2, savedQueue.LastSaved.Items.Count);
        // An in-flight download cannot be resumed; it must be saved as Queued.
        Assert.Contains(savedQueue.LastSaved.Items, i => i.State == DownloadState.Queued);
        Assert.DoesNotContain(savedQueue.LastSaved.Items,
            i => i.State is DownloadState.Downloading or DownloadState.Analyzing);
    }

    [Fact]
    public async Task QueueMutation_SchedulesDebouncedAutosave()
    {
        var savedQueue = new TestSavedQueueService();
        var viewModel = CreateViewModel(new MockYtDlpRunner(), savedQueue: savedQueue);

        viewModel.QueueTracks.Add(CreateTrack("Autosaved", selectedForDownload: true));
        await Task.Delay(MainViewModel.AutosaveDebounceMilliseconds + 500);

        Assert.True(savedQueue.SaveCallCount >= 1);
        Assert.NotNull(savedQueue.LastSaved);
        Assert.Single(savedQueue.LastSaved.Items);
    }

    [Fact]
    public async Task SubmitInputAsync_RejectsDirectYouTubeVideoUrl()
    {
        bool metadataQueried = false;
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) =>
            {
                metadataQueried = true;
                return Task.FromResult(ParseJson(
                    """{ "id": "video-id", "title": "Video", "uploader": "Channel" }"""));
            }
        };
        var viewModel = CreateViewModel(runner);
        viewModel.InputText = "https://www.youtube.com/watch?v=video-id";

        await viewModel.SubmitInputAsync();

        Assert.Empty(viewModel.QueueTracks);
        Assert.False(metadataQueried);
        Assert.Contains("YouTube video links are not queued", viewModel.StatusMessage);
    }
}
