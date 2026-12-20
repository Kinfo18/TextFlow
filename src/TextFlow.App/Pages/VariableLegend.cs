using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TextFlow.App.Pages;

/// <summary>What each variable does, a row each: the editor's help and Complementos › Variables extra.</summary>
internal static class VariableLegend
{
    private const double TokenWidth = 132; // "{{tf.fecha:+3d}}"

    public static IReadOnlyList<Grid> ExtraVariableRows() =>
    [
        Row("{{tf.saludo}}",
            "Buenos días, Buenas tardes (desde las 12:00) o Buenas noches (desde las 19:00), según la hora."),
        Row("{{tf.dia}}", "El día de la semana: viernes."),
        Row("{{tf.mes}}", "El mes: diciembre."),
        Row("{{tf.fecha:+3d}}",
            "La fecha dentro de 3 días: 21 de diciembre de 2026. También con - para antes, w para semanas y m para meses: "
            + "{{tf.fecha:-1d}}, {{tf.fecha:+2w}}, {{tf.fecha:+1m}}."),
    ];

    public static Grid Row(string token, string description)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TokenWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var chip = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = ThemeBrushes.Get("SubtleFillColorSecondaryBrush"),
            Child = new TextBlock
            {
                Text = token,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                Foreground = ThemeBrushes.Get("AccentTextFillColorPrimaryBrush"),
                IsTextSelectionEnabled = true,
            },
        };
        var text = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        Grid.SetColumn(text, 1);
        grid.Children.Add(chip);
        grid.Children.Add(text);
        return grid;
    }
}
