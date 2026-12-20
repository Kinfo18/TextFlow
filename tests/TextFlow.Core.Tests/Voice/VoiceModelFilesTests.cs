using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Voice;

/// <summary>V0.2 H4.2: which files each dictation engine uses.</summary>
public sealed class VoiceModelFilesTests
{
    private const string Data = @"C:\Users\u\AppData\Local\TextFlow";

    [Fact]
    public void Gpu_UsesWhisperAndThePack_WithoutTheCpuModel()
    {
        var files = VoiceModelFiles.For(Data, hasNvidia: true, DictationEngine.Gpu);

        Assert.NotNull(files.GpuPackPath);
        Assert.Null(files.CpuModelPath);
    }

    [Fact]
    public void GpuWithFallback_UsesBoth()
    {
        var files = VoiceModelFiles.For(Data, hasNvidia: true, DictationEngine.GpuWithCpuFallback);

        Assert.NotNull(files.GpuPackPath);
        Assert.Equal(Path.Combine(Data, "models", VoiceModelFiles.CpuModelFolder), files.CpuModelPath);
    }

    [Theory]
    [InlineData(2048L, DictationEngine.Cpu)]
    [InlineData(3019L, DictationEngine.Gpu)] // a 3 GB card
    [InlineData(4096L, DictationEngine.Gpu)]
    [InlineData(null, DictationEngine.Gpu)]
    public void DefaultEngine_IsTheCpu_OnlyOnACardKnownToBeSmall(long? megabytes, DictationEngine expected) =>
        Assert.Equal(expected, VoiceModelFiles.DefaultEngine(megabytes * 1024 * 1024));

    [Theory]
    [InlineData(true, DictationEngine.Cpu)]
    [InlineData(false, DictationEngine.Gpu)]
    [InlineData(false, DictationEngine.GpuWithCpuFallback)]
    [InlineData(false, DictationEngine.Cpu)]
    public void CpuChosen_OrNoNvidia_UsesOnlyTheCpuModel(bool hasNvidia, DictationEngine engine)
    {
        var files = VoiceModelFiles.For(Data, hasNvidia, engine);

        Assert.True(files.CpuOnly);
        Assert.Null(files.GpuPackPath);
    }
}
