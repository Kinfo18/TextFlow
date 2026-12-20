using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using TextFlow.Contracts.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>Why a transcription is offered instead of typed (V0.2 H4.1). Only the reason is logged, never the text.</summary>
public enum DictationDoubt
{
    None,

    /// <summary>One of the stock phrases whisper invents out of noise ("Sous-titrage…", "Gracias por ver el video").</summary>
    KnownInvention,

    /// <summary>Not Spanish: dictation is Spanish only, so whisper did not understand.</summary>
    OtherLanguage,

    /// <summary>The same words over and over: whisper got stuck in a loop.</summary>
    Repetition,

    /// <summary>Whisper itself was unsure of the words (very fast speech, loud background).</summary>
    LowConfidence,
}

/// <summary>
/// Decides whether a transcription can be typed as it is (V0.2 H4.1). Prefers trusting: a wrong doubt costs the user a
/// paste, so every rule needs clear evidence.
/// </summary>
public static class DictationTextCheck
{
    /// <summary>
    /// Measured on the H0.2 corpus at 1×, 1.5× and 1.9× speed (220 phrases): below this, 9 phrases and all 9 had a
    /// third or more of their words wrong. At 0.70 it would also have doubted 3 good ones.
    /// </summary>
    public const double MinConfidence = 0.65;

    private const int MaxLoopWords = 6;
    private const int MinLoopRepeats = 3;
    private const int MinSingleWordRepeats = 6; // "no, no, no, no" is how people talk
    private const int MinForeignWords = 2;
    private const double MinForeignShare = 0.4; // quoting an English button inside a Spanish sentence is fine
    private const int MinForeignLetters = 2; // one may be a name: Škoda, Strauß

    private static readonly string[] InventedStarts = ["sous titrage", "subtítulos realizados por", "subtítulos por la comunidad"];

    private static readonly FrozenSet<string> InventedPhrases = FrozenSet.ToFrozenSet(
        ["gracias por ver el video", "gracias por ver el vídeo", "gracias por ver", "suscríbete al canal"], StringComparer.Ordinal);

    // Frequent words of the languages whisper drifts to; none is also a Spanish word.
    private static readonly FrozenSet<string> ForeignWords = FrozenSet.ToFrozenSet(
        [
            "the", "and", "you", "is", "to", "of", "that", "what", "this", "for", "are", "with", "have", "we", "they", "them",
            "je", "vous", "nous", "est", "dans", "pour", "avec", "votre", "une", "pas", "et",
            "não", "você", "uma", "isso", "eu", "é", "fazer", "muito",
        ],
        StringComparer.Ordinal);

    // Latin letters that Spanish (and the odd loanword) never uses.
    private const string ForeignLetters = "ðþæøåßłşğıőűčšžřěđ";

    public static DictationDoubt Evaluate(string text, TranscriptionQuality? quality)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = Words(text);
        var plain = string.Join(' ', words);

        if (InventedPhrases.Contains(plain) || InventedStarts.Any(start => plain.StartsWith(start, StringComparison.Ordinal)))
        {
            return DictationDoubt.KnownInvention;
        }

        if (HasForeignLetters(plain) || IsForeign(words))
        {
            return DictationDoubt.OtherLanguage;
        }

        if (IsLoop(words))
        {
            return DictationDoubt.Repetition;
        }

        // Null: the engine gives no confidence (Parakeet on the CPU, V0.2 H4.2), which is not a doubt.
        return quality?.Confidence is { } confidence && confidence < MinConfidence ? DictationDoubt.LowConfidence : DictationDoubt.None;
    }

    public static int CountWords(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Words(text).Length;
    }

    private static string[] Words(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormC).ToLower(CultureInfo.InvariantCulture))
        {
            clean.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>A letter beyond Latin Extended-A (Cyrillic, Japanese…) or several no Spanish text has.</summary>
    private static bool HasForeignLetters(string text) =>
        text.Any(c => char.IsLetter(c) && c > 'ſ') || text.Count(c => ForeignLetters.Contains(c, StringComparison.Ordinal)) >= MinForeignLetters;

    private static bool IsForeign(string[] words)
    {
        var foreign = words.Count(ForeignWords.Contains);
        return foreign >= MinForeignWords && foreign >= words.Length * MinForeignShare;
    }

    private static bool IsLoop(string[] words)
    {
        for (var size = 1; size <= MaxLoopWords; size++)
        {
            var needed = size == 1 ? MinSingleWordRepeats : MinLoopRepeats;
            var matching = 0; // consecutive words equal to the one `size` places before
            for (var i = size; i < words.Length; i++)
            {
                matching = words[i] == words[i - size] && !IsNumber(words[i]) ? matching + 1 : 0;
                if (matching >= size * (needed - 1))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Dictated phone or order numbers repeat digits legitimately, spelled out too (the CPU engine does).</summary>
    private static bool IsNumber(string word) => word.All(char.IsDigit) || SpokenNumbers.IsNumberWord(word);
}
