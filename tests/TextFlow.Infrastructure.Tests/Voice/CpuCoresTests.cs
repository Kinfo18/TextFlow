using TextFlow.VoiceWorker.Speech;

namespace TextFlow.Infrastructure.Tests.Voice;

public sealed class CpuCoresTests
{
    [Theory]
    [InlineData(4, 4, 4)] // i5-12450H
    [InlineData(2, 8, 2)] // thin laptops
    [InlineData(8, 16, 6)]
    [InlineData(1, 4, 1)]
    public void WithSlowCores_OneThreadPerFastCore(int fast, int slow, int expected) =>
        Assert.Equal(expected, CpuCores.ThreadsFor([.. Enumerable.Repeat((byte)1, fast), .. Enumerable.Repeat((byte)0, slow)]));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 3)]
    [InlineData(6, 5)]
    [InlineData(16, 6)]
    public void WithEqualCores_OneIsLeftFree_FromFourOn(int cores, int expected) =>
        Assert.Equal(expected, CpuCores.ThreadsFor([.. Enumerable.Repeat((byte)0, cores)]));

    [Fact]
    public void ThisPc_SaysItsCores()
    {
        Assert.NotEmpty(CpuCores.EfficiencyClasses());
        Assert.InRange(CpuCores.SpeechThreads(), 1, 6);
    }
}
