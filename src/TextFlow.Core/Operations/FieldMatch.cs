using TextFlow.Contracts.Targeting;
using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Operations;

/// <summary>
/// Whether the focused field is still the one an operation was started in: same window and process, same Win32 control
/// and, when UI Automation named it, the same element. Browser tabs and the fields of a web page share one window and
/// one focus handle, so only the element tells them apart (V0.1 H5.2 template fields, V0.2 H2.3 dictation).
/// </summary>
public static class FieldMatch
{
    public static FieldReturnMiss MissOf(ActiveTarget original, ActiveTarget? current)
    {
        ArgumentNullException.ThrowIfNull(original);
        return current switch
        {
            null => FieldReturnMiss.NoTarget,
            _ when current.WindowHandle != original.WindowHandle || current.ProcessId != original.ProcessId => FieldReturnMiss.OtherWindow,
            // UI Automation naming the very element wins over the Win32 focus handle, which browsers update late.
            _ when original.Control.ElementId is { } id && current.Control.ElementId == id => FieldReturnMiss.None,
            _ when original.FocusHandle != 0 && current.FocusHandle != original.FocusHandle => FieldReturnMiss.OtherControl,
            _ when original.Control.ElementId is null || current.Control.ElementId == original.Control.ElementId => FieldReturnMiss.None,
            _ when current.Control.ElementId is null => FieldReturnMiss.ElementUnknown,
            _ => FieldReturnMiss.OtherElement,
        };
    }

    public static bool IsSameField(ActiveTarget original, ActiveTarget? current) => MissOf(original, current) == FieldReturnMiss.None;
}
