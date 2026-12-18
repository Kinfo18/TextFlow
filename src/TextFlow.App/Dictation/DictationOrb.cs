using Microsoft.UI.Dispatching;
using TextFlow.Core.Dictation;

namespace TextFlow.App.Dictation;

/// <summary>
/// The dictation indicator (V0.2 H3, redesigned): an orb at the bottom centre of the monitor the user works on
/// (<see cref="OrbWindow"/>), and for a notice or an error an island beside it (<see cref="DictationIsland"/>). Neither
/// takes the focus nor catches a click. Each state ends by itself after <see cref="DictationOrbMessage.Visible"/>.
/// UI thread only.
/// </summary>
internal sealed class DictationOrb : IDisposable
{
    private readonly OrbWindow _orb;
    private readonly DictationIsland _island = new();
    private readonly DispatcherQueueTimer _autoHide;

    public DictationOrb()
    {
        var ui = DispatcherQueue.GetForCurrentThread();
        _orb = new OrbWindow(ui);

        // One timer, restarted by every state: a late auto-hide can never hide a newer state.
        _autoHide = ui.CreateTimer();
        _autoHide.IsRepeating = false;
        _autoHide.Tick += (_, _) => Hide();
    }

    public bool IsVisible => _orb.IsVisible;

    public void Prime() => _island.Prime();

    public void ApplyTheme(AppTheme theme) => _island.ApplyTheme(theme);

    public void Show(DictationOrbMessage message, OrbPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(message);
        _autoHide.Stop();
        _orb.Show(placement, message.Kind);
        if (message.HasIsland)
        {
            _island.Show(message, _orb.Bounds, placement.Scale);
        }
        else
        {
            _island.Hide();
        }

        if (message.Visible != Timeout.InfiniteTimeSpan)
        {
            _autoHide.Interval = message.Visible;
            _autoHide.Start();
        }
    }

    /// <summary>See <see cref="OrbWindow.SetLevel"/>.</summary>
    public void SetLevel(float? level) => _orb.SetLevel(level);

    public void Hide()
    {
        _autoHide.Stop();
        _orb.Hide();
        _island.Hide();
    }

    public void Dispose()
    {
        _autoHide.Stop();
        _orb.Dispose();
        _island.Close();
    }
}
