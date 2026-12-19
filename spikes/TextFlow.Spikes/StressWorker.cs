using System.Globalization;
using System.Text;
using TextFlow.Contracts.Voice;
using TextFlow.VoiceWorker;
using TextFlow.VoiceWorker.Audio;
using TextFlow.VoiceWorker.Speech;

namespace TextFlow.Spikes;

/// <summary>The 16 kHz mono PCM16 WAV files that record-corpus.ps1 writes.</summary>
internal static class WavFile
{
    public static byte[] ReadPcm16(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, offset, 4);
            var size = BitConverter.ToInt32(bytes, offset + 4);
            if (id == "data")
            {
                return bytes.AsSpan(offset + 8, Math.Min(size, bytes.Length - offset - 8)).ToArray();
            }

            offset += 8 + size + (size % 2);
        }

        throw new InvalidDataException($"No data chunk in {path}");
    }
}

/// <summary>
/// The voice worker of the stress run (V0.2 H5.3): the shipped one, except that the "microphone" plays the recording
/// named by the microphone id. Started by <see cref="VoiceStressRun"/> through the app's own launcher.
/// </summary>
internal static class StressWorker
{
    /// <summary>Environment variable with the recordings' folder; empty means rehearsal (no model, made-up speech).</summary>
    public const string RecordingsVariable = "TEXTFLOW_STRESS_WAVS";

    /// <summary>The microphone id that hears nothing.</summary>
    public const string Silence = "silence";

    public static Task<int> RunAsync(string[] args)
    {
        var recordings = Environment.GetEnvironmentVariable(RecordingsVariable);
        return string.IsNullOrEmpty(recordings)
            ? WorkerHost.RunAsync(args, new Recordings(null), new MadeUpSpeech())
            : WorkerHost.RunAsync(args, new Recordings(recordings));
    }

    private sealed class Recordings(string? directory) : IMicrophones
    {
        public IReadOnlyList<MicrophoneInfo> List() => [];

        public IMicrophoneCapture Start(string? microphoneId, CaptureBuffer buffer)
        {
            ArgumentNullException.ThrowIfNull(microphoneId);
            buffer.WritePcm16(
                microphoneId == Silence ? new byte[VoiceProtocol.SampleRate * 2]
                : directory is null ? Tone(int.Parse(microphoneId, CultureInfo.InvariantCulture))
                : WavFile.ReadPcm16(Path.Combine(directory, microphoneId)));
            return new Capture();
        }

        /// <summary>Audible, and as long as its number says, so <see cref="MadeUpSpeech"/> can tell it back.</summary>
        private static byte[] Tone(int number)
        {
            var pcm = new byte[(VoiceProtocol.SampleRate + number) * 2];
            for (var i = 1; i < pcm.Length; i += 2)
            {
                pcm[i] = (byte)(i % 4 == 1 ? 0x20 : 0xE0);
            }

            return pcm;
        }

        private sealed class Capture : IMicrophoneCapture
        {
            public string Name => "Recording";

            public bool Stop() => true;

            public void Dispose()
            {
            }
        }
    }

    private sealed class MadeUpSpeech : ISpeechModels, ILoadedSpeechModel
    {
        private static readonly TimeSpan DecodeTime = TimeSpan.FromMilliseconds(150);

        public string Runtime => VoiceRuntimes.ParakeetCpu;

        public double LoadMs => 0;

        public double WarmupMs => 0;

        public ILoadedSpeechModel Load(LoadModelRequest request) => this;

        public async Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken)
        {
            var number = samples.Length - VoiceProtocol.SampleRate;
            var heard = samples.Any(s => s != 0);
            await Task.Delay(DecodeTime, cancellationToken).ConfigureAwait(false);
            return heard
                ? new HeardSpeech($"frase de prueba número {number}.", new TranscriptionQuality(0.9, 900))
                : new HeardSpeech(string.Empty, new TranscriptionQuality(0, 0));
        }

        public void Dispose()
        {
        }
    }
}
