using TextFlow.Infrastructure.Voice;

namespace TextFlow.Infrastructure.Tests.Voice;

public sealed class NvidiaDriverTests
{
    /// <summary>Runs with or without an NVIDIA card (CI has none): unknown, or a plausible size in bytes.</summary>
    [Fact]
    public void MemoryBytes_IsUnknown_OrAPlausibleSize()
    {
        var bytes = NvidiaDriver.MemoryBytes();

        Assert.True(bytes is null or (>= 256L << 20 and <= 1024L << 30), $"{bytes}");
    }
}
