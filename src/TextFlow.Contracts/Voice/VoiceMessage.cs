using System.Text.Json.Serialization;

namespace TextFlow.Contracts.Voice;

/// <summary>
/// A message on the named pipe between TextFlow and <c>TextFlow.VoiceWorker</c> (V0.2 H1.1). Only control and text
/// cross the pipe: audio is captured and kept inside the worker (spec §7, ADR-0006). <see cref="VoiceFrame"/> carries
/// one per frame.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(ReadyMessage), "ready")]
[JsonDerivedType(typeof(ShutdownMessage), "shutdown")]
[JsonDerivedType(typeof(PingRequest), "ping")]
[JsonDerivedType(typeof(PongReply), "pong")]
[JsonDerivedType(typeof(ListMicrophonesRequest), "list-microphones")]
[JsonDerivedType(typeof(MicrophonesReply), "microphones")]
[JsonDerivedType(typeof(StartCaptureRequest), "start-capture")]
[JsonDerivedType(typeof(CaptureStartedReply), "capture-started")]
[JsonDerivedType(typeof(CaptureLevelRequest), "capture-level")]
[JsonDerivedType(typeof(CaptureLevelReply), "level")]
[JsonDerivedType(typeof(StopCaptureRequest), "stop-capture")]
[JsonDerivedType(typeof(CaptureStoppedReply), "capture-stopped")]
[JsonDerivedType(typeof(LoadModelRequest), "load-model")]
[JsonDerivedType(typeof(ModelLoadedReply), "model-loaded")]
[JsonDerivedType(typeof(TranscribeRequest), "transcribe")]
[JsonDerivedType(typeof(TranscriptionReply), "transcription")]
[JsonDerivedType(typeof(ErrorReply), "error")]
public abstract record VoiceMessage;

/// <summary>App → worker, first message: the protocol the app speaks.</summary>
public sealed record HelloMessage(int ProtocolVersion) : VoiceMessage;

/// <summary>Worker → app, answer to <see cref="HelloMessage"/>: the worker is up and speaks <paramref name="ProtocolVersion"/>.</summary>
public sealed record ReadyMessage(int ProtocolVersion, int ProcessId) : VoiceMessage;

/// <summary>App → worker: finish and exit.</summary>
public sealed record ShutdownMessage : VoiceMessage;

/// <summary>App → worker; the worker answers each one with a <see cref="VoiceReply"/> carrying the same id.</summary>
public abstract record VoiceRequest(long Id) : VoiceMessage;

/// <summary>Worker → app, answer to the <see cref="VoiceRequest"/> with the same id; <see cref="ErrorReply"/> if it failed.</summary>
public abstract record VoiceReply(long Id) : VoiceMessage;

/// <summary>Heartbeat (H1.1).</summary>
public sealed record PingRequest(long Id) : VoiceRequest(Id);

public sealed record PongReply(long Id) : VoiceReply(Id);

/// <summary>Active capture devices (H1.2).</summary>
public sealed record ListMicrophonesRequest(long Id) : VoiceRequest(Id);

public sealed record MicrophonesReply(long Id, IReadOnlyList<MicrophoneInfo> Microphones) : VoiceReply(Id);

/// <param name="Id">Windows endpoint id: stable while the device stays plugged in the same port.</param>
/// <param name="Name">As Windows shows it, e.g. "Micrófono (Realtek(R) Audio)".</param>
/// <param name="IsDefault">Windows' default recording device right now.</param>
public sealed record MicrophoneInfo(string Id, string Name, bool IsDefault);

/// <summary>
/// Opens the microphone and starts filling the in-memory buffer (16 kHz mono). A capture still open (a start the app
/// gave up on) is closed and its audio discarded first, so the microphone is never left open by a lost reply.
/// </summary>
/// <param name="MicrophoneId">A <see cref="MicrophoneInfo.Id"/>, or null for Windows' default device at this moment.</param>
public sealed record StartCaptureRequest(long Id, string? MicrophoneId) : VoiceRequest(Id);

public sealed record CaptureStartedReply(long Id, string MicrophoneName) : VoiceReply(Id);

