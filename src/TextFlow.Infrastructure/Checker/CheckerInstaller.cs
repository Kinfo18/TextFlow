using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure.Checker;

/// <param name="UnpackedSize">What it takes on disk once unpacked.</param>
public sealed record CheckerSource(Uri Pack, long Size, string Sha256, long UnpackedSize);

/// <summary>
/// Gets the checker's pack into the data folder (V0.2 H6.3), like <see cref="VoiceFilesInstaller"/>: free space first,
/// resumable and hash-checked download, unpacked aside and renamed only when complete.
/// </summary>
public sealed class CheckerInstaller(ResumableDownloader downloader, CheckerFiles files, CheckerSource source, Func<string, long>? freeSpace = null)
{
    public bool Installed => CheckerFiles.IsComplete(files.PackPath);

    /// <param name="progress">Bytes of the pack on disk; its full size means it is being unpacked.</param>
    /// <exception cref="NotEnoughDiskSpaceException">Checked before downloading anything.</exception>
    /// <exception cref="DownloadException">The download failed; the next call resumes it.</exception>
    /// <exception cref="InvalidDataException">The pack (with the right hash) lacks a file: a broken build of it.</exception>
    /// <exception cref="IOException">The pack could not be moved into place; the next call unpacks it again.</exception>
    public async Task InstallAsync(IProgress<long>? progress, CancellationToken cancellationToken)
    {
        if (Installed)
        {
            return;
        }

        var zip = new DownloadItem(source.Pack, source.Size, source.Sha256, files.PackPath + ".zip");
        var part = new FileInfo(ResumableDownloader.PartPath(zip));
        var left = File.Exists(zip.Destination) ? 0 : Math.Max(0, zip.Size - (part.Exists ? part.Length : 0));
        PackFolder.CheckSpace(left + source.UnpackedSize, () => (freeSpace ?? PackFolder.FreeSpace)(Path.GetFullPath(files.PackPath)));
        await downloader.DownloadAsync(zip, progress, cancellationToken).ConfigureAwait(false);
        await PackFolder.UnpackAsync(zip.Destination, files.PackPath, CheckerFiles.IsComplete, cancellationToken).ConfigureAwait(false);
    }
}
