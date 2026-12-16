namespace TextFlow.Core.Dictation;

public enum WordRuleMode
{
    /// <summary>Only proposed, once the checker exists (H6.3): the user decides each time.</summary>
    Suggest,

    /// <summary>Changed in every dictation, without asking.</summary>
    AlwaysWhenDictating,
}

/// <summary>One of the user's own rules (V0.2 H6.1): write <paramref name="To"/> instead of <paramref name="From"/>.</summary>
public sealed record WordRule(string From, string To, WordRuleMode Mode);

/// <summary>The user's list of rules, at most one per <see cref="WordRule.From"/> (ignoring case).</summary>
public static class WordRules
{
    public const int MaxLength = 80;
    public const int MaxRules = 200;

    /// <summary>A tidy rule, or null when it is blank, too long or would change nothing.</summary>
    public static WordRule? Create(string? from, string? to, WordRuleMode mode)
    {
        var cleanFrom = Tidy(from);
        var cleanTo = Tidy(to);
        return cleanFrom.Length is 0 or > MaxLength || cleanTo.Length is 0 or > MaxLength || cleanFrom == cleanTo
            ? null
            : new WordRule(cleanFrom, cleanTo, mode);
    }

    /// <summary>A copy with that rule: in the place of the one for the same words, or at the end if there is room.</summary>
    public static IReadOnlyList<WordRule> With(IReadOnlyList<WordRule>? rules, WordRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var current = rules ?? [];
        return current.Any(r => IsSame(r, rule))
            ? [.. current.Select(r => IsSame(r, rule) ? rule : r)]
            : current.Count >= MaxRules ? current : [.. current, rule];
    }

    /// <summary>Only usable rules, the first for each words: settings.json may be edited by hand.</summary>
    public static IReadOnlyList<WordRule> Clean(IEnumerable<WordRule?>? rules) =>
        [.. (rules ?? [])
            .Select(r => r is null ? null : Create(r.From, r.To, r.Mode))
            .OfType<WordRule>()
            .DistinctBy(r => r.From, StringComparer.OrdinalIgnoreCase)
            .Take(MaxRules)];

    private static bool IsSame(WordRule a, WordRule b) => string.Equals(a.From, b.From, StringComparison.OrdinalIgnoreCase);

    private static string Tidy(string? text) =>
        string.Join(' ', (text ?? string.Empty).Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
