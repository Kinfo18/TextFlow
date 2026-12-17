using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SherpaOnnx;
using TextFlow.Contracts.Voice;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// The CPU fallback (V0.2 H4.2): Parakeet TDT 0.6b v3 int8 (NVIDIA, CC-BY-4.0) through sherpa-onnx 1.13.8. Measured over
/// the 55 recordings: 7.3 % WER with the user's words as hotwords, 0.47 s per phrase, ~1.2 GB of RAM, against whisper's
/// 2.4–7.3 % on the GPU. It gives no probabilities, so there is no confidence.
/// </summary>
internal static partial class ParakeetSpeechModels
{
    /// <summary>The model's files, as downloaded from the pinned revision (Infrastructure's VoiceDownloads).</summary>
    public static IReadOnlyList<string> Files { get; } =
        ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt", "bpe.vocab"];

    /// <summary>The i5-12450H measured has 8 cores, 12 threads: 6 was the fastest.</summary>
    private const int MaxThreads = 6;

    /// <summary>2.0 measured best: 13.3 → 9.9 % on the old revision, 9.4 → 7.3 % on this one; 4.0 was worse.</summary>
    private const float HotwordsScore = 2.0f;

    private const string HotwordsFileName = "hotwords.txt";

    private static readonly float[] WarmupAudio = new float[VoiceProtocol.SampleRate];

    /// <param name="prompt">The hint the phrases will bring: its hotwords are ready from the start.</param>
    public static ILoadedSpeechModel Load(string folder, string? prompt)
    {
        if (!Files.All(name => File.Exists(Path.Combine(folder, name))))
        {
            throw new SpeechModelException(VoiceErrorCode.ModelNotFound);
        }

        SherpaNative.Register();
        var watch = Stopwatch.StartNew();
        var model = new LoadedModel(folder, VoiceDetector.TryCreate());
        try
        {
            model.Prepare(prompt);
            var loadMs = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            model.Warmup();
            model.SetTimes(loadMs, watch.Elapsed.TotalMilliseconds);
            return model;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            model.Dispose();
            throw ex as SpeechModelException ?? new SpeechModelException(VoiceErrorCode.ModelLoadFailed, ex);
        }
    }

    /// <summary>
    /// The words of whisper's hint, one per line, the way the measurement made them: the part after the colon
    /// (<c>Soporte de pedidos a domicilio: rider, pickup…</c>), letters only. Never the dictated text.
    /// </summary>
    public static IReadOnlyList<string> Hotwords(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return [];
        }

        var colon = prompt.IndexOf(':', StringComparison.Ordinal);
        var list = colon < 0 ? prompt : prompt[(colon + 1)..];
        return [.. Letters().Matches(list).Select(m => m.Value).Distinct(StringComparer.Ordinal)];
    }

    [GeneratedRegex(@"[^\W\d_]+")]
    private static partial Regex Letters();

    private static OfflineRecognizer Create(string folder, string? hotwordsFile)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = VoiceProtocol.SampleRate;
        config.ModelConfig.Transducer.Encoder = Path.Combine(folder, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(folder, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(folder, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, MaxThreads);
        config.ModelConfig.Debug = 0;
        if (hotwordsFile is not null)
        {
            // Hotwords need beam search and the official bpe.vocab of this revision.
            config.ModelConfig.ModelingUnit = "bpe";
            config.ModelConfig.BpeVocab = Path.Combine(folder, "bpe.vocab");
            config.DecodingMethod = "modified_beam_search";
            config.HotwordsFile = hotwordsFile;
            config.HotwordsScore = HotwordsScore;
        }
        else
        {
            config.DecodingMethod = "greedy_search";
        }

        return new OfflineRecognizer(config);
    }

    private sealed class LoadedModel(string folder, VoiceDetector? detector) : ILoadedSpeechModel
    {
        // Hotwords cannot be set per phrase: a change of words builds another recognizer (~2.5 s, once).
        private OfflineRecognizer? _recognizer;
        private IReadOnlyList<string>? _words;
        private double _loadMs;
        private double _warmupMs;

        public string Runtime => VoiceRuntimes.ParakeetCpu;

        public double LoadMs => _loadMs;

        public double WarmupMs => _warmupMs;

        public void SetTimes(double loadMs, double warmupMs)
        {
            _loadMs = loadMs;
            _warmupMs = warmupMs;
        }

        public void Warmup() => Decode(WarmupAudio);

        // sherpa-onnx decodes synchronously (~1 s, ~2 s more when the words changed). The worker may reach this call
        // without ever leaving its pipe loop (model loaded, decode gate free): off the loop, or pings would stall.
        public Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken) =>
            Task.Run(
                () =>
                {
                    var speechMs = detector?.SpeechMs(samples);
                    if (speechMs == 0)
                    {
                        return new HeardSpeech(string.Empty, new TranscriptionQuality(Confidence: null, speechMs));
                    }

                    Prepare(prompt);
                    return new HeardSpeech(Decode(samples), new TranscriptionQuality(Confidence: null, speechMs));
                },
                cancellationToken);

        /// <summary>The recognizer for these words; rebuilt only when they change.</summary>
        public void Prepare(string? prompt)
        {
            var words = Hotwords(prompt);
            if (_recognizer is not null && _words is not null && _words.SequenceEqual(words, StringComparer.Ordinal))
            {
                return;
            }

            // Remembered first: a rebuild that fails is not retried (~2 s) on every phrase; the old recognizer stays.
            _words = words;
            var next = Create(folder, WriteHotwords(words));
            _recognizer?.Dispose();
            _recognizer = next;
        }

        /// <summary>
        /// The words for sherpa-onnx, in the model's own folder: the worker's folder may be read-only and the words are
        /// not content (Configuración's list, never the dictation). Null without words, or when the file cannot be
        /// written: then the phrase is decoded without them rather than lost.
        /// </summary>
        private string? WriteHotwords(IReadOnlyList<string> words)
        {
            var file = Path.Combine(folder, HotwordsFileName);
            try
            {
                if (words.Count == 0)
                {
                    File.Delete(file);
                    return null;
                }

                var temporary = file + ".tmp";
                File.WriteAllText(temporary, string.Join('\n', words) + "\n", new UTF8Encoding(false));
                File.Move(temporary, file, overwrite: true);
                return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            _recognizer?.Dispose();
            _recognizer = null;
            detector?.Dispose();
        }

        private string Decode(float[] samples)
        {
            var recognizer = _recognizer ?? throw new InvalidOperationException("Prepare the recognizer first.");
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(VoiceProtocol.SampleRate, samples);
            recognizer.Decode(stream);
            return stream.Result.Text.Trim();
        }
    }
}
