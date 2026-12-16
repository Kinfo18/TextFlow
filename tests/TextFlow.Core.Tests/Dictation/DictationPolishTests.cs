using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H6.1: spaces, first capital, signs and the user's own rules. The final period is whisper's call.</summary>
public sealed class DictationPolishTests
{
    private static readonly DictationPolish Plain = new([]);

    [Theory]
    [InlineData("  Hola   mundo ", "Hola mundo")]
    [InlineData("Hola , mundo .", "Hola, mundo.")]
    [InlineData("¿ Cómo estás ?", "¿Cómo estás?")]
    [InlineData("Uno ( dos ) tres", "Uno (dos) tres")]
    [InlineData("Hola,mundo;adiós", "Hola, mundo; adiós")]
    [InlineData("Hola,, mundo", "Hola, mundo")]
    [InlineData("Faltan dos cosas : pan y leche", "Faltan dos cosas: pan y leche")]
    public void Spaces_AndSigns_AreTidied(string heard, string expected) => Assert.Equal(expected, Plain.Apply(heard));

    [Theory]
    [InlineData("hola mundo", "Hola mundo")]
    [InlineData("¿cómo estás?", "¿Cómo estás?")]
    [InlineData("ñandú", "Ñandú")]
    [InlineData("3 pedidos", "3 pedidos")]
    [InlineData("iPhone nuevo", "iPhone nuevo")]
    [InlineData("ana@empresa.com es el correo", "ana@empresa.com es el correo")]
    [InlineData("www.empresa.com no abre", "www.empresa.com no abre")]
    public void FirstLetter_IsCapital_UnlessTheWordHasItsOwnSpelling(string heard, string expected) =>
        Assert.Equal(expected, Plain.Apply(heard));

    [Theory]
    [InlineData("Hola mundo")]
    [InlineData("Hola mundo.")]
    [InlineData("Esta es una primer prueba previo a la suspensión.")]
    [InlineData("Son 1,5 km, a las 10:30, por $3.500,00.")]
    [InlineData("A las 10 : 30")]
    [InlineData("Mira https://a.com/b?c=d,e;f y www.b.com/x,y.")]
    [InlineData("Escribe a ana.perez+x@empresa.com.co, por favor...")]
    [InlineData("Bueno… ya veremos :)")]
    [InlineData("")]
    public void AlreadyFine_StaysIdentical(string heard) => Assert.Equal(heard, Plain.Apply(heard));

    [Theory]
    [InlineData("Abre one view ahora", "Abre OneView ahora")]
    [InlineData("Abre One  View.", "Abre OneView.")]
    [InlineData("one view no carga", "OneView no carga")]
    [InlineData("Los one views", "Los one views")]
    [InlineData("Someone viewed it", "Someone viewed it")]
    public void Rule_ChangesWholeWords_IgnoringCase(string heard, string expected) =>
        Assert.Equal(expected, Always(("one view", "OneView")).Apply(heard));

    [Fact]
    public void Rule_DoesNotMatchInsideAccentedWords() =>
        Assert.Equal("Está ahí", Always(("est", "X"), ("ah", "Y")).Apply("Está ahí"));

    [Fact]
    public void LongestRule_Wins_AndTheResultIsNotChangedAgain()
    {
        var polish = Always(("one", "uno"), ("one view", "OneView two"), ("two", "dos"));

        Assert.Equal("Abre OneView two y uno y dos", polish.Apply("Abre one view y one y two"));
    }

    [Theory]
    [InlineData("Orden lista", "Pedido lista")]
    [InlineData("La Orden lista", "La pedido lista")]
    [InlineData("Listo. ¿Orden nueva?", "Listo. ¿Pedido nueva?")]
    public void LowercaseReplacement_TakesTheCapital_OnlyWhereASentenceStarts(string heard, string expected) =>
        Assert.Equal(expected, Always(("orden", "pedido")).Apply(heard));

    [Fact]
    public void UsersSpelling_IsKept_AtTheStart() => Assert.Equal("iView abre", Always(("ai view", "iView")).Apply("Ai view abre"));

    [Theory]
    [InlineData("Va a orden@empresa.com")]
    [InlineData("Mira www.orden.com/orden")]
    [InlineData("Abre orden.com")]
    [InlineData("Son 3.5 y 10:3")]
    public void Rules_LeaveMailsAddressesAndNumbersAlone(string heard) =>
        Assert.Equal(heard, Always(("orden", "pedido"), ("3", "tres")).Apply(heard));

    [Fact]
    public void RuleText_IsLiteral_NotAPattern() =>
        Assert.Equal("Uso $1 y a.b", Always(("c++", "$1"), (".*", "todo")).Apply("Uso C++ y a.b"));

    [Fact]
    public void SuggestRules_DoNothingYet()
    {
        var polish = new DictationPolish([new WordRule("orden", "pedido", WordRuleMode.Suggest)]);

        Assert.Equal("La orden llegó", polish.Apply("La orden llegó"));
    }

    [Fact]
    public void ManyRules_OnALongPhrase_StayFast()
    {
        var polish = new DictationPolish([.. Enumerable.Range(0, WordRules.MaxRules)
            .Select(i => new WordRule($"palabra {i} larga", $"P{i}", WordRuleMode.AlwaysWhenDictating))]);
        var text = string.Join(' ', Enumerable.Repeat("esto es una palabra 7 larga de prueba", 60));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = polish.Apply(text);

        Assert.Contains("una P7 de", result, StringComparison.Ordinal);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms");
    }

    /// <summary>The H0.2 phrases, written as they should come out: polishing must not touch a single one.</summary>
    [Fact]
    public void CorpusPhrases_StayIdentical()
    {
        var phrases = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Dictation", "corpus.tsv"))
            .Skip(1) // header
            .Select(line => line.Split('\t'))
            .Where(columns => columns.Length > 1)
            .Select(columns => columns[^1])
            .ToArray();

        Assert.True(phrases.Length >= 50);
        Assert.All(phrases, phrase => Assert.Equal(phrase, Plain.Apply(phrase)));
    }

    private static DictationPolish Always(params (string From, string To)[] rules) =>
        new([.. rules.Select(r => new WordRule(r.From, r.To, WordRuleMode.AlwaysWhenDictating))]);
}
