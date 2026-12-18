using Microsoft.UI.Dispatching;
using TextFlow.Core.Dictation;
using TextFlow.Infrastructure.Feedback;

namespace TextFlow.App.Dictation;

/// <summary>
/// <see cref="IDictationFeedback"/> over the ORB and the "speak now" cue (V0.2 H3). Called in order from any thread,
/// under the controller's lock: it only queues work (the cue on the thread pool, the ORB on the UI thread), so a slow
/// audio device never delays the next key edge. The ORB stays on the monitor where the phrase started.
/// </summary>
/// <param name="readLevel">The live microphone level (V0.2 H3.2), asked only while the ORB says "listening".</param>
/// <param name="lastOfferShown">UI thread: whether the last text offered reached the clipboard. The session offers it before
/// this hears how the phrase ended, and both queue on the same UI thread.</param>
internal sealed class WinUiDictationFeedback(
    DispatcherQueue ui, DictationOrb orb, ExpansionSound sound, Func<CancellationToken, Task<double>> readLevel, Func<bool> lastOfferShown)
    : IDictationFeedback, IDisposable
{
    private readonly CaptureLevelMeter _meter = new(readLevel, level => ui.TryEnqueue(() => orb.SetLevel(level)));
    private OrbPlacement _placement; // UI thread only

    public void Listening()
    {
        ThreadPool.QueueUserWorkItem(_ => sound.PlayListening());
        ui.TryEnqueue(() => orb.Show(DictationOrbMessage.Listening, PlaceNew()));
        _meter.Start();
    }

    public void Limit(bool reached)
    {
        _meter.Stop();
        ui.TryEnqueue(() => orb.Show(reached ? DictationOrbMessage.LimitReached : DictationOrbMessage.LimitNear, PlaceIfHidden()));
    }

    public void Processing()
    {
        _meter.Stop();
        ui.TryEnqueue(() => orb.Show(DictationOrbMessage.Processing, PlaceIfHidden()));
    }

    public void Finished(DictationOutcome outcome)
    {
        _meter.Stop();
        ui.TryEnqueue(() =>
        {
            var message = DictationOrbMessage.For(outcome, outcome.OfferedText is null || lastOfferShown());
            if (message is null)
            {
                orb.Hide();
            }
            else
            {
                orb.Show(message, PlaceIfHidden());
            }
        });
    }

    private OrbPlacement PlaceNew() => _placement = OrbPlacement.ForForeground();

    /// <summary>A visible ORB stays put; a new one (the microphone did not open, a slow start) goes where the user is.</summary>
    private OrbPlacement PlaceIfHidden() => orb.IsVisible ? _placement : PlaceNew();

    public void Hide()
    {
        _meter.Stop();
        ui.TryEnqueue(orb.Hide);
    }

    public void Dispose() => _meter.Dispose();
}
