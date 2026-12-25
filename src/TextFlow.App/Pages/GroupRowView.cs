using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TextFlow.App.Pages;

/// <summary>
/// What a group tree row shows: plain data kept in <see cref="TreeViewNode.Content"/>. The node must not hold the row's
/// controls: the TreeView recycles its rows while a node is dragged to another level, and one control placed in two rows
/// closed the app inside WinUI with E_INVALIDARG (2026-12-24). Each row builds its own <see cref="GroupRowView"/>.
/// </summary>
public sealed class GroupRowItem : INotifyPropertyChanged
{
    private bool _isMarked;

    public GroupRowItem(string name, string? abbreviation, int commands, string description, string glyph, string activeGlyph)
    {
        Name = name;
        Abbreviation = abbreviation;
        Commands = commands;
        Description = description;
        Glyph = glyph;
        ActiveGlyph = activeGlyph;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public string? Abbreviation { get; }

    public int Commands { get; }

    public string Description { get; }

    public string Glyph { get; }

    public string ActiveGlyph { get; }

    /// <summary>The group whose commands are listed: bold name and an open, accent-colored folder.</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set
        {
            if (_isMarked != value)
            {
                _isMarked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMarked)));
            }
        }
    }
}

/// <summary>One tree row's controls, built for its own row from a <see cref="GroupRowItem"/>.</summary>
public sealed partial class GroupRowView : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(object), typeof(GroupRowView), new PropertyMetadata(null, (d, e) => ((GroupRowView)d).OnItemChanged(e)));

    private const double IdleIconOpacity = 0.7;
    private const double ChipMaxWidth = 64;

    private FontIcon? _icon;
    private TextBlock? _name;

    public GroupRowView()
    {
        Loaded += (_, _) => NameContainer();
    }

    public object? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    private GroupRowItem? Row => Item as GroupRowItem;

    private void OnItemChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is GroupRowItem old)
        {
            old.PropertyChanged -= OnRowChanged;
        }

        if (e.NewValue is not GroupRowItem row)
        {
            Content = null;
            return;
        }

        row.PropertyChanged += OnRowChanged;
        Content = Build(row);
        ShowMark(row);
        NameContainer();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Row is { } row)
        {
            ShowMark(row);
        }
    }

    private Grid Build(GroupRowItem row)
    {
        _icon = new FontIcon { Glyph = row.Glyph, FontSize = 14, Opacity = IdleIconOpacity, VerticalAlignment = VerticalAlignment.Center };
        _name = new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 3, 6, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_icon);
        Grid.SetColumn(_name, 1);
        grid.Children.Add(_name);

        if (row.Abbreviation is { } abbreviation)
        {
            var chip = AbbreviationChip(abbreviation);
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }

        var count = new TextBlock
        {
            Text = row.Commands.ToString(System.Globalization.CultureInfo.CurrentCulture),
            FontSize = 12,
            Opacity = 0.7,
            MinWidth = 22,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(count, 3);
        grid.Children.Add(count);
        ToolTipService.SetToolTip(grid, row.Description);
        return grid;
    }

    private void ShowMark(GroupRowItem row)
    {
        if (_icon is null || _name is null)
        {
            return;
        }

        _name.FontWeight = row.IsMarked ? FontWeights.SemiBold : FontWeights.Normal;
        _icon.Glyph = row.IsMarked ? row.ActiveGlyph : row.Glyph;
        _icon.Opacity = row.IsMarked ? 1 : IdleIconOpacity;
        if (row.IsMarked)
        {
            _icon.Foreground = ThemeBrushes.Get("AccentTextFillColorPrimaryBrush");
        }
        else
        {
            _icon.ClearValue(IconElement.ForegroundProperty);
        }
    }

    /// <summary>Screen readers read the row's container, which would otherwise announce the node's type name.</summary>
    private void NameContainer()
    {
        if (Row is not { } row)
        {
            return;
        }

        DependencyObject? container = VisualTreeHelper.GetParent(this);
        while (container is not null and not TreeViewItem)
        {
            container = VisualTreeHelper.GetParent(container);
        }

        if (container is TreeViewItem item)
        {
            AutomationProperties.SetName(item, row.Description);
        }
    }

    /// <summary>The abbreviation that opens a group's menu, drawn as a small tag.</summary>
    private static Border AbbreviationChip(string abbreviation) => new()
    {
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1, 6, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Background = ThemeBrushes.Get("SubtleFillColorSecondaryBrush"),
        MaxWidth = ChipMaxWidth, // a long abbreviation is cut before the group's name is
        Child = new TextBlock
        {
            Text = abbreviation,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 12,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            Foreground = ThemeBrushes.Get("AccentTextFillColorPrimaryBrush"),
        },
    };
}
