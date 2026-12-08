using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using YtDlpAudio.Core.Services;

namespace YtDlpAudio.Infrastructure.Dependencies;

public class DependencyManager : IDependencyManager
{
    private const string YtDlpDownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private const string YtDlpChecksumUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS";
    private const string FFmpegDownloadUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";
    private const string DenoDownloadUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";
    private const string YtDlpLatestReleaseApiUrl = "https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest";
    private static readonly Version MinimumDenoVersion = new(2, 3, 0);

    private readonly HttpClient _httpClient;

    public string BinDirectory { get; }
    public string YtDlpPath => Path.Combine(BinDirectory, "yt-dlp.exe");
    public string FFmpegPath => Path.Combine(BinDirectory, "ffmpeg.exe");
    public string FFprobePath => Path.Combine(BinDirectory, "ffprobe.exe");
    public string DenoPath => Path.Combine(BinDirectory, "deno.exe");

    public DependencyManager(IAppPathsService appPaths, HttpClient? httpClient = null)
        : this(appPaths.BinDirectory, httpClient)
    {
    }

    public DependencyManager(string? customBinDir = null, HttpClient? httpClient = null)
    {
        BinDirectory = customBinDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YtDlpAudio",
            "bin"
        );
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public async Task<DependencyStatus> CheckStatusAsync(CancellationToken ct = default)
    {
        bool ytDlpExists = File.Exists(YtDlpPath);
        bool ffmpegExists = File.Exists(FFmpegPath);
        string? denoVersion = await GetDenoVersionAsync(ct);
        bool denoExists = IsSupportedDenoVersion(denoVersion);

        string? ytDlpVersion = null;
        if (ytDlpExists)
        {
            ytDlpVersion = await GetYtDlpVersionAsync(ct);
            if (string.IsNullOrWhiteSpace(ytDlpVersion))
            {
                ytDlpExists = false;
            }
        }

        string? ffmpegVersion = null;
        if (ffmpegExists)
        {
            ffmpegVersion = await GetFFmpegVersionAsync(ct);
            if (string.IsNullOrWhiteSpace(ffmpegVersion))
            {
                ffmpegExists = false;
            }
        }

        return new DependencyStatus(ytDlpExists, ytDlpVersion, ffmpegExists, ffmpegVersion, denoExists, denoVersion);
    }

    public async Task<bool> ProvisionAllAsync(IProgress<ProvisioningProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(BinDirectory);

        // 1. Download yt-dlp
        progress?.Report(new ProvisioningProgress("Downloading yt-dlp...", 0, 0, null));
        await DownloadYtDlpInternalAsync(progress, ct);

        // 2. Install Deno for YouTube JavaScript challenge solving
        await EnsureDenoAsync(progress, ct);

        // 3. Download & Extract FFmpeg
        progress?.Report(new ProvisioningProgress("Downloading FFmpeg package...", 55, 0, null));
        await DownloadAndExtractFFmpegInternalAsync(progress, ct);

        progress?.Report(new ProvisioningProgress("Verifying installations...", 95, 0, null));
        var status = await CheckStatusAsync(ct);
        progress?.Report(new ProvisioningProgress(status.AllReady ? "Ready" : "Verification Failed", 100, 0, null));

        return status.AllReady;
    }

    public async Task<bool> UpdateYtDlpAsync(IProgress<ProvisioningProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(BinDirectory);
        progress?.Report(new ProvisioningProgress("Checking yt-dlp updates...", 0, 0, null));
        await DownloadYtDlpInternalAsync(progress, ct);
        string? version = await GetYtDlpVersionAsync(ct);
        bool denoReady = await EnsureDenoAsync(progress, ct);
        return !string.IsNullOrWhiteSpace(version) && denoReady;
    }

    public async Task<bool> EnsureDenoAsync(
        IProgress<ProvisioningProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(BinDirectory);
        string? version = await GetDenoVersionAsync(ct);
        if (IsSupportedDenoVersion(version))
        {
            return true;
        }

        progress?.Report(new ProvisioningProgress("Downloading Deno JavaScript runtime...", 45, 0, null));
        await DownloadAndExtractDenoInternalAsync(progress, ct);
        version = await GetDenoVersionAsync(ct);
        return IsSupportedDenoVersion(version);
    }

