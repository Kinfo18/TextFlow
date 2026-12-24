using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TextFlow.Core.Library;

namespace TextFlow.App.Pages;

/// <summary>
/// Group navigation: tree rows with icon, abbreviation and command count, a "you are here" mark on the group shown,
/// and the breadcrumb above the list (click a level to go up).
/// </summary>
public sealed partial class SnippetsPage
{
    private const string LibraryGlyph = "";
    private const string FolderGlyph = "";
    private const string OpenFolderGlyph = "";
    private readonly Dictionary<string, GroupRowItem> _rows = new(StringComparer.Ordinal);
    private readonly List<string> _crumbIds = [];
    private GroupRowItem? _marked;

    /// <summary>The row's data only: <see cref="GroupRowView"/> builds the controls inside each tree row.</summary>
    private GroupRowItem GroupRowContent(LibraryGroup group, bool isRoot)
    {
        // Everything inside, subgroups included: a parent group with no commands of its own is not "empty".
        var total = Count(group).Commands;
        var row = new GroupRowItem(
            group.Name, group.Abbreviation, total, Describe(group, group.Snippets.Count, total),
            isRoot ? LibraryGlyph : FolderGlyph, isRoot ? LibraryGlyph : OpenFolderGlyph);
        _rows[group.Id] = row;
        return row;
    }

    private static string Describe(LibraryGroup group, int own, int total)
    {
        var commands = total == 1 ? "1 comando" : $"{total} comandos";
        var below = total > own ? $" ({total - own} en subgrupos)" : string.Empty;
        var opens = group.Abbreviation is { } abbreviation ? $" · se abre con {abbreviation}" : string.Empty;
        return $"{group.Name}: {commands}{below}{opens}";
    }

    /// <summary>Bold name and an open, accent-colored folder on the group whose commands are listed.</summary>
    private void MarkGroup(string groupId)
    {
        if (_marked is { } old)
        {
            old.IsMarked = false;
        }

        _marked = _rows.GetValueOrDefault(groupId);
        if (_marked is { } row)
        {
            row.IsMarked = true;
        }
    }

    private void ShowBreadcrumb(LibraryGroup group)
    {
        var chain = PathTo(Library, group.Id) ?? [Library];
        _crumbIds.Clear();
        _crumbIds.AddRange(chain.Select(g => g.Id));
        GroupCrumbs.ItemsSource = chain.Select(g => g.Name).ToList();
        GroupCrumbs.Visibility = Visibility.Visible;
        ListTitle.Visibility = Visibility.Collapsed;
    }

    private void ShowPlainTitle()
    {
        GroupCrumbs.Visibility = Visibility.Collapsed;
        ListTitle.Visibility = Visibility.Visible;
    }

    private void OnCrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index >= 0 && args.Index < _crumbIds.Count)
        {
            GoToGroup(_crumbIds[args.Index]);
        }
    }

    /// <summary>Shows a group's commands and selects it in the tree, opening its parents (breadcrumb, "Ir al grupo").</summary>
    private void GoToGroup(string groupId)
    {
        if (PathTo(Library, groupId) is not [.., var group])
        {
            return;
        }

        RevealGroup(groupId);
        UnusedToggle.IsChecked = false;
        SearchBox.Text = string.Empty;
        ShowGroup(group);
    }

    /// <summary>Selects a group in the tree with its parents expanded and scrolls it into view; the list is left alone.</summary>
    private void RevealGroup(string groupId)
    {
        if (_groups.FirstOrDefault(pair => pair.Value.Id == groupId).Key is not { } node)
        {
            return;
        }

        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
        {
            parent.IsExpanded = true;
        }

        _selectedGroupId = groupId;
        GroupTree.SelectedNode = node;
        MarkGroup(groupId);
        // The row may not exist yet right after its parent expands.
        DispatcherQueue.TryEnqueue(() => (GroupTree.ContainerFromNode(node) as UIElement)?.StartBringIntoView());
    }

    /// <summary>Groups from the root down to <paramref name="id"/>; null when it is not in the tree.</summary>
    private static IReadOnlyList<LibraryGroup>? PathTo(LibraryGroup from, string id)
    {
        if (from.Id == id)
        {
            return [from];
        }

        foreach (var child in from.Groups)
        {
            if (PathTo(child, id) is { } rest)
            {
                return [from, .. rest];
            }
        }

        return null;
    }
}
