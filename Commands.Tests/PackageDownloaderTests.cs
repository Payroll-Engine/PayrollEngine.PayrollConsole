using System.Net;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

public class PackageDownloaderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pecmd-download-test-" + Guid.NewGuid().ToString("N"));

    public PackageDownloaderTests() =>
        Directory.CreateDirectory(folder);

    public void Dispose() =>
        Directory.Delete(folder, true);

    private static HttpResponseMessage Ok(byte[] bytes = null) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes ?? [1, 2, 3]) };

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(location);
        return response;
    }

    [Theory]
    [InlineData("http://example.org/a.lexpkg", "only https")]
    [InlineData("ftp://example.org/a.lexpkg", "only https")]
    [InlineData("https://user:pw@example.org/a.lexpkg", "user information")]
    [InlineData("not a url", "not valid")]
    public void Problem_RejectsAllButPlainHttps(string url, string expected) =>
        Assert.Contains(expected, PackageDownloader.Problem(url));

    [Fact]
    public void Problem_AcceptsHttps() =>
        Assert.Null(PackageDownloader.Problem("https://example.org/a.lexpkg?x=1"));

    [Fact]
    public void Display_DropsQueryAndFragment() =>
        Assert.Equal("https://example.org/p/a.lexpkg", PackageDownloader.Display("https://example.org/p/a.lexpkg?sig=abc#f"));

    [Theory]
    [InlineData("https://example.org/p/Example.Lex.2026.1.lexpkg?sig=abc", "Example.Lex.2026.1.lexpkg")]
    [InlineData("https://example.org/", "package.lexpkg")]
    [InlineData("https://example.org/p/a%20b.lexpkg", "a b.lexpkg")]
    public void FileNameOf_IsTheLastSegment(string url, string expected) =>
        Assert.Equal(expected, PackageDownloader.FileNameOf(url));

    [Fact]
    public async Task Http_IsRejectedWithoutRequest()
    {
        var handler = new FakeHandler(_ => Ok());
        await Assert.ThrowsAsync<PackageDownloadException>(() =>
            new PackageDownloader(handler).DownloadAsync("http://example.org/a.lexpkg", "token", folder, 1000));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Download_SendsBearerTokenAndWritesFile()
    {
        var handler = new FakeHandler(_ => Ok([9, 8, 7]));
        var file = await new PackageDownloader(handler).DownloadAsync("https://example.org/p/a.lexpkg", "token", folder, 1000);
        Assert.Equal("a.lexpkg", Path.GetFileName(file));
        Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(file));
        Assert.Equal("Bearer", handler.Requests.Single().Headers.Authorization!.Scheme);
        Assert.Equal("token", handler.Requests.Single().Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task Download_WithoutToken_SendsNoHeader()
    {
        var handler = new FakeHandler(_ => Ok());
        await new PackageDownloader(handler).DownloadAsync("https://example.org/p/a.lexpkg", null, folder, 1000);
        Assert.Null(handler.Requests.Single().Headers.Authorization);
    }

    [Fact]
    public async Task Redirect_ToOtherHost_DropsToken_SameHostKeepsIt()
    {
        var handler = new FakeHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/p/a.lexpkg" => Redirect("https://example.org/q/a.lexpkg"),
            "/q/a.lexpkg" => Redirect("https://cdn.example.net/a.lexpkg"),
            _ => Ok()
        });
        await new PackageDownloader(handler).DownloadAsync("https://example.org/p/a.lexpkg", "token", folder, 1000);
        Assert.Equal(3, handler.Requests.Count);
        Assert.NotNull(handler.Requests[0].Headers.Authorization);
        Assert.NotNull(handler.Requests[1].Headers.Authorization);
        Assert.Null(handler.Requests[2].Headers.Authorization);
    }

    [Fact]
    public async Task Redirect_ToHttp_IsRejected()
    {
        var handler = new FakeHandler(_ => Redirect("http://example.org/a.lexpkg"));
        var exception = await Assert.ThrowsAsync<PackageDownloadException>(() =>
            new PackageDownloader(handler).DownloadAsync("https://example.org/a.lexpkg", "token", folder, 1000));
        Assert.Contains("non-https", exception.Message);
    }

    [Fact]
    public async Task Download_ErrorStatus_IsRejected()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var exception = await Assert.ThrowsAsync<PackageDownloadException>(() =>
            new PackageDownloader(handler).DownloadAsync("https://example.org/a.lexpkg", "token", folder, 1000));
        Assert.Contains("403", exception.Message);
    }

    [Fact]
    public async Task Download_AboveSizeLimit_IsRejected()
    {
        var handler = new FakeHandler(_ => Ok(new byte[200]));
        var exception = await Assert.ThrowsAsync<PackageDownloadException>(() =>
            new PackageDownloader(handler).DownloadAsync("https://example.org/a.lexpkg", null, folder, 100));
        Assert.Contains("larger than", exception.Message);
    }

    [Fact]
    public async Task Download_ExceptionMessages_ContainNeitherTokenNorQuery()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var exception = await Assert.ThrowsAsync<PackageDownloadException>(() =>
            new PackageDownloader(handler).DownloadAsync("https://example.org/a.lexpkg?sig=hidden", "secret", folder, 100));
        Assert.DoesNotContain("hidden", exception.Message);
        Assert.DoesNotContain("secret", exception.Message);
    }
}
