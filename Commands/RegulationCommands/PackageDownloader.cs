using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// The download of a package failed (status, size, redirect)
/// </summary>
internal sealed class PackageDownloadException(string message, Exception inner = null) : Exception(message, inner);

/// <summary>
/// Downloads a package file over https. The bearer token goes only to the host of the given URL; redirects are
/// followed only to https, and the token is not sent to another host.
/// </summary>
internal sealed class PackageDownloader(HttpMessageHandler handler = null)
{
    /// <summary>Maximum number of redirects</summary>
    private const int MaxRedirects = 5;

    /// <summary>Time limit of a download</summary>
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Why a source is no valid download URL: only <c>https://</c> is permitted. Null for a valid URL.
    /// </summary>
    internal static string Problem(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return "the URL is not valid";
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return $"only https downloads are permitted, not '{uri.Scheme}'";
        }
        return string.IsNullOrEmpty(uri.UserInfo) ? null : "user information in the URL is not permitted";
    }

    /// <summary>
    /// The URL without user information, query and fragment, for output and log
    /// </summary>
    internal static string Display(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Path)
            : "<url>";

    /// <summary>
    /// File name of a download from the last segment of the URL
    /// </summary>
    internal static string FileNameOf(string url, string fallback = "package.lexpkg")
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var segment = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                segment = segment.Replace(invalid, '_');
            }
            if (!string.IsNullOrWhiteSpace(segment) && segment != "." && segment != "..")
            {
                return segment;
            }
        }
        return fallback;
    }

    /// <summary>
    /// Download into a folder
    /// </summary>
    /// <param name="url">https URL</param>
    /// <param name="token">Bearer token, null or empty for none</param>
    /// <param name="folder">Existing target folder; the file is named after the URL</param>
    /// <param name="maxBytes">Maximum size of the file</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <param name="fallbackFileName">File name when the URL has no usable last segment</param>
    /// <returns>Path of the downloaded file</returns>
    /// <exception cref="PackageDownloadException">Status, size or redirect not accepted</exception>
    internal async Task<string> DownloadAsync(string url, string token, string folder, long maxBytes,
        CancellationToken cancellationToken = default, string fallbackFileName = "package.lexpkg")
    {
        var problem = Problem(url);
        if (problem != null)
        {
            throw new PackageDownloadException($"Download rejected: {problem}.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DownloadTimeout);
        // one download per console process; the single client is reused across all redirects of that
        // download, so there is no repeated creation and no risk of socket exhaustion
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false },
            disposeHandler: handler == null);
        // the download is limited by the linked cancellation token, not by the client timeout
        client.Timeout = Timeout.InfiniteTimeSpan;

        var origin = new Uri(url);
        var current = origin;
        try
        {
            for (var redirect = 0; ; redirect++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                if (!string.IsNullOrEmpty(token) &&
                    string.Equals(current.Host, origin.Host, StringComparison.OrdinalIgnoreCase) &&
                    current.Port == origin.Port)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (IsRedirect(response.StatusCode))
                {
                    var location = response.Headers.Location;
                    if (location == null || redirect >= MaxRedirects)
                    {
                        throw new PackageDownloadException($"Download failed: too many or invalid redirects from {Display(url)}.");
                    }
                    var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (!string.Equals(next.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new PackageDownloadException($"Download failed: redirect from {Display(url)} to a non-https URL is not permitted.");
                    }
                    current = next;
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                {
                    throw new PackageDownloadException(
                        $"Download failed: {Display(url)} answered {(int)response.StatusCode} {response.ReasonPhrase}.");
                }
                if (response.Content.Headers.ContentLength > maxBytes)
                {
                    throw new PackageDownloadException($"Download failed: the package is larger than {maxBytes} bytes.");
                }

                var target = Path.Combine(folder, FileNameOf(url, fallbackFileName));
                await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
                await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        throw new PackageDownloadException($"Download failed: the package is larger than {maxBytes} bytes.");
                    }
                    await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                }
                return target;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PackageDownloadException($"Download failed: time limit of {DownloadTimeout.TotalMinutes:0} minutes exceeded.");
        }
        catch (HttpRequestException exception)
        {
            throw new PackageDownloadException($"Download failed: {Display(url)}: {exception.Message}", exception);
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod or
            HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
