using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H2.4: the user's words, as typed in Configuración and as given to whisper.</summary>
public sealed class DictationVocabularyTests
{
    [Fact]
    public void Parse_AcceptsCommasSemicolonsAndLines_AndDropsBlanksAndRepeats()
    {
        Assert.Equal(["Rider", "OneView", "Back Office", "Jira"], DictationVocabulary.Parse(" Rider, OneView;;\r\nBack   Office.\nrider, Jira ,"));
    }

    [Fact]
    public void Prompt_KeepsTheSpelling()
    {
        Assert.Equal("Soporte de pedidos a domicilio: Rider, OneView.", DictationVocabulary.Prompt(["Rider", "OneView"]));
    }

    [Fact]
    public void Prompt_WithoutChoice_UsesTheDefaults()
    {
        var prompt = DictationVocabulary.Prompt(null);

        Assert.Contains("rider", prompt, StringComparison.Ordinal);
        Assert.Contains("OneView, Backoffice.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_WithNoWords_IsNoHint() => Assert.Null(DictationVocabulary.Prompt([]));

    [Fact]
    public void Parse_KeepsTheFirstWordsThatFit()
    {
        var words = DictationVocabulary.Parse(string.Join(',', Enumerable.Range(0, 200).Select(i => $"palabra{i}")));

        Assert.Equal("palabra0", words[0]);
        Assert.True(DictationVocabulary.Format(words).Length <= DictationVocabulary.MaxCharacters);
        Assert.Empty(DictationVocabulary.Parse(new string('x', 41)));
    }

    [Fact]
    public void Prompt_SurvivesAHandEditedSettingsFile() => Assert.Null(DictationVocabulary.Prompt([null!, " ", ""]));
}
