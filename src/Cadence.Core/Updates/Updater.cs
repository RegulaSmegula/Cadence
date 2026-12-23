using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cadence.Core.Updates;

/// <summary>A newer version on the Releases page. Sha256 is what GitHub calculated when the installer was uploaded.</summary>
public sealed record Release(Version Version, string Notes, Uri Download, long Size, byte[] Sha256);

/// <summary>Why there's no update, in words for the user. IsError false: nothing went wrong.</summary>
public sealed class UpdateException(string title, string message, bool isError = true, Exception? inner = null) : Exception(message, inner)
{
    public string Title { get; } = title;
    public bool IsError { get; } = isError;
}

/// <summary>
/// Finds and downloads a newer version, only when asked. A release has the tag <c>v1.2.3</c> and the installer
/// <c>Cadence-Setup-1.2.3.exe</c>; nothing else is accepted, and nothing that doesn't have the size and SHA-256 GitHub gives.
/// </summary>
public sealed partial class Updater(HttpClient http, Uri latest, string downloads, Version current, string tempFolder, TimeSpan patience)
{
    public const string ReleasesPage = "https://github.com/RegulaSmegula/Cadence/releases";
    private const string TempPrefix = $"{AppPaths.Name}-Update-";

    public static Updater Create(Version current)
    {
        var latest = "https://api.github.com/repos/RegulaSmegula/Cadence/releases/latest";
        var downloads = $"{ReleasesPage}/download/";
#if DEV_IDENTITY
        // To test with: the address of a local server, in this file. Not in the real app.
        var test = Path.Combine(AppPaths.LocalRoot, "update-source.txt");
        if (File.Exists(test))
        {
            var server = File.ReadAllText(test).Trim().TrimEnd('/');
            (latest, downloads) = ($"{server}/latest", $"{server}/download/");
        }
#endif
        // The time limits are ours, per step (patience). An https address never redirects to http (SocketsHttpHandler).
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4 << 20 };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cadence", current.ToString()));
        return new Updater(http, new Uri(latest), downloads, current, Path.GetTempPath(), TimeSpan.FromSeconds(30));
    }

    /// <summary>The latest release if it is newer than this version, else null.</summary>
    public async Task<Release?> CheckAsync(CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        using var request = new HttpRequestMessage(HttpMethod.Get, latest);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
        try
        {
            using var response = await http.SendAsync(request, limit.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) throw NoRelease();
            if (IsRateLimit(response)) throw new UpdateException("Too many checks", $"GitHub limits how often it can be asked from one network. Try again {When(response)}.");
            if (!response.IsSuccessStatusCode) throw new UpdateException("Couldn't check for updates", $"GitHub answered with an error ({(int)response.StatusCode}). Try again later.");
            return Read(await response.Content.ReadAsByteArrayAsync(limit.Token), downloads, current);
        }
        catch (Exception e) when (IsNetwork(e, cancel))
        {
            throw new UpdateException("Couldn't reach GitHub", "Check your internet connection and try again.", inner: e);
        }
    }

    /// <summary>Reads GitHub's answer. Null: this version is the latest.</summary>
    public static Release? Read(ReadOnlySpan<byte> json, string downloads, Version current)
    {
        GitHubRelease? release;
        try { release = JsonSerializer.Deserialize(json, GitHubJsonContext.Default.GitHubRelease); }
        catch (JsonException e) { throw Unclear(e); }
        if (release is null) throw Unclear();
        if (release.Draft || release.Prerelease) throw NoRelease();
        if (release.TagName is not { } tag || !Tag().IsMatch(tag) || !Version.TryParse(tag[1..], out var version)) throw Unclear();
        if (version <= current) return null;

        var file = $"{AppPaths.Name}-Setup-{version}.exe";
        if (release.Assets?.Find(a => a.Name == file && a.State == "uploaded") is not { } asset)
            throw new UpdateException($"Cadence {version} is out, but without an installer", "It may still be on its way. Try again later.");
        // Exactly the address this file has in our repo, so it can't come from anywhere else.
        if (asset.BrowserDownloadUrl != $"{downloads}{tag}/{file}" || asset.Size <= 0
            || asset.Digest is not { } digest || !Digest().IsMatch(digest))
            throw new UpdateException($"Cadence {version} is out, but can't be checked", "GitHub gave no usable checksum or address for the installer, so Cadence won't install it.");
        return new Release(version, release.Body ?? "", new Uri(asset.BrowserDownloadUrl), asset.Size, Convert.FromHexString(digest["sha256:".Length..]));
    }

    /// <summary>
    /// Downloads the installer to a new folder and checks it. The file it returns stays open and can be read and started,
    /// but not changed, replaced or deleted until it's disposed; so what was checked is what gets started.
    /// </summary>
    public async Task<FileStream> DownloadAsync(Release release, Action<long> progress, CancellationToken cancel = default)
    {
        CleanUp();
        string? folder = null;
        FileStream? done = null;
        try
        {
            folder = Directory.CreateDirectory(Path.Combine(tempFolder, TempPrefix + Guid.NewGuid().ToString("N"))).FullName;
            var path = Path.Combine(folder, release.Download.Segments[^1]);
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await FetchAsync(release, file, progress, cancel);
            done = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (done.Length != release.Size || !(await SHA256.HashDataAsync(done, cancel)).AsSpan().SequenceEqual(release.Sha256)) throw Wrong();
            return done;
        }
        catch (Exception e)
        {
            done?.Dispose();
            if (folder is not null) Delete(folder);
            if (e is IOException or UnauthorizedAccessException)
                throw new UpdateException("Couldn't save the download", e.Message, inner: e);
            throw;
        }
    }

    private async Task FetchAsync(Release release, FileStream file, Action<long> progress, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        HttpResponseMessage response;
        try { response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, limit.Token); }
        catch (Exception e) when (IsNetwork(e, cancel)) { throw Stopped(e); }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new UpdateException("The download failed", $"GitHub answered with an error ({(int)response.StatusCode}). Try again later.");
            await using var body = await response.Content.ReadAsStreamAsync(cancel);
            var buffer = new byte[128 * 1024];
            long total = 0;
            while (true)
            {
                int read;
                limit.CancelAfter(patience); // for each piece: a slow download may take long, a silent one not
                try { read = await body.ReadAsync(buffer, limit.Token); }
                catch (Exception e) when (IsNetwork(e, cancel)) { throw Stopped(e); }
                if (read == 0) break;
                total += read;
                if (total > release.Size) throw Wrong();
                await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress(total);
            }
            if (total < release.Size) throw Stopped();
        }
    }

    /// <summary>Removes earlier downloads. One that is in use stays, for a next time.</summary>
    public void CleanUp()
    {
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(tempFolder, TempPrefix + "*")) Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>No connection, a connection that broke, or our own time limit; not the user's Cancel.</summary>
    private static bool IsNetwork(Exception e, CancellationToken cancel) =>
        e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested;

    private static bool IsRateLimit(HttpResponseMessage response) => response.StatusCode == HttpStatusCode.TooManyRequests
        || response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null || Header(response, "x-ratelimit-remaining") == "0");

    private static string When(HttpResponseMessage response)
    {
        DateTimeOffset? at = response.Headers.RetryAfter?.Delta is { } wait ? DateTimeOffset.UtcNow + wait
            : long.TryParse(Header(response, "x-ratelimit-reset"), out var seconds) && seconds is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        return at is { } time && time > DateTimeOffset.UtcNow ? $"after {time.ToLocalTime().AddMinutes(1):H:mm}" : "in a few minutes";
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static UpdateException NoRelease() => new("No releases yet", "There's nothing to update to. You have the newest version there is.", isError: false);
    private static UpdateException Unclear(Exception? inner = null) => new("Couldn't check for updates", "GitHub gave an answer that Cadence doesn't understand. The Releases page may tell more.", inner: inner);
    private static UpdateException Stopped(Exception? inner = null) => new("The download stopped", "Check your internet connection and try again.", inner: inner);
    private static UpdateException Wrong() => new("The download isn't right", "It isn't the file GitHub has a checksum of, so it was removed and not installed. Try again.");

    [GeneratedRegex(@"\Av(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\z", RegexOptions.CultureInvariant | RegexOptions.ECMAScript)]
    private static partial Regex Tag();
    [GeneratedRegex(@"\Asha256:[0-9a-fA-F]{64}\z")]
    private static partial Regex Digest();
}

/// <summary>The fields we use of https://docs.github.com/en/rest/releases/releases#get-the-latest-release.</summary>
internal sealed record GitHubRelease(string? TagName, string? Body, bool Draft, bool Prerelease, List<GitHubAsset>? Assets);
internal sealed record GitHubAsset(string? Name, string? State, long Size, string? Digest, string? BrowserDownloadUrl);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(GitHubRelease))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;
