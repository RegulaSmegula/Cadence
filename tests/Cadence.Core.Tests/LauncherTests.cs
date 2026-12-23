using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class LauncherTests
{
    [Theory]
    [InlineData("youtube.com", LauncherKind.Url, "https://youtube.com")]
    [InlineData(" https://mail.google.com/mail/u/0/#inbox ", LauncherKind.Url, "https://mail.google.com/mail/u/0/#inbox")]
    [InlineData("example.com:8080/x", LauncherKind.Url, "https://example.com:8080/x")]
    [InlineData("localhost:3000", LauncherKind.Url, "http://localhost:3000")]
    [InlineData("192.168.1.10/admin", LauncherKind.Url, "http://192.168.1.10/admin")]
    [InlineData("steam://rungameid/620", LauncherKind.Url, "steam://rungameid/620")]
    [InlineData("spotify:", LauncherKind.Url, "spotify:")]
    [InlineData("\"C:\\Program Files\\App\\app.exe\"", LauncherKind.Path, "C:\\Program Files\\App\\app.exe")]
    [InlineData("file:///C:/My%20Files/a.txt", LauncherKind.Path, "C:\\My Files\\a.txt")]
    [InlineData("%USERPROFILE%\\Documents", LauncherKind.Path, "%USERPROFILE%\\Documents")]
    [InlineData("\\\\server\\share", LauncherKind.Path, "\\\\server\\share")]
    [InlineData("shell:Downloads", LauncherKind.Path, "shell:Downloads")]
    public void Reads_targets(string text, LauncherKind kind, string target) => Assert.Equal((kind, target), LauncherList.ParseTarget(text));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("youtube")]
    [InlineData("my notes. today")]
    [InlineData("https://")]
    public void Refuses_what_is_no_target(string text) => Assert.Null(LauncherList.ParseTarget(text));

    [Theory]
    [InlineData(LauncherKind.Url, "https://www.youtube.com/feed", "Youtube")]
    [InlineData(LauncherKind.Url, "https://mail.google.com/mail/u/0/", "Google Mail")]
    [InlineData(LauncherKind.Url, "https://www.bbc.co.uk", "Bbc")]
    [InlineData(LauncherKind.Url, "http://localhost:3000", "Localhost")]
    [InlineData(LauncherKind.Url, "steam://run/1", "Steam")]
    [InlineData(LauncherKind.Url, "http://192.168.1.10/", "192.168.1.10")]
    [InlineData(LauncherKind.Path, "C:\\Tools\\My App.exe", "My App")]
    [InlineData(LauncherKind.Path, "D:\\Work\\Project.Files\\", "Project.Files")]
    [InlineData(LauncherKind.Path, "C:\\", "C:\\")]
    public void Default_titles(LauncherKind kind, string target, string title) => Assert.Equal(title, LauncherList.DefaultTitle(kind, target));

    [Fact]
    public void New_launchers_go_last_and_reordering_keeps_unknown_ones()
    {
        var data = new DataPayload();
        Launcher a = new() { Title = "a" }, b = new() { Title = "b" }, c = new() { Title = "c" };
        foreach (var l in (Launcher[])[a, b, c]) LauncherList.Add(data, l);
        Assert.Equal([a, b, c], LauncherList.Ordered(data));

        LauncherList.Reorder(data, [c.Id, Guid.NewGuid(), a.Id]);
        Assert.Equal([c, a, b], LauncherList.Ordered(data));
    }

    [Fact]
    public void Icons_best_first()
    {
        const string html = """
            <head><link rel="stylesheet" href="x.css"><link rel="shortcut icon" href="/favicon.ico">
            <LINK rel=icon type=image/svg+xml href=/icon.svg><link rel="mask-icon" href="/mask.png">
            <link rel="apple-touch-icon" sizes="180x180" href="https://cdn.example.com/touch.png?a=1&amp;b=2">
            <link sizes='32x32 96x96' rel='icon' href='icons/96.png'><link rel="icon" sizes="144x144" href="//cdn.example.com/144.png">
            <link rel="icon" href="data:image/png;base64,AAAA"></head>
            """;
        Assert.Equal(
            ["https://cdn.example.com/144.png", "https://example.com/app/icons/96.png", "https://cdn.example.com/touch.png?a=1&b=2", "https://example.com/favicon.ico"],
            WebPage.Icons(html, new Uri("https://example.com/app/")).Select(u => u.AbsoluteUri));
    }

    [Theory]
    [InlineData("https://miro.com", "<title>AI Workspace | Miro</title>", "Miro")]
    [InlineData("https://storm.youtrack.cloud", "<title>Dashboards - YouTrack</title>", "YouTrack")]
    [InlineData("https://news.example.com", "<title>All the news</title><meta property='og:site_name' content='Tom &amp; Co'>", "Tom & Co")]
    [InlineData("https://example.com", "", "Example")]
    public void Names(string url, string html, string name) => Assert.Equal(name, WebPage.Name(html, new Uri(url)));
}
