using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Fenpo.Transport.Share;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Transport.Tests;

/// <summary>
/// A browser without Fenpo against the page the PC shares.
/// </summary>
public sealed class ShareServerTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-share").FullName;
    private readonly ShareServer _server = new(NullLogger<ShareServer>.Instance);
    private readonly HttpClient _client = new();
    private readonly ShareTexts _texts = new("tr", "PC <1>", "Dosyalar", "Boş", "İndir", "Gönder", "Dosya seç", "%{0}", "Gitti", "Olmadı", "Yer yok");

    public ValueTask InitializeAsync()
    {
        Assert.True(_server.Start(IPAddress.Loopback, Path.Combine(_folder, "in"), _texts));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task ThePageListsTheFilesAndGivesThem()
    {
        var content = RandomNumberGenerator.GetBytes(700_000);
        var file = Shared("Teklif & (plan) ğ.pdf", content);
        _server.Files = [file];
        var downloaded = new TaskCompletionSource<string>();
        _server.Downloaded += (_, path) => downloaded.TrySetResult(path);

        var page = await _client.GetAsync(_server.Address, TestContext.Current.CancellationToken);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("PC &lt;1&gt;", html, StringComparison.Ordinal);
        Assert.Contains("href=\"f/0\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("type=\"file\"", html, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        var got = await _client.GetAsync(new Uri(_server.Address!, "f/0"), TestContext.Current.CancellationToken);
        Assert.Equal(content, await got.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Path.GetFileName(file), got.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(file, await downloaded.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ABrokenDownloadGoesOnWhereItStopped()
    {
        var content = RandomNumberGenerator.GetBytes(5000);
        _server.Files = [Shared("a.bin", content)];
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_server.Address!, "f/0")) { Headers = { Range = new RangeHeaderValue(3000, null) } };

        var rest = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.PartialContent, rest.StatusCode);
        Assert.Equal(content[3000..], await rest.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WithoutTheKeyThereIsNothing()
    {
        _server.Files = [Shared("a.bin", [1, 2, 3])];
        var root = new Uri(_server.Address!, "/");

        foreach (var path in new[] { "", "f/0", new string('0', 32) + "/", new string('0', 32) + "/f/0" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri(root, path), TestContext.Current.CancellationToken)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri(_server.Address!, "f/1"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri(_server.Address!, "f/..%2Fa.bin"), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task FilesComeBackOnlyWhenTheUserAllowsIt()
    {
        var content = RandomNumberGenerator.GetBytes(300_000);
        await Assert.ThrowsAnyAsync<Exception>(async () => (await _client.PostAsync(new Uri(_server.Address!, "up?name=x.jpg"), new ByteArrayContent(content), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode());

        _server.Receives = true;
        var received = new List<string>();
        _server.Received += (_, path) => received.Add(path);

        foreach (var name in new[] { "foto.jpg", "foto.jpg", "../../kötü:ad.txt", "" })
        {
            (await _client.PostAsync(new Uri(_server.Address!, "up?name=" + Uri.EscapeDataString(name)), new ByteArrayContent(content), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        Assert.Equal(["foto.jpg", "foto (2).jpg", "kötü_ad.txt", "Fenpo"], received.Select(Path.GetFileName));
        Assert.All(received, path => Assert.Equal(Path.Combine(_folder, "in"), Path.GetDirectoryName(path)));
        Assert.Equal(content, await File.ReadAllBytesAsync(received[2], TestContext.Current.CancellationToken));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_folder, "in")), f => f.EndsWith(".fenpo-part", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AfterStoppingTheAddressIsDead()
    {
        var address = _server.Address!;
        await _server.StopAsync();

        Assert.Null(_server.Address);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => _client.GetAsync(address, TestContext.Current.CancellationToken));

        Assert.True(_server.Start(IPAddress.Loopback, _folder, _texts));
        Assert.NotEqual(address.AbsolutePath, _server.Address!.AbsolutePath);
    }

    private string Shared(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }
}
