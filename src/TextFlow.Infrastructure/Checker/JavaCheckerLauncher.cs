using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using TextFlow.Core.Checker;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure.Checker;

/// <summary>
/// Starts LanguageTool's HTTP server with the pack's own Java (V0.2 H6.3). It listens on this PC only, dies with TextFlow
/// (job object), and nothing it prints is kept: an error message could carry the text being checked (ADR-0006).
/// </summary>
public sealed class JavaCheckerLauncher : ICheckerLauncher, IDisposable
{
    /// <summary>Where the LanguageTool browser extension looks for a local server.</summary>
    public const int DefaultPort = 8081;

    /// <summary>With 256 MB, detecting a third language ran out of memory (H6.2).</summary>
    private const string NormalHeap = "-Xmx512m";

    /// <summary>
    /// The user's choice (2026-12-27): with four languages loaded, 512 MB leaves so little free that a check of 2,000
    /// characters takes 12.4 s, and 0.8 s with this. The process then uses up to about 970 MB instead of 700.
    /// </summary>
    private const string LargeHeap = "-Xmx768m";

    /// <summary>What LanguageTool prints for each request to check; the text is not in it.</summary>
    private const string CheckRequested = "Handling POST /v2/check";

    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Java takes extra options from these, and one can make it write or listen elsewhere.</summary>
    private static readonly string[] JavaVariables = ["JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "CLASSPATH"];

    private readonly CheckerFiles _files;
    private readonly Func<bool> _moreMemory;
    private readonly int _port;
    private readonly KillOnCloseJob _job = new();
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = HealthTimeout };

    /// <param name="moreMemory">Read at each start, from any thread: whether it may use more memory. Null never does.</param>
    public JavaCheckerLauncher(CheckerFiles files, Func<bool>? moreMemory = null, int port = DefaultPort)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _moreMemory = moreMemory ?? (() => false);
        _port = port;
    }

    public ICheckerProcess Launch()
    {
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == _port))
        {
            throw new CheckerPortBusyException();
        }

        var process = Process.Start(StartInfo()) ?? throw new IOException("The checker did not start.");
        var used = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // Read and dropped: an unread pipe would fill up and freeze the server. All that is kept is whether it was asked.
            process.OutputDataReceived += (_, line) => NoteCheck(line.Data, used);
            process.ErrorDataReceived += (_, line) => NoteCheck(line.Data, used);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _job.Add(process);
        }
        catch (Win32Exception) when (process.HasExited)
        {
            // Died at once: whoever waits for Exited sees it.
        }
        catch
        {
            // Not in the job, so it would outlive a TextFlow crash: never leave it running.
            Server.TryKill(process);
            process.Dispose();
            throw;
        }

        return new Server(process, used.Task, _http, new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{_port}/v2/healthcheck")));
    }

    public void Dispose()
    {
        _job.Dispose();
        _http.Dispose();
    }

    private static void NoteCheck(string? line, TaskCompletionSource used)
    {
        if (line is not null && line.Contains(CheckRequested, StringComparison.Ordinal))
        {
            used.TrySetResult();
        }
    }

    internal ProcessStartInfo StartInfo()
    {
        var start = new ProcessStartInfo(_files.Java)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _files.PackPath,
            ArgumentList =
            {
                _moreMemory() ? LargeHeap : NormalHeap,
                "-XX:+UseSerialGC",
                "-XX:+ExitOnOutOfMemoryError", // half dead otherwise: it stays up and stops answering
                "-XX:-CreateCoredumpOnCrash", // a dump would hold the text being checked
                "-XX:ErrorFile=NUL",
                "-XX:-UsePerfData",
                "-cp", CheckerFiles.ServerJar,
                "org.languagetool.server.HTTPServer",
                "--port", _port.ToString(CultureInfo.InvariantCulture),
                "--config", CheckerFiles.ServerSettings,
            },
        };
        foreach (var variable in JavaVariables)
        {
            start.Environment.Remove(variable);
        }

        return start;
    }

    private sealed class Server : ICheckerProcess
    {
        private readonly Process _process;
        private readonly HttpClient _http;
        private readonly Uri _health;

        public Server(Process process, Task used, HttpClient http, Uri health)
        {
            Used = used;
            _process = process;
            _http = http;
            _health = health;
            Exited = WaitForExitAsync(process);
        }

        public Task Exited { get; }

        public Task Used { get; }

        public int? ExitCode
        {
            get
            {
                try
                {
                    return _process.HasExited ? _process.ExitCode : null;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    return null; // disposed, or Windows does not say
                }
            }
        }

        public long MemoryBytes
        {
            get
            {
                try
                {
                    _process.Refresh();
                    return _process.WorkingSet64;
                }
                catch (InvalidOperationException)
                {
                    return 0; // ended or disposed
                }
            }
        }

        public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var reply = await _http.GetAsync(_health, cancellationToken).ConfigureAwait(false);
                return reply.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                return false;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false; // no answer in time
            }
        }

        public void Kill() => TryKill(_process);

        public void Dispose() => _process.Dispose();

        internal static void TryKill(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Already gone.
            }
        }

        private static async Task WaitForExitAsync(Process process)
        {
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // Disposed before it was seen to exit.
            }
        }
    }
}
