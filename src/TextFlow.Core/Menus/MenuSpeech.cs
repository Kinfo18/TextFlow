namespace TextFlow.Core.Menus;

/// <summary>
/// What a screen reader says for the group menu. The menu never takes the focus (ADR-0008), so nothing would be read
/// otherwise. Contains user content: only for announcing, never log it.
/// </summary>
public static class MenuSpeech
{
    /// <summary>On opening, or on entering or leaving a subgroup: title, size, the marked option and the notes.</summary>
    public static string Level(MenuLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        var options = level.Entries.Count(e => e.IsSelectable);
        var size = options switch
        {
            0 => "sin opciones",
            1 => "1 opción",
            _ => $"{options} opciones",
        };
        string[] notes = [.. level.Entries.Where(e => !e.IsSelectable).Select(e => $"Nota: {e.Label}")]; // the arrows skip them
        string[] parts = [$"Menú {level.Title}, {size}", Selected(level), .. notes];
        return string.Join(". ", parts.Where(p => p.Length > 0));
    }

    /// <summary>The marked option and its position among the selectable ones, which up to 9 is also its number key.</summary>
    public static string Selected(MenuLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.Selected < 0 || level.Selected >= level.Entries.Count)
        {
            return string.Empty;
        }

        var entry = level.Entries[level.Selected];
        var position = level.Entries.Take(level.Selected + 1).Count(e => e.IsSelectable);
        var kind = entry is MenuGroupEntry ? ", submenú" : string.Empty;
        return $"{entry.Label}{kind}, {position} de {level.Entries.Count(e => e.IsSelectable)}";
    }
}
