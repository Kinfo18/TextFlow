namespace TextFlow.Core.Voice;

/// <summary>Which engine dictates on a PC with NVIDIA (V0.2 H4.2, Complementos › Dictado por voz). Without NVIDIA: always the CPU.</summary>
public enum DictationEngine
{
    /// <summary>Whisper on the GPU (default, except on small cards: <see cref="VoiceModelFiles.DefaultEngine"/>): the most accurate and fastest.</summary>
    Gpu,

    /// <summary>Whisper on the GPU; Parakeet on the CPU when the GPU fails or its memory is taken (~671 MB more).</summary>
    GpuWithCpuFallback,

    /// <summary>Parakeet on the CPU only: no GPU memory used, slower and somewhat less accurate.</summary>
    Cpu,
}
