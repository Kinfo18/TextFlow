using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TextFlow.App.Plugins;
using TextFlow.Core.Plugins;

namespace TextFlow.App.Pages;

/// <summary>
/// Complementos (V0.2 H6.0): the list of plugins, built once TextFlow has started, and the settings of the one opened.
/// </summary>
public sealed partial class PluginsPage : Page, IRefreshable
{
    private bool _built;
    private PluginRow? _opened;

    public PluginsPage()
    {
        InitializeComponent();
        Refresh();
    }

    /// <summary>Builds the rows the first time the plugins exist; the rows update themselves after that.</summary>
    public void Refresh()
    {
        var host = App.Current.Plugins;
        PluginsUnavailable.Visibility = host is null ? Visibility.Visible : Visibility.Collapsed;
        if (host is null || _built)
        {
            return;
        }

        _built = true;
        foreach (var plugin in host.Plugins)
        {
            try
            {
                var row = new PluginRow(host, plugin);
                row.Opened += () => Open(row, host, plugin);
                PluginList.Children.Add(row);
            }
            catch (Exception ex)
            {
                App.Current.RecordFault(ex); // the other rows still show
            }
        }
    }

    /// <summary>Back to the list, also from the side menu; nothing to do if it is already there.</summary>
    public void ShowList()
    {
        if (_opened is not { } row)
        {
            return;
        }

        _opened = null;
        ListView.Visibility = Visibility.Visible;
        row.FocusRow(); // before hiding: a box being edited saves when it loses the focus
        DetailView.Visibility = Visibility.Collapsed;
        DetailContent.Children.Clear();
    }

    private void Open(PluginRow row, PluginHost host, IPlugin plugin)
    {
        _opened = row;
        DetailTitle.Text = plugin.Title;
        DetailContent.Children.Clear();
        foreach (var create in Settings(host, plugin))
        {
            try
            {
                DetailContent.Children.Add(create());
            }
            catch (Exception ex)
            {
                App.Current.RecordFault(ex); // the rest of the settings still show
            }
        }

        DetailView.Visibility = Visibility.Visible;
        DetailView.ChangeView(null, 0, null, disableAnimation: true);
        ListView.Visibility = Visibility.Collapsed;
        DetailView.UpdateLayout(); // the first time, the button cannot take the focus until it is laid out
        BackButton.Focus(FocusState.Programmatic);
    }

    /// <summary>What a plugin's own screen shows, from top to bottom.</summary>
    private static IReadOnlyList<Func<UIElement>> Settings(PluginHost host, IPlugin plugin) => plugin.Key switch
    {
        DictationPlugin.PluginKey => [() => new DictationSettingsView()], // with its own switch and download progress
        DictationPolishPlugin.PluginKey => [() => new PluginCard(host, plugin), () => new WordRulesEditor()],
        CheckerPlugin.PluginKey => [() => new PluginCard(host, plugin), () => new CheckerMemoryCard(), () => new WordRulesEditor()],
        ExtraVariablesPlugin.PluginKey => [() => new PluginCard(host, plugin), ExtraVariables],
        _ => [() => new PluginCard(host, plugin)],
    };

    private static Border ExtraVariables()
    {
        var rows = new StackPanel { Spacing = 12 };
        rows.Children.Add(new TextBlock
        {
            Text = "Agrégalas a un texto desde el menú Insertar del editor de snippets.",
            Style = (Style)Application.Current.Resources["SettingDescription"],
        });
        foreach (var row in VariableLegend.ExtraVariableRows())
        {
            rows.Children.Add(row);
        }

        return new Border { Style = (Style)Application.Current.Resources["SettingCard"], Child = rows };
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowList();
}
