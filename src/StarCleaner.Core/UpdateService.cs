using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StarCleaner.Core;

public sealed record UpdateInfo(
    Version Version,
    string TagName,
    string ReleaseName,
    string ReleaseNotes,
    string DownloadUrl,
    string Source,
    string? Sha256,
    long SizeBytes);

public sealed record UpdateCheckResult(
    UpdateInfo? Update,
    IReadOnlyList<string> Errors)
{
    public bool HasUpdate => Update is not null;
}

/// <summary>
/// Repository locations used by the update checker. Replace these with the
/// public GitHub and/or Gitee repositories that host StarCleaner releases.
/// Environment variables STARCLEANER_GITHUB_REPO / STARCLEANER_GITEE_REPO can
/// override them for local testing.
/// </summary>
public static class UpdateConfiguration
{
    public const string DefaultGitHubRepository = "unic0rn2026/StarCleaner";
    public const string DefaultGiteeRepository = "unic0rn2026/StarCleaner";
}

/// <summary>
/// Checks GitHub/Gitee release feeds and downloads the new portable launcher.
/// All network errors are non-fatal: the caller simply keeps the update button
/// hidden when no newer release can be determined.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const long MaximumUpdateBytes = 250L * 1024 * 1024;
    private const long MinimumUpdateBytes = 1024L * 1024;
    private static readonly Regex Sha256Pattern = new(
        @"SHA256\s*[:=]\s*([0-9a-fA-F]{64})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(
        @"^[vV]?(\d+(?:\.\d+){1,3})",
        RegexOptions.CultureInvariant);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _githubRepository;
    private readonly string _giteeRepository;

    public UpdateService(
        HttpClient? httpClient = null,
        string? githubRepository = null,
        string? giteeRepository = null)
    {
        if (httpClient is null)
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true,
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
        }

        _githubRepository = (githubRepository ??
                             Environment.GetEnvironmentVariable("STARCLEANER_GITHUB_REPO") ??
                             UpdateConfiguration.DefaultGitHubRepository).Trim();
        _giteeRepository = (giteeRepository ??
                            Environment.GetEnvironmentVariable("STARCLEANER_GITEE_REPO") ??
                            UpdateConfiguration.DefaultGiteeRepository).Trim();
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        var errors = new List<string>();
        var candidates = new List<UpdateInfo>();
        var tasks = new List<Task>();

        if (!string.IsNullOrWhiteSpace(_githubRepository))
        {
            tasks.Add(FetchCandidateAsync(
                $"https://api.github.com/repos/{_githubRepository}/releases/latest",
                "GitHub",
                candidates,
                errors,
                cancellationToken));
        }

        if (!string.IsNullOrWhiteSpace(_giteeRepository))
        {
            tasks.Add(FetchCandidateAsync(
                $"https://gitee.com/api/v5/repos/{_giteeRepository}/releases/latest",
                "Gitee",
                candidates,
                errors,
                cancellationToken));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        var current = NormalizeVersion(currentVersion);
        var latest = candidates
            .Where(candidate => candidate is not null)
            .OrderByDescending(candidate => candidate.Version)
            .FirstOrDefault();
        if (latest is not null && latest.Version > current)
        {
            return new UpdateCheckResult(latest, errors);
        }

        return new UpdateCheckResult(null, errors);
    }

    public async Task<string> DownloadUpdateAsync(
        UpdateInfo update,
        string destinationDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new ArgumentException("Destination directory is required.", nameof(destinationDirectory));
        }

        if (!Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Update download URL must use HTTPS.");
        }

        Directory.CreateDirectory(destinationDirectory);
        var fileName = $"StarCleaner-{update.Version.ToString(3)}.exe";
        var finalPath = Path.Combine(destinationDirectory, fileName);
        var tempPath = finalPath + ".download";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("StarCleaner");
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalLength = response.Content.Headers.ContentLength;
            if (totalLength.HasValue && totalLength.Value > MaximumUpdateBytes)
            {
                throw new InvalidDataException("Update package is too large.");
            }

            long received = 0;
            using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            using (var output = new FileStream(
                       tempPath,
                       FileMode.Create,
                       FileAccess.Write,
                       FileShare.None,
                       81920,
                       useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                    received += read;
                    if (received > MaximumUpdateBytes)
                    {
                        throw new InvalidDataException("Update package is too large.");
                    }

                    if (totalLength is > 0)
                    {
                        progress?.Report(Math.Clamp((double)received / totalLength.Value, 0, 1));
                    }
                }
            }

            if (received < MinimumUpdateBytes)
            {
                throw new InvalidDataException("Update package is incomplete.");
            }

            if (!string.IsNullOrWhiteSpace(update.Sha256))
            {
                string actual;
                await using (var stream = new FileStream(
                                 tempPath,
                                 FileMode.Open,
                                 FileAccess.Read,
                                 FileShare.Read,
                                 81920,
                                 useAsync: true))
                {
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, timeout.Token).ConfigureAwait(false));
                }

                if (!actual.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Update package checksum mismatch.");
                }
            }

            if (File.Exists(finalPath))
            {
                File.Delete(finalPath);
            }

            File.Move(tempPath, finalPath);
            progress?.Report(1);
            return finalPath;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup only.
            }

            throw;
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task FetchCandidateAsync(
        string apiUrl,
        string source,
        List<UpdateInfo> candidates,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            request.Headers.UserAgent.ParseAdd("StarCleaner");
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                errors.Add($"{source}: HTTP {(int)response.StatusCode}");
                return;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            var update = ParseRelease(document.RootElement, source);
            if (update is not null)
            {
                candidates.Add(update);
            }
        }
        catch (OperationCanceledException)
        {
            errors.Add($"{source}: timeout");
        }
        catch (Exception ex)
        {
            errors.Add($"{source}: {ex.Message}");
        }
    }

    private static UpdateInfo? ParseRelease(JsonElement root, string source)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var tagName = GetString(root, "tag_name") ?? GetString(root, "name") ?? string.Empty;
        if (!TryParseVersion(tagName, out var version))
        {
            return null;
        }

        var releaseName = GetString(root, "name") ?? tagName;
        var releaseNotes = GetString(root, "body") ?? string.Empty;
        var sha256 = TryExtractSha256(releaseNotes);
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? bestUrl = null;
        var bestScore = -1;
        long bestSize = 0;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = GetString(asset, "name") ?? string.Empty;
            var url = GetString(asset, "browser_download_url") ?? GetString(asset, "download_url");
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var score = -1;
            if (name.Equals("StarCleaner.exe", StringComparison.OrdinalIgnoreCase))
            {
                score = 100;
            }
            else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                     name.Contains("StarCleaner", StringComparison.OrdinalIgnoreCase) &&
                     !name.Contains("Source", StringComparison.OrdinalIgnoreCase))
            {
                score = 50;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestUrl = uri.AbsoluteUri;
                bestSize = asset.TryGetProperty("size", out var sizeElement) &&
                           sizeElement.TryGetInt64(out var parsedSize)
                    ? parsedSize
                    : 0;
            }
        }

        if (string.IsNullOrWhiteSpace(bestUrl))
        {
            return null;
        }

        return new UpdateInfo(
            version,
            tagName.Trim(),
            releaseName.Trim(),
            releaseNotes.Trim(),
            bestUrl,
            source,
            sha256,
            bestSize);
    }

    private static string? TryExtractSha256(string notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        var match = Sha256Pattern.Match(notes);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static bool TryParseVersion(string tagName, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        var match = VersionPattern.Match(tagName.Trim());
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var parsed))
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    private static Version NormalizeVersion(Version version) =>
        new(
            Math.Max(version.Major, 0),
            Math.Max(version.Minor, 0),
            Math.Max(version.Build, 0),
            Math.Max(version.Revision, 0));
}

