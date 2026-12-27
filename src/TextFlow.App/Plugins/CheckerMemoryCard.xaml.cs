using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace TextFlow.App.Plugins;

/// <summary>Lets the checker use more memory (2026-12-27); off by default, for PCs with little.</summary>
internal sealed partial class CheckerMemoryCard : UserControl
{
    private readonly bool _ready;

    public CheckerMemoryCard()
    {
        InitializeComponent();
        MemorySwitch.IsOn = App.Current.CheckerMoreMemory;
        _ready = true;
    }

    private void OnToggled(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        try
        {
            App.Current.SetCheckerMoreMemory(MemorySwitch.IsOn);
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex);
        }
    }
}
