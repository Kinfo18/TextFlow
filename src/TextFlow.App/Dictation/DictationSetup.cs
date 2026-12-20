using System.Runtime.InteropServices;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Voice;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.App.Dictation;

internal enum DictationSetupState
{
    /// <summary>Dictation is off.</summary>
    Off,

    /// <summary>Getting the voice files (once; resumable).</summary>
    Downloading,

    /// <summary>Starting the voice worker and the dictation key.</summary>
    Starting,

    /// <summary>Holding the dictation key dictates.</summary>
    Ready,

    /// <summary>The download or the start failed; <see cref="DictationSetupStatus.Error"/> says what to do.</summary>
    Failed,
}

/// <param name="Done">Bytes downloaded so far (while <see cref="DictationSetupState.Downloading"/>).</param>
/// <param name="Total">Bytes to download in all; 0 until known.</param>
/// <param name="Unpacking">The download is over and the GPU pack is being unpacked.</param>
internal sealed record DictationSetupStatus(
    DictationSetupState State, long Done = 0, long Total = 0, bool Unpacking = false, string? Error = null)
{
    public static DictationSetupStatus Off { get; } = new(DictationSetupState.Off);

    /// <summary>The switch shows on while dictation is wanted: downloading, starting, ready, or failed and retryable.</summary>
    public bool Wanted => State is DictationSetupState.Downloading or DictationSetupState.Starting or DictationSetupState.Ready;
}

