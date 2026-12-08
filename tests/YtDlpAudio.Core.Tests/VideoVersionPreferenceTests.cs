using System.Text.Json;
using Xunit;
using YtDlpAudio.Core.Models;
using YtDlpAudio.Core.Services;
using YtDlpAudio.Infrastructure.Process;

namespace YtDlpAudio.Core.Tests;

public class VideoVersionPreferenceTests
{
    [Theory]
    [InlineData("Song Title (Official Video)", true)]
    [InlineData("Song Title (Official Music Video)", true)]
    [InlineData("Song Title [Official Video]", true)]
    [InlineData("Some Song - Official Video", true)]
    [InlineData("Some Song (Music Video)", true)]
    [InlineData("Some Song - MV", true)]
    [InlineData("Some Song (Full Video)", true)]
    [InlineData("Some Song (Video Clip)", true)]
    [InlineData("Some Song Official Video 4K", true)]
    [InlineData("Some Song", false)]
    [InlineData("Some Song (Official Audio)", false)]
    [InlineData("Some Song (Lyrics)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsVideoVersion_DetectsVideoUploadMarkers(string? title, bool expected)
    {
        Assert.Equal(expected, VideoVersionDetector.IsVideoVersion(title));
    }

    [Fact]
    public async Task SearchAsync_SortsVideoVersionsToBottomAndKeepsOrder()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
            {
                "entries": [
                    { "id": "v1", "title": "Song One (Official Video)", "uploader": "Artist A", "duration": 200.0 },
                    { "id": "a1", "title": "Song Two", "uploader": "Artist B - Topic", "duration": 210.0 },
                    { "id": "v2", "title": "Song Three (Official Music Video)", "uploader": "Artist C", "duration": 220.0 },
                    { "id": "a2", "title": "Song Four", "uploader": "Artist D - Topic", "duration": 230.0 }
                ]
            }
            """))
        };
        var searchService = new SearchService(runner, authManager: null);

        var results = await searchService.SearchAsync("mixed");

        Assert.Equal(4, results.Count);
        // Audio-oriented entries first, in their original relative order.
        Assert.Equal("a1", results[0].Id);
        Assert.Equal("a2", results[1].Id);
        // Video versions last, still in original order, and flagged.
        Assert.Equal("v1", results[2].Id);
        Assert.Equal("v2", results[3].Id);
        Assert.False(results[0].IsVideoVersion);
        Assert.False(results[1].IsVideoVersion);
        Assert.True(results[2].IsVideoVersion);
        Assert.True(results[3].IsVideoVersion);
        // All YT Music search results still use music.youtube.com URLs.
        Assert.All(results, r => Assert.StartsWith("https://music.youtube.com/watch?v=", r.Url));
    }

    [Fact]
    public async Task SearchAsync_PlaylistResultsAreNotAffected()
    {
        var runner = new MockYtDlpRunner
        {
            QueryMetadataHandler = (_, _, _, _) => Task.FromResult(ParseJson("""
            {
                "entries": [
                    { "id": "p1", "title": "Best Of (Official Video) Mix", "uploader": "Channel", "playlist_count": 12 }
                ]
            }
            """))
        };
        var searchService = new SearchService(runner, authManager: null);

        var results = await searchService.SearchAsync("mix", SearchFilterType.Playlists);

        var single = Assert.Single(results);
        Assert.Equal(SearchResultType.Playlist, single.ResultType);
        Assert.False(single.IsVideoVersion);
    }

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}