/// <summary>How loud the microphone is right now, asked several times a second while the orb listens (V0.2 H3.2).</summary>
public sealed record CaptureLevelRequest(long Id) : VoiceRequest(Id);

/// <param name="Level">Loudest sample recorded since the previous request, 0–1; 0 once the buffer is full.</param>
public sealed record CaptureLevelReply(long Id, double Level) : VoiceReply(Id);

/// <summary>
/// Closes the microphone. The audio never leaves the worker: with <paramref name="KeepAudio"/> it waits there, under this
/// request's id, for the <see cref="TranscribeRequest"/> naming it (a finished phrase, V0.2 H2.1), whatever captures
/// come in between; without it (a cancelled or discarded hold) it is zeroed at once (ADR-0006). The app transcribes
/// every phrase it kept, even one the user cancelled meanwhile, so the audio is always consumed and zeroed.
/// </summary>
public sealed record StopCaptureRequest(long Id, bool KeepAudio = false) : VoiceRequest(Id);

/// <param name="DurationMs">Audio actually captured, from the sample count.</param>
/// <param name="PeakLevel">Loudest sample, 0–1: near 0 means the microphone heard nothing.</param>
/// <param name="Truncated">The buffer filled up (<c>MaxCaptureSeconds</c>) and later audio was dropped.</param>
/// <param name="MicrophoneLost">The device went away (unplugged, driver reset) before the stop: only the audio up to
/// that moment was captured.</param>
public sealed record CaptureStoppedReply(long Id, double DurationMs, double PeakLevel, bool Truncated, bool MicrophoneLost = false)
    : VoiceReply(Id);

/// <summary>
/// Loads the speech model (V0.2 H1.3) and warms it up with a short silent decode, so the first dictation does not pay
/// the CUDA kernel start. Answered at once when that model is already loaded; a second request while it loads waits for
/// the same load. The worker keeps answering pings while it loads. There is no unload: freeing the model inside the
/// process leaves the CUDA context (~70 MiB of VRAM) and ~700 MB of RAM, so TextFlow ends the worker instead.
/// </summary>
/// <param name="ModelPath">The ggml model file.</param>
/// <param name="GpuPackPath">Folder of the GPU pack (ADR-0009 §H0.5, holds <c>runtimes\cuda12\win-x64</c>), or null
/// to use only what ships next to the worker. Without it whisper is not tried when <paramref name="CpuModelPath"/> is set.</param>
/// <param name="CpuModelPath">Folder of the CPU fallback model (V0.2 H4.2: Parakeet v3 int8 through sherpa-onnx), used
/// when there is no GPU pack or whisper fails on the GPU (no NVIDIA, VRAM busy); null for no fallback.</param>
/// <param name="Prompt">The vocabulary hint the next phrases will bring (<see cref="TranscribeRequest.Prompt"/>): the CPU
/// model builds its hotwords with it at load time, not on the first phrase (~2.5 s). Whisper ignores it here.</param>
public sealed record LoadModelRequest(long Id, string ModelPath, string? GpuPackPath, string? CpuModelPath = null, string? Prompt = null)
    : VoiceRequest(Id);

/// <param name="Runtime">The engine that loaded: <see cref="VoiceRuntimes.Cuda12"/> or <see cref="VoiceRuntimes.ParakeetCpu"/>.</param>
/// <param name="LoadMs">Reading the model into the GPU; 0 when <paramref name="WasLoaded"/>.</param>
/// <param name="WarmupMs">The silent warm-up decode; 0 when <paramref name="WasLoaded"/>.</param>
/// <param name="WasLoaded">The model was already loaded: nothing was done.</param>
/// <param name="GpuFailure">Why the GPU was given up for the CPU model (V0.2 H4.2); null when it was not tried or worked.</param>
public sealed record ModelLoadedReply(long Id, string Runtime, double LoadMs, double WarmupMs, bool WasLoaded, VoiceErrorCode? GpuFailure = null)
    : VoiceReply(Id);

