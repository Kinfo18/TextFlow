using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TextFlow.Core.Dictation;
using Windows.System;

namespace TextFlow.App.Plugins;

/// <summary>«Mis reglas» (V0.2 H6.1): add, change and remove the user's own word rules. Never logs their text.</summary>
internal sealed partial class WordRulesEditor : UserControl
{
    private const int AlwaysIndex = 0;
    private const int SuggestIndex = 1;

    public WordRulesEditor()
    {
        InitializeComponent();
        FromBox.MaxLength = WordRules.MaxLength;
        ToBox.MaxLength = WordRules.MaxLength;
        AutomationProperties.SetName(ModeBox, "Qué hacer con la regla nueva");
        Render();
    }

    private static int IndexOf(WordRuleMode mode) => mode == WordRuleMode.Suggest ? SuggestIndex : AlwaysIndex;

    private static WordRuleMode ModeAt(int index) => index == SuggestIndex ? WordRuleMode.Suggest : WordRuleMode.AlwaysWhenDictating;

    private static bool SameWords(WordRule rule, string from) => string.Equals(rule.From, from, StringComparison.OrdinalIgnoreCase);

    private void OnAdd(object sender, RoutedEventArgs e) => Add();

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Add();
        }
    }

    private void Add()
    {
        var rule = WordRules.Create(FromBox.Text, ToBox.Text, ModeAt(ModeBox.SelectedIndex));
        if (rule is null)
        {
            ShowStatus("Escribe las dos partes, y que sean distintas.");
            return;
        }

        var current = App.Current.WordRuleList;
        var updated = WordRules.With(current, rule);
        if (!updated.Contains(rule))
        {
            ShowStatus($"Ya tienes el máximo de {WordRules.MaxRules} reglas. Quita alguna para agregar otra.");
            return;
        }

        var existed = current.Any(r => SameWords(r, rule.From));
        App.Current.SetWordRules(updated);
        FromBox.Text = string.Empty;
        ToBox.Text = string.Empty;
        ShowStatus(existed
            ? "Regla actualizada."
            : rule.Mode == WordRuleMode.Suggest ? "Regla guardada para el corrector." : "Regla guardada. Se usa desde el próximo dictado.");
        Render();
        FromBox.Focus(FocusState.Programmatic);
    }

    private void Remove(WordRule rule)
    {
        App.Current.SetWordRules([.. App.Current.WordRuleList.Where(r => !SameWords(r, rule.From))]);
        RuleStatus.Visibility = Visibility.Collapsed;
        Render();
        FromBox.Focus(FocusState.Programmatic); // the removed row's button is gone
    }

    private void ChangeMode(WordRule rule, WordRuleMode mode)
    {
        var saved = App.Current.WordRuleList.FirstOrDefault(r => SameWords(r, rule.From));
        if (saved is null || saved.Mode == mode)
        {
            return;
        }

        App.Current.SetWordRules(WordRules.With(App.Current.WordRuleList, saved with { Mode = mode }));
        ShowStatus(mode == WordRuleMode.Suggest ? "Regla guardada para el corrector." : "Regla guardada. Se usa desde el próximo dictado.");
    }

    private void ShowStatus(string text)
    {
        RuleStatus.Text = text;
        RuleStatus.Visibility = Visibility.Visible;
    }

    private void Render()
    {
        var rules = App.Current.WordRuleList;
        RuleList.Children.Clear();
        foreach (var rule in rules)
        {
            RuleList.Children.Add(CreateRow(rule));
        }

        NoRules.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid CreateRow(WordRule rule)
    {
        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        var text = new TextBlock
        {
            Text = $"{rule.From} → {rule.To}",
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(text, $"{rule.From} se escribe {rule.To}");
        row.Children.Add(text);

        var mode = CreateModeBox(rule);
        Grid.SetColumn(mode, 1);
        row.Children.Add(mode);

        var remove = new Button { Content = "Quitar" };
        AutomationProperties.SetName(remove, $"Quitar la regla {rule.From}");
        remove.Click += (_, _) => Remove(rule);
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        return row;
    }

    private ComboBox CreateModeBox(WordRule rule)
    {
        var box = new ComboBox { Items = { "Cambiar siempre", "Sugerir" }, MinWidth = 150 };
        box.SelectedIndex = IndexOf(rule.Mode); // fires SelectionChanged before the handler exists
        AutomationProperties.SetName(box, $"Qué hacer con la regla {rule.From}");
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) // no selection is not a choice
            {
                ChangeMode(rule, ModeAt(box.SelectedIndex));
            }
        };
        return box;
    }
}
