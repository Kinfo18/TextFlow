using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace TextFlow.App;

/// <summary>
/// <c>app:LiveText.IsAnnounced="True"</c> on a TextBlock: Narrator reads its text when it changes or appears, without
/// moving the focus. <c>AutomationProperties.LiveSetting</c> alone only says how to read it: WinUI leaves raising the
/// event to the app.
/// </summary>
public static class LiveText
{
    public static readonly DependencyProperty IsAnnouncedProperty = DependencyProperty.RegisterAttached(
        "IsAnnounced", typeof(bool), typeof(LiveText), new PropertyMetadata(false, OnIsAnnouncedChanged));

    public static bool GetIsAnnounced(TextBlock element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsAnnouncedProperty);
    }

    public static void SetIsAnnounced(TextBlock element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsAnnouncedProperty, value);
    }

    /// <summary>
    /// Has Narrator say <paramref name="text"/> for something that changed while the focus stayed on
    /// <paramref name="source"/>. A new one replaces the one still being read, so holding an arrow key does not queue.
    /// </summary>
    public static void Say(UIElement source, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            FrameworkElementAutomationPeer.CreatePeerForElement(source)?.RaiseNotificationEvent(
                AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "TextFlow");
        }
    }

    private static void OnIsAnnouncedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBlock text || e.NewValue is not true)
        {
            return; // set once from XAML, never turned off
        }

        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Announce(text));
        text.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Announce(text));
    }

    private static void Announce(TextBlock text)
    {
        if (text.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(text.Text)
            && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            FrameworkElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
