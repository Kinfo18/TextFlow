using TextFlow.Core.Voice;

namespace TextFlow.Infrastructure.Voice;

/// <summary>Where each voice file comes from; <see cref="Default"/> are the pinned ones in <see cref="VoiceDownloads"/>.</summary>
public sealed record VoiceSources(Uri Model, long ModelSize, string ModelSha256, Uri GpuPack, long GpuPackSize, string GpuPackSha256, long GpuPackUnpackedSize)
{
    public static VoiceSources Default { get; } = new(
        VoiceDownloads.ModelSource, VoiceDownloads.ModelSize, VoiceDownloads.ModelSha256,
        VoiceDownloads.GpuPackSource, VoiceDownloads.GpuPackSize, VoiceDownloads.GpuPackSha256, VoiceDownloads.GpuPackUnpackedSize);
}

public enum VoiceInstallStep
{
    Model,
    GpuPack,
    Unpacking,
    Done,
}

/// <param name="Done">Bytes downloaded so far, both files together.</param>
/// <param name="Total">Bytes of both downloads (only what was still missing when the install started).</param>
public readonly record struct VoiceInstallProgress(VoiceInstallStep Step, long Done, long Total);

public sealed class NotEnoughDiskSpaceException : IOException
{
    public NotEnoughDiskSpaceException()
    {
    }

    public NotEnoughDiskSpaceException(long neededBytes, long freeBytes)
        : base($"Not enough disk space: {neededBytes} bytes needed, {freeBytes} free.")
    {
        NeededBytes = neededBytes;
        FreeBytes = freeBytes;
    }

    public NotEnoughDiskSpaceException(string message)
        : base(message)
    {
    }

    public NotEnoughDiskSpaceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public long NeededBytes { get; }

    public long FreeBytes { get; }
}

/// <summary>
/// Gets the model and the GPU pack into the data folder (V0.2 H1.4, ADR-0009 §H0.5): checks the free space first,
/// downloads what is missing (resumable, hash-checked), unpacks the pack into a temporary folder and renames it into
/// place only when every DLL is there. Run again after any failure: it continues where it stopped.
/// Whisper.net picks its runtime once per worker, so a worker already running must be replaced after installing.
/// A new pack version goes to a folder of its own (<see cref="VoiceModelFiles.GpuPackFolder"/>), so it is never
/// mistaken for the old one.
/// </summary>
public sealed class VoiceFilesInstaller
{
    /// <summary>Inside the pack, where Whisper.net looks for its CUDA 12 runtime (ADR-0009 §H1.3).</summary>
    public static readonly string RuntimeFolder = Path.Combine("runtimes", "cuda12", "win-x64");

    public static readonly IReadOnlyList<string> RequiredFiles =
    [
        "whisper.dll", "ggml-whisper.dll", "ggml-base-whisper.dll", "ggml-cpu-whisper.dll", "ggml-cuda-whisper.dll",
        "cudart64_12.dll", "cublas64_12.dll", "cublasLt64_12.dll",
    ];

    private readonly ResumableDownloader _downloader;
    private readonly VoiceModelFiles _files;
    private readonly VoiceSources _sources;
    private readonly Func<string, long> _freeSpace;
    private int _installing;

    public VoiceFilesInstaller(
        ResumableDownloader downloader, VoiceModelFiles files, VoiceSources? sources = null, Func<string, long>? freeSpace = null)
    {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        if (_files.GpuPackPath is null)
        {
            throw new ArgumentException("The voice files need a GPU pack folder.", nameof(files));
        }

        _sources = sources ?? VoiceSources.Default;
        _freeSpace = freeSpace ?? PackFolder.FreeSpace;
    }

    public bool ModelInstalled => File.Exists(_files.ModelPath);

    public bool GpuPackInstalled => IsCompletePack(PackPath);

    public bool Installed => ModelInstalled && GpuPackInstalled;

    private string PackPath => _files.GpuPackPath!;

    private string PackZip => PackPath + ".zip";

