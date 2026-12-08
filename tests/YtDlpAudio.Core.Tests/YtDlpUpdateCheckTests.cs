using Xunit;
using YtDlpAudio.Infrastructure.Dependencies;

namespace YtDlpAudio.Core.Tests;

public class YtDlpUpdateCheckTests
{
    [Theory]
    [InlineData("2026.08.19", "2026.12.06", true)]   // the regression that broke downloads
    [InlineData("2026.12.06", "2026.12.06", false)]  // already up to date
    [InlineData("2026.12.06", "2026.08.19", false)]  // remote older: never downgrade
    [InlineData("2026.9.1", "2026.12.06", true)]     // unpadded segments still compare numerically
    [InlineData(null, "2026.12.06", false)]
    [InlineData("2026.12.06", null, false)]
    [InlineData("nightly", "garbage", false)]        // unparseable versions: stay silent
    public void IsNewerVersion_ComparesDateStyleVersions(string? local, string? remote, bool expected)
    {
        Assert.Equal(expected, DependencyManager.IsNewerVersion(local, remote));
    }
}