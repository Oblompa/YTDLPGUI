using System.Text.RegularExpressions;

namespace YtDlpAudio.Core.Services;

/// <summary>
/// Detects search results that point at a video upload (for example
/// "Song Title (Official Video)") instead of an audio-oriented YouTube Music
/// entry. Video uploads sometimes carry intro chatter or clip audio that the
/// plain track version does not have.
/// </summary>
public static partial class VideoVersionDetector
{
    [GeneratedRegex(
        @"[\[(](official\s+)?(music\s+)?(audio[\s-]*)?video[\])]|official\s+(music\s+)?video|full\s+video|\bmv\b|video\s+clip",
        RegexOptions.IgnoreCase)]
    private static partial Regex VideoVersionPattern { get; }

    public static bool IsVideoVersion(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return VideoVersionPattern.IsMatch(title);
    }
}