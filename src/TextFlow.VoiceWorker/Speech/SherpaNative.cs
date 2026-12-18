using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// Loads sherpa-onnx's native DLL from <c>sherpa\</c> next to the worker (V0.2 H4.2). They live there, not beside
/// TextFlow.exe, because the Windows App SDK ships another <c>onnxruntime.dll</c>: on the same name, whichever was copied
/// last would win. onnxruntime is loaded by full path first, so the C API's import of it finds that one already loaded.
/// </summary>
internal static class SherpaNative
{
    private const string CApi = "sherpa-onnx-c-api";

    private static readonly Lock Gate = new();
    private static bool _registered;

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "sherpa");

    /// <summary>Call before the first sherpa-onnx type is used; later calls do nothing.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (_registered)
            {
                return;
            }

            _registered = true;
            NativeLibrary.SetDllImportResolver(typeof(OfflineRecognizer).Assembly, Resolve);
        }
    }

    /// <summary>Throws when sherpa-onnx.dll or its native DLL cannot be loaded. Not inlined: the caller catches it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Check()
    {
        Register();
        _ = VersionInfo.Version;
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!libraryName.StartsWith(CApi, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        // Missing files throw DllNotFoundException: the model load reports ModelLoadFailed.
        NativeLibrary.Load(Path.Combine(Folder, "onnxruntime.dll"));
        return NativeLibrary.Load(Path.Combine(Folder, CApi + ".dll"));
    }
}
