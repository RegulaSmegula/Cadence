using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class MarkdownTests
{
    [Fact]
    public void Blocks()
    {
        var blocks = Markdown.Parse("# Title\r\ntext\rmore\n\n- a\n  - [x] b\n3. c\n---\n```\n# not a heading\n```\n* [ ] d");
        Assert.Equal(
        [
            new MdBlock(MdBlockKind.Heading, "Title", 1, Line: 0),
            new MdBlock(MdBlockKind.Paragraph, "text\nmore"),
            new MdBlock(MdBlockKind.Bullet, "a", 0, Line: 4),
            new MdBlock(MdBlockKind.Check, "b", 1, Checked: true, Line: 5),
            new MdBlock(MdBlockKind.Numbered, "c", 0, "3.", Line: 6),
            new MdBlock(MdBlockKind.Rule, "", Line: 7),
            new MdBlock(MdBlockKind.Code, "# not a heading", Line: 8),
            new MdBlock(MdBlockKind.Check, "d", 0, Line: 11),
        ], blocks);
        Assert.Empty(Markdown.Parse(null));
    }

    [Fact]
    public void Inlines()
    {
        Assert.Equal(
        [
            new MdInline("a "), new MdInline("b ", Bold: true), new MdInline("c", Bold: true, Italic: true), new MdInline(" "),
            new MdInline("**x**", Code: true), new MdInline(" "), new MdInline("docs", Url: "https://e.org/a"), new MdInline(" "),
            new MdInline("https://e.org", Url: "https://e.org"), new MdInline("."),
        ], Markdown.ParseInlines("a **b *c*** `**x**` [docs](https://e.org/a) https://e.org."));
        Assert.Equal([new MdInline("both", Bold: true, Italic: true)], Markdown.ParseInlines("***both***"));
    }

    [Theory]
    [InlineData("snake_case_name and 2 * 3 * 4")]
    [InlineData("a ** b")]
    [InlineData("unclosed **bold")]
    public void Plain_text_stays_plain(string text) => Assert.Equal([new MdInline(text)], Markdown.ParseInlines(text));

    [Fact]
    public void Toggling_a_checkbox_changes_only_its_line()
    {
        const string text = "- [ ] a\n  - [x] b";
        Assert.Equal("- [x] a\n  - [x] b", Markdown.ToggleCheck(text, 0));
        Assert.Equal("- [ ] a\n  - [ ] b", Markdown.ToggleCheck(text, 1));
        Assert.Equal(text, Markdown.ToggleCheck(text, 7));
    }

    [Theory]
    [InlineData("https://e.org", "https://e.org/")]
    [InlineData("example.com/x", "https://example.com/x")]
    [InlineData("file:///c:/windows/system32/calc.exe", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("not a link", null)]
    public void Only_web_and_mail_links_open(string url, string? expected) =>
        Assert.Equal(expected, Markdown.SafeLink(url)?.AbsoluteUri);

    [Fact]
    public void Images_come_from_the_assets_only()
    {
        Assert.Equal(
        [
            new MdInline("a "), new MdInline("my plan", Image: "0a1b.png"), new MdInline(" b "),
            new MdInline("logo", Url: "https://e.org/x.png"), new MdInline(" "), new MdInline("assets/../data.json", Url: "assets/../data.json"),
        ], Markdown.ParseInlines("a ![my plan](assets/0a1b.png) b ![logo](https://e.org/x.png) ![](assets/../data.json)"));
        Assert.Equal([new MdInline("", Image: "0a.jpg")], Markdown.ParseInlines(Markdown.Image("0a.jpg", "")));
        Assert.Equal("![a  b](assets/0a.jpg)", Markdown.Image("0a.jpg", "a] b"));
        Assert.Equal("x plan y [l](https://e.org)", Markdown.WithoutImages("x ![plan](assets/0a.jpg) y [l](https://e.org)"));
    }

    [Theory]
    [InlineData("\n![](assets/0a.png)\n## The **plan**\ntext", "The plan")]
    [InlineData("- [ ] call\n- b", "call")]
    [InlineData("---\n![x](assets/0a.png)", "")]
    [InlineData(null, "")]
    public void Preview_is_the_first_line_with_text(string? text, string expected) => Assert.Equal(expected, Markdown.Preview(text));
}
