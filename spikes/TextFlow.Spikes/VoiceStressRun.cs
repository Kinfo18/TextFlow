using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Voice;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.Spikes;

/// <summary>
/// V0.2 H5.3: many dictations in a row through the real session, supervisor, worker process, speech model and insertion;
/// only the microphone is replaced, by the H0.2 recordings. Some phrases meet trouble on purpose (<see cref="Step"/>).
/// After each one both fields must hold exactly what was reported as inserted: anything else is a wrong-target error. A
/// phrase that never ends is a hang. Prints counts and times only, never text (the recordings are the user's voice).
/// </summary>
internal static class VoiceStressRun
{
    private const int DefaultPhrases = 200;
    private const string DefaultRecordings = "models/recordings-v2";
    private const string Rehearsal = "ensayo";
    private const string FailingRehearsal = "ensayo-mal";

    /// <summary>Fewer than the supervisor tolerates in two minutes: it must recover from every one.</summary>
    private const int WorkerKills = 4;

    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(150);

    /// <summary>Longer than the supervisor waits for a hung transcription, which it must solve by itself.</summary>
    private static readonly TimeSpan HangAfter = TimeSpan.FromSeconds(100);

    /// <summary>After a crash the supervisor waits 0.5 s, then 1, 2, 4… before restarting, and refuses dictations meanwhile.</summary>
    private static readonly TimeSpan RecoveryTimeout = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan PasteTimeout = TimeSpan.FromSeconds(2);

    private enum Step
    {
        Plain,

        /// <summary>The user moves to the other field while speaking: the text must be offered, not typed.</summary>
        FieldChanged,

        Silence,

        /// <summary>Esc right after the release.</summary>
        Cancelled,

        /// <summary>A tap.</summary>
        Discarded,

        /// <summary>Two phrases, the second one spoken while the first transcribes.</summary>
        Overlapped,

        /// <summary>The worker dies while transcribing; the next phrase must work.</summary>
        WorkerKilled,
    }

    public static async Task<int> RunAsync(string[] args)
    {
        var count = args.Length > 0 && int.TryParse(args[0], CultureInfo.InvariantCulture, out var n) && n > 0 ? n : DefaultPhrases;
        var engine = args.Length > 1 ? args[1] : "gpu";
        if (engine is not ("gpu" or "cpu" or Rehearsal or FailingRehearsal))
        {
            Console.WriteLine("Motor: gpu, cpu o ensayo.");
            return 2;
        }

        var isRehearsal = engine is Rehearsal or FailingRehearsal;
        var recordings = Path.GetFullPath(args.Length > 2 ? args[2] : DefaultRecordings);
        var microphones = isRehearsal ? MadeUpMicrophones() : RecordingsIn(recordings);
        if (microphones.Length == 0)
        {
            Console.WriteLine($"No hay grabaciones en {recordings}.");
            return 2;
        }

        Environment.SetEnvironmentVariable(StressWorker.RecordingsVariable, isRehearsal ? string.Empty : recordings);
        using IStressFields? fields = isRehearsal ? new MemoryFields(misplaceFifth: engine == FailingRehearsal) : await WindowFields.OpenAsync();
        if (fields is null)
        {
            Console.WriteLine("La ventana de prueba no llegó a tener el foco.");
            return 2;
        }

        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TextFlow");
        var files = engine == "gpu" ? VoiceModelFiles.In(data) : VoiceModelFiles.In(data, gpu: false, cpu: true);
        return await new Run(fields, microphones, files, count).ExecuteAsync();
    }

    private static string[] MadeUpMicrophones() =>
        Enumerable.Range(1, 55).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();

    private static string[] RecordingsIn(string directory) => Directory.Exists(directory)
        ? Directory.GetFiles(directory, "*.wav").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray()
        : [];

    private sealed class Run(IStressFields fields, string[] microphones, VoiceModelFiles files, int count)
    {
        private readonly Sink _sink = new();
        private readonly string[] _expected = [string.Empty, string.Empty];
        private readonly Dictionary<string, int> _endings = [];
        private readonly List<double> _waits = [];
        private readonly List<double> _recoveries = [];
        private readonly List<string> _problems = [];
        private string _microphone = StressWorker.Silence;
        private int _field;
        private int _played;

