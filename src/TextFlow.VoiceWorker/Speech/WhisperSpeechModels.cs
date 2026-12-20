using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TextFlow.Contracts.Voice;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// whisper.cpp through Whisper.net 1.9.1 (ADR-0009): CUDA 12 runtime from the GPU pack, flash attention on, refused when
/// only the CPU runtime loads. Whisper.net picks its native runtime once per process, at the first load.
/// </summary>
internal sealed class WhisperSpeechModels
{
    /// <summary>One second of silence: enough for the first decode to start the CUDA kernels.</summary>
    private static readonly float[] WarmupAudio = new float[VoiceProtocol.SampleRate];

    /// <summary>Of the 1500 whisper uses: only to keep the GPU busy ~0.1 s. Phrases use all: fewer lose accuracy (ADR-0009).</summary>
    private const int KeepAwakeAudioContext = 128;

    private readonly Lock _gate = new();
    private bool _runtimeChosen;

    public ILoadedSpeechModel Load(string modelPath, string? gpuPackPath)
    {
        if (!File.Exists(modelPath))
        {
            throw new SpeechModelException(VoiceErrorCode.ModelNotFound);
        }

        ChooseRuntime(gpuPackPath);

        var watch = Stopwatch.StartNew();
        WhisperFactory factory;
        try
        {
            // Without flash attention turbo filled the 4 GB RTX 2050 and took 5–12 s per phrase (ADR-0009).
            factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseFlashAttention = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new SpeechModelException(VoiceErrorCode.ModelLoadFailed, ex);
        }

        var loadMs = watch.Elapsed.TotalMilliseconds;
        try
        {
            if (RuntimeOptions.LoadedLibrary is not RuntimeLibrary.Cuda12)
            {
                throw new SpeechModelException(VoiceErrorCode.NoGpu);
            }

            watch.Restart();
            Warmup(factory);
            var keepAwake = TryCreateKeepAwake(factory);
            var warmupMs = watch.Elapsed.TotalMilliseconds;
            return new LoadedModel(factory, VoiceDetector.TryCreate(), keepAwake, VoiceRuntimes.Cuda12, loadMs, warmupMs);
        }
        catch
        {
            factory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Points Whisper.net at the GPU pack. It looks for <c>runtimes\cuda12\win-x64</c> next to the file named by
    /// <see cref="RuntimeOptions.LibraryPath"/>, but checks CUDA by loading <c>cudart64_12</c> by name, which Windows
    /// does not look for there: loaded by full path first, the check finds it already in the process.
    /// </summary>
    private void ChooseRuntime(string? gpuPackPath)
    {
        lock (_gate)
        {
            if (_runtimeChosen)
            {
                return;
            }

            _runtimeChosen = true;
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cuda12, RuntimeLibrary.Cpu];
            if (gpuPackPath is null)
            {
                return;
            }

            var cudart = Path.Combine(gpuPackPath, "runtimes", "cuda12", "win-x64", "cudart64_12.dll");
            if (NativeLibrary.TryLoad(cudart, out _))
            {
                RuntimeOptions.LibraryPath = Path.Combine(gpuPackPath, "whisper.dll");
            }
        }
    }

    private static void Warmup(WhisperFactory factory)
    {
        using var processor = factory.CreateBuilder().WithLanguage("es").Build();
        processor.Process(WarmupAudio); // only the decode matters: silence yields no text worth reading
    }

    /// <summary>
    /// The processor of the keep-awake passes, already used once: building it takes longer than a pass, and must not
    /// happen with a phrase about to wait for it. Null when it fails, such as for lack of VRAM: dictation works without.
    /// </summary>
    private static WhisperProcessor? TryCreateKeepAwake(WhisperFactory factory)
    {
        WhisperProcessor? processor = null;
        try
        {
            processor = factory.CreateBuilder().WithLanguage("es").WithAudioContextSize(KeepAwakeAudioContext).WithTemperatureInc(0).Build();
            processor.Process(WarmupAudio);
            return processor;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            processor?.Dispose();
            return null;
        }
    }

    private sealed class LoadedModel(
        WhisperFactory factory, VoiceDetector? detector, WhisperProcessor? keepAwake, string runtime, double loadMs, double warmupMs) : ILoadedSpeechModel
    {
        // One processor, rebuilt only when the prompt changes: building one allocates whisper's state on the GPU.
        private WhisperProcessor? _processor;
        private string? _processorPrompt;

        // Its own processor: the phrases' one, and what it hears, are never touched. Null: not available, or it failed.
        private WhisperProcessor? _keepAwake = keepAwake;

        public string Runtime => runtime;

        public double LoadMs => loadMs;

        public double WarmupMs => warmupMs;

        public async Task<bool> KeepAwakeAsync(CancellationToken cancellationToken)
        {
            if (_keepAwake is not { } processor)
            {
                return false;
            }

            try
            {
                await foreach (var _ in processor.ProcessAsync(WarmupAudio, cancellationToken).ConfigureAwait(false))
                {
                    // Whatever it makes of silence is thrown away.
                }

                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not tried again with this model: it would delay every phrase.
                _keepAwake = null;
                await processor.DisposeAsync().ConfigureAwait(false);
                return false;
            }
        }

        public async Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken)
        {
            var speechMs = detector?.SpeechMs(samples);
            if (speechMs == 0)
            {
                return new HeardSpeech(string.Empty, new TranscriptionQuality(Confidence: 0, speechMs));
            }

            var processor = ProcessorFor(prompt);
            var text = new StringBuilder();
            var tokens = 0;
            var probability = 0.0;
            await foreach (var segment in processor.ProcessAsync(samples, cancellationToken).ConfigureAwait(false))
            {
                text.Append(segment.Text);
                tokens += segment.Tokens.Length;
                probability += segment.Probability * segment.Tokens.Length;
            }

            return new HeardSpeech(text.ToString().Trim(), new TranscriptionQuality(tokens == 0 ? 0 : probability / tokens, speechMs));
        }

        public void Dispose()
        {
            _processor?.Dispose();
            _processor = null;
            _keepAwake?.Dispose();
            _keepAwake = null;
            detector?.Dispose();
            factory.Dispose();
        }

        private WhisperProcessor ProcessorFor(string? prompt)
        {
            if (_processor is not null && _processorPrompt == prompt)
            {
                return _processor;
            }

            _processor?.Dispose();
            var builder = factory.CreateBuilder().WithLanguage("es").WithProbabilities();
            if (!string.IsNullOrWhiteSpace(prompt))
            {
                builder = builder.WithPrompt(prompt);
            }

            _processor = builder.Build();
            _processorPrompt = prompt;
            return _processor;
        }
    }
}
