using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace PelShot;

public sealed class UpdateCheckResult
{
    public bool IsSuccess { get; init; }
    public bool IsUpdateAvailable { get; init; }
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string? InstallerDownloadUrl { get; init; }
    public string? InstallerFileName { get; init; }
    public string ReleasePageUrl { get; init; } = $"https://github.com/{NativeUiHelper.GitHubOwner}/{NativeUiHelper.GitHubRepo}/releases";
    public string? ErrorMessage { get; init; }
}

public static class UpdateChecker
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"PelShot/{NativeUiHelper.AppVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        string apiUrl = $"https://api.github.com/repos/{NativeUiHelper.GitHubOwner}/{NativeUiHelper.GitHubRepo}/releases/latest";
        string releasesPage = $"https://github.com/{NativeUiHelper.GitHubOwner}/{NativeUiHelper.GitHubRepo}/releases";

        try
        {
            using var response = await Http.GetAsync(apiUrl, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult
                {
                    IsSuccess = false,
                    ReleasePageUrl = releasesPage,
                    ErrorMessage = "No public GitHub Release found yet. Make sure the repository is Public and has a published release."
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    IsSuccess = false,
                    ReleasePageUrl = releasesPage,
                    ErrorMessage = $"GitHub returned status {(int)response.StatusCode} ({response.ReasonPhrase})."
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            string rawTag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string latestStr = rawTag.Trim().TrimStart('v', 'V');
            string body = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? releasesPage) : releasesPage;

            string? downloadUrl = null;
            string? fileName = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        fileName = name;
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                        break;
                    }
                }
            }

            bool isNewer = IsNewerVersion(latestStr, NativeUiHelper.AppVersion);
            return new UpdateCheckResult
            {
                IsSuccess = true,
                IsUpdateAvailable = isNewer,
                LatestVersion = string.IsNullOrEmpty(latestStr) ? NativeUiHelper.AppVersion : latestStr,
                ReleaseNotes = body.Trim(),
                InstallerDownloadUrl = downloadUrl,
                InstallerFileName = fileName,
                ReleasePageUrl = htmlUrl
            };
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                ReleasePageUrl = releasesPage,
                ErrorMessage = "Update check timed out. Please check your internet connection."
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                ReleasePageUrl = releasesPage,
                ErrorMessage = $"Unable to reach GitHub: {ex.Message}"
            };
        }
    }

    public static async Task<string> DownloadInstallerAsync(
        string downloadUrl,
        string fileName,
        IProgress<int>? progress,
        CancellationToken ct = default)
    {
        string safeName = string.IsNullOrWhiteSpace(fileName) ? "PelShot-Setup-Update.exe" : Path.GetFileName(fileName);
        string destPath = Path.Combine(Path.GetTempPath(), safeName);

        using var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long? totalBytes = response.Content.Headers.ContentLength;
        await using var contentStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        byte[] buffer = new byte[81920];
        long totalRead = 0;
        int bytesRead;

        while ((bytesRead = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
            totalRead += bytesRead;
            if (totalBytes.HasValue && totalBytes.Value > 0)
            {
                int pct = (int)Math.Clamp((totalRead * 100L) / totalBytes.Value, 0, 100);
                progress?.Report(pct);
            }
        }

        progress?.Report(100);
        return destPath;
    }

    public static void LaunchInstallerAndExit(string installerPath, Action exitApp)
    {
        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        };
        Process.Start(psi);
        exitApp();
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    private static bool IsNewerVersion(string latest, string current)
    {
        if (Version.TryParse(NormalizeVersion(latest), out var latestVer) &&
            Version.TryParse(NormalizeVersion(current), out var currentVer))
        {
            return latestVer > currentVer;
        }
        return false;
    }

    private static string NormalizeVersion(string ver)
    {
        string clean = ver.Split('-')[0].Trim();
        int dots = clean.Count(c => c == '.');
        return dots == 1 ? clean + ".0" : clean;
    }
}
