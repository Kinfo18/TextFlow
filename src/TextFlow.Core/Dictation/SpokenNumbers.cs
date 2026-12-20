using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TextFlow.Core.Dictation;

/// <summary>
/// Writes dictated Spanish numbers and times with digits: "veinte minutos" → "20 minutos", "las cuatro y media" →
/// "las 4:30". Parakeet always spells them out and whisper does so now and then, so both engines go through here.
/// What is not clearly a number stays as heard: "un", "una", "mil gracias", "cada uno". Pure: any thread.
/// </summary>
public static partial class SpokenNumbers
{
    private const int MatchTimeoutMs = 50;
    private const int Thousand = 1_000;
    private const int Million = 1_000_000;
    private const int MaxHour = 24;
    private const int MinutesPerHour = 60;
    private const int FirstTwoDigitMinute = 10;

    private static readonly FrozenDictionary<string, int> Units = Map(
        ("un", 1), ("uno", 1), ("una", 1), ("dos", 2), ("tres", 3), ("cuatro", 4), ("cinco", 5), ("seis", 6),
        ("siete", 7), ("ocho", 8), ("nueve", 9));

    // Nothing can follow these inside the same group of three digits.
    private static readonly FrozenDictionary<string, int> TeensAndTwenties = Map(
        ("diez", 10), ("once", 11), ("doce", 12), ("trece", 13), ("catorce", 14), ("quince", 15),
        ("dieciséis", 16), ("dieciseis", 16), ("diecisiete", 17), ("dieciocho", 18), ("diecinueve", 19), ("veinte", 20),
        ("veintiún", 21), ("veintiun", 21), ("veintiuno", 21), ("veintiuna", 21), ("veintidós", 22), ("veintidos", 22),
        ("veintitrés", 23), ("veintitres", 23), ("veinticuatro", 24), ("veinticinco", 25), ("veintiséis", 26),
        ("veintiseis", 26), ("veintisiete", 27), ("veintiocho", 28), ("veintinueve", 29));

    private static readonly FrozenDictionary<string, int> Tens = Map(
        ("treinta", 30), ("cuarenta", 40), ("cincuenta", 50), ("sesenta", 60), ("setenta", 70), ("ochenta", 80), ("noventa", 90));

    private static readonly FrozenDictionary<string, int> Hundreds = Map(
        ("ciento", 100), ("doscientos", 200), ("doscientas", 200), ("trescientos", 300), ("trescientas", 300),
        ("cuatrocientos", 400), ("cuatrocientas", 400), ("quinientos", 500), ("quinientas", 500), ("seiscientos", 600),
        ("seiscientas", 600), ("setecientos", 700), ("setecientas", 700), ("ochocientos", 800), ("ochocientas", 800),
        ("novecientos", 900), ("novecientas", 900));

    /// <summary>After these, "uno" is the number and not the pronoun: "opción uno".</summary>
    private static readonly FrozenSet<string> NumberedThings = FrozenSet.ToFrozenSet(
        [
            "número", "numero", "opción", "opcion", "paso", "punto", "nivel", "piso", "caso", "línea", "linea", "mesa", "fase",
            "versión", "version", "parte", "capítulo", "página", "día", "artículo", "ítem", "turno", "caja", "puerta", "torre",
            "bloque", "local", "ruta", "grupo", "tipo",
        ],
        StringComparer.Ordinal);

    private static readonly FrozenSet<string> BeforeOneOClock = FrozenSet.ToFrozenSet(
        ["a", "desde", "hasta", "es", "sobre", "para"], StringComparer.Ordinal);

