using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TextFlow.Core.Library;

namespace TextFlow.App.Pages;

/// <summary>
/// Duplicate and copy/paste of commands (2026-12-24). Copies have no abbreviation, so they never fire alongside the
/// original (user's choice). "Copiar" stays inside TextFlow: it does not touch the Windows clipboard.
/// </summary>
public sealed partial class SnippetsPage
{
    /// <summary>Static: the page is rebuilt on every visit, and what was copied should survive a trip to Inicio.</summary>
    private static IReadOnlyList<LibrarySnippet> _copied = [];

    private void OnCopyInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (TakeShortcut(args))
        {
            Copy(SelectedRows());
        }
    }

    /// <remarks>async void: every failure is caught; an escaping exception freezes WinUI.</remarks>
    private async void OnPasteInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (TakeShortcut(args))
        {
            await RunCopyAsync(() => PasteAsync(SelectedGroup));
        }
    }

    private async void OnDuplicateInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (TakeShortcut(args))
        {
            await RunCopyAsync(() => DuplicateAsync(SelectedRows()));
        }
    }

    /// <summary>
    /// The shortcuts act on commands only while the list or the tree has the focus: WinUI also offers them when the
    /// focus is elsewhere, and Ctrl+C/Ctrl+V in the editor or the search box must stay plain text copy and paste.
    /// </summary>
    private bool TakeShortcut(KeyboardAcceleratorInvokedEventArgs args)
    {
        for (var element = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; element is not null;
             element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            if (element is TextBox or AutoSuggestBox)
            {
                break;
            }

            if (ReferenceEquals(element, SnippetList) || ReferenceEquals(element, GroupTree))
            {
                args.Handled = true;
                return true;
            }
        }

        args.Handled = false;
        return false;
    }

    private async void OnDuplicateSelected(object sender, RoutedEventArgs e) =>
        await RunCopyAsync(() => DuplicateAsync(SelectedRows()));

    private async void OnPasteIntoGroup(object sender, RoutedEventArgs e) =>
        await RunCopyAsync(() => PasteAsync(SelectedGroup));

    private void OnGroupActionsOpening(object sender, object e)
    {
        PasteGroupItem.IsEnabled = _copied.Count > 0;
        PasteGroupItem.Text = _copied.Count switch
        {
            0 => "Pegar comandos aquí",
            1 => "Pegar el comando copiado aquí",
            var n => $"Pegar {n} comandos aquí",
        };
    }

    /// <summary>The right-click menu's copy entries for <paramref name="rows"/>, pasting into <paramref name="groupId"/>.</summary>
    private void AddCopyItems(IList<MenuFlyoutItemBase> items, List<(LibrarySnippet Snippet, string GroupId, string? Path)> rows, string groupId)
    {
        var duplicate = new MenuFlyoutItem
        {
            Text = rows.Count == 1 ? "Duplicar" : $"Duplicar {rows.Count} comandos",
            Icon = new FontIcon { Glyph = "\uF413" },
            KeyboardAcceleratorTextOverride = "Ctrl+D",
        };
        duplicate.Click += async (_, _) => await RunCopyAsync(() => DuplicateAsync(rows));
        var copy = new MenuFlyoutItem
        {
            Text = rows.Count == 1 ? "Copiar" : $"Copiar {rows.Count} comandos",
            Icon = new FontIcon { Glyph = "\uE8C8" },
            KeyboardAcceleratorTextOverride = "Ctrl+C",
        };
        copy.Click += (_, _) => Copy(rows);
        var paste = new MenuFlyoutItem
        {
            Text = _copied.Count > 1 ? $"Pegar {_copied.Count} comandos aquí" : "Pegar aquí",
            Icon = new FontIcon { Glyph = "\uE77F" },
            KeyboardAcceleratorTextOverride = "Ctrl+V",
            IsEnabled = _copied.Count > 0,
        };
        paste.Click += async (_, _) =>
        {
            if (PathTo(Library, groupId) is [.., var target])
            {
                await RunCopyAsync(() => PasteAsync(target));
            }
        };

        items.Add(new MenuFlyoutSeparator());
        items.Add(duplicate);
        items.Add(copy);
        items.Add(paste);
    }

    private async Task RunCopyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            App.Current.RecordFault(ex);
            MoveNotice.IsOpen = false;
            Refresh(); // some copies of a batch may already be stored: show them
            ListSubtitle.Text = $"No se pudo copiar: {ex.Message}"; // after Refresh, which rewrites the subtitle
        }
    }

    /// <summary>Remembers the stored version of the commands (unsaved edits are not copied).</summary>
    private void Copy(List<(LibrarySnippet Snippet, string GroupId, string? Path)> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        _copied = [.. rows.Select(row => Stored(row.Snippet.Id)?.Snippet ?? row.Snippet)];
        _noticeGroupId = null;
        MoveNotice.Message = rows.Count == 1
            ? "Comando copiado. Elige un grupo y pulsa Ctrl+V (o «Grupo» › «Pegar comandos aquí»)."
            : $"{rows.Count} comandos copiados. Elige un grupo y pulsa Ctrl+V (o «Grupo» › «Pegar comandos aquí»).";
        MoveNotice.IsOpen = true;
    }

    /// <summary>A copy of each command goes last in the command's own group.</summary>
    private async Task DuplicateAsync(List<(LibrarySnippet Snippet, string GroupId, string? Path)> rows)
    {
        if (rows.Count == 0 || !await ConfirmLeaveAsync())
        {
            return;
        }

        // Read again after ConfirmLeaveAsync: the user may just have saved edits to one of them.
        var sources = rows.Select(row => Stored(row.Snippet.Id)).OfType<(LibrarySnippet Snippet, string GroupId)>().ToList();
        var copies = sources.Select(source => (Copy: SnippetCopy.Of(source.Snippet), source.GroupId)).ToList();
        if (copies.Count == 0 || !await SaveCopiesAsync(copies))
        {
            return;
        }

        var groups = copies.Select(c => c.GroupId).Distinct(StringComparer.Ordinal).ToList();
        ShowCopied(copies, groups.Count == 1 ? groups[0] : null, copies.Count == 1 ? "Copia creada" : $"{copies.Count} copias creadas");
    }

    private async Task PasteAsync(LibraryGroup target)
    {
        if (_copied.Count == 0 || !await ConfirmLeaveAsync())
        {
            return;
        }

        // The current version if it still exists; a deleted original still pastes as it was copied.
        var copies = _copied.Select(snippet => (Copy: SnippetCopy.Of(Stored(snippet.Id)?.Snippet ?? snippet), GroupId: target.Id)).ToList();
        if (!await SaveCopiesAsync(copies))
        {
            return;
        }

        _selectedGroupId = target.Id;
        ShowCopied(copies, target.Id, copies.Count == 1 ? "Comando pegado" : $"{copies.Count} comandos pegados");
    }

    private Task<bool> SaveCopiesAsync(List<(LibrarySnippet Copy, string GroupId)> copies) =>
        App.Current.EditLibraryAsync(XamlRoot, async service =>
        {
            foreach (var (copy, groupId) in copies)
            {
                await service.SaveSnippetAsync(groupId, copy, CancellationToken.None);
            }
        });

    /// <summary>One copy opens in the editor, ready for its abbreviation; several are just listed.</summary>
    private void ShowCopied(List<(LibrarySnippet Copy, string GroupId)> copies, string? groupId, string what)
    {
        _selectedSnippetId = copies.Count == 1 ? copies[0].Copy.Id : null;
        _noticeGroupId = groupId;
        if (groupId is not null)
        {
            // Show the group the copies went to: a search or "Sin usar" filter would hide a copy without abbreviation.
            _selectedGroupId = groupId;
            SearchBox.Text = string.Empty;
            UnusedToggle.IsChecked = false;
        }

        var where = groupId is null ? string.Empty : $" en «{GroupPathOf(groupId)}»";
        MoveNotice.Message = copies.Count == 1
            ? $"{what}{where}. No tiene abreviatura: ponle una para usarla."
            : $"{what}{where}. No tienen abreviatura: ponles una para usarlas.";
        MoveNotice.IsOpen = true;
        Refresh();
        if (copies.Count == 1 && _draft?.Id == copies[0].Copy.Id)
        {
            AbbreviationsBox.Focus(FocusState.Programmatic);
        }
        else
        {
            // Refresh dropped the focused row: give the focus back to the list so the next Ctrl+V or Ctrl+D still works.
            DispatcherQueue.TryEnqueue(() => SnippetList.Focus(FocusState.Keyboard));
        }
    }

    /// <summary>The stored command with that id and the group it is in, or null when it no longer exists.</summary>
    private static (LibrarySnippet Snippet, string GroupId)? Stored(string snippetId)
    {
        static (LibrarySnippet, string)? Find(LibraryGroup group, string id)
        {
            if (group.Snippets.FirstOrDefault(s => s.Id == id) is { } found)
            {
                return (found, group.Id);
            }

            return group.Groups.Select(child => Find(child, id)).FirstOrDefault(hit => hit is not null);
        }

        return Find(Library, snippetId);
    }
}
