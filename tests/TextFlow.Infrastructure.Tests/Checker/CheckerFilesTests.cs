using TextFlow.Infrastructure.Checker;

namespace TextFlow.Infrastructure.Tests.Checker;

/// <summary>The files the checker's server reads when it starts (V0.2 H6.3).</summary>
public sealed class CheckerFilesTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "textflow-checker-files-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task WriteRules_WritesTheTwoRuleFilesAndTheSettings_WithoutBom()
    {
        var files = CheckerFiles.In(_data);
        var spelling = Path.Combine(files.PackPath, "org", "languagetool", "resource", "es", "hunspell");
        var grammar = Path.Combine(files.PackPath, "org", "languagetool", "rules", "es");
        Directory.CreateDirectory(spelling);
        Directory.CreateDirectory(grammar);

        await files.WriteRulesAsync("Zoe\nOneView\n", "<rules lang=\"es\"/>");

        var spellingFile = Path.Combine(spelling, "spelling_custom.txt");
        var grammarFile = Path.Combine(grammar, "grammar_custom.xml");
        var settingsFile = Path.Combine(files.PackPath, "textflow.properties");
        Assert.Equal("Zoe\nOneView\n", await File.ReadAllTextAsync(spellingFile));
        Assert.Equal("<rules lang=\"es\"/>", await File.ReadAllTextAsync(grammarFile));
        Assert.StartsWith("disabledRuleIds=", await File.ReadAllTextAsync(settingsFile), StringComparison.Ordinal);
        foreach (var file in new[] { spellingFile, grammarFile, settingsFile })
        {
            var start = (await File.ReadAllBytesAsync(file)).Take(3).ToArray();
            Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, start);
        }
    }
}
