using System.Xml.Linq;
using TextFlow.Core.Checker;
using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Checker;

/// <summary>The user's words and «Sugerir» rules as LanguageTool's custom files (V0.2 H6.3).</summary>
public sealed class CheckerRulesTests
{
    private static readonly string[] Own =
    [
        "TEXTFLOW_PUNTUACION", "TEXTFLOW_GRAMATICA", "TEXTFLOW_PREGUNTAS", "TEXTFLOW_CONCORDANCIA", "TEXTFLOW_VERBOS", "TEXTFLOW_CONSTRUCCION", "TEXTFLOW_CONFUSIONES", "TEXTFLOW_SIMBOLOS",
    ];

    private static WordRule Suggest(string from, string to) => new(from, to, WordRuleMode.Suggest);

    private static WordRule Always(string from, string to) => new(from, to, WordRuleMode.AlwaysWhenDictating);

    private static string[] Lines(string spelling) => spelling.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Spelling_HasOneWordPerLine_EndingWithNewline()
    {
        var text = CheckerRules.Spelling(["Kubernetes", "Zoe"], []);

        Assert.Equal("Kubernetes\nZoe\n", text);
    }

    [Fact]
    public void Spelling_IncludesTheTargetOfRulesInBothModes()
    {
        var text = CheckerRules.Spelling([], [Suggest("one view", "OneView"), Always("pre orden", "pre-orden")]);

        Assert.Equal(["OneView", "pre-orden"], Lines(text));
    }

    [Fact]
    public void Spelling_SplitsPhrasesIntoWords()
    {
        var text = CheckerRules.Spelling(["Banco Sabadell", "Ana  María"], [Suggest("x y", "Mi Empresa")]);

        Assert.Equal(["Banco", "Sabadell", "Ana", "María", "Mi", "Empresa"], Lines(text));
    }

    [Fact]
    public void Spelling_HasNoDuplicates_ButKeepsCaseDifferences()
    {
        var text = CheckerRules.Spelling(["OneView", "oneview", "OneView"], [Suggest("a b", "OneView")]);

        Assert.Equal(["OneView", "oneview"], Lines(text));
    }

    [Theory]
    [InlineData("C#")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("<b>")]
    [InlineData("3")]
    [InlineData("2024")]
    [InlineData("---")]
    public void Spelling_DropsWordsThatMeanSomethingToLanguageTool(string word)
    {
        var text = CheckerRules.Spelling(["válida", word], []);

        Assert.Equal(["válida"], Lines(text));
    }

    [Fact]
    public void Spelling_TrimsSignsAtTheEdges()
    {
        var text = CheckerRules.Spelling(["«Hola»,", "(Zoe).", "¿Quién?", "¡Hey!", "\"Ana\"", "it's", "pre-orden"], []);

        Assert.Equal(["Hola", "Zoe", "Quién", "Hey", "Ana", "it's", "pre-orden"], Lines(text));
    }

    [Fact]
    public void Spelling_WithNothing_IsEmpty()
    {
        Assert.Equal(string.Empty, CheckerRules.Spelling([], []));
    }

    [Fact]
    public void Grammar_OnlyWritesSuggestRules()
    {
        var doc = Parse(CheckerRules.Grammar([Always("aa", "bb"), Suggest("cc", "dd")]));

        var rule = Assert.Single(doc.Descendants("rule"));
        Assert.Equal("dd", rule.Descendants("suggestion").Single().Value);
    }

