using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TextFlow.Core.Library;

namespace TextFlow.App.Pages;

/// <summary>Create or edit a group (H3.4): name, abbreviation that opens its menu, and "ignore case".</summary>
internal static class GroupDialog
{
    /// <returns>The validated group, or null when cancelled.</returns>
    /// <param name="library">Current library, for the live abbreviation warnings (H3.5).</param>
    public static async Task<GroupInfo?> EditAsync(XamlRoot root, GroupDraft draft, bool isNew, LibraryGroup library)
    {
        var name = new TextBox { Header = "Nombre", Text = draft.Name, PlaceholderText = "Por ejemplo: Local cerrado" };
        var abbreviation = new TextBox
        {
            Header = "Abreviatura que abre su menú (opcional)",
            Text = draft.AbbreviationText,
            PlaceholderText = "Por ejemplo: LC",
        };
        var ignoreCase = new ToggleSwitch
        {
            Header = "Ignorar mayúsculas",
            IsOn = draft.IgnoreCase,
            OnContent = "lc también abre LC (y vale para sus comandos)",
            OffContent = "Solo con las mayúsculas exactas",
        };
        var error = new TextBlock
        {
            Foreground = ThemeBrushes.Get("SystemFillColorCriticalBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        LiveText.SetIsAnnounced(error, true);

        var warnings = new StackPanel { Spacing = 4, Visibility = Visibility.Collapsed };
        void UpdateWarnings() => AbbreviationWarningsView.Render(
            warnings, AbbreviationAdvisor.ForGroup(library, draft.Id, abbreviation.Text, ignoreCase.IsOn));
        abbreviation.TextChanged += (_, _) => UpdateWarnings();
        ignoreCase.Toggled += (_, _) => UpdateWarnings();
        UpdateWarnings();

        var panel = new StackPanel { Spacing = 14, MinWidth = 380 };
        panel.Children.Add(name);
        panel.Children.Add(abbreviation);
        panel.Children.Add(warnings);
        panel.Children.Add(ignoreCase);
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = isNew ? "Nuevo grupo" : "Editar grupo",
            Content = panel,
            PrimaryButtonText = isNew ? "Crear" : "Guardar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };

        GroupInfo? result = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var (info, errors) = (draft with { Name = name.Text, AbbreviationText = abbreviation.Text, IgnoreCase = ignoreCase.IsOn }).ToGroupInfo();
            if (info is null)
            {
                error.Text = string.Join(" ", errors.Select(Describe));
                args.Cancel = true; // keep the dialog open with the reason
                return;
            }

            result = info;
        };

        name.Loaded += (_, _) => name.Focus(FocusState.Programmatic);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? result : null;
    }

    private static string Describe(GroupDraftError error) => error switch
    {
        GroupDraftError.NameRequired => "El grupo necesita un nombre.",
        GroupDraftError.AbbreviationTooLong => $"La abreviatura es demasiado larga (máximo {GroupDraft.MaxAbbreviationLength} caracteres).",
        _ => "No se puede guardar.",
    };
}
