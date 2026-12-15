using TextFlow.Core.Diagnostics;
using TextFlow.Core.Voice;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.App.Dictation;

internal enum DictationSetupState
{
    /// <summary>Dictation is off.</summary>
    Off,

    /// <summary>No NVIDIA driver with CUDA 12: dictation cannot run on this PC (ADR-0009).</summary>
    NeedsNvidia,

    /// <summary>Getting the model and the GPU pack (once; resumable).</summary>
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
/// Turning dictation on from Configuración (V0.2 H4.4, activation): checks the NVIDIA driver, downloads the model and
/// the GPU pack with progress (hash-checked, resumable after a cut or a restart, ADR-0009 §H1.4), then starts the voice
/// worker and the dictation key; off stops them at once. One operation at a time: turning it off cancels an attempt in
/// progress and waits for it before stopping, so nothing is left running or shown as ready after "off". Lives as long
/// as the app, so a download keeps going when the page closes. UI thread only.
/// </summary>
internal sealed class DictationSetup : IDisposable
{
    private readonly VoiceModelFiles _files;
    private readonly Func<Task> _start;
    private readonly Func<Task> _stop;
    private readonly Action<bool> _remember;
    private readonly IDiagnosticSink _sink;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan }; // the downloader has its own timeouts
    private readonly VoiceFilesInstaller _installer;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private CancellationTokenSource _attempt = new();

    /// <param name="start">Starts the voice worker and the dictation key (files installed).</param>
    /// <param name="stop">Stops them; safe to call when nothing runs.</param>
    /// <param name="remember">Saves whether dictation is on (settings.json <c>VoiceEnabled</c>).</param>
    public DictationSetup(VoiceModelFiles files, Func<Task> start, Func<Task> stop, Action<bool> remember, IDiagnosticSink sink)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _start = start ?? throw new ArgumentNullException(nameof(start));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _remember = remember ?? throw new ArgumentNullException(nameof(remember));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _installer = new VoiceFilesInstaller(new ResumableDownloader(_http), _files);
    }

    public event Action<DictationSetupStatus>? Changed;

    public DictationSetupStatus Status { get; private set; } = DictationSetupStatus.Off;

    /// <summary>Whether the model and the GPU pack are on disk (nothing left to download).</summary>
    public bool Installed => _installer.Installed;

    /// <summary>Megabytes still to download, roughly (for the hint before turning it on).</summary>
    public static long DownloadMegabytes => (VoiceDownloads.ModelSize + VoiceDownloads.GpuPackSize) / 1_000_000;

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

    /// <summary>At exit: stops a download in progress (the app disposes the worker itself).</summary>
    public void Dispose()
    {
        _attempt.Cancel();
        _http.Dispose();
    }

    private async Task RunAttemptAsync(CancellationToken cancel)
    {
        // Loads nvcuda.dll: off the UI thread.
        if (!await Task.Run(NvidiaDriver.SupportsCuda12, cancel).ConfigureAwait(true))
        {
            _remember(false);
            SetUnless(new DictationSetupStatus(DictationSetupState.NeedsNvidia), cancel);
            return;
        }

        cancel.ThrowIfCancellationRequested();
        _remember(true);
        if (!_installer.Installed && !await DownloadAsync(cancel).ConfigureAwait(true))
        {
            return;
        }

        cancel.ThrowIfCancellationRequested();
        SetUnless(new DictationSetupStatus(DictationSetupState.Starting), cancel);
        await _start().ConfigureAwait(true);
        if (cancel.IsCancellationRequested)
        {
            await StopQuietlyAsync().ConfigureAwait(true); // turned off while it started
            return;
        }

        Set(new DictationSetupStatus(DictationSetupState.Ready));
    }

    /// <returns>True once both files are in place; false after a failure it already showed.</returns>
    private async Task<bool> DownloadAsync(CancellationToken cancel)
    {
        SetUnless(new DictationSetupStatus(DictationSetupState.Downloading), cancel);
        var progress = new Progress<VoiceInstallProgress>(p => SetUnless(
            new DictationSetupStatus(DictationSetupState.Downloading, p.Done, p.Total, p.Step == VoiceInstallStep.Unpacking), cancel));
        try
        {
            await _installer.InstallAsync(progress, cancel).ConfigureAwait(true);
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
