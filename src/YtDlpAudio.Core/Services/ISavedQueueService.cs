using YtDlpAudio.Core.Models;

namespace YtDlpAudio.Core.Services;

/// <summary>Persists the download queue snapshot across sessions (crash safety + restore on start).</summary>
public interface ISavedQueueService
{
    /// <summary>Loads the saved snapshot, or returns null when absent or unreadable/corrupt.</summary>
    Task<SavedQueueSnapshot?> LoadAsync(CancellationToken ct = default);

    Task SaveAsync(SavedQueueSnapshot snapshot, CancellationToken ct = default);

    /// <summary>Removes any saved snapshot (queue fully completed or user declined to save).</summary>
    Task ClearAsync(CancellationToken ct = default);
}