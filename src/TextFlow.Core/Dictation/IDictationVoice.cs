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
    /// <returns>The engine that loaded, one of <see cref="VoiceRuntimes"/> (V0.2 H4.2).</returns>
    Task<string> PrepareAsync(CancellationToken cancellationToken);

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

/// <param name="Prompt">Asked on every phrase (any thread), so a change in Configuración applies to the next one: the
/// <see cref="DictationVocabulary.Prompt"/> hint for whisper, or null for none.</param>
/// <param name="MicrophoneId">Asked on every phrase too: a <see cref="MicrophoneInfo.Id"/>, or null for Windows' default
/// device.</param>
public sealed record DictationVoiceOptions(Func<string?> Prompt, Func<string?> MicrophoneId);

/// <summary><see cref="IDictationVoice"/> over the running <see cref="VoiceWorkerSupervisor"/>.</summary>
public sealed class SupervisorDictationVoice(VoiceWorkerSupervisor supervisor, VoiceModelFiles files, DictationVoiceOptions options)
    : IDictationVoice
{
    public async Task<string> PrepareAsync(CancellationToken cancellationToken) =>
        (await supervisor.EnsureModelAsync(files, options.Prompt(), cancellationToken).ConfigureAwait(false)).Runtime;

    /// <summary>The chosen microphone; unplugged, Windows' default one, so dictation keeps working (H4.4).</summary>
    public async Task StartListeningAsync(CancellationToken cancellationToken)
    {
        var chosen = options.MicrophoneId();
        try
        {
            await supervisor.StartCaptureAsync(chosen, cancellationToken).ConfigureAwait(false);
        }
        catch (VoiceRequestException ex) when (chosen is not null && ex.Code == VoiceErrorCode.MicrophoneNotFound)
        {
            await supervisor.StartCaptureAsync(microphoneId: null, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<CaptureStoppedReply> StopListeningAsync(bool keepAudio, CancellationToken cancellationToken) =>
        supervisor.StopCaptureAsync(keepAudio, cancellationToken);

    public Task<TranscriptionReply> TranscribeAsync(long audioId, CancellationToken cancellationToken) =>
        supervisor.TranscribeAsync(audioId, options.Prompt(), cancellationToken);
}
