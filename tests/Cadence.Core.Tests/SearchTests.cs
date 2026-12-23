using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class SearchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly DataPayload _data = new();
    private readonly Project _project = new() { Name = "Lighthouse" };
    private readonly Epic _epic;

    public SearchTests()
    {
        ProjectList.Add(_data, _project);
        ProjectList.Add(_data, _epic = new Epic { ProjectId = _project.Id, Name = "Performance test" });
    }

    private string[] Titles(string text) => [.. Search.Find(_data, text).Select(h => h.Title)];

    [Fact]
    public void Finds_every_kind_grouped_with_projects_first()
    {
        ProjectList.AddTask(_data, _project, _epic, "Write a lighthouse test plan", Now);
        QuickList.Add(_data, new DateOnly(2026, 12, 24), null, "9:30 Test drive", Now);
        var hits = Search.Find(_data, "T");
        Assert.Equal([SearchKind.Project, SearchKind.Epic, SearchKind.Task, SearchKind.Task], hits.Select(h => h.Kind));
        Assert.Equal("Test drive", hits[2].Title); // starts with it
        Assert.Equal("Thu 24 Dec 2026", hits[2].Detail);
        Assert.Equal("Lighthouse · Performance test", hits[3].Detail);
        Assert.Empty(Search.Find(_data, "  "));
    }

    [Fact]
    public void All_words_in_any_order_without_case_or_accents()
    {
        ProjectList.AddTask(_data, _project, null, "Café menu ontwerpen", Now);
        Assert.Equal(["Café menu ontwerpen"], Titles("MENU cafe"));
        Assert.Empty(Titles("menu thee"));
    }

    [Fact]
    public void Titles_go_before_descriptions_and_open_before_done()
    {
        var described = ProjectList.AddTask(_data, _project, null, "a", Now)!;
        described.DescriptionMd = "First line\nAsk about the **budget** of the whole thing\nLast";
        var done = ProjectList.AddTask(_data, _project, null, "budget 1", Now.AddDays(1))!;
        ProjectList.SetStatus(_data, done, TaskItemStatus.Done, Now.AddDays(1));
        ProjectList.AddTask(_data, _project, null, "budget 2", Now);
        ProjectList.AddTask(_data, _project, null, "the budget", Now);
        var hits = Search.Find(_data, "budget");
        Assert.Equal(["budget 2", "budget 1", "the budget", "a"], hits.Select(h => h.Title));
        Assert.Equal([false, false, false, true], hits.Select(h => h.HasDescription));
        Assert.Equal("Ask about the budget of the whole thing", hits[3].Detail);
    }

    [Theory]
    [InlineData("- **Keep the light on.** A [calm](https://example.com) game", "keep", "Keep the light on. A calm game")]
    [InlineData("See [the plan](https://example.com/budget)", "budget", "…the plan](https://example.com/budget)")]
    [InlineData("0123456789 0123456789 0123456789 0123456789 word after", "word", "…3456789 0123456789 0123456789 word after")]
    public void A_piece_of_text_shows_without_formatting(string text, string find, string detail)
    {
        ProjectList.AddTask(_data, _project, null, "a", Now)!.DescriptionMd = $"First\n{text}\nLast";
        Assert.Equal(detail, Assert.Single(Search.Find(_data, find)).Detail);
    }

    [Fact]
    public void Groups_are_left_out_and_the_number_of_hits_is_limited()
    {
        var group = QuickList.Add(_data, new DateOnly(2026, 12, 24), null, "item group", Now)!;
        DataRules.MakeGroup(group, Now);
        for (var i = 0; i < 40; i++) ProjectList.AddTask(_data, _project, null, $"item {i}", Now);
        Assert.Equal(Search.MaxTasks, Titles("item").Length);
        Assert.DoesNotContain("item group", Titles("item"));
    }
}
