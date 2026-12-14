using TextFlow.Contracts.Voice;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>
/// What a <see cref="DictationSession"/> needs from the voice worker (V0.2 H2.1): the supervisor in the app
/// (<see cref="SupervisorDictationVoice"/>), a fake in tests. Every call may throw
/// <see cref="VoiceWorkerUnavailableException"/>, <see cref="VoiceRequestException"/> or <see cref="TimeoutException"/>.
/// </summary>
public interface IDictationVoice
{
    /// <summary>Loads the speech model unless it is already loaded (1–3 s cold, a few ms warm).</summary>
    Task PrepareAsync(CancellationToken cancellationToken);

    /// <summary>Opens the microphone.</summary>
    Task StartListeningAsync(CancellationToken cancellationToken);

    /// <summary>Closes the microphone; <paramref name="keepAudio"/> keeps the phrase for <see cref="TranscribeAsync"/>.</summary>
    Task<CaptureStoppedReply> StopListeningAsync(bool keepAudio, CancellationToken cancellationToken);

    /// <summary>
    /// Transcribes the phrase kept by the stop whose reply had id <paramref name="audioId"/>; waits for a model load still
    /// running. Every kept phrase must be transcribed, even one no longer wanted: that is what zeroes it in the worker.
    /// </summary>
    Task<TranscriptionReply> TranscribeAsync(long audioId, CancellationToken cancellationToken);
}

/// <param name="MicrophoneId">A <see cref="MicrophoneInfo.Id"/>, or null for Windows' default device.</param>
/// <param name="Prompt">Vocabulary hint for whisper (editable in Settings from H2.4), or null for none.</param>
public sealed record DictationVoiceOptions(string? MicrophoneId = null, string? Prompt = DictationVoiceOptions.DefaultPrompt)
{
    /// <summary>The H0.2 benchmark prompt: took silent-room WER from 3.0 % to 2.4 %.</summary>
    public const string DefaultPrompt =
        "Soporte de pedidos a domicilio: rider, pickup, dropoff, pedido, orden, reembolso, cupón, stock, standup, dashboard, ticket, Jira, Slack.";
}

/// <summary><see cref="IDictationVoice"/> over the running <see cref="VoiceWorkerSupervisor"/>.</summary>
public sealed class SupervisorDictationVoice(VoiceWorkerSupervisor supervisor, VoiceModelFiles files, DictationVoiceOptions options)
    : IDictationVoice
{
    public Task PrepareAsync(CancellationToken cancellationToken) => supervisor.EnsureModelAsync(files, cancellationToken);

    public Task StartListeningAsync(CancellationToken cancellationToken) =>
        supervisor.StartCaptureAsync(options.MicrophoneId, cancellationToken);

    public Task<CaptureStoppedReply> StopListeningAsync(bool keepAudio, CancellationToken cancellationToken) =>
        supervisor.StopCaptureAsync(keepAudio, cancellationToken);

    public Task<TranscriptionReply> TranscribeAsync(long audioId, CancellationToken cancellationToken) =>
        supervisor.TranscribeAsync(audioId, options.Prompt, cancellationToken);
}
