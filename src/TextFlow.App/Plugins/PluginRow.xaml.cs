using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>A plugin in the list of «Complementos»: what it is, whether it is on, and a click opens its settings.</summary>
internal sealed partial class PluginRow : UserControl
{
    private readonly PluginHost _host;
    private readonly IPlugin _plugin;

    public PluginRow(PluginHost host, IPlugin plugin)
    {
        _host = host;
        _plugin = plugin;
        InitializeComponent();
        PluginIcon.Glyph = plugin.Glyph;
        PluginTitle.Text = plugin.Title;
        Show();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public event Action? Opened;

    public void FocusRow() => RowButton.Focus(FocusState.Programmatic);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _plugin.Changed -= Show; // never twice
        _plugin.Changed += Show;
        Show();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _plugin.Changed -= Show;

    private void Show()
    {
        var state = _host.Read(_plugin);
        PluginStateText.Text = state.IsOn ? "Activado" : "Desactivado";
        PluginDescription.Text = _plugin.Description;
        PluginMessage.Text = state.Message ?? string.Empty;
        PluginMessage.Visibility = state.NeedsAttention ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(RowButton, $"{_plugin.Title}, {PluginStateText.Text}");
        AutomationProperties.SetHelpText(RowButton, state.NeedsAttention ? state.Message : _plugin.Description);
    }

    private void OnClick(object sender, RoutedEventArgs e) => Opened?.Invoke();
}
