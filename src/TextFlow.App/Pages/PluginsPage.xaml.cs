using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TextFlow.App.Plugins;

namespace TextFlow.App.Pages;

/// <summary>Complementos (V0.2 H6.0): one card per plugin, built once TextFlow has started.</summary>
public sealed partial class PluginsPage : Page, IRefreshable
{
    private bool _built;

    public PluginsPage()
    {
        InitializeComponent();
        Refresh();
    }

    /// <summary>Builds the cards the first time the plugins exist; the cards update themselves after that.</summary>
    public void Refresh()
    {
        var host = App.Current.Plugins;
        PluginsUnavailable.Visibility = host is null ? Visibility.Visible : Visibility.Collapsed;
        DictationSettingsLink.Visibility = host is null ? Visibility.Collapsed : Visibility.Visible;
        if (host is null || _built)
        {
            return;
        }

        _built = true;
        foreach (var plugin in host.Plugins)
        {
            try
            {
                PluginList.Children.Add(new PluginCard(host, plugin));
            }
            catch (Exception ex)
            {
                App.Current.RecordFault(ex); // the other cards still show
            }
        }

        try
        {
            WordRulesHost.Children.Add(new WordRulesEditor());
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // the cards still work without the editor
        }
    }

    private void OnOpenDictationSettings(object sender, RoutedEventArgs e) => App.Current.ShowSection("settings");
}
