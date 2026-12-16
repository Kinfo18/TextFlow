using TextFlow.App;
using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

public sealed class WordRulesTests
{
    [Fact]
    public void Create_TidiesBothSides()
    {
        Assert.Equal(
            new WordRule("one view", "OneView", WordRuleMode.AlwaysWhenDictating),
            WordRules.Create("  one   view ", " OneView ", WordRuleMode.AlwaysWhenDictating));
    }

    [Theory]
    [InlineData("", "algo")]
    [InlineData("algo", "  ")]
    [InlineData("igual", "igual")]
    public void Create_RefusesWhatWouldDoNothing(string from, string to) =>
        Assert.Null(WordRules.Create(from, to, WordRuleMode.Suggest));

    [Fact]
    public void Create_AcceptsAChangeOfCaseOnly() => Assert.NotNull(WordRules.Create("jira", "Jira", WordRuleMode.AlwaysWhenDictating));

    [Fact]
    public void Create_RefusesTooLongText() =>
        Assert.Null(WordRules.Create(new string('a', WordRules.MaxLength + 1), "b", WordRuleMode.Suggest));

    [Fact]
    public void With_ReplacesTheRuleForTheSameWords_InItsPlace()
    {
        WordRule[] rules = [Rule("orden", "pedido"), Rule("one view", "OneView")];

        var changed = WordRules.With(rules, Rule("Orden", "Pedido"));

        Assert.Equal([Rule("Orden", "Pedido"), Rule("one view", "OneView")], changed);
        Assert.Equal("orden", rules[0].From); // the original list is untouched
    }

    [Fact]
    public void With_AddsANewRuleAtTheEnd_UpToTheLimit()
    {
        var full = Enumerable.Range(0, WordRules.MaxRules).Select(i => Rule($"w{i}", "x")).ToArray();

        Assert.Equal([Rule("a", "b")], WordRules.With(null, Rule("a", "b")));
        Assert.Equal(WordRules.MaxRules, WordRules.With(full, Rule("new", "x")).Count);
    }

    [Fact]
    public void Clean_DropsWhatAHandEditedFileMayBring()
    {
        WordRule?[] rules = [null, new(null!, "x", WordRuleMode.Suggest), Rule(" a ", "b"), Rule("A", "c")];

        Assert.Equal([Rule("a", "b")], WordRules.Clean(rules!));
        Assert.Empty(WordRules.Clean(null));
    }

    [Fact]
    public void Rules_SurviveTheSettingsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"textflow-settings-{Guid.NewGuid():N}.json");
        try
        {
            WordRule[] rules = [Rule("one view", "OneView"), new("orden", "pedido", WordRuleMode.Suggest)];
            (new AppSettings() with { WordRules = rules }).Save(path);

            Assert.Equal(rules, AppSettings.Load(path).WordRules!);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static WordRule Rule(string from, string to) => new(from, to, WordRuleMode.AlwaysWhenDictating);
}
