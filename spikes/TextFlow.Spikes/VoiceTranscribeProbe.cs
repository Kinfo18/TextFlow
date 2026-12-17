using System.Diagnostics;
using System.Globalization;
using System.Text;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;
using TextFlow.VoiceWorker.Speech;

namespace TextFlow.Spikes;

/// <summary>
/// V0.2 H2.1 by hand: the worker's own Whisper code (<see cref="WhisperSpeechModels"/>, the same processor reuse and
/// prompt as a dictation) over the H0.2 corpus recordings. Prints only per-phrase error counts and times, never the text
/// (the recordings are the user's voice). Compare with H0.2: 2.4 % WER in silence, 0.39 s warm.
/// Usage: <c>voice-transcribe corpus.tsv carpeta-wav modelo.bin|carpeta-parakeet carpeta-paquete-gpu|- [n] [palabras]</c>.
/// </summary>
internal static class VoiceTranscribeProbe
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 4)
        {
            Console.WriteLine("Uso: voice-transcribe corpus.tsv carpeta-wav modelo.bin carpeta-paquete-gpu [n] [palabras]");
            return 2;
        }

        var limit = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : int.MaxValue;
        var prompt = DictationVocabulary.Prompt(args.Length > 5 ? DictationVocabulary.Parse(args[5]) : null);
        var items = LoadCorpus(args[0], args[1]).Take(limit).ToList();
        Console.WriteLine($"Frases: {items.Count}");

        var load = Stopwatch.StartNew();
        // V0.2 H4.2: a folder instead of the .bin is the CPU model (Parakeet), loaded as the worker would without GPU pack.
        var request = Directory.Exists(args[2])
            ? new LoadModelRequest(0, string.Empty, GpuPackPath: null, CpuModelPath: args[2], Prompt: prompt)
            : new LoadModelRequest(0, args[2], args[3]);
        using var model = new SpeechEngines().Load(request);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Modelo: {model.Runtime}, carga {model.LoadMs:F0} ms, calentamiento {model.WarmupMs:F0} ms (total {load.ElapsedMilliseconds} ms)"));

        var errorsByCond = new Dictionary<string, (int Errors, int Words)>();
        var decodeMs = new List<double>();
        foreach (var (id, cond, wav, reference) in items)
        {
            var samples = ReadWav(wav);
            var watch = Stopwatch.StartNew();
            var (text, quality) = await model.TranscribeAsync(samples, prompt, CancellationToken.None);
            var ms = watch.Elapsed.TotalMilliseconds;
            decodeMs.Add(ms);
            var (errors, words) = WordErrors(reference, text);
            var current = errorsByCond.GetValueOrDefault(cond);
            errorsByCond[cond] = (current.Errors + errors, current.Words + words);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {id} {cond,-9} audio {samples.Length / 16.0,6:F0} ms  decode {ms,5:F0} ms  errores {errors}/{words}  confianza {quality.Confidence:F2}  voz {quality.SpeechMs:F0} ms  {DictationTextCheck.Evaluate(text, quality)}"));
        }

        foreach (var (cond, (errors, words)) in errorsByCond)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"WER {cond}: {100.0 * errors / words:F1} % ({errors}/{words})"));
        }

        decodeMs.Sort(); // the warm-up in Load already paid the first decode: every phrase here is warm
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Decode p50 {Percentile(decodeMs, 0.5):F0} ms, p95 {Percentile(decodeMs, 0.95):F0} ms"));
        return 0;
    }

    private static IEnumerable<(string Id, string Cond, string Wav, string Reference)> LoadCorpus(string tsv, string dir)
    {
        var lines = File.ReadAllLines(tsv, Encoding.UTF8);
        var header = lines[0].Split('\t');
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var cols = header.Zip(line.Split('\t')).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
            var wav = Path.Combine(dir, cols["id"] + ".wav");
            if (File.Exists(wav))
            {
                yield return (cols["id"], cols.GetValueOrDefault("cond", "silencio"), wav, cols["reference"]);
            }
        }
    }

    /// <summary>16 kHz mono PCM16 WAV (what record-corpus.ps1 writes) as −1…1 floats.</summary>
    private static float[] ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, offset, 4);
            var size = BitConverter.ToInt32(bytes, offset + 4);
            if (id == "data")
            {
                var count = Math.Min(size, bytes.Length - offset - 8) / 2;
                var samples = new float[count];
                for (var i = 0; i < count; i++)
                {
                    samples[i] = BitConverter.ToInt16(bytes, offset + 8 + (i * 2)) / 32768f;
                }

                return samples;
            }

            offset += 8 + size + (size % 2);
        }

        throw new InvalidDataException($"No data chunk in {path}");
    }

    /// <summary>Same as spikes/asr/bench.py: digits spelled out, so "10 minutos" == "diez minutos".</summary>
    private static readonly Dictionary<string, string> Numbers = new(StringComparer.Ordinal)
    {
        ["0"] = "cero", ["1"] = "uno", ["2"] = "dos", ["3"] = "tres", ["4"] = "cuatro", ["5"] = "cinco", ["6"] = "seis",
        ["7"] = "siete", ["8"] = "ocho", ["9"] = "nueve", ["10"] = "diez", ["15"] = "quince", ["20"] = "veinte",
        ["30"] = "treinta",
    };

    /// <summary>Word-level edit distance after lowercasing and dropping punctuation (accents kept, as H0.2's WER).</summary>
    private static (int Errors, int Words) WordErrors(string reference, string hypothesis)
    {
        var r = Words(reference);
        var h = Words(hypothesis);
        var d = new int[r.Length + 1, h.Length + 1];
        for (var i = 0; i <= r.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= h.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= r.Length; i++)
        {
            for (var j = 1; j <= h.Length; j++)
            {
                var cost = r[i - 1] == h[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }

        return (d[r.Length, h.Length], r.Length);
    }

    private static string[] Words(string text)
    {
        var clean = new StringBuilder();
        foreach (var c in text.ToLower(CultureInfo.GetCultureInfo("es-ES")))
        {
            clean.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => Numbers.GetValueOrDefault(w, w))
            .ToArray();
    }

    private static double Percentile(List<double> sorted, double p) =>
        sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1)];
}
