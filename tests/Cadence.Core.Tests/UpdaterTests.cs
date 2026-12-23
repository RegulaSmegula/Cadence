using System.Net;
using System.Security.Cryptography;
using System.Text;
using Cadence.Core.Updates;

namespace Cadence.Core.Tests;

public sealed class UpdaterTests : IDisposable
{
    private const string Downloads = "https://example.test/download/";
    private static readonly Version Current = new(1, 2, 3);
    private static readonly byte[] Installer = RandomNumberGenerator.GetBytes(300_000);
    private static readonly string Hash = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Installer));
    private readonly string _temp = Directory.CreateTempSubdirectory("cadence-test-").FullName;

    public void Dispose() => Directory.Delete(_temp, true);

    private static string File(string version) => $"{AppPaths.Name}-Setup-{version}.exe";

    private static string Json(string version = "1.2.4", string? tag = null, string? file = null, string? digest = "", string? url = null, bool prerelease = false, bool draft = false, string state = "uploaded")
    {
        file ??= File(version);
        tag ??= $"v{version}";
        return $$"""
            {"tag_name":"{{tag}}","body":"## New\r\n- One","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},"immutable":false,"assets":[
              {"name":"notes.txt","state":"uploaded","size":5,"digest":null,"browser_download_url":"{{Downloads}}{{tag}}/notes.txt"},
              {"name":"{{file}}","state":"{{state}}","size":{{Installer.Length}},"digest":{{(digest is null ? "null" : $"\"{(digest == "" ? Hash : digest)}\"")}},
               "browser_download_url":"{{url ?? $"{Downloads}{tag}/{file}"}}"}]}
            """;
    }

    private static Release? Read(string json) => Updater.Read(Encoding.UTF8.GetBytes(json), Downloads, Current);

    [Fact]
    public void A_newer_release_with_its_installer()
    {
        var release = Read(Json())!;
        Assert.Equal(new Version(1, 2, 4), release.Version);
        Assert.Equal("## New\r\n- One", release.Notes);
        Assert.Equal($"{Downloads}v1.2.4/{File("1.2.4")}", release.Download.AbsoluteUri);
        Assert.Equal(Installer.Length, release.Size);
        Assert.Equal(SHA256.HashData(Installer), release.Sha256);
        Assert.NotNull(Read(Json("1.10.0"))); // numbers, not text
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.2")]
    [InlineData("0.99.0")]
    public void Never_an_equal_or_older_version(string version) => Assert.Null(Read(Json(version)));

    [Fact]
    public void Drafts_and_prereleases_dont_count()
    {
        Assert.False(Assert.Throws<UpdateException>(() => Read(Json(prerelease: true))).IsError);
        Assert.False(Assert.Throws<UpdateException>(() => Read(Json(draft: true))).IsError);
    }

    [Fact]
    public void Anything_that_isnt_as_it_should_be_is_refused()
    {
        string[] wrong =
        [
            "", "null", "[]", "{}", "<html>", Json(tag: "1.2.4"), Json(tag: "v1.2.4-beta"), Json(tag: "v1.2"), Json(tag: "v1.2.4.5"), Json(tag: "v1.2.99999999999"),
            Json(file: "Other-Setup-1.2.4.exe"), Json(file: File("1.2.5")), Json(state: "starter"),
            Json(digest: null), Json(digest: "sha512:00"), Json(digest: "sha256:00"), Json(digest: Hash + "0"),
            Json(url: $"https://example.test/other/v1.2.4/{File("1.2.4")}"), Json(url: $"http://example.test/download/v1.2.4/{File("1.2.4")}"),
        ];
        foreach (var json in wrong) Assert.Throws<UpdateException>(() => Read(json));
    }

    // ---------------------------------------------------------------- over HTTP

    private sealed class Server(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => answer(request, cancel);
    }

    private Updater With(Func<HttpResponseMessage> answer) => With((_, _) => Task.FromResult(answer()));

    private Updater With(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) =>
        new(new HttpClient(new Server(answer)), new Uri("https://example.test/latest"), Downloads, Current, _temp, TimeSpan.FromMilliseconds(300));

    private static HttpResponseMessage Status(HttpStatusCode status, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("{}") };
        foreach (var (name, value) in headers) response.Headers.Add(name, value);
        return response;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Checking_says_what_is_wrong()
    {
        Assert.NotNull(await With(() => new HttpResponseMessage { Content = new StringContent(Json()) }).CheckAsync(Token));

        async Task<UpdateException> Fails(Updater updater) => await Assert.ThrowsAsync<UpdateException>(() => updater.CheckAsync(Token));
        var none = await Fails(With(() => Status(HttpStatusCode.NotFound)));
        Assert.Equal(("No releases yet", false), (none.Title, none.IsError));
        var reset = DateTimeOffset.UtcNow.AddMinutes(20);
        var limited = await Fails(With(() => Status(HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", $"{reset.ToUnixTimeSeconds()}"))));
        Assert.Equal("Too many checks", limited.Title);
        Assert.Contains($"after {reset.ToLocalTime().AddMinutes(1):H:mm}", limited.Message);
        Assert.Equal("Too many checks", (await Fails(With(() => Status(HttpStatusCode.TooManyRequests)))).Title);
        Assert.Contains("403", (await Fails(With(() => Status(HttpStatusCode.Forbidden)))).Message);
        Assert.Contains("502", (await Fails(With(() => Status(HttpStatusCode.BadGateway)))).Message);
        Assert.Equal("Couldn't reach GitHub", (await Fails(With((_, _) => throw new HttpRequestException("no such host")))).Title);
        Assert.Equal("Couldn't reach GitHub", (await Fails(With(Never))).Title);
    }

    private static async Task<HttpResponseMessage> Never(HttpRequestMessage _, CancellationToken cancel)
    {
        await Task.Delay(Timeout.Infinite, cancel);
        return null!;
    }

    [Fact]
    public async Task What_was_checked_cant_be_changed_and_is_cleaned_up_later()
    {
        var updater = With(() => new HttpResponseMessage { Content = new ByteArrayContent(Installer) });
        long last = 0;
        var file = await updater.DownloadAsync(Read(Json())!, total => last = total, Token);
        Assert.Equal(Installer.Length, last);
        Assert.Equal(File("1.2.4"), Path.GetFileName(file.Name));
        Assert.Throws<IOException>(() => System.IO.File.WriteAllText(file.Name, "other"));
        Assert.Throws<IOException>(() => System.IO.File.Delete(file.Name));
        Assert.Throws<IOException>(() => System.IO.File.Move(file.Name, file.Name + "2"));
        Assert.Equal(Installer, await System.IO.File.ReadAllBytesAsync(file.Name, Token));

        updater.CleanUp(); // still in use
        Assert.True(System.IO.File.Exists(file.Name));
        file.Dispose();
        updater.CleanUp();
        Assert.Empty(Directory.GetFileSystemEntries(_temp));
    }

    [Fact]
    public async Task A_download_that_isnt_right_leaves_nothing_behind()
    {
        var release = Read(Json())!;
        async Task<string> Fails(Updater updater)
        {
            var error = await Assert.ThrowsAsync<UpdateException>(() => updater.DownloadAsync(release, _ => { }, Token));
            Assert.Empty(Directory.GetFileSystemEntries(_temp));
            return error.Title;
        }
        HttpResponseMessage Body(Stream body) => new() { Content = new StreamContent(body) };

        var changed = (byte[])Installer.Clone();
        changed[^1] ^= 1;
        Assert.Equal("The download isn't right", await Fails(With(() => Body(new MemoryStream(changed)))));
        Assert.Equal("The download isn't right", await Fails(With(() => Body(new MemoryStream([.. Installer, 0])))));
        Assert.Equal("The download stopped", await Fails(With(() => Body(new MemoryStream(Installer[..1000])))));
        Assert.Equal("The download stopped", await Fails(With(() => Body(new Halfway(hang: true)))));
        Assert.Equal("The download stopped", await Fails(With(() => Body(new Halfway(hang: false)))));
        Assert.Equal("The download stopped", await Fails(With(Never)));
        Assert.Equal("The download failed", await Fails(With(() => Status(HttpStatusCode.NotFound))));

        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            With(() => Body(new MemoryStream(Installer))).DownloadAsync(release, _ => cancel.Cancel(), cancel.Token));
        Assert.Empty(Directory.GetFileSystemEntries(_temp));
    }

    /// <summary>Gives some of the installer, then nothing more (hang) or a broken connection.</summary>
    private sealed class Halfway(bool hang) : MemoryStream(Installer[..1000])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            var read = Read(buffer.Span);
            if (read > 0) return read;
            if (hang) await Task.Delay(Timeout.Infinite, cancel);
            throw new IOException("connection reset");
        }
    }
}
