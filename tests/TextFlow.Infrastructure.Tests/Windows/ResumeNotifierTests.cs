using TextFlow.Infrastructure.Windows;

namespace TextFlow.Infrastructure.Tests.Windows;

public sealed class ResumeNotifierTests
{
    private const uint Suspend = 0x4;
    private const uint ResumeSuspend = 0x7;
    private const uint ResumeAutomatic = 0x12;

    [Fact]
    public async Task Resume_IsReportedOnce()
    {
        var calls = 0;
        using var called = new SemaphoreSlim(0);
        using var notifier = new ResumeNotifier(() =>
        {
            Interlocked.Increment(ref calls);
            called.Release();
        });

        ResumeNotifier.Dispatch(notifier.Key, Suspend);
        ResumeNotifier.Dispatch(notifier.Key, ResumeAutomatic);
        ResumeNotifier.Dispatch(notifier.Key, ResumeSuspend);

        Assert.True(await called.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(await called.WaitAsync(TimeSpan.FromMilliseconds(100)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task AfterDispose_NothingIsReported()
    {
        var calls = 0;
        var notifier = new ResumeNotifier(() => Interlocked.Increment(ref calls));

        notifier.Dispose();
        notifier.Dispose();
        ResumeNotifier.Dispatch(notifier.Key, ResumeAutomatic);

        await Task.Delay(100);
        Assert.Equal(0, calls);
    }
}