        public async Task<int> ExecuteAsync()
        {
            using var launcher = new NamedPipeVoiceWorkerLauncher(Environment.ProcessPath);
            await using var supervisor = new VoiceWorkerSupervisor(launcher, _sink);
            supervisor.Start();
            var voice = new HeardVoice(new SupervisorDictationVoice(
                supervisor, files, new DictationVoiceOptions(() => DictationVocabulary.Prompt(null), () => Volatile.Read(ref _microphone))));
            var session = new DictationSession(voice, fields.Resolver, fields.Insertion, _sink, allows: fields.Owns);
            using var meter = new CaptureLevelMeter(supervisor.CaptureLevelAsync, _ => { });

            await fields.FocusAsync(0);
            var clock = Stopwatch.StartNew();
            var done = 0;
            for (; done < count; done++)
            {
                if (!fields.HasFocus)
                {
                    Console.WriteLine($"\nLa ventana de prueba perdió el foco en la ronda {done + 1}: prueba parada.");
                    break;
                }

                var step = StepOf(done);
                try
                {
                    await PlayAsync(step, session, voice, meter).WaitAsync(HangAfter);
                }
                catch (TimeoutException)
                {
                    _problems.Add($"ronda {done + 1} ({step}): CUELGUE, sin terminar en {HangAfter.TotalSeconds:0} s");
                    break;
                }

                await CheckFieldsAsync(done, step);
                if (step == Step.WorkerKilled && !await RecoversAsync(supervisor))
                {
                    _problems.Add($"ronda {done + 1}: el proceso de voz no volvió en {RecoveryTimeout.TotalSeconds:0} s");
                    break;
                }

                if ((done + 1) % 10 == 0)
                {
                    Console.Write($"\r  {done + 1}/{count}");
                }
            }

            return Report(done, clock.Elapsed);
        }

        private async Task<bool> RecoversAsync(VoiceWorkerSupervisor supervisor)
        {
            for (var waited = Stopwatch.StartNew(); waited.Elapsed < RecoveryTimeout; await Task.Delay(20))
            {
                if (_sink.Started > _sink.Killed && supervisor.State == VoiceWorkerState.Ready)
                {
                    _recoveries.Add(waited.Elapsed.TotalSeconds);
                    return true;
                }
            }

            return false;
        }

        private Step StepOf(int i)
        {
            // Spread evenly; never the last one: nothing would prove the recovery.
            var every = count / (WorkerKills + 1);
            if (every > 1 && i % every == every - 1 && i / every < WorkerKills)
            {
                return Step.WorkerKilled;
            }

            return (i % 20) switch
            {
                3 or 13 => Step.FieldChanged,
                6 => Step.Silence,
                9 => Step.Cancelled,
                11 => Step.Discarded,
                8 or 16 => Step.Overlapped,
                _ => Step.Plain,
            };
        }

        private string NextRecording() => microphones[_played++ % microphones.Length];

        private async Task PlayAsync(Step step, DictationSession session, HeardVoice voice, CaptureLevelMeter meter)
        {
            voice.Forget();
            Volatile.Write(ref _microphone, step == Step.Silence ? StressWorker.Silence : NextRecording());
            if (await session.TryBeginAsync() is { } refused)
            {
                Count(step, refused);
                return;
            }

            meter.Start(); // as the orb does
            await Task.Delay(Hold);
            meter.Stop();
            var field = _field;
            if (step == Step.Discarded)
            {
                await session.DiscardAsync();
                Add(nameof(DictationStatus.Discarded));
                return;
            }

            if (step == Step.FieldChanged)
            {
                _field = 1 - _field;
                await fields.FocusAsync(_field);
            }

            var ending = session.EndAsync();
            if (step == Step.Cancelled)
            {
                await session.CancelAsync();
            }
            else if (step == Step.WorkerKilled)
            {
                await voice.Transcribing;
                _sink.KillWorker();
            }
            else if (step == Step.Overlapped)
            {
                Volatile.Write(ref _microphone, NextRecording());
                if (await session.TryBeginAsync() is { } refusedToo)
                {
                    Count(step, refusedToo);
                }
                else
                {
                    await Task.Delay(Hold);
                    var second = session.EndAsync();
                    Settle(step, field, (await ending)!, voice);
                    Settle(step, field, (await second)!, voice);
                    return;
                }
            }

            Settle(step, field, (await ending)!, voice);
        }

        /// <summary>One transcription per released phrase, in order: what was heard is what must be in the field.</summary>
        private void Settle(Step step, int field, DictationOutcome outcome, HeardVoice voice)
        {
            Count(step, outcome);
            var heard = voice.TakeHeard();
            if (outcome.Status == DictationStatus.Inserted)
            {
                _expected[field] += heard?.Trim();
                _waits.Add(outcome.TotalMs);
            }
        }

        private void Count(Step step, DictationOutcome outcome)
        {
            var name = outcome.Failure == DictationFailure.None ? $"{outcome.Status}" : $"{outcome.Status}/{outcome.Failure}";
            Add(name);
            var isExpected = step switch
            {
                Step.Silence => outcome.Status == DictationStatus.Empty,
                Step.Cancelled => outcome.Status == DictationStatus.Cancelled,
                Step.FieldChanged => outcome.Status is DictationStatus.TargetLost or DictationStatus.Doubtful,
                Step.WorkerKilled => outcome.Failure == DictationFailure.WorkerUnavailable,
                _ => outcome.Status is DictationStatus.Inserted or DictationStatus.Doubtful, // some recordings are noisy
            };
            if (!isExpected)
            {
                _problems.Add($"{step}: acabó en {name}{(outcome.Insertion is { } insertion ? $" ({insertion})" : string.Empty)}");
            }
        }

        private void Add(string ending) => _endings[ending] = _endings.GetValueOrDefault(ending) + 1;

