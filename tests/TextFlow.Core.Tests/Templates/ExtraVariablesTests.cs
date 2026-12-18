using System.Globalization;
using TextFlow.Core.Templates;

namespace TextFlow.Core.Tests.Templates;

/// <summary>The <c>{{tf.…}}</c> variables (V0.2 H6.4).</summary>
public sealed class ExtraVariablesTests
{
    private static readonly DateTimeOffset Friday = new(2026, 12, 18, 15, 0, 0, TimeSpan.FromHours(-5));

    /// <summary>Null when the variable cannot be filled in.</summary>
    private static string? Resolve(string token, DateTimeOffset? now = null) =>
        ExtraVariables.Resolve(Assert.Single(TemplateParser.Parse(token).ExtraVariables), now ?? Friday);

    [Theory]
    [InlineData(0, 0, "Buenos días")]
    [InlineData(11, 59, "Buenos días")]
    [InlineData(12, 0, "Buenas tardes")]
    [InlineData(18, 59, "Buenas tardes")]
    [InlineData(19, 0, "Buenas noches")]
    [InlineData(23, 59, "Buenas noches")]
    public void Greeting_FollowsTheHour(int hour, int minute, string expected)
    {
        Assert.Equal(expected, Resolve("{{tf.saludo}}", new DateTimeOffset(2026, 12, 18, hour, minute, 0, TimeSpan.FromHours(-5))));
    }

    [Theory]
    [InlineData("{{tf.dia}}", "viernes")]
    [InlineData("{{tf.día}}", "viernes")]
    [InlineData("{{tf.mes}}", "diciembre")]
    [InlineData("{{tf.fecha}}", "18 de diciembre de 2026")]
    [InlineData("{{tf.fecha:+3d}}", "21 de diciembre de 2026")]
    [InlineData("{{tf.fecha:-1d}}", "17 de diciembre de 2026")]
    [InlineData("{{tf.fecha:+2w}}", "1 de enero de 2027")]
    [InlineData("{{tf.fecha:+1m}}", "18 de enero de 2027")]
    [InlineData("{{ TF.Fecha : +3D }}", "21 de diciembre de 2026")]
    public void Known_GiveTheirValue(string token, string expected)
    {
        Assert.Equal(expected, Resolve(token));
    }

    [Theory]
    [InlineData(2027, 1, 31, "{{tf.fecha:+1m}}", "28 de febrero de 2027")]
    [InlineData(2028, 1, 31, "{{tf.fecha:+1m}}", "29 de febrero de 2028")]
    [InlineData(2028, 2, 28, "{{tf.fecha:+1d}}", "29 de febrero de 2028")]
    [InlineData(2026, 12, 31, "{{tf.fecha:+1d}}", "1 de enero de 2027")]
    public void Dates_HandleMonthEndsAndLeapYears(int year, int month, int day, string token, string expected)
    {
        Assert.Equal(expected, Resolve(token, new DateTimeOffset(year, month, day, 9, 0, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData("{{tf.}}")]
    [InlineData("{{tf.salud}}")]
    [InlineData("{{tf.saludo=hola}}")]
    [InlineData("{{tf.saludo:x}}")]
    [InlineData("{{tf.fecha +3d}}")]
    [InlineData("{{tf.fecha:}}")]
    [InlineData("{{tf.fecha:3d}}")]
    [InlineData("{{tf.fecha:+3x}}")]
    [InlineData("{{tf.fecha:+99999d}}")]
    public void Mistyped_AreStillVariables_WithoutAValue(string token)
    {
        Assert.Null(Resolve(token));
        Assert.Empty(TemplateParser.Parse(token).Fields); // never asked to the user
    }

    [Fact]
    public void TheLargestOffsets_DoNotOverflow()
    {
        Assert.NotNull(Resolve("{{tf.fecha:+9999m}}"));
        Assert.NotNull(Resolve("{{tf.fecha:-9999m}}"));
    }

    [Fact]
    public void WithoutThePrefix_TheyAreFieldsAsBefore()
    {
        var parsed = TemplateParser.Parse("{{saludo}} {{dia}} {{tf}} {{tfx.mes}}");

        Assert.Equal(["saludo", "dia", "tf", "tfx.mes"], parsed.FieldNames);
        Assert.Empty(parsed.ExtraVariables);
    }

    [Fact]
    public void Escaped_IsLiteralText()
    {
        Assert.Empty(TemplateParser.Parse(@"\{{tf.saludo}}").ExtraVariables);
    }

    [Fact]
    public void Rendered_InSpanish_WhateverTheCulture()
    {
        var rendered = TemplateRenderer.Render(
            TemplateParser.Parse("{{tf.saludo}}, {{cliente}}: antes del {{tf.fecha:+3d}}."),
            new Dictionary<string, string> { ["cliente"] = "Ana" },
            new Clock(Friday),
            CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("Buenas tardes, Ana: antes del 21 de diciembre de 2026.", rendered.Text);
    }

    private sealed record Clock(DateTimeOffset Now) : IVariableSource
    {
        public string? GetClipboardText() => null;

        public string? GetSelectionText() => null;
    }
}
