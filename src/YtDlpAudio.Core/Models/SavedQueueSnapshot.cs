namespace YtDlpAudio.Core.Models;

/// <summary>Persisted snapshot of the download queue, used to restore it on the next app start.</summary>
public record SavedQueueSnapshot(
    DateTimeOffset SavedAt,
    IReadOnlyList<SavedQueueItem> Items);

/// <summary>One restorable queue row. Runtime-only fields (progress, speed, eta) are not persisted.</summary>
public record SavedQueueItem(
    string Id,
    string Title,
    string Artist,
    string Url,
    bool IsPlaylist,
    bool IsSelected,
    string OutputFolderName,
    TimeSpan? Duration,
    string? ThumbnailUrl,
    DownloadState State,
    string? ErrorMessage);