    /// <exception cref="RegexMatchTimeoutException">It took too long: use the text as heard.</exception>
    public static string Write(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = WordPattern().Matches(text).Select(m => new Word(m.Value.ToLowerInvariant(), m.Index, m.Index + m.Length)).ToArray();
        var phrase = new Phrase(text, words);
        var result = new StringBuilder(text.Length);
        var copied = 0;
        for (var i = 0; i < words.Length;)
        {
            if ((Time(phrase, i) ?? Cardinal(phrase, i)) is not { } found)
            {
                i++;
                continue;
            }

            if (found.Text is not null)
            {
                result.Append(text, copied, words[i].Start - copied).Append(found.Text);
                copied = words[found.Next - 1].End;
            }

            i = found.Next;
        }

        return result.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>A lowercase word that is a number by itself; not "un" or "una", which are mostly articles.</summary>
    internal static bool IsNumberWord(string word) =>
        word is "cero" or "cien" or "mil" or "uno"
        || (Units.ContainsKey(word) && word is not ("un" or "una"))
        || TeensAndTwenties.ContainsKey(word) || Tens.ContainsKey(word) || Hundreds.ContainsKey(word);

    private static Written? Cardinal(Phrase phrase, int i)
    {
        if (Number(phrase, i) is not { } number)
        {
            return null;
        }

        // "5 mil doscientos" came half in digits: converting the rest would read "5 1200".
        var continuesDigits = phrase.Is(i, "mil") && phrase.Joined(i - 1) && phrase.IsDigits(i - 1);
        if (continuesDigits || (number.Next == i + 1 && !StandsAlone(phrase, i)))
        {
            return new Written(null, number.Next);
        }

        var last = phrase[number.Next - 1];
        if (last is "millón" or "millon" or "millones")
        {
            // "un millón" reads better as heard; "2 millones" better than 2000000.
            return number.Value == Million
                ? new Written(null, number.Next)
                : new Written($"{Digits(number.Value / Million)} {last}", number.Next);
        }

        return new Written(Digits(number.Value), number.Next);
    }

    /// <summary>Whether a one-word number is meant as one.</summary>
    private static bool StandsAlone(Phrase phrase, int i) => phrase[i] switch
    {
        "un" or "una" or "mil" or "ciento" => false, // "un pedido", "mil gracias", "por ciento"
        "uno" => IsOneTheNumber(phrase, i),
        _ => true,
    };

    private static bool IsOneTheNumber(Phrase phrase, int i)
    {
        if (phrase[i - 1] == "cada")
        {
            return false;
        }

        return phrase.Count == 1
            || NumberedThings.Contains(phrase[i - 1])
            || (phrase.Is(i + 1, "por") && phrase.Is(i + 2, "ciento"))
            || IsListed(phrase, i - 1, -1)
            || IsListed(phrase, i + 1, +1);
    }

    /// <summary>Another number right beside it: "uno dos tres", "uno, dos", "uno o dos".</summary>
    private static bool IsListed(Phrase phrase, int i, int step)
    {
        var other = phrase[i] is "y" or "o" ? i + step : i;
        return phrase.SameClause(Math.Min(other, i - step), Math.Max(other, i - step))
            && (IsNumberWord(phrase[other]) || phrase.IsDigits(other));
    }

    /// <summary>"las cuatro y media", "las 3 menos cuarto", "tres quince de la tarde", "a la una".</summary>
    private static Written? Time(Phrase phrase, int i)
    {
        if (HourOrMinute(phrase, i) is not { Value: >= 1 and <= MaxHour } hour)
        {
            return null;
        }

        var hasArticle = phrase.Joined(i - 1) && phrase[i - 1] == (hour.Value == 1 ? "la" : "las");
        if (Minutes(phrase, hour.Next, isRange: phrase[i - 2] == "entre") is { } minutes
            && (hasArticle || DayPart().IsMatch(phrase.After(minutes.Next))))
        {
            var isBefore = minutes.Value < 0;
            var shownHour = !isBefore ? hour.Value : hour.Value == 1 ? 12 : hour.Value - 1;
            var shownMinutes = isBefore ? minutes.Value + MinutesPerHour : minutes.Value;
            return new Written(string.Create(CultureInfo.InvariantCulture, $"{shownHour}:{shownMinutes:00}"), minutes.Next);
        }

        // The other hours on the dot are plain numbers; "una" needs to be told from the article.
        var isOneOClock = phrase[i] == "una" && hasArticle && !TheOther().IsMatch(phrase.After(hour.Next))
            && (BeforeOneOClock.Contains(phrase[i - 2]) || DayPart().IsMatch(phrase.After(hour.Next)));
        return isOneOClock ? new Written("1", hour.Next) : null;
    }

    /// <summary>The minutes after the hour; negative for "menos".</summary>
    /// <param name="isRange">"entre las cinco y diez" may be two hours.</param>
    private static Parsed? Minutes(Phrase phrase, int i, bool isRange)
    {
        if (!phrase.Joined(i - 1))
        {
            return null;
        }

        var isBefore = phrase.Is(i, "menos");
        var hasLink = isBefore || phrase.Is(i, "y");
        var at = hasLink ? i + 1 : i;
        if (hasLink && !phrase.Joined(i))
        {
            return null;
        }

        if (hasLink && phrase[at] is "cuarto" or "media" && !(isBefore && phrase.Is(at, "media")))
        {
            var part = phrase.Is(at, "media") ? 30 : 15;
            return new Parsed(isBefore ? -part : part, at + 1);
        }

        if (!hasLink && phrase.Is(at, "cero") && phrase.Joined(at) && Units.TryGetValue(phrase[at + 1], out var unit))
        {
            return new Parsed(unit, at + 2); // "las tres cero cinco"
        }

        if ((isRange && !isBefore) || HourOrMinute(phrase, at) is not { Value: > 0 and < MinutesPerHour } minutes)
        {
            return null;
        }

        var saysMinutes = phrase.Joined(minutes.Next - 1) && phrase[minutes.Next] is "minuto" or "minutos";
        var isClear = minutes.Value >= FirstTwoDigitMinute || (hasLink && (minutes.Value == 5 || saysMinutes));
        return isClear
            ? new Parsed(isBefore ? -minutes.Value : minutes.Value, saysMinutes ? minutes.Next + 1 : minutes.Next)
            : null;
    }

    private static Parsed? HourOrMinute(Phrase phrase, int i) =>
        phrase.IsDigits(i) && phrase[i].Length <= 2
            ? new Parsed(int.Parse(phrase[i], NumberStyles.None, CultureInfo.InvariantCulture), i + 1)
            : Number(phrase, i);

    /// <summary>The longest well-formed number starting at this word, below a thousand million.</summary>
    private static Parsed? Number(Phrase phrase, int i)
    {
        if (phrase.Is(i, "cero"))
        {
            return new Parsed(0, i + 1);
        }

        if (BelowMillion(phrase, i) is not { } first)
        {
            return null;
        }

        if (!phrase.Joined(first.Next - 1) || phrase[first.Next] is not ("millón" or "millon" or "millones") || first.Value >= Thousand)
        {
            return first;
        }

        var millions = new Parsed(first.Value * Million, first.Next + 1);
        return phrase.Joined(first.Next) && BelowMillion(phrase, millions.Next) is { } rest
            ? new Parsed(millions.Value + rest.Value, rest.Next)
            : millions;
    }

    private static Parsed? BelowMillion(Phrase phrase, int i)
    {
        var group = BelowThousand(phrase, i);
        var at = group?.Next ?? i;
        if (!phrase.Is(at, "mil") || (group is not null && !phrase.Joined(at - 1)))
        {
            return group;
        }

        var thousands = new Parsed((group?.Value ?? 1) * Thousand, at + 1);

        // "dos mil tres mil" is two numbers, not 2003 and a loose "mil".
        return phrase.Joined(at) && BelowThousand(phrase, at + 1) is { } rest
            && !(phrase.Joined(rest.Next - 1) && phrase[rest.Next] is "mil" or "millones")
            ? new Parsed(thousands.Value + rest.Value, rest.Next)
            : thousands;
    }

    private static Parsed? BelowThousand(Phrase phrase, int i)
    {
        if (phrase.Is(i, "cien"))
        {
            return new Parsed(100, i + 1);
        }

        if (!Hundreds.TryGetValue(phrase[i], out var hundreds))
        {
            return BelowHundred(phrase, i);
        }

        return phrase.Joined(i) && BelowHundred(phrase, i + 1) is { } rest
            ? new Parsed(hundreds + rest.Value, rest.Next)
            : new Parsed(hundreds, i + 1);
    }

    private static Parsed? BelowHundred(Phrase phrase, int i)
    {
        if (Units.TryGetValue(phrase[i], out var value) || TeensAndTwenties.TryGetValue(phrase[i], out value))
        {
            return new Parsed(value, i + 1);
        }

        if (!Tens.TryGetValue(phrase[i], out var tens))
        {
            return null;
        }

        return phrase.Joined(i) && phrase.Is(i + 1, "y") && phrase.Joined(i + 1) && Units.TryGetValue(phrase[i + 2], out var unit)
            ? new Parsed(tens + unit, i + 3)
            : new Parsed(tens, i + 1);
    }

    private static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static FrozenDictionary<string, int> Map(params (string Word, int Value)[] words) =>
        words.ToFrozenDictionary(w => w.Word, w => w.Value, StringComparer.Ordinal);

    // Whole words only: nothing inside a mail, an address, 3.5 or 10:30.
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}_@/\\]|[\p{L}\p{N}][.:,'’-])(?:\p{L}+|\d+)(?![\p{L}\p{N}_@/\\]|[.:,'’-][\p{L}\p{N}])",
        RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex WordPattern();

    [GeneratedRegex(
        @"^\s+(?:de\s+la\s+(?:mañana|tarde|noche|madrugada)|del\s+mediodía|en\s+punto|[ap]\.?\s?m)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex DayPart();

    [GeneratedRegex(@"^\s+(?:y|o|ni)\s+(?:a\s+)?la\s+otra(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeoutMs)]
    private static partial Regex TheOther();

    private readonly record struct Word(string Text, int Start, int End);

    /// <param name="Next">The word after the number.</param>
    private readonly record struct Parsed(int Value, int Next);

    /// <param name="Text">Null to leave those words as heard.</param>
    private readonly record struct Written(string? Text, int Next);

    /// <summary>The words with their separators; out of range is an empty word.</summary>
    private readonly record struct Phrase(string Text, Word[] Words)
    {
        public int Count => Words.Length;

        public string this[int i] => i >= 0 && i < Words.Length ? Words[i].Text : string.Empty;

        public bool Is(int i, string word) => this[i] == word;

        public bool IsDigits(int i) => this[i] is { Length: > 0 } word && char.IsAsciiDigit(word[0]);

        /// <summary>Only blanks between this word and the next.</summary>
        public bool Joined(int i) => i >= 0 && i + 1 < Words.Length && Between(i).IsWhiteSpace();

        /// <summary>Only blanks and commas from one word to the other, whatever is in between.</summary>
        public bool SameClause(int from, int to)
        {
            if (from < 0 || to >= Words.Length)
            {
                return false;
            }

            for (var i = from; i < to; i++)
            {
                if (!Between(i).Trim(" ,").IsEmpty)
                {
                    return false;
                }
            }

            return true;
        }

        public string After(int next) => next > 0 && next <= Words.Length ? Text[Words[next - 1].End..] : string.Empty;

        private ReadOnlySpan<char> Between(int i) => Text.AsSpan(Words[i].End, Words[i + 1].Start - Words[i].End);
    }
}
