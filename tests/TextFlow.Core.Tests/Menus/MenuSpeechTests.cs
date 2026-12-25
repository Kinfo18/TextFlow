using TextFlow.Core.Menus;

namespace TextFlow.Core.Tests.Menus;

public class MenuSpeechTests
{
    private static readonly GroupMenu Menu = new("m", "LC", true,
    [
        new MenuSnippetEntry("Revisa la dirección", string.Empty),
        new MenuSnippetEntry("No confirmado", "texto uno"),
        new MenuGroupEntry("Reasignación", [new MenuSnippetEntry("Otro repartidor", "texto dos")]),
    ]);

    [Fact]
    public void Opening_says_title_size_marked_option_and_notes() =>
        Assert.Equal(
            "Menú LC, 2 opciones. No confirmado, 1 de 2. Nota: Revisa la dirección",
            MenuSpeech.Level(MenuNavigator.Open(Menu).Current));

    [Fact]
    public void Moving_says_only_the_option_and_its_position_without_counting_notes()
    {
        var state = MenuNavigator.Apply(MenuNavigator.Open(Menu), MenuInput.Down).State;

        Assert.Equal("Reasignación, submenú, 2 de 2", MenuSpeech.Selected(state.Current));
    }

    [Fact]
    public void Entering_a_subgroup_says_the_subgroup()
    {
        var state = MenuNavigator.Apply(MenuNavigator.Open(Menu), MenuInput.Down).State;
        state = MenuNavigator.Apply(state, MenuInput.Right).State;

        Assert.Equal("Menú Reasignación, 1 opción. Otro repartidor, 1 de 1", MenuSpeech.Level(state.Current));
    }

    [Fact]
    public void Menu_without_options_says_so()
    {
        var level = MenuNavigator.Open(Menu with { Entries = [] }).Current;

        Assert.Equal("Menú LC, sin opciones", MenuSpeech.Level(level));
        Assert.Equal(string.Empty, MenuSpeech.Selected(level));
    }

    [Fact]
    public void The_snippet_text_is_never_said() =>
        Assert.DoesNotContain("texto uno", MenuSpeech.Level(MenuNavigator.Open(Menu).Current), StringComparison.Ordinal);
}
