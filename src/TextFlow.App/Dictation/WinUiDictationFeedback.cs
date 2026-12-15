using Microsoft.UI.Dispatching;
using TextFlow.Core.Dictation;
using TextFlow.Infrastructure.Feedback;

namespace TextFlow.App.Dictation;

/// <summary>
/// <see cref="IDictationFeedback"/> over the ORB and the "speak now" cue (V0.2 H3). Called in order from any thread,
/// under the controller's lock: it only queues work (the cue on the thread pool, the ORB on the UI thread), so a slow
/// audio device never delays the next key edge. The ORB stays on the monitor where the phrase started.
/// </summary>
internal sealed class WinUiDictationFeedback(DispatcherQueue ui, DictationOrb orb, ExpansionSound sound) : IDictationFeedback
{
    private OrbPlacement _placement; // UI thread only

    public void Listening()
    {
        ThreadPool.QueueUserWorkItem(_ => sound.PlayListening());
        ui.TryEnqueue(() => orb.Show(DictationOrbMessage.Listening, PlaceNew()));
    }

    public void Processing() => ui.TryEnqueue(() => orb.Show(DictationOrbMessage.Processing, PlaceIfHidden()));

    public void Finished(DictationOutcome outcome)
    {
        var message = DictationOrbMessage.For(outcome);
        ui.TryEnqueue(() =>
        {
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

    public void Hide() => ui.TryEnqueue(orb.Hide);
}
