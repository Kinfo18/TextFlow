using TextFlow.VoiceWorker.Speech;

namespace TextFlow.Infrastructure.Tests.Voice;

/// <summary>V0.2 H4.1. Without the model file the worker would silently go back to inventing text out of noise.</summary>
public sealed class VoiceDetectorTests
{
    [Fact]
    public void TheModel_ShipsNextToTheWorker() => Assert.True(File.Exists(VoiceDetector.ModelPath), VoiceDetector.ModelPath);
}