    private async Task<string?> GetDenoVersionAsync(CancellationToken ct)
    {
        if (!File.Exists(DenoPath))
        {
            return null;
        }

        return await ExecuteVersionCommandAsync(DenoPath, "--version", ct);
    }

    private static bool IsSupportedDenoVersion(string? versionText)
    {
        if (string.IsNullOrWhiteSpace(versionText))
        {
            return false;
        }

        var match = System.Text.RegularExpressions.Regex.Match(versionText, @"\d+\.\d+\.\d+");
        return match.Success &&
               Version.TryParse(match.Value, out var version) &&
               version >= MinimumDenoVersion;
    }

    public async Task<string?> GetYtDlpVersionAsync(CancellationToken ct = default)
    {
        if (!File.Exists(YtDlpPath)) return null;
        return await ExecuteVersionCommandAsync(YtDlpPath, "--version", ct);
    }

    public async Task<YtDlpUpdateCheck?> CheckYtDlpUpdateAsync(CancellationToken ct = default)
    {
        string? localVersion = await GetYtDlpVersionAsync(ct);
        if (string.IsNullOrWhiteSpace(localVersion))
        {
            return null; // Nothing installed yet; provisioning handles first download.
        }

        string? latestVersion = await GetLatestYtDlpReleaseVersionAsync(ct);
        if (string.IsNullOrWhiteSpace(latestVersion))
        {
            return null; // Network/API unavailable; stay silent rather than nag.
        }

        return new YtDlpUpdateCheck(IsNewerVersion(localVersion, latestVersion), localVersion, latestVersion);
    }

    /// <summary>
    /// Compares date-style yt-dlp versions (e.g. "2026.12.06"). Returns true when
    /// <paramref name="remote"/> is strictly newer than <paramref name="local"/>.
    /// </summary>
    public static bool IsNewerVersion(string? local, string? remote)
    {
        if (string.IsNullOrWhiteSpace(local) || string.IsNullOrWhiteSpace(remote))
        {
            return false;
        }

        if (Version.TryParse(local.Trim(), out var localVersion) && Version.TryParse(remote.Trim(), out var remoteVersion))
        {
            return remoteVersion > localVersion;
        }

        return false;
    }

