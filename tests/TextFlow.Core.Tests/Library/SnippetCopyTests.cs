using TextFlow.Core.Library;

namespace TextFlow.Core.Tests.Library;

public sealed class SnippetCopyTests
{
    private static readonly LibrarySnippet Source = new(
        "tf-original", "Saludo", "Hola, {{nombre}}\nUn saludo", IsRichText: true, ["sal", "hola"], SnippetMode.AfterDelimiter,
        Enabled: false, SendEnter: true);

    [Fact]
    public void Of_GetsAFreshId_AndMarksTheNameAsACopy()
    {
        var copy = SnippetCopy.Of(Source);

        Assert.NotEqual(Source.Id, copy.Id);
        Assert.StartsWith("tf-", copy.Id, StringComparison.Ordinal);
        Assert.Equal("Saludo (copia)", copy.Name);
    }

    [Fact]
    public void Of_LeavesOutTheAbbreviations_SoTheCopyNeverClashesWithTheOriginal()
    {
        Assert.Empty(SnippetCopy.Of(Source).Abbreviations);
    }

    [Fact]
    public void Of_KeepsTheTextAndSettings()
    {
        var copy = SnippetCopy.Of(Source);

        Assert.Equal(Source.Content, copy.Content);
        Assert.Equal(Source.IsRichText, copy.IsRichText);
        Assert.Equal(Source.Mode, copy.Mode);
        Assert.Equal(Source.Enabled, copy.Enabled);
        Assert.Equal(Source.SendEnter, copy.SendEnter);
    }

    [Fact]
    public void Of_TwoCopies_GetDifferentIds()
    {
        Assert.NotEqual(SnippetCopy.Of(Source).Id, SnippetCopy.Of(Source).Id);
    }

    [Fact]
    public void Of_ANamelessSnippet_IsNamedAfterItsFirstAbbreviation()
    {
        var copy = SnippetCopy.Of(Source with { Name = " " });

        Assert.Equal("sal (copia)", copy.Name);
    }

    [Fact]
    public void Of_TheCopy_PassesTheEditorsValidation()
    {
        var (snippet, errors) = SnippetDraft.From(SnippetCopy.Of(Source)).ToSnippet();

        Assert.Empty(errors);
        Assert.NotNull(snippet);
    }
}
