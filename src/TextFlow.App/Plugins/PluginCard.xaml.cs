using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>The main card of a plugin's own screen in «Complementos»: icon, title, description, a switch and the state message (ADR-0010).</summary>
internal sealed partial class PluginCard : UserControl
{
    private readonly PluginHost _host;
    private readonly IPlugin _plugin;
    private bool _syncing;

    public PluginCard(PluginHost host, IPlugin plugin)
    {
        _host = host;
        _plugin = plugin;
        InitializeComponent();
        PluginIcon.Glyph = plugin.Glyph;
        PluginTitle.Text = plugin.Title;
        AutomationProperties.SetName(PluginSwitch, plugin.Title);
        Show();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _plugin.Changed -= Show; // never twice
        _plugin.Changed += Show;
        Show();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _plugin.Changed -= Show;

    private void Show()
    {
        _syncing = true;
        try
        {
            var state = _host.Read(_plugin);
            PluginSwitch.IsOn = state.IsOn;
            PluginSwitch.IsEnabled = state.CanToggle;
            PluginMessage.Text = state.Message ?? string.Empty;
            PluginMessage.Visibility = string.IsNullOrEmpty(state.Message) ? Visibility.Collapsed : Visibility.Visible;
            PluginDescription.Text = _plugin.Description;
        }
        finally
        {
            _syncing = false;
        }
    }

    private async void OnToggled(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        try
        {
            await _host.SetEnabledAsync(_plugin, PluginSwitch.IsOn);
            Show(); // a failed switch goes back to the real value
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // async void: never let it escape
        }
    }
}
