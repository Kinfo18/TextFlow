namespace TextFlow.Infrastructure.Checker;

/// <summary>
/// Where the checker lives in the data folder (V0.2 H6.3): LanguageTool trimmed to four languages plus its own Java.
/// A new pack goes to a folder of its own, so it is never mistaken for the old one.
/// </summary>
public sealed record CheckerFiles(string PackPath)
{
    public const string PackName = "lt-1";

    /// <summary>Inside the pack; what the server cannot start without.</summary>
    public static readonly IReadOnlyList<string> RequiredFiles =
    [
        Path.Combine("java", "bin", "java.exe"),
        ServerJar,
        Path.Combine("libs", "languagetool-core.jar"),
        Path.Combine("libs", "spanish-pos-dict.jar"),
        Path.Combine("META-INF", "org", "languagetool", "language-module.properties"),
    ];

    internal const string ServerJar = "languagetool-server.jar";
    internal const string ServerSettings = "textflow.properties";

    private static readonly string Spelling = Path.Combine("org", "languagetool", "resource", "es", "hunspell", "spelling_custom.txt");
    private static readonly string Grammar = Path.Combine("org", "languagetool", "rules", "es", "grammar_custom.xml");

    /// <summary>«Valida los datos» → «Válida los datos»: the one rule that spoiled correct sentences in H6.2.</summary>
    private const string Settings = "disabledRuleIds=DIACRITICS_OTHERS\n";

    public static CheckerFiles In(string dataDirectory) => new(Path.Combine(dataDirectory, "corrector", PackName));

    public string Java => Path.Combine(PackPath, RequiredFiles[0]);

    public static bool IsComplete(string folder) => RequiredFiles.All(name => File.Exists(Path.Combine(folder, name)));

    /// <summary>Writes what the server reads when it starts; one already running does not notice.</summary>
    public async Task WriteRulesAsync(string spelling, string grammar)
    {
        await File.WriteAllTextAsync(Path.Combine(PackPath, Spelling), spelling).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(PackPath, Grammar), grammar).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(PackPath, ServerSettings), Settings).ConfigureAwait(false);
    }
}