    [Fact]
    public void Grammar_SplitsAPhraseIntoWordTokens()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("one view", "OneView")]));

        Assert.Equal(["one", "view"], Tokens(doc.Descendants("rule").Single()));
        Assert.Equal("es", doc.Root!.Attribute("lang")!.Value);
    }

    [Fact]
    public void Grammar_PutsEverySignInATokenOfItsOwn()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("pre-orden", "preorden")]));

        Assert.Equal(["pre", "-", "orden"], Tokens(doc.Descendants("rule").Single()));
    }

    [Fact]
    public void Grammar_EscapesXmlSigns_AndTheyComeBackEqual()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("R&D <x>", "I+D \"a\" & <b> >")]));

        var rule = doc.Descendants("rule").Single();
        Assert.Equal(["R", "&", "D", "<", "x", ">"], Tokens(rule));
        Assert.Equal("I+D \"a\" & <b> >", rule.Descendants("suggestion").Single().Value);
    }

    [Fact]
    public void Grammar_OmitsARuleWithABackslashInTheSuggestion()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("aa", @"b\1"), Suggest("cc", "dd")]));

        var rule = Assert.Single(doc.Descendants("rule"));
        Assert.Equal("dd", rule.Descendants("suggestion").Single().Value);
    }

    [Fact]
    public void Grammar_OmitsOnlyTheRuleWithACharacterXmlCannotHold()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("aa", "b\u0001b"), Suggest("c\u0001c", "dd"), Suggest("ee", "ff"), Suggest("gg", "hh")]));

        var rules = doc.Descendants("rule").ToArray();
        Assert.Equal(["ff", "hh"], rules.Select(r => r.Descendants("suggestion").Single().Value));
        Assert.Equal(["TEXTFLOW_1", "TEXTFLOW_2"], rules.Select(r => r.Attribute("id")!.Value));
    }

    [Fact]
    public void Grammar_WithoutSuggestRules_HasNoCategory()
    {
        var doc = Parse(CheckerRules.Grammar([Always("aa", "bb")]));

        Assert.Equal("rules", doc.Root!.Name.LocalName);
        Assert.Equal("es", doc.Root.Attribute("lang")!.Value);
        Assert.Empty(doc.Descendants("category"));
    }

    [Fact]
    public void Grammar_GivesEveryRuleAUniqueId()
    {
        var doc = Parse(CheckerRules.Grammar([Suggest("a1", "b1"), Suggest("a2", "b2"), Suggest("a3", "b3")]));

        var ids = doc.Descendants("rule").Select(r => r.Attribute("id")!.Value).ToArray();
        Assert.Equal(["TEXTFLOW_1", "TEXTFLOW_2", "TEXTFLOW_3"], ids);
        Assert.Equal("TEXTFLOW", doc.Descendants("category").Single().Attribute("id")!.Value);
    }

    [Fact]
    public void Grammar_AlwaysHasTextFlowsRules_WithNothingLeftToExpand()
    {
        var xml = CheckerRules.Grammar([]);

        var categories = XDocument.Parse(xml).Descendants("category").ToArray();
        Assert.Equal(Own, categories.Select(c => c.Attribute("id")!.Value));
        Assert.DoesNotContain("<!DOCTYPE", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("&w;", xml, StringComparison.Ordinal);
        var clause = categories[0].Elements("rulegroup").Single(g => g.Attribute("id")!.Value == "TF_PERO");
        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 9], clause.Elements("rule").Select(r => r.Element("pattern")!.Descendants("token").Count() - 1));
    }

    [Fact]
    public void Grammar_OwnRulesHaveTheirOwnNamesAndSayWhatToWrite()
    {
        var doc = XDocument.Parse(CheckerRules.Grammar([]));

        var names = doc.Descendants("category").Elements().Select(r => r.Attribute("id")!.Value).ToArray();
        Assert.Equal(names.Distinct(StringComparer.Ordinal), names);
        Assert.All(names, name => Assert.StartsWith("TF_", name, StringComparison.Ordinal));
        // A suggestion, or the filter that conjugates the verb.
        Assert.All(doc.Descendants("rule"), r => Assert.True(r.Descendants("suggestion").Any() || r.Element("filter") is not null, r.ToString()));
        Assert.All(doc.Descendants("rule"), r => Assert.NotNull(r.Element("message")));
    }

    [Fact]
    public void Grammar_LeavesNoBlanksAroundASuggestion()
    {
        var doc = XDocument.Parse(CheckerRules.Grammar([Suggest("aa", "bb")]), LoadOptions.PreserveWhitespace);

        Assert.All(doc.Descendants("suggestion"), s => Assert.DoesNotContain(s.Nodes().OfType<XText>(), t => t.Value.Trim() != t.Value));
    }

    /// <summary>Only the user's rules: TextFlow's are always there.</summary>
    private static XDocument Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        doc.Descendants("category").Where(c => Own.Contains(c.Attribute("id")!.Value)).Remove();
        return doc;
    }

    private static string[] Tokens(XElement rule) => [.. rule.Element("pattern")!.Elements("token").Select(t => t.Value)];
}
