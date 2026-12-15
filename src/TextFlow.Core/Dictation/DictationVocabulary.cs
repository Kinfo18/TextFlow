namespace TextFlow.Core.Dictation;

/// <summary>
/// The user's own words (V0.2 H2.4): names and terms whisper would otherwise misspell, given to it as a hint and written
/// the way they are spelled here. Edited in Configuración as one comma-separated line.
/// </summary>
public static class DictationVocabulary
{
    /// <summary>Whisper reads at most ~224 tokens of hint and drops the rest, so the words share this many characters.</summary>
    public const int MaxCharacters = 500;

    private const int MaxWordLength = 40;

    // The sentence gives whisper the subject; H0.2 measured it with these words: 3.0 → 2.4 % WER in a quiet room.
    private const string Context = "Soporte de pedidos a domicilio: ";

    public static IReadOnlyList<string> DefaultWords { get; } =
    [
        "rider", "pickup", "dropoff", "pedido", "orden", "reembolso", "cupón", "stock", "standup", "dashboard", "ticket", "Jira",
        "Slack", "OneView", "Backoffice",
    ];

    /// <summary>Words separated by commas, semicolons or line breaks; blanks, repeats and what does not fit are left out.</summary>
    public static IReadOnlyList<string> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Clean(text.Split([',', ';', '\r', '\n']));
    }

    public static string Format(IEnumerable<string> words) => string.Join(", ", words);

    /// <summary>The hint for whisper; null when there are no words.</summary>
    /// <param name="words">Null uses <see cref="DefaultWords"/>. Cleaned here too: settings.json may be edited by hand.</param>
    public static string? Prompt(IEnumerable<string>? words)
    {
        var clean = Clean(words ?? DefaultWords);
        return clean.Count == 0 ? null : $"{Context}{Format(clean)}.";
    }

    private static List<string> Clean(IEnumerable<string?> words)
    {
        var kept = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var length = 0;
        foreach (var raw in words)
        {
            var word = string.Join(' ', (raw ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
            if (word.Length is 0 or > MaxWordLength || length + word.Length + 2 > MaxCharacters || !seen.Add(word))
            {
                continue;
            }

            kept.Add(word);
            length += word.Length + 2; // ", "
        }

        return kept;
    }
}
