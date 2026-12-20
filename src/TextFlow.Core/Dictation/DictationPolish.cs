using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TextFlow.Core.Dictation;

/// <summary>
/// Last touch on a dictated phrase before it is typed (V0.2 H6.1, H4.3): spaces, signs, the first capital, numbers and
/// times in digits (<see cref="SpokenNumbers"/>) and the user's <see cref="WordRuleMode.AlwaysWhenDictating"/> rules. It never rewrites, and never adds or removes the final period.
/// Mails, addresses and numbers such as 3.5 or 10:30 are left as heard. Pure and immutable: any thread.
/// </summary>
public sealed partial class DictationPolish
{
    /// <summary>Per search; a normal phrase takes well under 1 ms.</summary>
    private const int MatchTimeoutMs = 50;

    /// <summary>Mail, address, number with separators, or a name with dots (empresa.com, v3.5).</summary>
    private const string Untouchable =
        @"(?<keep>(?:https?://|www\.)\S+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+|\d+(?:[.,:/-]\d+)+|[\w-]+(?:\.[\w-]+)+(?:/\S*)?)";

    private const string SentenceEnds = ".!?…";
    private const string Openers = "¿¡\"'«“(";

    private readonly Dictionary<string, string> _replacements;
    private readonly Regex? _rules;

    public DictationPolish(IEnumerable<WordRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var always = WordRules.Clean(rules).Where(r => r.Mode == WordRuleMode.AlwaysWhenDictating).ToArray();
        _replacements = always.ToDictionary(r => r.From, r => r.To, StringComparer.OrdinalIgnoreCase);
        if (always.Length > 0)
        {
            // Longest first: "one view" must win over "one". One pass: a replacement is never replaced again.
            var words = string.Join('|', always.Select(r => r.From).OrderByDescending(f => f.Length).Select(Pattern));
            _rules = new Regex(
                $@"{Untouchable}|(?<![\p{{L}}\p{{N}}_])(?:{words})(?![\p{{L}}\p{{N}}_])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(MatchTimeoutMs));
        }
    }

    /// <exception cref="RegexMatchTimeoutException">It took too long: use the text as heard.</exception>
    public string Apply(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // The capital goes before the rules: the user's own spelling ("iView") has the last word.
        var tidy = Capitalize(WriteNumbers(TidySigns(text)));
        return _rules is null ? tidy : _rules.Replace(tidy, match => Replacement(tidy, match));
    }

    /// <summary>Numbers in digits, except in the words of the user's own rules: those must still match.</summary>
    private string WriteNumbers(string text)
    {
        if (_rules is null)
        {
            return SpokenNumbers.Write(text);
        }

        var result = new StringBuilder(text.Length);
        var from = 0;
        foreach (Match match in _rules.Matches(text))
        {
            result.Append(SpokenNumbers.Write(text[from..match.Index])).Append(match.Value);
            from = match.Index + match.Length;
        }

        return result.Append(SpokenNumbers.Write(text[from..])).ToString();
    }

    private static string Pattern(string from) => string.Join(@"\s+", from.Split(' ').Select(Regex.Escape));

    private static string TidySigns(string text)
    {
        var spaced = Blanks().Replace(text, " ").Trim();
        var closed = SpaceBeforeSign().Replace(spaced, string.Empty);
        var opened = SpaceAfterOpener().Replace(closed, string.Empty);
        var single = RepeatedComma().Replace(opened, ",");
        return MissingSpace().Replace(single, match => match.Groups["keep"].Success ? match.Value : match.Value + " ");
    }

    private static string Capitalize(string text)
    {
        var start = 0;
        while (start < text.Length && (Openers.Contains(text[start], StringComparison.Ordinal) || text[start] == ' '))
        {
            start++;
        }

        if (start == text.Length || !char.IsLower(text[start]))
        {
            return text;
        }

        var end = text.IndexOf(' ', start);
        var word = text.AsSpan(start, (end < 0 ? text.Length : end) - start);
        var hasOwnSpelling = word.ContainsAnyInRange('A', 'Z'); // iPhone, eBay
        var untouchable = UntouchableStart().Match(text, start);
        return hasOwnSpelling || (untouchable.Success && untouchable.Index == start) ? text : CapitalAt(text, start);
    }

    private string Replacement(string text, Match match)
    {
        if (match.Groups["keep"].Success
            || !_replacements.TryGetValue(Blanks().Replace(match.Value, " "), out var replacement))
        {
            return match.Value;
        }

        var takesCapital = char.IsUpper(match.Value[0]) && !replacement.Any(char.IsUpper) && StartsSentence(text, match.Index);
        return takesCapital ? CapitalAt(replacement, 0) : replacement;
    }

    private static bool StartsSentence(string text, int index)
    {
        var before = text.AsSpan(0, index).TrimEnd(" " + Openers);
        return before.IsEmpty || SentenceEnds.Contains(before[^1], StringComparison.Ordinal);
    }

    private static string CapitalAt(string text, int index) =>
        string.Concat(text.AsSpan(0, index), char.ToUpper(text[index], CultureInfo.InvariantCulture).ToString(), text.AsSpan(index + 1));

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex Blanks();

    // ":" and "." only when no number follows: "10 : 30" is left as heard.
    [GeneratedRegex(@" (?=[,;!?…)](?:[\s,;.!?…)]|$)|[:.](?: \D|$))", RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex SpaceBeforeSign();

    [GeneratedRegex(@"(?<=[¿¡(]) ", RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex SpaceAfterOpener();

    [GeneratedRegex(",{2,}", RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex RepeatedComma();

    [GeneratedRegex(Untouchable + @"|(?<=\p{L})[,;](?=\p{L})", RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex MissingSpace();

    [GeneratedRegex(Untouchable, RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex UntouchableStart();
}
