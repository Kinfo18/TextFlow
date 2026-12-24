namespace TextFlow.Core.Library;

/// <summary>
/// Duplicate and copy/paste of commands (2026-12-24): the copy keeps the text and settings but has no abbreviation,
/// so it never fires alongside the original; the user gives it one in the editor (user's choice).
/// </summary>
public static class SnippetCopy
{
    public const string NameSuffix = " (copia)";

    public static LibrarySnippet Of(LibrarySnippet source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var name = !string.IsNullOrWhiteSpace(source.Name) ? source.Name.Trim()
            : source.Abbreviations.Count > 0 ? source.Abbreviations[0]
            : "Comando";
        return source with { Id = SnippetDraft.New().Id, Name = name + NameSuffix, Abbreviations = [] };
    }
}
