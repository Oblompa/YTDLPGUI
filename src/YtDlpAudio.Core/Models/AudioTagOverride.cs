namespace YtDlpAudio.Core.Models;

/// <summary>
/// Preferred (YouTube Music) title/artist used to overwrite the video-derived
/// ID3 tags after a download finishes.
/// </summary>
public record AudioTagOverride(string Title, string? Artist);