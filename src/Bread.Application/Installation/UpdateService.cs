namespace Bread.Application.Installation;

using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Bread.Core.Distribution;

/// <summary>Outcome of downloading and verifying one release package.</summary>
public sealed record DownloadVerificationResult(
    bool Success,
    string Message,
    string? FilePath,
    string Sha256,
    long BytesWritten,
    SignatureStatus SignatureStatus,
    string SignatureDetail)
{
    public static DownloadVerificationResult Fail(
        string message,
        SignatureStatus signatureStatus = SignatureStatus.NotSigned,
        string signatureDetail = "") =>
        new(false, message, null, string.Empty, 0, signatureStatus, signatureDetail);
}

/// <summary>
/// Checks a release feed for a newer version and downloads/verifies a release package.
/// Both the feed body and the package download are bounded before allocation; downloads
/// carry a SHA-256 integrity check when the feed publishes a digest and always require an
/// Authenticode pass on the extracted <c>Bread.exe</c> before the package is kept.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultFeedUrl = "https://api.github.com/repos/atawaji/BreadBox/releases";
    public const int MaxFeedBytes = 2 * 1024 * 1024;
    public const long MaxPackageBytes = 512L * 1024 * 1024;
    public const int FeedTimeoutSeconds = 15;
    public const int DownloadTimeoutSeconds = 300;
    public const int BufferSize = 81920;
    public const string AcceptHeader = "application/vnd.github+json";

    private readonly HttpClient _httpClient;
    private readonly ISignatureVerifier _signatureVerifier;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly bool _ownsClient;
    private readonly string _userAgent;

    public UpdateService(
        HttpClient? httpClient = null,
        ISignatureVerifier? signatureVerifier = null,
        Func<DateTimeOffset>? utcNow = null,
        string? currentVersion = null)
    {
        _ownsClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _signatureVerifier = signatureVerifier ?? new AuthenticodeVerifier();
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        var versionText = string.IsNullOrWhiteSpace(currentVersion) ? "0.0.0" : currentVersion.Trim();
        _userAgent = $"Bread/{versionText}";
    }

    /// <summary>
    /// Fetches the feed, selects the newest non-draft release for <paramref name="channel"/> and
    /// compares it with <paramref name="currentVersion"/>. Network/parse failures return a
    /// <see cref="UpdateCheckStatus.Failed"/> result instead of throwing.
    /// </summary>
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        SemanticVersion currentVersion,
        UpdateChannel channel,
        string? feedUrl = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        var url = string.IsNullOrWhiteSpace(feedUrl) ? DefaultFeedUrl : feedUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return Failed(currentVersion, channel, $"Update feed URL '{url}' is not an absolute HTTP(S) URL.");
        }

        string? body;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(FeedTimeoutSeconds));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptHeader));
            request.Headers.UserAgent.ParseAdd(_userAgent);
            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Failed(
                    currentVersion,
                    channel,
                    $"Update feed returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            if (response.Content.Headers.ContentLength is { } declared && declared > MaxFeedBytes)
            {
                return Failed(
                    currentVersion,
                    channel,
                    $"Update feed is larger than the {MaxFeedBytes} byte limit.");
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            body = await ReadBoundedTextAsync(stream, MaxFeedBytes, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(currentVersion, channel, "Update feed request timed out.");
        }
        catch (OperationCanceledException)
        {
            return Failed(currentVersion, channel, "Update feed check was cancelled.");
        }
        catch (HttpRequestException exception)
        {
            return Failed(currentVersion, channel, $"Update feed request failed: {exception.Message}");
        }
        catch (IOException exception)
        {
            return Failed(currentVersion, channel, $"Update feed could not be read: {exception.Message}");
        }

        if (body is null)
        {
            return Failed(
                currentVersion,
                channel,
                $"Update feed is larger than the {MaxFeedBytes} byte limit.");
        }

        var parsed = ReleaseFeedParser.Parse(body);
        if (!parsed.Success)
        {
            return Failed(currentVersion, channel, parsed.Error ?? "Update feed could not be parsed.");
        }

        var latest = ReleaseSelector.SelectLatest(parsed.Releases, channel);
        if (latest is null)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.NoReleases,
                currentVersion,
                channel,
                null,
                $"No releases are published for the {UpdateChannels.ToName(channel)} channel yet.",
                _utcNow());
        }

        if (ReleaseSelector.IsUpdateAvailable(currentVersion, latest))
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                currentVersion,
                channel,
                latest,
                $"Bread {latest.Version} is available on the {UpdateChannels.ToName(channel)} channel (running {currentVersion}).",
                _utcNow());
        }

        return new UpdateCheckResult(
            UpdateCheckStatus.UpToDate,
            currentVersion,
            channel,
            latest,
            $"Bread {currentVersion} is up to date on the {UpdateChannels.ToName(channel)} channel (latest is {latest.Version}).",
            _utcNow());
    }

    /// <summary>
    /// Streams <paramref name="asset"/> to <c>destinationPath.part</c> with a byte cap and
    /// incremental SHA-256, extracts it into a temporary directory, verifies the extracted
    /// <c>Bread.exe</c> signature and only then moves the archive to <paramref name="destinationPath"/>.
    /// A <see cref="SignatureStatus.Invalid"/> executable is always refused; an unsigned one is
    /// accepted only with <paramref name="allowUnsigned"/>. The verified archive hash is returned
    /// so the caller can pass it to the installation service.
    /// </summary>
    public async Task<DownloadVerificationResult> DownloadPackageAsync(
        ReleaseInfo release,
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        bool allowUnsigned = false,
        string? expectedSha256 = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(asset);
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return DownloadVerificationResult.Fail("Download destination path is empty.");
        }

        if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return DownloadVerificationResult.Fail($"Download URL for '{asset.Name}' is not an absolute HTTP(S) URL.");
        }

        var expectedDigest = PackageIntegrity.NormalizeSha256(
            string.IsNullOrWhiteSpace(expectedSha256) ? asset.Sha256 : expectedSha256);
        if (!string.IsNullOrWhiteSpace(expectedSha256) && expectedDigest.Length == 0)
        {
            return DownloadVerificationResult.Fail(
                $"Expected SHA-256 '{expectedSha256}' is not a valid 64-character hex digest.");
        }

        string fullDestination;
        try
        {
            fullDestination = Path.GetFullPath(destinationPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return DownloadVerificationResult.Fail($"Download destination path is invalid: {exception.Message}");
        }

        var directory = Path.GetDirectoryName(fullDestination);
        if (string.IsNullOrEmpty(directory))
        {
            return DownloadVerificationResult.Fail("Download destination has no directory.");
        }

        var partPath = fullDestination + ".part";
        var inspectDirectory = Path.Combine(
            Path.GetTempPath(),
            "bread-update-inspect-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            if (File.Exists(partPath))
            {
                File.Delete(partPath);
            }

            long bytesWritten = 0;
            string actualDigest;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(DownloadTimeoutSeconds));
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.UserAgent.ParseAdd(_userAgent);
                using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return DownloadVerificationResult.Fail(
                        $"Package download returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}.");
                }

                var declaredLength = response.Content.Headers.ContentLength;
                if (declaredLength is { } declared && declared > MaxPackageBytes)
                {
                    return DownloadVerificationResult.Fail(
                        $"Package is larger than the {MaxPackageBytes} byte limit.");
                }

                if (asset.SizeBytes > MaxPackageBytes)
                {
                    return DownloadVerificationResult.Fail(
                        $"Feed declares a package larger than the {MaxPackageBytes} byte limit.");
                }

                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = await response.Content
                    .ReadAsStreamAsync(timeout.Token)
                    .ConfigureAwait(false))
                await using (var output = new FileStream(
                    partPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    BufferSize,
                    useAsync: true))
                {
                    var buffer = new byte[BufferSize];
                    int read;
                    while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                    {
                        bytesWritten += read;
                        if (bytesWritten > MaxPackageBytes)
                        {
                            return DownloadVerificationResult.Fail(
                                $"Package exceeds the {MaxPackageBytes} byte limit; download removed.");
                        }

                        hasher.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                        if (declaredLength is { } total && total > 0)
                        {
                            progress?.Report(Math.Min(1.0, (double)bytesWritten / total));
                        }
                    }
                }

                progress?.Report(1.0);
                actualDigest = Convert.ToHexStringLower(hasher.GetHashAndReset());
            }

            if (expectedDigest.Length > 0 && !PackageIntegrity.FixedTimeEqualsSha256(expectedDigest, actualDigest))
            {
                return DownloadVerificationResult.Fail(
                    $"SHA-256 mismatch for '{asset.Name}': expected {expectedDigest}, got {actualDigest}. Download refused.");
            }

            var extraction = PackageExtractor.Extract(partPath, inspectDirectory);
            if (!extraction.Success || extraction.ExtractedRoot is null)
            {
                return DownloadVerificationResult.Fail(
                    extraction.Error ?? "Downloaded package could not be extracted.");
            }

            var executable = Path.Combine(extraction.ExtractedRoot, PackageExtractor.RequiredExecutable);
            var signature = _signatureVerifier.Verify(executable);
            if (signature.Status == SignatureStatus.Invalid
                || (signature.Status == SignatureStatus.NotSigned && !allowUnsigned))
            {
                return DownloadVerificationResult.Fail(
                    $"Package {PackageExtractor.RequiredExecutable} signature verification failed ({signature.StatusText}): {signature.Detail}",
                    signature.Status,
                    signature.Detail);
            }

            File.Move(partPath, fullDestination, overwrite: true);
            return new DownloadVerificationResult(
                true,
                $"Downloaded and verified Bread {release.Version} package ({bytesWritten} bytes, SHA-256 {actualDigest[..12]}…, signature {signature.StatusText}).",
                fullDestination,
                actualDigest,
                bytesWritten,
                signature.Status,
                signature.Detail);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DownloadVerificationResult.Fail("Package download timed out.");
        }
        catch (OperationCanceledException)
        {
            return DownloadVerificationResult.Fail("Package download was cancelled.");
        }
        catch (HttpRequestException exception)
        {
            return DownloadVerificationResult.Fail($"Package download failed: {exception.Message}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return DownloadVerificationResult.Fail($"Package download failed: {exception.Message}");
        }
        finally
        {
            TryDeleteFile(partPath);
            PackageExtractor.TryDeleteDirectory(inspectDirectory);
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private UpdateCheckResult Failed(SemanticVersion current, UpdateChannel channel, string message) =>
        new(UpdateCheckStatus.Failed, current, channel, null, message, _utcNow());

    private static async Task<string?> ReadBoundedTextAsync(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of the temporary download.
        }
    }
}