/// <summary>
/// Transcribes the audio kept by the <see cref="StopCaptureRequest"/> with id <paramref name="AudioId"/> (V0.2 H2.1),
/// then zeroes it: each recording is transcribed at most once. The decode runs off the pipe loop (pings go on) and
/// waits for a model load still running. Under 0.1 s of audio yields empty text. Spanish only (spec §8).
/// </summary>
/// <param name="AudioId">The <see cref="CaptureStoppedReply"/>'s id.</param>
/// <param name="Prompt">Vocabulary hint for whisper (rider, pickup, Jira…), or null for none. Not content: never the
/// dictated text.</param>
public sealed record TranscribeRequest(long Id, long AudioId, string? Prompt) : VoiceRequest(Id);

/// <param name="Text">What was said, trimmed; empty when whisper heard nothing. User content: never log it.</param>
/// <param name="AudioMs">Length of the audio transcribed.</param>
/// <param name="DecodeMs">Time whisper took, without waiting for the model.</param>
/// <param name="Quality">How well it was heard (V0.2 H4.1); null when the audio was too short to try.</param>
public sealed record TranscriptionReply(long Id, string Text, double AudioMs, double DecodeMs, TranscriptionQuality? Quality = null)
    : VoiceReply(Id);

/// <summary>How well a phrase was heard (V0.2 H4.1). Numbers only: safe to log.</summary>
/// <param name="Confidence">Whisper's mean token probability, 0–1; 0 when there is no text. High on inventions too: it
/// tells badly understood speech, not the absence of speech. Null when the engine gives none (Parakeet, V0.2 H4.2).</param>
/// <param name="SpeechMs">Speech found by the voice detector; 0 means nobody spoke (whisper is not asked then), null that
/// the detector was not available.</param>
public sealed record TranscriptionQuality(double? Confidence, double? SpeechMs);

/// <summary>The values of <see cref="ModelLoadedReply.Runtime"/>.</summary>
public static class VoiceRuntimes
{
    /// <summary>Whisper turbo on an NVIDIA GPU (ADR-0009).</summary>
    public const string Cuda12 = "Cuda12";

    /// <summary>Parakeet v3 int8 on the CPU (V0.2 H4.2): slower and somewhat less accurate.</summary>
    public const string ParakeetCpu = "ParakeetCpu";
}

public sealed record ErrorReply(long Id, VoiceErrorCode Code) : VoiceReply(Id);

[JsonConverter(typeof(JsonStringEnumConverter<VoiceErrorCode>))]
public enum VoiceErrorCode
{
    Unknown,
    /// <summary>The worker does not know this request (app and worker from different builds).</summary>
    UnknownRequest,
    /// <summary>No active recording device at all.</summary>
    NoMicrophone,
    /// <summary>The requested device is unplugged or disabled.</summary>
    MicrophoneNotFound,
    /// <summary>Windows privacy settings block microphone access for desktop apps.</summary>
    MicrophoneAccessDenied,
    /// <summary>The device went away (unplugged, driver reset) as it was being opened.</summary>
    MicrophoneLost,
    NotCapturing,
    /// <summary>The model file is not there (not downloaded yet, or deleted).</summary>
    ModelNotFound,
    /// <summary>whisper.cpp could not read the model (corrupt file, out of memory).</summary>
    ModelLoadFailed,
    /// <summary>No usable NVIDIA GPU: only the CPU runtime loaded, and turbo on CPU takes 23–27 s per phrase (ADR-0009).</summary>
    NoGpu,
    /// <summary>No recording kept under that id (never stopped with KeepAudio, already transcribed, or dropped).</summary>
    NoAudio,
    /// <summary>A transcription was asked for before any <see cref="LoadModelRequest"/>, or after the load failed.</summary>
    ModelNotLoaded,
}

public static class VoiceProtocol
{
    /// <summary>Bumped on any incompatible change; app and worker ship together, so a mismatch means a broken install.</summary>
    public const int Version = 7;

    public const string PipeArgument = "--pipe";

    public const string ParentArgument = "--parent";

    /// <summary>Whisper's input format, produced by Windows' own converter (H1.2).</summary>
    public const int SampleRate = 16000;

    /// <summary>Longest single dictation kept; later audio is dropped and reported as truncated.</summary>
    public const int MaxCaptureSeconds = 60;

    /// <summary>Phrases kept for transcription at most (V0.2 H2.1); a further one drops the oldest.</summary>
    public const int MaxKeptPhrases = 4;
}
