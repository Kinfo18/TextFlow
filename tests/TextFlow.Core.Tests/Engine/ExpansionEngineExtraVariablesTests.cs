using System.Text.RegularExpressions;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Input;
using TextFlow.Core.Library;
using TextFlow.Core.Menus;

namespace TextFlow.Core.Tests.Engine;

/// <summary>Snippets with <c>{{tf.…}}</c> variables (V0.2 H6.4): filled in, or not inserted at all.</summary>
public sealed partial class ExpansionEngineTests
{
    private async Task StartWithAsync(string content)
    {
        _index = LibraryIndex.Build(new LibraryGroup("root", "root", null, true, [], [Snippet("x", "sal1", content)]));
        await StartAsync();
    }

    [Fact]
    public async Task ExtraVariable_IsFilledIn()
    {
        await StartWithAsync("El {{tf.fecha}}.");

        await TypeAsync(new TriggerTyped(Match("sal1"), FakeResolver.Window));

        Assert.Matches(new Regex(@"^El \d{1,2} de [a-z]+ de \d{4}\.$"), Assert.Single(_insertion.Requests).Text);
        Assert.Null(_fields.Unavailable);
    }

    [Theory]
    [InlineData("{{tf.saludo}}", false, true)]
    [InlineData("{{tf.salud}}", true, false)]
    public async Task OffOrUnknown_InsertsNothing_KeepsTheAbbreviation_AndSaysWhy(string token, bool enabled, bool isOff)
    {
        _engine.UseExtraVariables(enabled);
        await StartWithAsync($"{token}, {{{{cliente}}}}");

        await TypeAsync(new TriggerTyped(Match("sal1"), FakeResolver.Window));

        Assert.Empty(_insertion.Requests); // not even the abbreviation is deleted
        Assert.Null(_fields.Shown);        // nor are the fields asked
        Assert.Equal((token, isOff), _fields.Unavailable);
        Assert.Contains(_sink.Events, e => e is TargetRejected { Reason: RejectionReason.VariableUnavailable });
    }

    [Fact]
    public async Task Refused_GivesBackTheKeyThatFiredIt()
    {
        await StartWithAsync("{{tf.salud}}");

        await TypeAsync(new TriggerTyped(Match("sal1", ' '), FakeResolver.Window));

        var typedBack = Assert.Single(_insertion.Requests);
        Assert.Equal((" ", 0), (typedBack.Text, typedBack.BackspacesBefore));
    }

    [Fact]
    public async Task Off_DoesNotAffectOtherTemplates()
    {
        _engine.UseExtraVariables(false);
        await StartAsync();

        await TypeAsync(new TriggerTyped(Match("s1"), FakeResolver.Window));

        Assert.Equal(["cliente"], _fields.Shown!.Select(f => f.Name));
    }
}