/// <summary>
/// Turning dictation on from Configuración (V0.2 H4.4, activation): checks the NVIDIA driver and picks the files
/// (V0.2 H4.2: with NVIDIA, whisper's model and the GPU pack, plus the CPU model when the fallback is on; without it, the
/// CPU model alone), downloads them with progress (hash-checked, resumable after a cut or a restart, ADR-0009 §H1.4), then starts the voice
/// worker and the dictation key; off stops them at once. One operation at a time: turning it off cancels an attempt in
/// progress and waits for it before stopping, so nothing is left running or shown as ready after "off". Lives as long
/// as the app, so a download keeps going when the page closes. UI thread only.
/// </summary>
internal sealed class DictationSetup : IDisposable
{
    private readonly string _dataDirectory;
    private readonly Func<DictationEngine?> _engine;
    private readonly Task<NvidiaCard> _nvidia;
    private readonly Func<VoiceModelFiles, Task> _start;
    private readonly Func<Task> _stop;
    private readonly Action<bool> _remember;
    private readonly IDiagnosticSink _sink;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan }; // the downloader has its own timeouts
    private readonly SemaphoreSlim _turn = new(1, 1);
    private CancellationTokenSource _attempt = new();
    private bool _disposed;

    /// <param name="dataDirectory">Where the voice files go (<see cref="VoiceModelFiles.In"/>).</param>
    /// <param name="engine">The engine chosen for a PC with NVIDIA (settings.json <c>DictationEngine</c>);
    /// null while the user has not chosen.</param>
    /// <param name="start">Starts the voice worker and the dictation key with these files (installed).</param>
    /// <param name="stop">Stops them; safe to call when nothing runs.</param>
    /// <param name="remember">Saves whether dictation is on (settings.json <c>VoiceEnabled</c>).</param>
    public DictationSetup(
        string dataDirectory, Func<DictationEngine?> engine, Func<VoiceModelFiles, Task> start, Func<Task> stop, Action<bool> remember,
        IDiagnosticSink sink)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _dataDirectory = dataDirectory;
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _start = start ?? throw new ArgumentNullException(nameof(start));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _remember = remember ?? throw new ArgumentNullException(nameof(remember));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        // Loads nvcuda.dll and nvml.dll: off the UI thread, once. Until it answers the texts assume the GPU (the usual case).
        // A check that fails counts as no NVIDIA: the CPU still dictates.
        _nvidia = Task.Run(() =>
        {
            try
            {
                return NvidiaDriver.SupportsCuda12()
                    ? new NvidiaCard(Usable: true, NvidiaDriver.MemoryBytes())
                    : new NvidiaCard(Usable: false, MemoryBytes: null);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
                or SEHException)
            {
                return new NvidiaCard(Usable: false, MemoryBytes: null);
            }
        });
        if (SynchronizationContext.Current is not null)
        {
            _ = _nvidia.ContinueWith(
                _ =>
                {
                    if (!_disposed)
                    {
                        Changed?.Invoke(Status);
                    }
                },
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    public event Action<DictationSetupStatus>? Changed;

    public DictationSetupStatus Status { get; private set; } = DictationSetupStatus.Off;

    /// <summary>No NVIDIA GPU with CUDA 12 here (V0.2 H4.2): dictation runs on the CPU, slower and somewhat less accurate.</summary>
    public bool NoNvidia => _nvidia is { IsCompletedSuccessfully: true, Result.Usable: false };

    /// <summary>The user's engine, or the default for this PC's card while none was chosen.</summary>
    public DictationEngine Engine => _engine() ?? DefaultEngine;

    /// <summary>The CPU was picked for the user because the NVIDIA card has little memory.</summary>
    public bool CpuBySmallCard => !NoNvidia && _engine() is null && DefaultEngine == DictationEngine.Cpu;

    private DictationEngine DefaultEngine =>
        VoiceModelFiles.DefaultEngine(_nvidia.IsCompletedSuccessfully ? _nvidia.Result.MemoryBytes : null);

    /// <summary>Dictation runs on the CPU only: no NVIDIA, a card with little memory, or the user chose the CPU.</summary>
    public bool RunsOnCpu => Files.CpuOnly;

    /// <summary>The files dictation uses on this PC with the current settings.</summary>
    public VoiceModelFiles Files => VoiceModelFiles.For(_dataDirectory, hasNvidia: !NoNvidia, Engine);

    /// <summary>Whether all of <see cref="Files"/> are on disk (nothing left to download).</summary>
    public bool Installed => Installer(Files).Installed;

    /// <summary>Megabytes to download from nothing for <see cref="Files"/> (for the hint before turning it on).</summary>
    public long DownloadMegabytes => VoiceFilesInstaller.DownloadMegabytes(Files);

    /// <summary>Turns dictation on: downloads what is missing, then starts it. Safe to call again after a failure.</summary>
    public async Task EnableAsync()
    {
        if (Status.Wanted)
        {
            return;
        }

        var attempt = new CancellationTokenSource();
        // Not disposed: an earlier attempt still waiting for its turn reads its own token. Without a timer a
        // CancellationTokenSource holds nothing native, so the collector is enough.
        _attempt = attempt;
        Set(new DictationSetupStatus(DictationSetupState.Starting));
        await _turn.WaitAsync().ConfigureAwait(true);
        try
        {
            await RunAttemptAsync(attempt.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            // Turned off meanwhile: DisableAsync shows it and stops what started.
        }
        catch (Exception ex)
        {
            _sink.Record(new EngineFault(DateTimeOffset.UtcNow, ex.GetType().Name));
            if (!attempt.IsCancellationRequested)
            {
                await StopQuietlyAsync().ConfigureAwait(true);
                Fail("No se pudo activar el dictado. Vuelve a intentarlo.");
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Turns dictation off: cancels an attempt in progress (a download resumes next time), then stops it.</summary>
    public async Task DisableAsync()
    {
        _remember(false);
        await _attempt.CancelAsync().ConfigureAwait(true);
        Set(DictationSetupStatus.Off);
        await _turn.WaitAsync().ConfigureAwait(true);
        try
        {
            await StopQuietlyAsync().ConfigureAwait(true);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Another engine was chosen (V0.2 H4.2). With dictation on, it starts again with the new files (downloading what
    /// is missing); off, only the texts change.
    /// </summary>
    public async Task EngineChangedAsync()
    {
        if (!Status.Wanted)
        {
            Set(Status); // off or failed (saved as off): only the download size in the text changes
            return;
        }

        await DisableAsync().ConfigureAwait(true);
        await EnableAsync().ConfigureAwait(true);
    }

    /// <summary>At exit: stops a download in progress (the app disposes the worker itself).</summary>
    public void Dispose()
    {
        _disposed = true;
        _attempt.Cancel();
        _http.Dispose();
    }

    private async Task RunAttemptAsync(CancellationToken cancel)
    {
        await _nvidia.WaitAsync(cancel).ConfigureAwait(true);
        var files = Files;
        var installer = Installer(files);
        _remember(true);
        if (!installer.Installed && !await DownloadAsync(installer, cancel).ConfigureAwait(true))
        {
            return;
        }

        cancel.ThrowIfCancellationRequested();
        SetUnless(new DictationSetupStatus(DictationSetupState.Starting), cancel);
        await _start(files).ConfigureAwait(true);
        if (cancel.IsCancellationRequested)
        {
            await StopQuietlyAsync().ConfigureAwait(true); // turned off while it started
            return;
        }

        Set(new DictationSetupStatus(DictationSetupState.Ready));
    }

    /// <param name="MemoryBytes">Null when the driver does not say.</param>
    private sealed record NvidiaCard(bool Usable, long? MemoryBytes);

    private VoiceFilesInstaller Installer(VoiceModelFiles files) => new(new ResumableDownloader(_http), files);

    /// <returns>True once every file is in place; false after a failure it already showed.</returns>
    private async Task<bool> DownloadAsync(VoiceFilesInstaller installer, CancellationToken cancel)
    {
        SetUnless(new DictationSetupStatus(DictationSetupState.Downloading), cancel);
        var progress = new Progress<VoiceInstallProgress>(p => SetUnless(
            new DictationSetupStatus(DictationSetupState.Downloading, p.Done, p.Total, p.Step == VoiceInstallStep.Unpacking), cancel));
        try
        {
            await installer.InstallAsync(progress, cancel).ConfigureAwait(true);
            return true;
        }
        catch (NotEnoughDiskSpaceException ex)
        {
            Fail($"Falta espacio en el disco: libera {Math.Ceiling(ex.NeededBytes / 1e9):0.#} GB y vuelve a activarlo.");
        }
        catch (Exception ex) when (ex is DownloadException or HttpRequestException or IOException or UnauthorizedAccessException
            || (ex is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            _sink.Record(new EngineFault(DateTimeOffset.UtcNow, ex.GetType().Name));
            Fail("Se cortó la descarga. Vuelve a activarlo: seguirá donde se quedó.");
        }
        catch (InvalidDataException ex)
        {
            _sink.Record(new EngineFault(DateTimeOffset.UtcNow, ex.GetType().Name));
            Fail("El paquete descargado está dañado. Vuelve a activarlo para descargarlo de nuevo.");
        }

        return false;
    }

    private async Task StopQuietlyAsync()
    {
        try
        {
            await _stop().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _sink.Record(new EngineFault(DateTimeOffset.UtcNow, ex.GetType().Name));
        }
    }

    /// <summary>A failure shows the switch off and is saved off too: turning it on again retries (and resumes).</summary>
    private void Fail(string error)
    {
        _remember(false);
        Set(new DictationSetupStatus(DictationSetupState.Failed, Error: error));
    }

    private void SetUnless(DictationSetupStatus status, CancellationToken cancel)
    {
        if (!cancel.IsCancellationRequested)
        {
            Set(status);
        }
    }

    private void Set(DictationSetupStatus status)
    {
        Status = status;
        Changed?.Invoke(status);
    }
}
