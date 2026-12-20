using System.Runtime.InteropServices;

namespace TextFlow.Infrastructure.Voice;

/// <summary>
/// Whether this PC can use the GPU pack (ADR-0009 §H0.5): an NVIDIA driver whose CUDA version is 12.0 or newer.
/// Asks <c>nvcuda.dll</c> (installed with every NVIDIA driver) for its version only, without <c>cuInit</c>: that would
/// start the CUDA driver inside TextFlow itself. Whether a GPU is really usable is known when the worker loads the
/// model (<c>NoGpu</c>).
/// </summary>
public static class NvidiaDriver
{
    private const int Cuda12 = 12000;

    /// <summary>The driver's CUDA version as 1000 × major + 10 × minor (12040 = 12.4); null without an NVIDIA driver.</summary>
    public static int? CudaVersion()
    {
        if (!NativeLibrary.TryLoad("nvcuda.dll", typeof(NvidiaDriver).Assembly, DllImportSearchPath.System32, out var library))
        {
            return null;
        }

        try
        {
            if (!NativeLibrary.TryGetExport(library, "cuDriverGetVersion", out var export))
            {
                return null;
            }

            unsafe
            {
                var getVersion = (delegate* unmanaged<int*, int>)export;
                int version;
                return getVersion(&version) == 0 ? version : null;
            }
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    /// <summary>
    /// The card's own memory, of the largest one if there are several; null when the driver does not say. Asks
    /// <c>nvml.dll</c> (installed with the driver, what nvidia-smi uses): it does not start CUDA either.
    /// </summary>
    public static long? MemoryBytes()
    {
        if (!NativeLibrary.TryLoad("nvml.dll", typeof(NvidiaDriver).Assembly, DllImportSearchPath.System32, out var library))
        {
            return null;
        }

        try
        {
            return LargestMemory(library);
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    private static unsafe long? LargestMemory(nint library)
    {
        if (!NativeLibrary.TryGetExport(library, "nvmlInit_v2", out var init)
            || !NativeLibrary.TryGetExport(library, "nvmlShutdown", out var shutdown)
            || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetCount_v2", out var getCount)
            || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetHandleByIndex_v2", out var getDevice)
            || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetMemoryInfo", out var getMemory)
            || ((delegate* unmanaged<int>)init)() != 0)
        {
            return null;
        }

        try
        {
            uint count;
            if (((delegate* unmanaged<uint*, int>)getCount)(&count) != 0)
            {
                return null;
            }

            long? largest = null;
            for (uint i = 0; i < count; i++)
            {
                nint device;
                NvmlMemory memory;
                if (((delegate* unmanaged<uint, nint*, int>)getDevice)(i, &device) == 0
                    && ((delegate* unmanaged<nint, NvmlMemory*, int>)getMemory)(device, &memory) == 0)
                {
                    largest = Math.Max(largest ?? 0, (long)memory.Total);
                }
            }

            return largest;
        }
        finally
        {
            _ = ((delegate* unmanaged<int>)shutdown)();
        }
    }

    /// <summary>nvmlMemory_t.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NvmlMemory
    {
        public readonly ulong Total;
        public readonly ulong Free;
        public readonly ulong Used;
    }

    public static bool SupportsCuda12() => CudaVersion() >= Cuda12;
}
