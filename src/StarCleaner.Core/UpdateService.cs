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
    IReadOnlyList<string> Errors,
    bool CheckSucceeded = false)
{
    public bool HasUpdate => Update is not null;
}

/// <summary>
/// Controls which release feed is tried first. Chinese users prefer Gitee
/// (GitHub is often slow or unreachable); English users prefer GitHub. The
/// other source is always used as a fallback when the preferred one fails.
/// </summary>
public enum UpdateSourcePreference
{
    GitHubFirst,
    GiteeFirst,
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
    // The launcher is currently below 1 MB; keep a conservative lower bound
    // while allowing the real single-file release to pass validation.
    private const long MinimumUpdateBytes = 256L * 1024;
    private const int MaximumReleaseMetadataBytes = 2 * 1024 * 1024;
    private const int MaximumRedirects = 5;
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
#if NETFRAMEWORK
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                // Redirects are followed manually so every hop must stay on HTTPS
                // and on an official update host.
                AllowAutoRedirect = false,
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
        UpdateSourcePreference preference = UpdateSourcePreference.GitHubFirst,
        CancellationToken cancellationToken = default)
    {
        Compat.ThrowIfNull(currentVersion);

        var errors = new List<string>();
        var current = NormalizeVersion(currentVersion);
        var sources = preference == UpdateSourcePreference.GiteeFirst
            ? new[]
            {
                (Source: "Gitee", Repository: _giteeRepository, ApiRoot: "https://gitee.com/api/v5/repos"),
                (Source: "GitHub", Repository: _githubRepository, ApiRoot: "https://api.github.com/repos"),
            }
            : new[]
            {
                (Source: "GitHub", Repository: _githubRepository, ApiRoot: "https://api.github.com/repos"),
                (Source: "Gitee", Repository: _giteeRepository, ApiRoot: "https://gitee.com/api/v5/repos"),
            };

        // Try the language-preferred feed first and return as soon as it answers,
        // so a slow/unstable GitHub connection cannot delay Chinese users. The
        // second feed is used when the preferred feed fails (true dual-link).
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.Repository))
            {
                continue;
            }

            var candidate = await FetchCandidateAsync(
                    $"{source.ApiRoot}/{source.Repository}/releases/latest",
                    source.Source,
                    errors,
                    cancellationToken)
                .ConfigureAwait(false);
            if (candidate is null)
            {
                continue;
            }

            return candidate.Version > current
                ? new UpdateCheckResult(candidate, errors, true)
                : new UpdateCheckResult(null, errors, true);
        }

        return new UpdateCheckResult(null, errors, false);
    }

    public async Task<string> DownloadUpdateAsync(
        UpdateInfo update,
        string destinationDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Compat.ThrowIfNull(update);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new ArgumentException("Destination directory is required.", nameof(destinationDirectory));
        }

        if (!IsSha256Hex(update.Sha256))
        {
            throw new InvalidDataException("Update package SHA-256 is required.");
        }

        if (!Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var uri) ||
            !IsAllowedUpdateUri(uri, update.Source))
        {
            throw new InvalidOperationException("Update download URL must use HTTPS on an official release host.");
        }

        var destination = Path.GetFullPath(destinationDirectory);
        if (!PathSafety.IsLocalDrivePath(destination) ||
            PathSafety.IsReparsePointOrUnderReparsePoint(destination))
        {
            throw new InvalidOperationException("Update destination must not use reparse points.");
        }

        Directory.CreateDirectory(destination);
        if (PathSafety.IsReparsePointOrUnderReparsePoint(destination))
        {
            throw new InvalidOperationException("Update destination must not use reparse points.");
        }

        var fileName = $"StarCleaner-{update.Version.ToString(3)}.exe";
        var finalPath = Path.Combine(destination, fileName);
        var tempPath = finalPath + ".download";
        if (PathSafety.IsReparsePointOrUnderReparsePoint(tempPath))
        {
            throw new InvalidOperationException("Update destination must not use reparse points.");
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            using var response = await SendWithSafeRedirectsAsync(
                    HttpMethod.Get,
                    uri,
                    request => request.Headers.UserAgent.ParseAdd("StarCleaner"),
                    candidate => IsAllowedUpdateUri(candidate, update.Source),
                    timeout.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalLength = response.Content.Headers.ContentLength;
            if (totalLength.HasValue && totalLength.Value > MaximumUpdateBytes)
            {
                throw new InvalidDataException("Update package is too large.");
            }

            long received = 0;
            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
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
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer, 0, read, timeout.Token).ConfigureAwait(false);
                    received += read;
                    if (received > MaximumUpdateBytes)
                    {
                        throw new InvalidDataException("Update package is too large.");
                    }

                    if (totalLength is > 0)
                    {
                        progress?.Report(Compat.Clamp((double)received / totalLength.Value, 0, 1));
                    }
                }
            }

            if (received < MinimumUpdateBytes)
            {
                throw new InvalidDataException("Update package is incomplete.");
            }

            string actual;
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.Read,
                       81920,
                       useAsync: true))
            {
                actual = Compat.Sha256Hex(stream);
            }

            if (!actual.Equals(update.Sha256!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Update package checksum mismatch.");
            }

            if (File.Exists(finalPath))
            {
                if (PathSafety.IsReparsePointOrUnderReparsePoint(finalPath))
                {
                    throw new InvalidOperationException("Update destination must not use reparse points.");
                }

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
                if (!PathSafety.IsReparsePointOrUnderReparsePoint(tempPath) && File.Exists(tempPath))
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

    private async Task<UpdateInfo?> FetchCandidateAsync(
        string apiUrl,
        string source,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Gitee/GitHub can be slow on some networks; keep the check in the
            // background with enough headroom to avoid false failures.
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var apiUri = new Uri(apiUrl);
            using var response = await SendWithSafeRedirectsAsync(
                    HttpMethod.Get,
                    apiUri,
                    request =>
                    {
                        request.Headers.UserAgent.ParseAdd("StarCleaner");
                        request.Headers.Accept.ParseAdd("application/json");
                    },
                    candidate => IsAllowedUpdateUri(candidate, source),
                    timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                errors.Add($"{source}: HTTP {(int)response.StatusCode}");
                return null;
            }

            var metadata = await ReadBoundedBytesAsync(
                    response.Content,
                    MaximumReleaseMetadataBytes,
                    timeout.Token)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(metadata);
            var update = ParseRelease(document.RootElement, source);
            if (update is null)
            {
                errors.Add($"{source}: release has no downloadable StarCleaner.exe");
                return null;
            }

            if (!IsSha256Hex(update.Sha256))
            {
                errors.Add($"{source}: release is missing SHA256 for StarCleaner.exe");
                return null;
            }

            return update;
        }
        catch (OperationCanceledException)
        {
            errors.Add($"{source}: timeout");
            return null;
        }
        catch (Exception ex)
        {
            errors.Add($"{source}: {ex.Message}");
            return null;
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
        string? bestSha256 = sha256;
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
                !IsAllowedUpdateUri(uri, source))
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
                bestSha256 = TryExtractAssetSha256(asset) ?? sha256;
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
            bestSha256,
            bestSize);
    }

    private async Task<HttpResponseMessage> SendWithSafeRedirectsAsync(
        HttpMethod method,
        Uri initialUri,
        Action<HttpRequestMessage> configureRequest,
        Func<Uri, bool> isAllowedUri,
        CancellationToken cancellationToken)
    {
        if (!isAllowedUri(initialUri))
        {
            throw new InvalidOperationException("Update request URL is not allowed.");
        }

        var currentUri = initialUri;
        for (var redirectCount = 0; ; redirectCount++)
        {
            var request = new HttpRequestMessage(method, currentUri);
            configureRequest(request);
            var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
            {
                return response;
            }

            try
            {
                if (redirectCount >= MaximumRedirects)
                {
                    throw new HttpRequestException("Too many update redirects.");
                }

                var location = response.Headers.Location;
                if (location is null)
                {
                    throw new HttpRequestException("Update redirect is missing a Location header.");
                }

                Uri? nextUri;
                if (location.IsAbsoluteUri)
                {
                    nextUri = location;
                }
                else
                {
                    try
                    {
                        nextUri = new Uri(currentUri, location);
                    }
                    catch
                    {
                        nextUri = null;
                    }
                }

                if (nextUri is null || !isAllowedUri(nextUri))
                {
                    throw new InvalidOperationException("Update redirect URL is not allowed.");
                }

                currentUri = nextUri;
            }
            finally
            {
                response.Dispose();
            }
        }
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is long declaredLength && declaredLength > maximumBytes)
        {
            throw new InvalidDataException("Release metadata is too large.");
        }

        using var input = await content.ReadAsStreamAsync().ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > maximumBytes)
            {
                throw new InvalidDataException("Release metadata is too large.");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static bool IsAllowedUpdateUri(Uri? uri, string? source)
    {
        if (uri is null ||
            !uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        if (string.Equals(source, "GitHub", StringComparison.OrdinalIgnoreCase))
        {
            return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(source, "Gitee", StringComparison.OrdinalIgnoreCase))
        {
            return uri.Host.Equals("gitee.com", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.EndsWith(".gitee.com", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    internal static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    private static string? TryExtractAssetSha256(JsonElement asset)
    {
        // GitHub release assets expose digest="sha256:..."; this is specific to
        // the executable asset and works even when the release body omits the hash.
        var digest = GetString(asset, "digest");
        if (!string.IsNullOrWhiteSpace(digest))
        {
            var value = digest.Trim();
            if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring("sha256:".Length).Trim();
            }

            if (IsSha256Hex(value))
            {
                return value.ToUpperInvariant();
            }
        }

        var sha256 = GetString(asset, "sha256");
        return IsSha256Hex(sha256) ? sha256!.Trim().ToUpperInvariant() : null;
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
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!PathSafety.IsLocalDrivePath(fullPath) || !File.Exists(fullPath))
            {
                return null;
            }

            return fullPath;
        }
        catch
        {
            return null;
        }
    }

    public static bool StartUpdater(string downloadedLauncherPath, string? expectedSha256, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(downloadedLauncherPath))
        {
            error = "downloaded launcher is missing";
            return false;
        }

        if (!UpdateService.IsSha256Hex(expectedSha256))
        {
            error = "downloaded launcher checksum is missing";
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(downloadedLauncherPath);
        }
        catch
        {
            error = "downloaded launcher path is invalid";
            return false;
        }

        if (!fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !PathSafety.IsLocalDrivePath(fullPath) ||
            PathSafety.IsReparsePointOrUnderReparsePoint(fullPath))
        {
            error = "downloaded file is not a safe launcher path";
            return false;
        }

        if (!File.Exists(fullPath))
        {
            error = "downloaded launcher is missing";
            return false;
        }

        try
        {
            // Hold a read-only handle that denies writers/deleters while the
            // checksum and version metadata are verified and the process starts.
            using var guard = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.SequentialScan);
            var actual = Compat.Sha256Hex(guard);
            if (!actual.Equals(expectedSha256!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                error = "downloaded launcher checksum mismatch";
                return false;
            }

            var versionInfo = System.Diagnostics.FileVersionInfo.GetVersionInfo(fullPath);
            if (!string.Equals(versionInfo.ProductName, "StarCleaner", StringComparison.OrdinalIgnoreCase))
            {
                error = "downloaded file is not a StarCleaner launcher";
                return false;
            }

            var launcherPath = ResolveLauncherPath();
            if (launcherPath is null)
            {
                error = Localization.Get("UpdateLauncherMissing");
                return false;
            }

            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fullPath,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(fullPath) ?? string.Empty,
            };
            var arguments = new List<string>
            {
                "--apply-update",
                launcherPath,
                System.Diagnostics.Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            arguments.AddRange(Environment.GetCommandLineArgs().Skip(1));
            startInfo.Arguments = string.Join(" ", arguments.Select(QuoteArgument));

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

    private static string QuoteArgument(string argument)
    {
        if (string.IsNullOrEmpty(argument))
        {
            return "\"\"";
        }

        if (argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
        {
            return argument;
        }

        var builder = new System.Text.StringBuilder();
        builder.Append('"');
        var backslashes = 0;
        foreach (var character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
            }
            else if (character == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    builder.Append('\\', backslashes);
                    backslashes = 0;
                }

                builder.Append(character);
            }
        }

        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }

        builder.Append('"');
        return builder.ToString();
    }
}
