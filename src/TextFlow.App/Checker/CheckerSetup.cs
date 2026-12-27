using TextFlow.Core.Checker;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Infrastructure.Checker;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.App.Checker;

internal enum CheckerSetupState
{
    Off,
    Downloading,

    /// <summary>The server is wanted; <see cref="CheckerSetup.Server"/> says how it is doing.</summary>
    Running,

    /// <summary>It could not be turned on; <see cref="CheckerSetupStatus.Error"/> says what to do.</summary>
    Failed,
}

/// <param name="Done">Bytes of the pack on disk, while downloading.</param>
internal sealed record CheckerSetupStatus(CheckerSetupState State, long Done = 0, long Total = 0, string? Error = null)
{
    public bool Wanted => State is CheckerSetupState.Downloading or CheckerSetupState.Running;
}

/// <summary>
/// Turning the checker on and off (V0.2 H6.3), like <see cref="Dictation.DictationSetup"/>: downloads the pack once,
/// writes the user's words and rules, and keeps the server running. One operation at a time, and only the last wish
/// counts. UI thread only; <see cref="Changed"/> is raised there too.
/// </summary>
internal sealed class CheckerSetup : IAsyncDisposable
{
    /// <summary>Several rules are usually changed in a row: one restart for all of them.</summary>
    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(5);

