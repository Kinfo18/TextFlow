using System.IO.Compression;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure;

/// <summary>
/// Unpacks a downloaded pack so that a folder with its final name is always complete (voice ADR-0009 §H1.4, checker
/// V0.2 H6.3): into <c>.partial</c> first, checked, then renamed.
/// </summary>
internal static class PackFolder
{
    /// <summary>Room left over on top of the files themselves.</summary>
    private const long SpaceMargin = 200L * 1024 * 1024;

    /// <summary>Right after unpacking many files, Defender or the indexer may still hold them for a moment.</summary>
    private const int Attempts = 10;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);

    public static long FreeSpace(string path) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;

    /// <exception cref="NotEnoughDiskSpaceException">There is less than <paramref name="needed"/> plus a margin.</exception>
    public static void CheckSpace(long needed, Func<long> freeSpace)
    {
        if (needed <= 0)
        {
            return;
        }

        var free = freeSpace();
        if (free < needed + SpaceMargin)
        {
            throw new NotEnoughDiskSpaceException(needed + SpaceMargin, free);
        }
    }

    /// <summary>Unpacks and then deletes the zip.</summary>
    /// <exception cref="InvalidDataException">The zip lacks something <paramref name="isComplete"/> asks for.</exception>
    /// <exception cref="IOException">The folder could not be moved into place; calling it again unpacks it again.</exception>
    public static async Task UnpackAsync(string zip, string folder, Func<string, bool> isComplete, CancellationToken cancellationToken)
    {
        var partial = folder + ".partial";
        await DeleteAsync(partial).ConfigureAwait(false);

        // Refuses entries that point outside the folder; the zip's hash is pinned anyway.
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, partial), cancellationToken).ConfigureAwait(false);
        if (!isComplete(partial))
        {
            await DeleteAsync(partial).ConfigureAwait(false);
            File.Delete(zip);
            throw new InvalidDataException("The pack lacks some file.");
        }

        await RetryAsync(() =>
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true); // an incomplete one
            }

            Directory.Move(partial, folder);
        }).ConfigureAwait(false);
        File.Delete(zip);
    }

    public static Task DeleteAsync(string folder) => RetryAsync(() =>
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    /// <summary>Runs a file-system step, retrying while something else briefly holds the files.</summary>
    public static async Task RetryAsync(Action step)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                step();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                await Task.Delay(RetryDelay).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException("The files are in use.", ex);
            }
        }
    }
}
