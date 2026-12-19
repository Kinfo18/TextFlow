using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TextFlow.Contracts.Insertion;
using TextFlow.Contracts.Targeting;
using TextFlow.Core.Operations;
using TextFlow.Infrastructure.Clipboard;
using TextFlow.Infrastructure.Input;
using TextFlow.Infrastructure.Targeting;

namespace TextFlow.Spikes;

/// <summary>The two fields the stress run dictates into (V0.2 H5.3).</summary>
internal interface IStressFields : IDisposable
{
    ITargetResolver Resolver { get; }

    ITextInsertionService Insertion { get; }

    /// <summary>False once the user took the focus elsewhere: the run stops.</summary>
    bool HasFocus { get; }

    /// <summary>Only these fields may be dictated into, whatever has the focus.</summary>
    bool Owns(ActiveTarget target);

    Task FocusAsync(int field);

    /// <summary>What both fields hold now.</summary>
    Task<string[]> ReadAsync();
}

/// <summary>
/// A window in a process of its own (TextFlow treats its own windows differently): WPF, so both fields share one window
/// handle and only UI Automation tells them apart, as in a web page. Real target resolver, real clipboard paste.
/// </summary>
internal sealed class WindowFields : IStressFields
{
    private static readonly TimeSpan FocusTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    private readonly Process _process;
    private readonly ClipboardStrategy _clipboard = new();

    private WindowFields(Process process)
    {
        _process = process;
        Resolver = new Win32TargetResolver(
            new UiaFocusedControlInspector(), fieldInspector: new UiaFocusedControlInspector(TimeSpan.FromSeconds(1)));
        Insertion = new InsertionCoordinator(Resolver, [_clipboard, new SendInputStrategy()], new InsertionOptions());
    }

    public ITargetResolver Resolver { get; }

    public ITextInsertionService Insertion { get; }

    public bool HasFocus
    {
        get
        {
            _ = GetWindowThreadProcessId(GetForegroundWindow(), out var owner);
            return owner == (uint)_process.Id;
        }
    }

    /// <returns>Null if the window never got the focus.</returns>
    public static async Task<WindowFields?> OpenAsync()
    {
        var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, StressWindow.Command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        }) ?? throw new IOException("The test window did not start.");
        var fields = new WindowFields(process);
        try
        {
            await fields.ReadAsync().ConfigureAwait(false); // answers once it is up
            Console.WriteLine($"Si la ventana de prueba no está delante, haz clic en ella ({FocusTimeout.TotalSeconds:0} s).");
            for (var waited = Stopwatch.StartNew(); waited.Elapsed < FocusTimeout; await Task.Delay(100).ConfigureAwait(false))
            {
                if (fields.HasFocus)
                {
                    return fields;
                }
            }
        }
        catch
        {
            fields.Dispose();
            throw;
        }

        fields.Dispose();
        return null;
    }

    public bool Owns(ActiveTarget target) => target.ProcessId == _process.Id;

    public async Task FocusAsync(int field) => await AskAsync($"focus {field}").ConfigureAwait(false);

    public async Task<string[]> ReadAsync() => JsonSerializer.Deserialize<string[]>(await AskAsync("read").ConfigureAwait(false))!;

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        _process.Dispose();
        _clipboard.Dispose();
    }

    private async Task<string> AskAsync(string command)
    {
        await _process.StandardInput.WriteLineAsync(command).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync().ConfigureAwait(false);
        return await _process.StandardOutput.ReadLineAsync().WaitAsync(AnswerTimeout).ConfigureAwait(false)
            ?? throw new IOException("The test window was closed.");
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}

/// <summary>The rehearsal: two strings in memory, behind the real <see cref="InsertionCoordinator"/>.</summary>
/// <param name="misplaceFifth">Proof that the run notices a text in the wrong field: the 5th one goes to the other.</param>
internal sealed class MemoryFields(bool misplaceFifth) : IStressFields, ITargetResolver, IInsertionStrategy
{
    private readonly Lock _gate = new();
    private readonly string[] _text = [string.Empty, string.Empty];
    private int _focused;
    private int _inserted;

    public ITargetResolver Resolver => this;

    public ITextInsertionService Insertion => new InsertionCoordinator(this, [this], new InsertionOptions());

    public bool HasFocus => true;

    public InsertionStrategyKind Kind => InsertionStrategyKind.Clipboard;

    public bool Owns(ActiveTarget target) => true;

    public Task FocusAsync(int field)
    {
        lock (_gate)
        {
            _focused = field;
        }

        return Task.CompletedTask;
    }

    public Task<string[]> ReadAsync()
    {
        lock (_gate)
        {
            return Task.FromResult(_text.ToArray());
        }
    }

    public ActiveTarget? CaptureTarget()
    {
        lock (_gate)
        {
            return new ActiveTarget(
                1, 1, 1, 1, "ensayo.exe", "Ensayo", string.Empty, new MonitorInfo(1, "D1", 96, 96, default),
                FocusedControlInfo.Unknown with { ElementId = _focused.ToString(CultureInfo.InvariantCulture) },
                IsElevated: false, DateTimeOffset.UtcNow);
        }
    }

    public TargetValidation ValidateTarget(ActiveTarget target) => TargetValidation.Valid;

    public bool Activate(ActiveTarget target) => true;

    public bool CanHandle(InsertionRequest request) => true;

    public Task<InsertionResult> InsertAsync(InsertionRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            _inserted++;
            _text[misplaceFifth && _inserted == 5 ? 1 - _focused : _focused] += request.Text;
        }

        return Task.FromResult(new InsertionResult(InsertionStatus.Success, Kind, TimeSpan.Zero, InputSent: true));
    }

    public void Dispose()
    {
    }
}
