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
        Assert.DoesNotContain("secreto", message.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void DoubtfulText_AsksToCheckIt_WithoutTheText()
    {
        var message = DictationOrbMessage.For(
            new DictationOutcome(DictationStatus.Doubtful, null, OfferedText: "secreto", Doubt: DictationDoubt.LowConfidence))!;

        Assert.Equal((DictationOrbKind.Notice, "No te entendí bien"), (message.Kind, message.Text));
        Assert.DoesNotContain("secreto", message.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DictationStatus.Doubtful)]
    [InlineData(DictationStatus.TargetLost)]
    public void TextThatCouldNotBeCopied_IsNeverSaidToBeOnTheClipboard(DictationStatus status)
    {
        var message = DictationOrbMessage.For(new DictationOutcome(status, null, OfferedText: "secreto"), offered: false)!;

        Assert.Equal(DictationOrbKind.Error, message.Kind);
        Assert.DoesNotContain("portapapeles", message.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CutPhrase_SaysTheRestWasNotRecorded()
    {
        var message = DictationOrbMessage.For(new DictationOutcome(DictationStatus.Inserted, null, Truncated: true))!;

        Assert.Equal((DictationOrbKind.Notice, "Escribí solo el primer minuto"), (message.Kind, message.Text));
    }

    /// <summary>The texts name these times.</summary>
    [Fact]
    public void LimitNotices_MatchTheRealLimit_AndStayUntilTheRelease()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), DictationController.LimitReachedAt);
        Assert.Equal(TimeSpan.FromSeconds(10), DictationController.LimitReachedAt - DictationController.LimitNearAt);
        Assert.All([DictationOrbMessage.LimitNear, DictationOrbMessage.LimitReached],
            m => Assert.True(m.HasIsland && m.Visible == Timeout.InfiniteTimeSpan));
    }

    [Fact]
    public void MissingMicrophone_IsNamed()
    {
        var outcome = new DictationOutcome(
            DictationStatus.Failed, null, DictationFailure.Voice, VoiceErrorCode.NoMicrophone);

        var message = DictationOrbMessage.For(outcome)!;

        Assert.Equal("No se encontró un micrófono", message.Text);
        Assert.Equal("Conecta un micrófono y vuelve a intentarlo.", message.Detail);
    }

    /// <summary>The island opens only for what the user must read; the orb alone says listening, writing, done.</summary>
    [Fact]
    public void OnlyNoticesAndErrors_OpenTheIsland_WithWhatToDo()
    {
        var problems = new[] { DictationStatus.Empty, DictationStatus.NotAllowed, DictationStatus.NoTarget, DictationStatus.TargetLost, DictationStatus.Failed }
            .Select(s => DictationOrbMessage.For(new DictationOutcome(s, null))!);

        Assert.All(problems, m => Assert.True(m.HasIsland && !string.IsNullOrWhiteSpace(m.Detail)));
        Assert.False(DictationOrbMessage.Listening.HasIsland);
        Assert.False(DictationOrbMessage.Processing.HasIsland);
        Assert.False(DictationOrbMessage.For(new DictationOutcome(DictationStatus.Inserted, null))!.HasIsland);
    }

    [Fact]
    public void Success_IsBrief_ProblemsStayLongerToBeRead()
    {
        var done = DictationOrbMessage.For(new DictationOutcome(DictationStatus.Inserted, null))!;
        var empty = DictationOrbMessage.For(new DictationOutcome(DictationStatus.Empty, null))!;

        Assert.True(done.Visible < empty.Visible);
    }
}