    private readonly CheckerFiles _files;
    private readonly Func<(IReadOnlyList<string> Words, IReadOnlyList<WordRule> Rules)> _content;
    private readonly Action<bool> _remember;
    private readonly IDiagnosticSink _sink;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan }; // the downloader has its own timeouts
    private readonly CheckerInstaller? _installer;
    private readonly JavaCheckerLauncher _launcher;
    private readonly CheckerSupervisor _server;
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>Cancelled by the next wish. Not disposed: whoever waits for its turn still reads its token.</summary>
    private CancellationTokenSource _attempt = new();
    private CancellationTokenSource _restartWait = new();

    /// <param name="content">The user's words and rules as they are now.</param>
    /// <param name="moreMemory">Whether the server may use more memory; read at each start, from any thread.</param>
    /// <param name="remember">Saves whether the checker is on.</param>
    /// <param name="onUi">Runs something on the UI thread.</param>
    public CheckerSetup(
        CheckerFiles files,
        Func<(IReadOnlyList<string> Words, IReadOnlyList<WordRule> Rules)> content,
        Func<bool> moreMemory,
        Action<bool> remember,
        Action<Action> onUi,
        IDiagnosticSink sink)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _remember = remember ?? throw new ArgumentNullException(nameof(remember));
        ArgumentNullException.ThrowIfNull(onUi);
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _installer = CheckerDownloads.Pack is { } pack ? new CheckerInstaller(new ResumableDownloader(_http), files, pack) : null;
        _launcher = new JavaCheckerLauncher(files, moreMemory);
        _server = new CheckerSupervisor(_launcher, sink);
        _server.StateChanged += _ => onUi(() => Changed?.Invoke());
    }

    public event Action? Changed;

    public CheckerSetupStatus Status { get; private set; } = new(CheckerSetupState.Off);

    public CheckerState Server => _server.State;

    /// <summary>The extension has sent something to the server running now.</summary>
    public bool IsUsed => _server.IsUsed;

    public long MemoryBytes => _server.MemoryBytes;

    public bool Installed => CheckerFiles.IsComplete(_files.PackPath);

    /// <summary>Null while there is no published pack.</summary>
    public static long? DownloadMegabytes => CheckerDownloads.Pack?.Size / 1_000_000;

    /// <summary>Turns it on, downloading what is missing. Safe to call again after a failure.</summary>
    public async Task EnableAsync()
    {
        if (Status.Wanted)
        {
            return;
        }

        var cancel = await NextAttemptAsync().ConfigureAwait(true);
        _remember(true);
        Set(new CheckerSetupStatus(CheckerSetupState.Running));
        await InTurnAsync(async () =>
        {
            if (!Installed && !await DownloadAsync(cancel).ConfigureAwait(true))
            {
                return;
            }

            cancel.ThrowIfCancellationRequested();
            Set(new CheckerSetupStatus(CheckerSetupState.Running));
            await StartServerAsync().ConfigureAwait(true);
        }, cancel).ConfigureAwait(true);
    }

    /// <summary>Turns it off; when this returns, the server is gone.</summary>
    public async Task DisableAsync()
    {
        _remember(false);
        var cancel = await NextAttemptAsync().ConfigureAwait(true);
        Set(new CheckerSetupStatus(CheckerSetupState.Off));
        await InTurnAsync(_server.StopAsync, cancel).ConfigureAwait(true);
    }

    /// <summary>The user's words, rules or memory choice changed: the server only takes them when it starts.</summary>
    public async Task SettingsChangedAsync()
    {
        await _restartWait.CancelAsync().ConfigureAwait(true);
        var wait = new CancellationTokenSource();
        _restartWait = wait;
        try
        {
            await Task.Delay(RestartDelay, wait.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return; // another change came: it restarts for both
        }

        var cancel = _attempt.Token;
        if (Status.State == CheckerSetupState.Running)
        {
            await InTurnAsync(StartServerAsync, cancel).ConfigureAwait(true);
        }
    }

    /// <summary>At exit: what was on stays saved as on.</summary>
    public async ValueTask DisposeAsync()
    {
        await _restartWait.CancelAsync().ConfigureAwait(true);
        await _attempt.CancelAsync().ConfigureAwait(true);
        // Not released: nothing starts after this. Unpacking cannot be cut short, and leaving does not wait for it.
        await _turn.WaitAsync(ExitWait, CancellationToken.None).ConfigureAwait(true);
        await _server.DisposeAsync().ConfigureAwait(true);
        _launcher.Dispose(); // closes the job: anything left dies here
        _http.Dispose();
    }

    private async Task<CancellationToken> NextAttemptAsync()
    {
        var previous = _attempt;
        var attempt = new CancellationTokenSource();
        _attempt = attempt;
        await previous.CancelAsync().ConfigureAwait(true);
        return attempt.Token;
    }

    /// <summary>Runs one operation after the one in progress, unless a later wish replaced it meanwhile.</summary>
    private async Task InTurnAsync(Func<Task> operation, CancellationToken cancel)
    {
        await _turn.WaitAsync(CancellationToken.None).ConfigureAwait(true);
        try
        {
            cancel.ThrowIfCancellationRequested();
            await operation().ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The later wish shows its own state and leaves the server as it wants it.
        }
        catch (Exception ex)
        {
            _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, ex));
            if (!cancel.IsCancellationRequested)
            {
                // Stays saved as on: a file held for a moment must not turn it off for good.
                Set(new CheckerSetupStatus(CheckerSetupState.Failed, Error: "No se pudo activar el corrector. Vuelve a intentarlo."));
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task StartServerAsync()
    {
        var (words, rules) = _content();
        await _server.StopAsync().ConfigureAwait(true); // it has the files open
        await _files.WriteRulesAsync(CheckerRules.Spelling(words, rules), CheckerRules.Grammar(rules)).ConfigureAwait(true);
        await _server.StartAsync().ConfigureAwait(true);
    }

    /// <returns>True once the pack is in place; false after a failure it already showed.</returns>
    private async Task<bool> DownloadAsync(CancellationToken cancel)
    {
        if (_installer is null || CheckerDownloads.Pack is not { } pack)
        {
            Fail("El paquete del corrector todavía no está publicado.", cancel);
            return false;
        }

        Set(new CheckerSetupStatus(CheckerSetupState.Downloading, 0, pack.Size));
        var progress = new Progress<long>(done =>
        {
            if (!cancel.IsCancellationRequested && Status.State == CheckerSetupState.Downloading)
            {
                Set(new CheckerSetupStatus(CheckerSetupState.Downloading, done, pack.Size));
            }
        });
        try
        {
            await _installer.InstallAsync(progress, cancel).ConfigureAwait(true);
            return true;
        }
        catch (NotEnoughDiskSpaceException ex)
        {
            Fail($"Falta espacio en el disco: libera {Math.Ceiling(ex.NeededBytes / 1e9):0.#} GB y vuelve a activarlo.", cancel);
        }
        catch (InvalidDataException ex)
        {
            _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, ex));
            Fail("El paquete descargado está dañado. Vuelve a activarlo para descargarlo de nuevo.", cancel);
        }
        catch (Exception ex) when (ex is DownloadException or HttpRequestException or IOException or UnauthorizedAccessException
            || (ex is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, ex));
            Fail("Se cortó la descarga. Vuelve a activarlo: seguirá donde se quedó.", cancel);
        }

        return false;
    }

    /// <summary>Shown off and saved off: turning it on again retries. Nothing to show if a later wish replaced this one.</summary>
    private void Fail(string error, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        _remember(false);
        Set(new CheckerSetupStatus(CheckerSetupState.Failed, Error: error));
    }

    private void Set(CheckerSetupStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