    private async Task<string?> GetLatestYtDlpReleaseVersionAsync(CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, YtDlpLatestReleaseApiUrl);
            request.Headers.UserAgent.ParseAdd("YtDlpAudio");
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await response.Content.ReadAsStringAsync(ct);
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("tag_name", out var tagElement)
                ? tagElement.GetString()
                : null;
        }
        catch (Exception)
        {
            // Offline or rate-limited: the update check is best effort and must never break startup.
            return null;
        }
    }

    public async Task<string?> GetFFmpegVersionAsync(CancellationToken ct = default)
    {
        if (!File.Exists(FFmpegPath)) return null;
        return await ExecuteVersionCommandAsync(FFmpegPath, "-version", ct);
    }

    private async Task DownloadYtDlpInternalAsync(IProgress<ProvisioningProgress>? progress, CancellationToken ct)
    {
        string tempYtDlp = Path.Combine(BinDirectory, "yt-dlp.exe.tmp");

        try
        {
            using (var response = await _httpClient.GetAsync(YtDlpDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                long? totalBytes = response.Content.Headers.ContentLength;

                await using var sourceStream = await response.Content.ReadAsStreamAsync(ct);
                await using var fileStream = new FileStream(tempYtDlp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await sourceStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    totalRead += bytesRead;

                    double percent = totalBytes.HasValue && totalBytes.Value > 0
                        ? (double)totalRead / totalBytes.Value * 50.0
                        : 25.0;

                    progress?.Report(new ProvisioningProgress("Downloading yt-dlp.exe", percent, totalRead, totalBytes));
                }
            }

            // Atomic replacement
            if (File.Exists(YtDlpPath))
            {
                File.Delete(YtDlpPath);
            }
            File.Move(tempYtDlp, YtDlpPath, true);
        }
        finally
        {
            if (File.Exists(tempYtDlp))
            {
                try { File.Delete(tempYtDlp); } catch { /* best effort cleanup */ }
            }
        }
    }

    private async Task DownloadAndExtractFFmpegInternalAsync(IProgress<ProvisioningProgress>? progress, CancellationToken ct)
    {
        string tempZip = Path.Combine(BinDirectory, "ffmpeg-download.zip.tmp");

        try
        {
            using (var response = await _httpClient.GetAsync(FFmpegDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                long? totalBytes = response.Content.Headers.ContentLength;

                await using var sourceStream = await response.Content.ReadAsStreamAsync(ct);
                await using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await sourceStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    totalRead += bytesRead;

                    double percent = totalBytes.HasValue && totalBytes.Value > 0
                        ? 50.0 + ((double)totalRead / totalBytes.Value * 40.0)
                        : 70.0;

                    progress?.Report(new ProvisioningProgress("Downloading FFmpeg archive", percent, totalRead, totalBytes));
                }

            }

            progress?.Report(new ProvisioningProgress("Inspecting FFmpeg archive...", 90, 0, null));

            using (var archive = ZipFile.OpenRead(tempZip))
            {
                var targetEntries = archive.Entries
                    .Where(e => e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                                e.Name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                int extractedCount = 0;
                foreach (var entry in targetEntries)
                {
                    progress?.Report(new ProvisioningProgress(
                        $"Extracting {entry.Name}...", 
                        90.0 + ((double)extractedCount / Math.Max(1, targetEntries.Count) * 5.0), 
                        0, 
                        null));

                    if (entry.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        entry.ExtractToFile(FFmpegPath, overwrite: true);
                    }
                    else if (entry.Name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        entry.ExtractToFile(FFprobePath, overwrite: true);
                    }

                    extractedCount++;
                }
            }
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { /* best effort cleanup */ }
            }
        }
    }

    private async Task DownloadAndExtractDenoInternalAsync(
        IProgress<ProvisioningProgress>? progress,
        CancellationToken ct)
    {
        string tempZip = Path.Combine(BinDirectory, "deno-download.zip.tmp");
        string tempDeno = Path.Combine(BinDirectory, "deno.exe.tmp");

        try
        {
            using (var response = await _httpClient.GetAsync(
                       DenoDownloadUrl,
                       HttpCompletionOption.ResponseHeadersRead,
                       ct))
            {
                response.EnsureSuccessStatusCode();
                long? totalBytes = response.Content.Headers.ContentLength;

                await using var sourceStream = await response.Content.ReadAsStreamAsync(ct);
                await using var fileStream = new FileStream(
                    tempZip,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    useAsync: true);

                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;
                while ((bytesRead = await sourceStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    totalRead += bytesRead;
                    double percent = totalBytes is > 0
                        ? 45.0 + ((double)totalRead / totalBytes.Value * 5.0)
                        : 47.5;
                    progress?.Report(new ProvisioningProgress(
                        "Downloading Deno JavaScript runtime",
                        percent,
                        totalRead,
                        totalBytes));
                }
            }

            using (var archive = ZipFile.OpenRead(tempZip))
            {
                var denoEntry = archive.Entries.FirstOrDefault(entry =>
                    entry.Name.Equals("deno.exe", StringComparison.OrdinalIgnoreCase));
                if (denoEntry is null)
                {
                    throw new InvalidDataException("The Deno release archive did not contain deno.exe.");
                }

                await using var entryStream = denoEntry.Open();
                await using var denoStream = new FileStream(
                    tempDeno,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    useAsync: true);
                await entryStream.CopyToAsync(denoStream, ct);
            }

            File.Move(tempDeno, DenoPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { /* best effort cleanup */ }
            }

            if (File.Exists(tempDeno))
            {
                try { File.Delete(tempDeno); } catch { /* best effort cleanup */ }
            }
        }
    }

    private static async Task<string?> ExecuteVersionCommandAsync(string executablePath, string argument, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = argument,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = new System.Diagnostics.Process { StartInfo = psi };
            process.Start();

            string output = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                string firstLine = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                return firstLine.Trim();
            }
        }
        catch
        {
            // Process launch failed
        }

        return null;
    }
}