/// <summary>
/// Hands the downloaded launcher to the bootstrap's --apply-update mode.
/// The bootstrap waits for this process to exit, replaces the outer exe and
/// starts the new version.
/// </summary>
public static class UpdateInstaller
{
    public const string LauncherPathEnvironmentVariable = "STARCLEANER_LAUNCHER_PATH";

    public static string? ResolveLauncherPath()
    {
        var path = Environment.GetEnvironmentVariable(LauncherPathEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }

    public static bool StartUpdater(string downloadedLauncherPath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(downloadedLauncherPath) || !File.Exists(downloadedLauncherPath))
        {
            error = "downloaded launcher is missing";
            return false;
        }

        try
        {
            var versionInfo = System.Diagnostics.FileVersionInfo.GetVersionInfo(downloadedLauncherPath);
            if (!string.Equals(versionInfo.ProductName, "StarCleaner", StringComparison.OrdinalIgnoreCase))
            {
                error = "downloaded file is not a StarCleaner launcher";
                return false;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        var launcherPath = ResolveLauncherPath();
        if (launcherPath is null)
        {
            error = Localization.Get("UpdateLauncherMissing");
            return false;
        }

        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.GetFullPath(downloadedLauncherPath),
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(downloadedLauncherPath) ?? string.Empty,
            };
            startInfo.ArgumentList.Add("--apply-update");
            startInfo.ArgumentList.Add(launcherPath);
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var argument in Environment.GetCommandLineArgs().Skip(1))
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = System.Diagnostics.Process.Start(startInfo);
            if (process is null)
            {
                error = Localization.Get("UpdateLauncherMissing");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
