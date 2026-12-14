using TextFlow.Contracts.Targeting;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Operations;
using TextFlow.Core.Tests.Engine;

namespace TextFlow.Core.Tests.Operations;

/// <summary>Same field or not: browser tabs and web page fields share one window and focus handle.</summary>
public sealed class FieldMatchTests
{
    private static readonly ActiveTarget Chat = FakeResolver.Notepad with
    {
        Control = FakeResolver.Notepad.Control with { ControlType = "Edit", ElementId = "42.1" },
    };

    private static ActiveTarget WithElement(string? id) => Chat with { Control = Chat.Control with { ElementId = id } };

    [Fact]
    public void SameElement_IsTheSameField_EvenIfTheWin32FocusMoved()
    {
        Assert.Equal(FieldReturnMiss.None, FieldMatch.MissOf(Chat, Chat with { FocusHandle = 0x7777 }));
    }

    [Fact]
    public void OtherElementOfTheSameWindow_IsAnotherField()
    {
        Assert.Equal(FieldReturnMiss.OtherElement, FieldMatch.MissOf(Chat, WithElement("42.9")));
        Assert.False(FieldMatch.IsSameField(Chat, WithElement("42.9")));
    }

    [Fact]
    public void OtherWindow_OrNothingFocused_IsNotTheField()
    {
        Assert.Equal(FieldReturnMiss.OtherWindow, FieldMatch.MissOf(Chat, Chat with { WindowHandle = 0x9 }));
        Assert.Equal(FieldReturnMiss.OtherWindow, FieldMatch.MissOf(Chat, Chat with { ProcessId = 9 }));
        Assert.Equal(FieldReturnMiss.NoTarget, FieldMatch.MissOf(Chat, null));
    }

    /// <summary>UI Automation did not answer now: it cannot be confirmed, so it does not count as the same field.</summary>
    [Fact]
    public void ElementUnknownNow_IsNotConfirmed()
    {
        Assert.Equal(FieldReturnMiss.ElementUnknown, FieldMatch.MissOf(Chat, WithElement(null)));
    }

    [Fact]
    public void NoElementAtCapture_FallsBackToTheWin32Control()
    {
        var original = WithElement(null);

        Assert.Equal(FieldReturnMiss.None, FieldMatch.MissOf(original, WithElement("42.9")));
        Assert.Equal(FieldReturnMiss.OtherControl, FieldMatch.MissOf(original, original with { FocusHandle = 0x7777 }));
    }
}
