using System.IO.Compression;
using System.Security.Cryptography;
using TextFlow.Infrastructure.Checker;
using TextFlow.Infrastructure.Tests.Voice;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure.Tests.Checker;

/// <summary>Getting the checker's pack into the data folder (V0.2 H6.3).</summary>
public sealed class CheckerInstallerTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "textflow-checker-" + Guid.NewGuid().ToString("N"));
    private readonly FakeFileServer _server = new();
    private readonly HttpClient _http;
    private readonly ResumableDownloader _downloader;
    private readonly CheckerFiles _files;

    public CheckerInstallerTests()
    {
        _http = new HttpClient(_server);
        _downloader = new ResumableDownloader(_http, new DownloadOptions
        {
            FirstRetryDelay = TimeSpan.Zero,
            MaxRetryDelay = TimeSpan.Zero,
            MaxAttemptsWithoutProgress = 2,
        });
        _files = CheckerFiles.In(_data);
    }

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task Install_DownloadsAndUnpacks_LeavingNoZipOrPartial()
    {
        var installer = Installer(PackZip(CheckerFiles.RequiredFiles));

        await installer.InstallAsync(null, CancellationToken.None);

        Assert.True(installer.Installed);
        Assert.True(File.Exists(_files.Java));
        Assert.False(File.Exists(_files.PackPath + ".zip"));
        Assert.False(File.Exists(_files.PackPath + ".zip.part"));
        Assert.False(Directory.Exists(_files.PackPath + ".partial"));
    }

    [Fact]
    public async Task AlreadyInstalled_AsksTheServerForNothing()
    {
        var installer = Installer(PackZip(CheckerFiles.RequiredFiles));
        await installer.InstallAsync(null, CancellationToken.None);
        var before = _server.Requests.Count;

        await installer.InstallAsync(null, CancellationToken.None);

        Assert.Equal(before, _server.Requests.Count);
    }

    [Fact]
    public async Task NotEnoughSpace_FailsBeforeDownloading()
    {
        var installer = Installer(PackZip(CheckerFiles.RequiredFiles), freeBytes: 1000);

        var error = await Assert.ThrowsAsync<NotEnoughDiskSpaceException>(() => installer.InstallAsync(null, CancellationToken.None));

        Assert.Equal(1000, error.FreeBytes);
        Assert.Empty(_server.Requests);
        Assert.False(installer.Installed);
    }

    [Fact]
    public async Task PackLackingARequiredFile_IsRejected_NotInstalled_AndItsZipDeleted()
    {
        var installer = Installer(PackZip(CheckerFiles.RequiredFiles.Skip(1)));

        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(null, CancellationToken.None));

        Assert.False(installer.Installed);
        Assert.False(Directory.Exists(_files.PackPath));
        Assert.False(Directory.Exists(_files.PackPath + ".partial"));
        Assert.False(File.Exists(_files.PackPath + ".zip"));
    }

    [Fact]
    public async Task CutDownload_IsResumedOnTheNextCall()
    {
        var pack = PackZip(CheckerFiles.RequiredFiles);
        var installer = Installer(pack);
        var part = _files.PackPath + ".zip.part";
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        await File.WriteAllBytesAsync(part, pack[..100]);
        _server.CutAfterBytes = 0; // the connection breaks before any byte

        await Assert.ThrowsAsync<DownloadException>(() => installer.InstallAsync(null, CancellationToken.None));
        Assert.False(installer.Installed);
        _server.CutAfterBytes = int.MaxValue;
        var before = _server.Requests.Count;

        await installer.InstallAsync(null, CancellationToken.None);

        Assert.True(installer.Installed);
        Assert.All(_server.Requests.Skip(before), r => Assert.Equal(100, r.From));
    }

    private CheckerInstaller Installer(byte[] pack, long freeBytes = long.MaxValue)
    {
        var source = new CheckerSource(_server.Add("lt.zip", pack), pack.Length, ResumableDownloaderTests.Sha(pack), UnpackedSize: 10_000);
        return new CheckerInstaller(_downloader, _files, source, _ => freeBytes);
    }

    private static byte[] PackZip(IEnumerable<string> names)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in names)
            {
                using var entry = zip.CreateEntry(name.Replace('\\', '/')).Open();
                entry.Write(RandomNumberGenerator.GetBytes(64));
            }
        }

        return buffer.ToArray();
    }
}
