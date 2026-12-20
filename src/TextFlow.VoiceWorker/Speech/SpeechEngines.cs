using TextFlow.Contracts.Voice;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// Picks the engine for a <see cref="LoadModelRequest"/> (V0.2 H4.2). With the GPU pack, whisper on CUDA first; when it
/// fails (no NVIDIA, VRAM taken by a game, a broken driver) and a CPU model was given, Parakeet on the CPU. Without the
/// GPU pack, Parakeet straight away. Without either, whisper alone, which answers <see cref="VoiceErrorCode.NoGpu"/> as
/// before. The worker is replaced when the model is released, so the next load tries the GPU again.
/// </summary>
internal sealed class SpeechEngines(
    Func<string, string?, ILoadedSpeechModel> gpu,
    Func<string, string?, ILoadedSpeechModel> cpu) : ISpeechModels
{
    public SpeechEngines()
        : this(new WhisperSpeechModels().Load, ParakeetSpeechModels.Load)
    {
    }

    public ILoadedSpeechModel Load(LoadModelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CpuModelPath is not { } cpuModel)
        {
            return gpu(request.ModelPath, request.GpuPackPath);
        }

        if (request.GpuPackPath is null)
        {
            return cpu(cpuModel, request.Prompt);
        }

        try
        {
            return gpu(request.ModelPath, request.GpuPackPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Whatever stopped the GPU (an out-of-VRAM warm-up comes as a plain exception), the CPU may still work.
            // WhisperSpeechModels frees what it loaded before throwing. The reason goes to the log, content-free.
            var reason = ex is SpeechModelException speech ? speech.Code : VoiceErrorCode.Unknown;
            return new FellBack(cpu(cpuModel, request.Prompt), reason);
        }
    }

    /// <summary>The CPU model, saying why the GPU was not used.</summary>
    private sealed class FellBack(ILoadedSpeechModel model, VoiceErrorCode reason) : ILoadedSpeechModel
    {
        public string Runtime => model.Runtime;

        public double LoadMs => model.LoadMs;

        public double WarmupMs => model.WarmupMs;

        public VoiceErrorCode? GpuFailure => reason;

        public Task<bool> KeepAwakeAsync(CancellationToken cancellationToken) => model.KeepAwakeAsync(cancellationToken);

        public Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken) =>
            model.TranscribeAsync(samples, prompt, cancellationToken);

        public void Dispose() => model.Dispose();
    }
}
