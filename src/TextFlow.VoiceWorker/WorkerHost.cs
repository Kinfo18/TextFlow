using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using TextFlow.Contracts.Voice;
using TextFlow.VoiceWorker.Audio;
using TextFlow.VoiceWorker.Speech;

namespace TextFlow.VoiceWorker;

/// <summary>Exit codes of the worker; TextFlow logs them in <c>VoiceWorkerExited</c>.</summary>
internal static class WorkerExitCode
{
    public const int Ok = 0;
    public const int BadArguments = 2;
    public const int ConnectFailed = 3;
    public const int ProtocolError = 4;
    public const int PipeBroken = 5;
    public const int ParentGone = 6;
    public const int EngineMissing = 7;
}

/// <summary>
/// Started by TextFlow as <c>TextFlow.VoiceWorker.exe --pipe NAME --parent PID</c>: connects to the pipe TextFlow
/// created and serves it until TextFlow says shutdown, closes the pipe, or its process disappears.
/// </summary>
internal static class WorkerHost
{
    /// <summary>Alone: loads the CPU engines and ends. build/publish-release.ps1 runs it on what it is about to ship.</summary>
    public const string CheckArgument = "--check";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    /// <param name="microphones">Null: Windows' own. The stress run (V0.2 H5.3) plays recordings instead.</param>
    /// <param name="models">Null: the real engines.</param>
    public static async Task<int> RunAsync(string[] args, IMicrophones? microphones = null, ISpeechModels? models = null)
    {
        if (args is [CheckArgument])
        {
            return CheckEngines() ? WorkerExitCode.Ok : WorkerExitCode.EngineMissing;
        }

        if (!TryParse(args, out var pipeName, out var parentId))
        {
            return WorkerExitCode.BadArguments;
        }

        using var parentGone = new CancellationTokenSource();
        if (!WatchParent(parentId, parentGone))
        {
            return WorkerExitCode.ParentGone;
        }

        // CurrentUserOnly: refuses a pipe of that name created by another user.
        await using var pipe = new NamedPipeClientStream(
            ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(ConnectTimeout, parentGone.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return WorkerExitCode.ConnectFailed;
        }
        catch (OperationCanceledException)
        {
            return WorkerExitCode.ParentGone;
        }

        using var loop = new WorkerLoop(pipe, microphones ?? new WasapiMicrophones(), models ?? new SpeechEngines());
        return await loop.RunAsync(parentGone.Token).ConfigureAwait(false);
    }

    /// <summary>The DLL of both engines load and the voice detector works; no speech model is needed.</summary>
    private static bool CheckEngines()
    {
        try
        {
            SherpaNative.Check();
            using var detector = VoiceDetector.TryCreate();
            return detector is not null;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or TypeLoadException)
        {
            return false;
        }
    }

    internal static bool TryParse(string[] args, out string pipeName, out int parentId)
    {
        pipeName = "";
        parentId = 0;
        for (var i = 0; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case VoiceProtocol.PipeArgument:
                    pipeName = args[i + 1];
                    break;
                case VoiceProtocol.ParentArgument:
                    _ = int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out parentId);
                    break;
                default:
                    return false;
            }
        }

        return pipeName.Length > 0 && parentId > 0;
    }

    /// <summary>Cancels <paramref name="parentGone"/> when TextFlow ends; false if it is already gone.</summary>
    private static bool WatchParent(int parentId, CancellationTokenSource parentGone)
    {
        Process parent;
        try
        {
            parent = Process.GetProcessById(parentId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        parent.EnableRaisingEvents = true;
        parent.Exited += (_, _) =>
        {
            try
            {
                parentGone.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // RunAsync already returned.
            }
        };
        return !parent.HasExited;
    }
}
