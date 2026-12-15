using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H3: how the ORB tells each ending apart (icon kind + text, never colour alone).</summary>
public sealed class DictationOrbMessageTests
{
    [Theory]
    [InlineData(DictationStatus.Inserted, DictationOrbKind.Done)]
    [InlineData(DictationStatus.Empty, DictationOrbKind.Notice)]
    [InlineData(DictationStatus.NotAllowed, DictationOrbKind.Notice)]
    [InlineData(DictationStatus.NoTarget, DictationOrbKind.Notice)]
    [InlineData(DictationStatus.Failed, DictationOrbKind.Error)]
    public void EachEnding_HasItsKind(DictationStatus status, DictationOrbKind kind)
    {
        var message = DictationOrbMessage.For(new DictationOutcome(status, null));

        Assert.Equal(kind, message!.Kind);
        Assert.False(string.IsNullOrWhiteSpace(message.Text));
        Assert.True(message.Visible > TimeSpan.Zero);
    }

    [Theory]
    [InlineData(DictationStatus.Cancelled)]
    [InlineData(DictationStatus.Discarded)]
    public void CancelledOrTapped_HidesAtOnce(DictationStatus status)
    {
        Assert.Null(DictationOrbMessage.For(new DictationOutcome(status, null)));
    }

    [Fact]
    public void OfferedText_SaysItIsOnTheClipboard_WithoutTheText()
    {
        var message = DictationOrbMessage.For(new DictationOutcome(DictationStatus.TargetLost, null, OfferedText: "secreto"));

        Assert.Equal(DictationOrbKind.Notice, message!.Kind);
        Assert.DoesNotContain("secreto", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingMicrophone_IsNamed()
    {
        var outcome = new DictationOutcome(
            DictationStatus.Failed, null, DictationFailure.Voice, VoiceErrorCode.NoMicrophone);

        Assert.Equal("No encuentro el micrófono", DictationOrbMessage.For(outcome)!.Text);
    }

    [Fact]
    public void Success_IsBrief_ProblemsStayLongerToBeRead()
    {
        var done = DictationOrbMessage.For(new DictationOutcome(DictationStatus.Inserted, null))!;
        var empty = DictationOrbMessage.For(new DictationOutcome(DictationStatus.Empty, null))!;

        Assert.True(done.Visible < empty.Visible);
    }
}
