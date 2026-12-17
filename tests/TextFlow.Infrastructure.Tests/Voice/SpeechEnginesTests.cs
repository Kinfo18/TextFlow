using TextFlow.Contracts.Voice;
using TextFlow.VoiceWorker.Speech;

namespace TextFlow.Infrastructure.Tests.Voice;

/// <summary>V0.2 H4.2: which engine a load request gets, and the fallback from the GPU to the CPU.</summary>
public sealed class SpeechEnginesTests
{
    private readonly List<string> _tried = [];
    private Exception? _gpuFailure;
    private string? _cpuPrompt;

    [Fact]
    public void WithoutCpuModel_OnlyTheGpuIsTried()
    {
        var model = Engines().Load(new LoadModelRequest(1, "turbo.bin", @"C:\pack"));

        Assert.Equal(VoiceRuntimes.Cuda12, model.Runtime);
        Assert.Equal(["gpu turbo.bin C:\\pack"], _tried);
    }

    [Fact]
    public void WithoutCpuModel_AGpuFailureIsTheAnswer()
    {
        _gpuFailure = new SpeechModelException(VoiceErrorCode.NoGpu);

        var error = Assert.Throws<SpeechModelException>(() => Engines().Load(new LoadModelRequest(1, "turbo.bin", null)));

        Assert.Equal(VoiceErrorCode.NoGpu, error.Code);
    }

    [Fact]
    public void WithoutGpuPack_TheCpuModelLoadsStraightAway()
    {
        var model = Engines().Load(new LoadModelRequest(1, "turbo.bin", null, @"C:\parakeet", "Soporte: rider"));

        Assert.Equal(VoiceRuntimes.ParakeetCpu, model.Runtime);
        Assert.Equal(["cpu C:\\parakeet"], _tried);
        Assert.Equal("Soporte: rider", _cpuPrompt); // its hotwords are built while loading
    }

    [Fact]
    public void WithBoth_TheGpuGoesFirst()
    {
        var model = Engines().Load(new LoadModelRequest(1, "turbo.bin", @"C:\pack", @"C:\parakeet"));

        Assert.Equal(VoiceRuntimes.Cuda12, model.Runtime);
        Assert.Equal(["gpu turbo.bin C:\\pack"], _tried);
    }

    [Theory]
    [InlineData(VoiceErrorCode.NoGpu)]
    [InlineData(VoiceErrorCode.ModelLoadFailed)]
    [InlineData(VoiceErrorCode.ModelNotFound)]
    public void WhenTheGpuFails_TheCpuTakesOver(VoiceErrorCode code)
    {
        _gpuFailure = new SpeechModelException(code);

        var model = Engines().Load(new LoadModelRequest(1, "turbo.bin", @"C:\pack", @"C:\parakeet"));

        Assert.Equal(VoiceRuntimes.ParakeetCpu, model.Runtime);
        Assert.Equal(code, model.GpuFailure);
        Assert.Equal(["gpu turbo.bin C:\\pack", "cpu C:\\parakeet"], _tried);
    }

    [Fact]
    public void AWarmupOutOfVram_AlsoFallsBackToTheCpu()
    {
        _gpuFailure = new InvalidOperationException("ggml_cuda: out of memory");

        var model = Engines().Load(new LoadModelRequest(1, "turbo.bin", @"C:\pack", @"C:\parakeet"));

        Assert.Equal((VoiceRuntimes.ParakeetCpu, VoiceErrorCode.Unknown), (model.Runtime, model.GpuFailure));
    }

    [Fact]
    public void Hotwords_AreTheWordsAfterTheColon_LettersOnly()
    {
        var words = ParakeetSpeechModels.Hotwords("Soporte de pedidos a domicilio: rider, pickup, Jira, cupón, A2B, Back office.");

        Assert.Equal(["rider", "pickup", "Jira", "cupón", "A", "B", "Back", "office"], words);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoPrompt_NoHotwords(string? prompt) => Assert.Empty(ParakeetSpeechModels.Hotwords(prompt));

    private SpeechEngines Engines() => new(
        (model, pack) =>
        {
            _tried.Add($"gpu {model} {pack}");
            return _gpuFailure is { } failure ? throw failure : new Loaded(VoiceRuntimes.Cuda12);
        },
        (folder, prompt) =>
        {
            _tried.Add($"cpu {folder}");
            _cpuPrompt = prompt;
            return new Loaded(VoiceRuntimes.ParakeetCpu);
        });

    private sealed class Loaded(string runtime) : ILoadedSpeechModel
    {
        public string Runtime => runtime;

        public double LoadMs => 0;

        public double WarmupMs => 0;

        public Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken) =>
            Task.FromResult(new HeardSpeech(string.Empty, new TranscriptionQuality(null, null)));

        public void Dispose()
        {
        }
    }
}
