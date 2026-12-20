using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace TextFlow.App.Pages;

/// <summary>"¿Qué hace cada una?": what each field and variable of the editor's Insertar menu does when it expands.</summary>
public sealed partial class SnippetsPage
{
    private const double LegendWidth = 400;

    private void OnShowVariableHelp(object sender, RoutedEventArgs e)
    {
        var palette = App.Current.PaletteHotkey?.Gesture ?? "el atajo de la paleta";
        var rows = new StackPanel { Spacing = 12, Width = LegendWidth };
        rows.Children.Add(new TextBlock { Text = "Qué se pone al expandir", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        rows.Children.Add(VariableLegend.Row("{{cliente}}",
            "Campo para rellenar: al expandir, se llena con lo que copies (un campo por dato, con el nombre que quieras). "
            + "Tras la última copia, el texto se inserta donde escribiste. Con {{cliente=valor}} propone un valor."));
        rows.Children.Add(VariableLegend.Row("{{date}}", "La fecha de hoy. Con otro formato: {{date:dd/MM/yyyy}} o {{date:yyyy}}."));
        rows.Children.Add(VariableLegend.Row("{{time}}", "La hora actual. Con otro formato: {{time:HH:mm:ss}}."));
        rows.Children.Add(VariableLegend.Row("{{clipboard}}", "Lo que tengas copiado en el momento de expandir."));
        rows.Children.Add(VariableLegend.Row("{{selection}}",
            $"El texto que tenías seleccionado al abrir la paleta ({palette}); el resultado lo reemplaza, "
            + "así «{{selection}}» lo pone entre comillas. Al escribir la abreviatura no hay selección y queda vacío."));
        rows.Children.Add(VariableLegend.Row("{{cursor}}",
            "Dónde queda el cursor después de insertar. Se ignora si el comando se envía con Enter."));
        foreach (var row in VariableLegend.ExtraVariableRows())
        {
            rows.Children.Add(row);
        }

        var flyout = new Flyout { Content = rows, Placement = FlyoutPlacementMode.Bottom };
        flyout.ShowAt((FrameworkElement)sender);
    }
}
