using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using TextFlow.Core.Voice;
using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure.Tests.Voice;

/// <summary>Getting the model and the GPU pack into the data folder (V0.2 H1.4).</summary>
public sealed class VoiceFilesInstallerTests : IDisposable
{
    private static readonly byte[] Model = RandomNumberGenerator.GetBytes(2000);
    private static readonly byte[] Encoder = RandomNumberGenerator.GetBytes(3000);
    private static readonly byte[] Tokens = RandomNumberGenerator.GetBytes(300);

    private readonly string _data = Path.Combine(Path.GetTempPath(), "textflow-voice-" + Guid.NewGuid().ToString("N"));
    private readonly FakeFileServer _server = new();
    private readonly HttpClient _http;
    private readonly ResumableDownloader _downloader;
    private readonly VoiceModelFiles _files;
    private VoiceSources _sources;

    public VoiceFilesInstallerTests()
    {
        _http = new HttpClient(_server);
        _downloader = new ResumableDownloader(_http, new DownloadOptions
        {
            FirstRetryDelay = TimeSpan.Zero,
            MaxRetryDelay = TimeSpan.Zero,
            MaxAttemptsWithoutProgress = 2,
        });
        _files = VoiceModelFiles.In(_data);
        _sources = Sources(PackZip(VoiceFilesInstaller.RequiredFiles));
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
    public async Task Install_GetsTheModel_AndUnpacksTheGpuPack()
    {
        var installer = Installer();
        var seen = new List<VoiceInstallProgress>();

        await installer.InstallAsync(new Sync(seen.Add), CancellationToken.None);

        Assert.True(installer.Installed);
        Assert.Equal(Model, await File.ReadAllBytesAsync(_files.ModelPath));
        Assert.True(File.Exists(Path.Combine(_files.GpuPackPath!, VoiceFilesInstaller.RuntimeFolder, "cudart64_12.dll")));
        Assert.False(File.Exists(_files.GpuPackPath + ".zip"));
        Assert.False(Directory.Exists(_files.GpuPackPath + ".partial"));
        Assert.Equal(VoiceInstallStep.Done, seen[^1].Step);
        Assert.Equal(seen[^1].Total, seen[^1].Done);
        Assert.Equal(Model.Length + _sources.GpuPackSize, seen[^1].Total);
    }

    [Fact]
    public async Task NotEnoughSpace_FailsBeforeDownloading()
    {
        var installer = Installer(freeBytes: 1000);

        var error = await Assert.ThrowsAsync<NotEnoughDiskSpaceException>(() => installer.InstallAsync(null, CancellationToken.None));

        Assert.Equal(1000, error.FreeBytes);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task PackWithoutAllTheDll_IsRejected_AndLeavesNoPackFolder()
    {
        _sources = Sources(PackZip(["whisper.dll"]));
        var installer = Installer();

        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(null, CancellationToken.None));

        Assert.False(Directory.Exists(_files.GpuPackPath));
        Assert.False(installer.GpuPackInstalled);
        Assert.True(installer.ModelInstalled);
    }

    [Fact]
    public async Task AfterAFailure_TheNextRunOnlyFetchesWhatIsMissing()
    {
        var working = _sources;
        _sources = _sources with { GpuPack = new Uri("https://files.test/missing.zip") };
        var error = await Assert.ThrowsAsync<DownloadException>(() => Installer().InstallAsync(null, CancellationToken.None));
        Assert.Equal(DownloadFailure.Refused, error.Failure);
        _sources = working;
        var before = _server.Requests.Count;

        var installer = Installer();
        await installer.InstallAsync(null, CancellationToken.None);

        Assert.Equal(["pack.zip"], _server.Requests.Skip(before).Select(r => r.Path));
        Assert.True(installer.Installed);
    }

    [Fact]
    public async Task EverythingInstalled_DownloadsNothing()
    {
        var installer = Installer();
        await installer.InstallAsync(null, CancellationToken.None);
        var before = _server.Requests.Count;

        await installer.InstallAsync(null, CancellationToken.None);

        Assert.Equal(before, _server.Requests.Count);
    }

    [Fact]
    public async Task Delete_RemovesAllTheVoiceFiles()
    {
        var installer = Installer();
        await installer.InstallAsync(null, CancellationToken.None);

        await installer.DeleteAsync();

        Assert.False(installer.ModelInstalled);
        Assert.False(Directory.Exists(_files.GpuPackPath));
    }

    [Fact]
    public async Task CpuOnly_GetsTheCpuModel_AndNeitherTheWhisperModelNorThePack()
    {
        var files = VoiceModelFiles.In(_data, gpu: false, cpu: true);
        var installer = new VoiceFilesInstaller(_downloader, files, WithCpuModel(), _ => long.MaxValue);
        var seen = new List<VoiceInstallProgress>();

        await installer.InstallAsync(new Sync(seen.Add), CancellationToken.None);

        Assert.True(installer.Installed);
        Assert.Equal(Encoder, await File.ReadAllBytesAsync(Path.Combine(files.CpuModelPath!, "encoder.int8.onnx")));
        Assert.Equal(Tokens, await File.ReadAllBytesAsync(Path.Combine(files.CpuModelPath!, "tokens.txt")));
        Assert.False(File.Exists(files.ModelPath));
        Assert.False(Directory.Exists(Path.Combine(_data, "voz")));
        Assert.Equal(Encoder.Length + Tokens.Length, seen[^1].Total);
        Assert.Contains(seen, p => p.Step == VoiceInstallStep.CpuModel);
    }

    [Fact]
    public async Task GpuWithFallback_GetsEverything_AndCountsItAll()
    {
        var files = VoiceModelFiles.In(_data, gpu: true, cpu: true);
        var installer = new VoiceFilesInstaller(_downloader, files, WithCpuModel(), _ => long.MaxValue);
        var seen = new List<VoiceInstallProgress>();

        await installer.InstallAsync(new Sync(seen.Add), CancellationToken.None);

        Assert.True((installer.ModelInstalled, installer.GpuPackInstalled, installer.CpuModelInstalled) is (true, true, true));
        Assert.Equal(Model.Length + _sources.GpuPackSize + Encoder.Length + Tokens.Length, seen[^1].Total);
    }

    [Fact]
    public async Task TurningTheFallbackOnLater_DownloadsOnlyTheCpuModel()
    {
        await Installer().InstallAsync(null, CancellationToken.None);
        var before = _server.Requests.Count;
        var installer = new VoiceFilesInstaller(_downloader, VoiceModelFiles.In(_data, gpu: true, cpu: true), WithCpuModel(), _ => long.MaxValue);

        Assert.False(installer.Installed);
        await installer.InstallAsync(null, CancellationToken.None);

        Assert.True(installer.Installed);
        Assert.Equal(2, _server.Requests.Count - before);
    }

    [Fact]
    public async Task CpuModel_WithoutSpace_FailsBeforeDownloading()
    {
        var installer = new VoiceFilesInstaller(_downloader, VoiceModelFiles.In(_data, gpu: false, cpu: true), WithCpuModel(), _ => 1000);

        await Assert.ThrowsAsync<NotEnoughDiskSpaceException>(() => installer.InstallAsync(null, CancellationToken.None));

        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task Delete_RemovesTheCpuModelToo()
    {
        var files = VoiceModelFiles.In(_data, gpu: false, cpu: true);
        var installer = new VoiceFilesInstaller(_downloader, files, WithCpuModel(), _ => long.MaxValue);
        await installer.InstallAsync(null, CancellationToken.None);

        await installer.DeleteAsync();

        Assert.False(Directory.Exists(files.CpuModelPath));
        Assert.False(installer.CpuModelInstalled);
    }

    [Fact]
    public void NoGpuPackAndNoCpuModel_IsRefused()
    {
        var nothing = new VoiceModelFiles(Path.Combine(_data, "m.bin"), GpuPackPath: null);

        Assert.Throws<ArgumentException>(() => new VoiceFilesInstaller(_downloader, nothing, _sources));
    }

    [Fact]
    public void DownloadSize_DependsOnTheMode()
    {
        var gpu = VoiceFilesInstaller.DownloadMegabytes(VoiceModelFiles.In(_data));
        var cpu = VoiceFilesInstaller.DownloadMegabytes(VoiceModelFiles.In(_data, gpu: false, cpu: true));
        var both = VoiceFilesInstaller.DownloadMegabytes(VoiceModelFiles.In(_data, gpu: true, cpu: true));

        Assert.Equal((1218, 671), (gpu, cpu));
        Assert.InRange(both, gpu + cpu, gpu + cpu + 1);
    }

    [Fact]
    public async Task SecondInstallAtTheSameTime_IsRefused()
    {
        _server.CutAfterBytes = 100;
        _server.StallInsteadOfCut = true; // keeps the first install busy until cancelled
        var installer = Installer();
        using var cancel = new CancellationTokenSource();
        var first = installer.InstallAsync(null, cancel.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(null, CancellationToken.None));

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
    }

    private VoiceFilesInstaller Installer(long freeBytes = long.MaxValue) =>
        new(_downloader, _files, _sources, _ => freeBytes);

    private VoiceSources Sources(byte[] pack) => new(
        _server.Add("model.bin", Model), Model.Length, ResumableDownloaderTests.Sha(Model),
        _server.Add("pack.zip", pack), pack.Length, ResumableDownloaderTests.Sha(pack), GpuPackUnpackedSize: 10_000);

    private VoiceSources WithCpuModel() => _sources with
    {
        CpuModel =
        [
            new PinnedFile("encoder.int8.onnx", _server.Add("encoder.int8.onnx", Encoder), Encoder.Length, ResumableDownloaderTests.Sha(Encoder)),
            new PinnedFile("tokens.txt", _server.Add("tokens.txt", Tokens), Tokens.Length, ResumableDownloaderTests.Sha(Tokens)),
        ],
    };

    private static byte[] PackZip(IEnumerable<string> dlls)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var dll in dlls)
            {
                using var entry = zip.CreateEntry("runtimes/cuda12/win-x64/" + dll).Open();
                entry.Write(RandomNumberGenerator.GetBytes(64));
            }

            using var notice = zip.CreateEntry("THIRD-PARTY-NOTICES.txt").Open();
            notice.Write("MIT"u8);
        }

        return buffer.ToArray();
    }

    private sealed class Sync(Action<VoiceInstallProgress> report) : IProgress<VoiceInstallProgress>
    {
        public void Report(VoiceInstallProgress value) => report(value);
    }
}
