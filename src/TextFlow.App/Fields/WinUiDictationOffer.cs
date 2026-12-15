using Microsoft.UI.Dispatching;
using TextFlow.Contracts.Targeting;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Engine;
using TextFlow.Core.Menus;
using Windows.Graphics;

namespace TextFlow.App.Fields;

/// <summary>
/// <see cref="IDictationOffer"/> over the template fields window (V0.2 H2.3): the same "it is on the clipboard"
/// message, near the pointer, without taking the focus. Never replaces template fields the user is filling: their
/// window listens to the clipboard, and the dictated text would land in a field.
/// </summary>
internal sealed class WinUiDictationOffer(DispatcherQueue ui, FieldPromptWindow window, IPointerLocator pointer, IDiagnosticSink sink)
    : IDictationOffer
{
    private const int GapDip = 6;

    /// <summary>UI thread only: whether the last text offered reached the clipboard.</summary>
    public bool LastShown { get; private set; }

    public void Offer(string text, ActiveTarget target, bool isDoubtful)
    {
        ArgumentNullException.ThrowIfNull(target);
        var anchor = pointer.CursorAnchor(); // the dictation target was captured without its caret
        ui.TryEnqueue(() =>
        {
            var shown = false;
            try
            {
                if (!window.IsBusy)
                {
                    window.ShowDictationNotInserted(text, isDoubtful, Bounds(anchor, target.Monitor));
                    shown = true;
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                // Clipboard locked by another app: nothing to offer, and the UI thread must not die for it.
                window.HidePrompt();
            }

            LastShown = shown;
            sink.Record(new DictationTextOffered(DateTimeOffset.UtcNow, target.ProcessName, shown));
        });
    }

    private static RectInt32 Bounds(PixelRect anchor, MonitorInfo monitor)
    {
        var size = FieldPromptWindow.SizeFor(0, monitor.Scale);
        var (x, y) = MenuPlacement.Place(anchor, monitor.Bounds, size.Width, size.Height, (int)Math.Round(GapDip * monitor.Scale));
        return new RectInt32(x, y, size.Width, size.Height);
    }
}
