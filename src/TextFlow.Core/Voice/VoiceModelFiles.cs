namespace TextFlow.Core.Voice;

/// <summary>Where the speech models and the GPU pack live (ADR-0009 §H0.5); H1.4 downloads them there.</summary>
/// <param name="ModelPath">The ggml model file (whisper, for the GPU).</param>
/// <param name="GpuPackPath">The unpacked GPU pack (holds <c>runtimes\cuda12\win-x64</c>), or null for no GPU: then
/// only <paramref name="CpuModelPath"/> is used, and without it the load fails with <c>NoGpu</c>.</param>
/// <param name="CpuModelPath">The CPU model's folder (V0.2 H4.2, Parakeet), or null for none: alone on a PC without
/// NVIDIA, as the fallback beside the GPU pack when the user turns it on.</param>
public sealed record VoiceModelFiles(string ModelPath, string? GpuPackPath, string? CpuModelPath = null)
{
    public const string ModelFileName = "ggml-large-v3-turbo-q5_0.bin";

    /// <summary>Version 1 of the GPU pack: Whisper.net 1.9.1 CUDA + CUDA 12.4 runtime and cuBLAS.</summary>
    public const string GpuPackFolder = "cuda12-1";

    /// <summary>Parakeet TDT 0.6b v3 int8, sherpa-onnx export at revision 47ae16f (V0.2 H4.2).</summary>
    public const string CpuModelFolder = "parakeet-v3-int8-47ae16f";

    /// <summary>
    /// Under the data folder (<c>%LOCALAPPDATA%\TextFlow</c>), outside Velopack's app folder. The GPU pack is left out
    /// when <paramref name="gpu"/> is false, the CPU model when <paramref name="cpu"/> is false.
    /// </summary>
    public static VoiceModelFiles In(string dataDirectory, bool gpu = true, bool cpu = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        return new VoiceModelFiles(
            Path.Combine(dataDirectory, "models", ModelFileName),
            gpu ? Path.Combine(dataDirectory, "voz", GpuPackFolder) : null,
            cpu ? Path.Combine(dataDirectory, "models", CpuModelFolder) : null);
    }

    /// <summary>
    /// Below this the GPU is not the default: on a 2 GB card whisper took over 55 s to load the first time and 4.1 s for a
    /// 3.2 s phrase, against 0.7 s on that PC's CPU (log of 2026-12-20). Under 3 GiB, as 3 GB cards report a bit less.
    /// </summary>
    public const long MinDefaultGpuMemory = 2816L * 1024 * 1024;

    /// <summary>The engine while the user has not chosen one.</summary>
    /// <param name="gpuMemoryBytes">The NVIDIA card's own memory; null when unknown, which keeps the GPU.</param>
    public static DictationEngine DefaultEngine(long? gpuMemoryBytes) =>
        gpuMemoryBytes < MinDefaultGpuMemory ? DictationEngine.Cpu : DictationEngine.Gpu;

    /// <summary>The files for the chosen engine (V0.2 H4.2); without NVIDIA only the CPU can dictate, whatever was chosen.</summary>
    public static VoiceModelFiles For(string dataDirectory, bool hasNvidia, DictationEngine engine) =>
        !hasNvidia || engine == DictationEngine.Cpu
            ? In(dataDirectory, gpu: false, cpu: true)
            : In(dataDirectory, gpu: true, cpu: engine == DictationEngine.GpuWithCpuFallback);

    /// <summary>The engine runs on the CPU only (no GPU pack): the whisper model is neither needed nor downloaded.</summary>
    public bool CpuOnly => GpuPackPath is null && CpuModelPath is not null;
}