    /// <exception cref="NotEnoughDiskSpaceException">Checked before downloading anything.</exception>
    /// <exception cref="DownloadException">A download failed (network, hash, disk); the next call resumes it.</exception>
    /// <exception cref="InvalidDataException">The pack (with the right hash) lacks a DLL: a broken build of it.</exception>
    /// <exception cref="IOException">The unpacked pack could not be moved into place; the next call unpacks it again.</exception>
    /// <exception cref="InvalidOperationException">Another install of this installer is still running.</exception>
    public async Task InstallAsync(IProgress<VoiceInstallProgress>? progress, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _installing, 1) == 1)
        {
            throw new InvalidOperationException("The voice files are already being installed.");
        }

        try
        {
            await InstallOnceAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _installing, 0);
        }
    }

    private async Task InstallOnceAsync(IProgress<VoiceInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var model = new DownloadItem(_sources.Model, _sources.ModelSize, _sources.ModelSha256, _files.ModelPath);
        var pack = new DownloadItem(_sources.GpuPack, _sources.GpuPackSize, _sources.GpuPackSha256, PackZip);
        var needPack = !GpuPackInstalled;
        var modelLeft = ModelInstalled ? 0 : Math.Max(0, model.Size - PartLength(model));
        var packLeft = needPack && !File.Exists(PackZip) ? Math.Max(0, pack.Size - PartLength(pack)) : 0;
        PackFolder.CheckSpace(
            modelLeft + packLeft + (needPack ? _sources.GpuPackUnpackedSize : 0),
            () => _freeSpace(Path.GetDirectoryName(Path.GetFullPath(_files.ModelPath))!));

        var total = modelLeft + packLeft;
        long modelDone = 0;
        var modelStart = model.Size - modelLeft;
        await _downloader.DownloadAsync(
            model,
            progress is null ? null : new Inline<long>(bytes =>
            {
                modelDone = Math.Max(0, bytes - modelStart);
                progress.Report(new VoiceInstallProgress(VoiceInstallStep.Model, modelDone, total));
            }),
            cancellationToken).ConfigureAwait(false);

        if (needPack)
        {
            var packStart = pack.Size - packLeft;
            await _downloader.DownloadAsync(
                pack,
                progress is null ? null : new Inline<long>(bytes =>
                    progress.Report(new VoiceInstallProgress(VoiceInstallStep.GpuPack, modelDone + Math.Max(0, bytes - packStart), total))),
                cancellationToken).ConfigureAwait(false);

            progress?.Report(new VoiceInstallProgress(VoiceInstallStep.Unpacking, total, total));
            await PackFolder.UnpackAsync(PackZip, PackPath, IsCompletePack, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(new VoiceInstallProgress(VoiceInstallStep.Done, total, total));
    }

    /// <summary>
    /// Removes everything voice put in the data folder (Diagnóstico → "Borrar archivos de voz"). Stop the voice worker
    /// first: it holds the model and the DLL open. The pack folder goes first, so a half-done delete never leaves
    /// something that looks installed.
    /// </summary>
    /// <exception cref="IOException">A file stayed in use; calling it again finishes the job.</exception>
    public async Task DeleteAsync()
    {
        await PackFolder.DeleteAsync(PackPath).ConfigureAwait(false);
        await PackFolder.DeleteAsync(PackPath + ".partial").ConfigureAwait(false);
        foreach (var file in new[] { _files.ModelPath, _files.ModelPath + ".part", PackZip, PackZip + ".part" })
        {
            await PackFolder.RetryAsync(() => File.Delete(file)).ConfigureAwait(false);
        }
    }

    private static bool IsCompletePack(string folder) =>
        RequiredFiles.All(name => File.Exists(Path.Combine(folder, RuntimeFolder, name)));

    private static long PartLength(DownloadItem item)
    {
        var part = ResumableDownloader.PartPath(item);
        return File.Exists(part) ? new FileInfo(part).Length : 0;
    }

    /// <summary>Reports on the calling thread: <see cref="Progress{T}"/> would post every 1 MB chunk to the UI.</summary>
    private sealed class Inline<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
