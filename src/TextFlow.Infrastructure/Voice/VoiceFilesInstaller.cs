using TextFlow.Core.Voice;

namespace TextFlow.Infrastructure.Voice;

/// <summary>Where each voice file comes from; <see cref="Default"/> are the pinned ones in <see cref="VoiceDownloads"/>.</summary>
public sealed record VoiceSources(Uri Model, long ModelSize, string ModelSha256, Uri GpuPack, long GpuPackSize, string GpuPackSha256, long GpuPackUnpackedSize)
{
    public static VoiceSources Default { get; } = new(
        VoiceDownloads.ModelSource, VoiceDownloads.ModelSize, VoiceDownloads.ModelSha256,
        VoiceDownloads.GpuPackSource, VoiceDownloads.GpuPackSize, VoiceDownloads.GpuPackSha256, VoiceDownloads.GpuPackUnpackedSize)
    {
        CpuModel = VoiceDownloads.CpuModel,
    };

    /// <summary>The CPU model's files (V0.2 H4.2), downloaded into <see cref="VoiceModelFiles.CpuModelPath"/>.</summary>
    public IReadOnlyList<PinnedFile> CpuModel { get; init; } = [];
}

public enum VoiceInstallStep
{
    Model,
    GpuPack,
    Unpacking,
    /// <summary>The CPU model (V0.2 H4.2).</summary>
    CpuModel,
    Done,
}

/// <param name="Done">Bytes downloaded so far, all files together.</param>
/// <param name="Total">Bytes of all downloads (only what was still missing when the install started).</param>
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
/// Gets the voice files of <see cref="VoiceModelFiles"/> into the data folder (V0.2 H1.4, ADR-0009 §H0.5): the whisper
/// model and the GPU pack when it names a GPU pack, the CPU model (V0.2 H4.2) when it names one. Checks the free space
/// first, downloads what is missing (resumable, hash-checked; a file only gets its final name once its hash is right),
/// unpacks the pack into a temporary folder and renames it into place only when every DLL is there. Run again after any
/// failure: it continues where it stopped. Whisper.net picks its runtime once per worker, so a worker already running
/// must be replaced after installing. A new pack version goes to a folder of its own
/// (<see cref="VoiceModelFiles.GpuPackFolder"/>), so it is never mistaken for the old one.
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
        if (_files.GpuPackPath is null && _files.CpuModelPath is null)
        {
            throw new ArgumentException("The voice files need a GPU pack or a CPU model folder.", nameof(files));
        }

        _sources = sources ?? VoiceSources.Default;
        _freeSpace = freeSpace ?? PackFolder.FreeSpace;
    }

    /// <summary>The whisper model; not needed (true) without GPU pack.</summary>
    public bool ModelInstalled => _files.GpuPackPath is null || File.Exists(_files.ModelPath);

    public bool GpuPackInstalled => _files.GpuPackPath is not { } pack || IsCompletePack(pack);

    /// <summary>Every CPU model file is there; true when no CPU model is wanted.</summary>
    public bool CpuModelInstalled => _files.CpuModelPath is null || CpuModelFiles().All(item => File.Exists(item.Destination));

    public bool Installed => ModelInstalled && GpuPackInstalled && CpuModelInstalled;

    /// <summary>Bytes to download for these files from nothing, in megabytes (for Configuración's text).</summary>
    public static long DownloadMegabytes(VoiceModelFiles files, VoiceSources? sources = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        var from = sources ?? VoiceSources.Default;
        var bytes = (files.GpuPackPath is null ? 0 : from.ModelSize + from.GpuPackSize)
            + (files.CpuModelPath is null ? 0 : from.CpuModel.Sum(file => file.Size));
        return bytes / 1_000_000;
    }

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
        var downloads = new List<(VoiceInstallStep Step, DownloadItem Item)>();
        if (!ModelInstalled)
        {
            downloads.Add((VoiceInstallStep.Model, new DownloadItem(_sources.Model, _sources.ModelSize, _sources.ModelSha256, _files.ModelPath)));
        }

        var needPack = !GpuPackInstalled;
        if (needPack && !File.Exists(PackZip))
        {
            downloads.Add((VoiceInstallStep.GpuPack, new DownloadItem(_sources.GpuPack, _sources.GpuPackSize, _sources.GpuPackSha256, PackZip)));
        }

        downloads.AddRange(CpuModelFiles().Where(item => !File.Exists(item.Destination)).Select(item => (VoiceInstallStep.CpuModel, item)));

        var left = downloads.Select(d => Math.Max(0, d.Item.Size - PartLength(d.Item))).ToList();
        PackFolder.CheckSpace(
            left.Sum() + (needPack ? _sources.GpuPackUnpackedSize : 0),
            () => _freeSpace(Path.GetDirectoryName(Path.GetFullPath(_files.ModelPath))!));

        var total = left.Sum();
        long done = 0;
        for (var i = 0; i < downloads.Count; i++)
        {
            var (step, item) = downloads[i];
            var start = item.Size - left[i];
            var before = done;
            await _downloader.DownloadAsync(
                item,
                progress is null ? null : new Inline<long>(bytes =>
                    progress.Report(new VoiceInstallProgress(step, before + Math.Max(0, bytes - start), total))),
                cancellationToken).ConfigureAwait(false);
            done = before + left[i];
        }

        if (needPack)
        {
            progress?.Report(new VoiceInstallProgress(VoiceInstallStep.Unpacking, total, total));
            await PackFolder.UnpackAsync(PackZip, _files.GpuPackPath!, IsCompletePack, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(new VoiceInstallProgress(VoiceInstallStep.Done, total, total));
    }

    /// <summary>
    /// Removes everything voice put in the data folder (Diagnóstico → "Borrar archivos de voz") of these files. Stop the
    /// voice worker first: it holds the model and the DLL open. The pack folder goes first, so a half-done delete never
    /// leaves something that looks installed.
    /// </summary>
    /// <exception cref="IOException">A file stayed in use; calling it again finishes the job.</exception>
    public async Task DeleteAsync()
    {
        if (_files.GpuPackPath is { } pack)
        {
            await PackFolder.DeleteAsync(pack).ConfigureAwait(false);
            await PackFolder.DeleteAsync(pack + ".partial").ConfigureAwait(false);
            foreach (var file in new[] { _files.ModelPath, _files.ModelPath + ".part", PackZip, PackZip + ".part" })
            {
                await PackFolder.RetryAsync(() => File.Delete(file)).ConfigureAwait(false);
            }
        }

        if (_files.CpuModelPath is { } cpu)
        {
            await PackFolder.DeleteAsync(cpu).ConfigureAwait(false);
        }
    }

    private string PackZip => _files.GpuPackPath + ".zip";

    private IEnumerable<DownloadItem> CpuModelFiles() => _files.CpuModelPath is not { } folder
        ? []
        : _sources.CpuModel.Select(file => new DownloadItem(file.Source, file.Size, file.Sha256, Path.Combine(folder, file.Name)));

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