        private async Task CheckFieldsAsync(int round, Step step)
        {
            var actual = await fields.ReadAsync();
            for (var waited = Stopwatch.StartNew();
                !actual.SequenceEqual(_expected) && waited.Elapsed < PasteTimeout;
                actual = await fields.ReadAsync())
            {
                await Task.Delay(20); // the window handles the paste in its own time
            }

            for (var field = 0; field < actual.Length; field++)
            {
                if (actual[field] != _expected[field])
                {
                    _problems.Add($"ronda {round + 1} ({step}): ERROR DE DESTINO, el campo {field + 1} tiene {actual[field].Length} "
                        + $"caracteres y debía tener {_expected[field].Length}");
                    _expected[field] = actual[field]; // count each mistake once
                }
            }
        }

        private int Report(int done, TimeSpan elapsed)
        {
            _waits.Sort();
            _problems.AddRange(_sink.Faults.Select(f => $"excepción registrada: {f}"));
            Console.WriteLine($"\n\nRondas: {done} de {count} en {elapsed:mm\\:ss}");
            Console.WriteLine("Finales: " + string.Join(" · ", _endings.OrderByDescending(e => e.Value).Select(e => $"{e.Key} {e.Value}")));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Al soltar la tecla: p50 {Percentile(0.5):0} ms, p95 {Percentile(0.95):0} ms, peor {Percentile(1):0} ms"));
            Console.WriteLine($"Motor: {string.Join(", ", _sink.Runtimes)} · procesos de voz arrancados: {_sink.Started} (matados a propósito: {_sink.Killed})");
            Console.WriteLine("Recuperación tras cada caída: " + string.Join(", ", _recoveries.Select(t => t.ToString("0.0 s", CultureInfo.InvariantCulture))));
            foreach (var problem in _problems)
            {
                Console.WriteLine("  FALLO " + problem);
            }

            var passed = _problems.Count == 0 && done == count;
            Console.WriteLine(passed ? "APROBADA: 0 errores de destino, 0 cuelgues." : $"NO APROBADA: {_problems.Count} fallos.");
            return passed ? 0 : 1;
        }

        private double Percentile(double p) => _waits.Count == 0 ? 0 : _waits[Math.Max(0, (int)Math.Ceiling(p * _waits.Count) - 1)];
    }

    /// <summary>Remembers, in memory only, what each phrase said, in the order they were released.</summary>
    private sealed class HeardVoice(IDictationVoice inner) : IDictationVoice
    {
        private readonly ConcurrentQueue<Task<TranscriptionReply>> _heard = new();
        private TaskCompletionSource _transcribing = NewSignal();

        /// <summary>Completes when the phrase being released has been sent to the worker.</summary>
        public Task Transcribing => Volatile.Read(ref _transcribing).Task;

        public Task<string> PrepareAsync(CancellationToken cancellationToken) => inner.PrepareAsync(cancellationToken);

        public Task StartListeningAsync(CancellationToken cancellationToken) => inner.StartListeningAsync(cancellationToken);

        public Task<CaptureStoppedReply> StopListeningAsync(bool keepAudio, CancellationToken cancellationToken) =>
            inner.StopListeningAsync(keepAudio, cancellationToken);

        public Task<TranscriptionReply> TranscribeAsync(long audioId, CancellationToken cancellationToken)
        {
            var reply = inner.TranscribeAsync(audioId, cancellationToken);
            _heard.Enqueue(reply);
            Volatile.Read(ref _transcribing).TrySetResult();
            return reply;
        }

        /// <summary>A new round: what cancelled phrases left behind is not its text.</summary>
        public void Forget()
        {
            _heard.Clear();
            Volatile.Write(ref _transcribing, NewSignal());
        }

        public string? TakeHeard() => _heard.TryDequeue(out var reply) && reply.IsCompletedSuccessfully ? reply.Result.Text : null;

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Sink : IDiagnosticSink
    {
        private readonly Lock _gate = new();
        private readonly SortedSet<string> _runtimes = new(StringComparer.Ordinal);
        private readonly List<string> _faults = [];
        private int _workerId;

        public int Started { get; private set; }

        public int Killed { get; private set; }

        public IReadOnlyCollection<string> Runtimes => _runtimes;

        public IReadOnlyList<string> Faults => _faults;

        public void Record(DiagnosticEvent diagnostic)
        {
            lock (_gate)
            {
                switch (diagnostic)
                {
                    case VoiceWorkerStarted started:
                        _workerId = started.ProcessId;
                        Started++;
                        break;
                    case DictationFinished { Runtime: { } runtime }:
                        _runtimes.Add(runtime);
                        break;
                    case EngineFault fault:
                        _faults.Add(fault.ExceptionType);
                        break;
                }
            }
        }

        /// <summary>Only ever the worker this run started.</summary>
        public void KillWorker()
        {
            lock (_gate)
            {
                using var worker = Process.GetProcessById(_workerId);
                worker.Kill();
                Killed++;
            }
        }
    }
}
