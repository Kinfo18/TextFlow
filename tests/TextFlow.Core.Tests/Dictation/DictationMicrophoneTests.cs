using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;
using TextFlow.Core.Tests.Engine;
using TextFlow.Core.Tests.Voice;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>The microphone chosen in Configuración (V0.2 H4.4): the list shown and what a phrase opens.</summary>
public sealed class DictationMicrophoneTests : IAsyncDisposable
{
    private static readonly MicrophoneInfo Laptop = new("m1", "Micrófono del portátil", IsDefault: true);
    private static readonly MicrophoneInfo Headset = new("m2", "Auriculares", IsDefault: false);
    private static readonly VoiceModelFiles Files = new(@"C:\m\turbo.bin", @"C:\m\cuda");

    private readonly FakeLauncher _launcher = new();
    private readonly VoiceWorkerSupervisor _supervisor;
    private string? _chosen;

    public DictationMicrophoneTests() => _supervisor = new VoiceWorkerSupervisor(_launcher, new ListSink());

    public async ValueTask DisposeAsync() => await _supervisor.DisposeAsync();

    [Fact]
    public void NothingSaved_SelectsWindowsDefault_AndNamesIt()
    {
        var choices = MicrophoneChoices.For([Laptop, Headset], saved: null);

        Assert.Equal(["El de Windows (Micrófono del portátil)", "Micrófono del portátil", "Auriculares"], choices.Items.Select(i => i.Label));
        Assert.Equal(0, choices.Selected);
        Assert.Null(choices.Items[0].Microphone);
    }

    [Fact]
    public void SavedAndConnected_IsSelected()
    {
        var choices = MicrophoneChoices.For([Laptop, Headset], new DictationMicrophone("m2", "old name"));

        Assert.Equal("Auriculares", choices.Items[choices.Selected].Label);
        Assert.Equal(3, choices.Items.Count);
    }

    [Fact]
    public void SavedButUnplugged_StaysSelected_AndSaysSo()
    {
        var saved = new DictationMicrophone("m2", "Auriculares");

        var choices = MicrophoneChoices.For([Laptop], saved);

        Assert.Equal(new MicrophoneChoice("Auriculares (no conectado)", saved), choices.Items[choices.Selected]);
    }

    [Fact]
    public void NoMicrophoneAtAll_OffersOnlyWindowsDefault()
    {
        Assert.Equal("El de Windows", Assert.Single(MicrophoneChoices.For([], saved: null).Items).Label);
    }

    [Fact]
    public async Task AChange_AppliesToTheNextPhrase()
    {
        var voice = await StartVoiceAsync(new WorkerScript());

        await voice.StartListeningAsync(CancellationToken.None);
        _chosen = "m2";
        await voice.StartListeningAsync(CancellationToken.None);

        Assert.Equal([null, "m2"], _launcher.Last.MicrophonesAsked);
    }

    [Fact]
    public async Task ChosenOneUnplugged_UsesWindowsDefault()
    {
        _chosen = "m2";
        var voice = await StartVoiceAsync(new WorkerScript(UnpluggedMicrophone: "m2"));

        await voice.StartListeningAsync(CancellationToken.None);

        Assert.Equal(["m2", null], _launcher.Last.MicrophonesAsked);
    }

    [Fact]
    public async Task OtherFailures_AreNotRetriedWithAnotherMicrophone()
    {
        _chosen = "m2";
        var voice = await StartVoiceAsync(new WorkerScript(CaptureError: VoiceErrorCode.MicrophoneAccessDenied));

        var error = await Assert.ThrowsAsync<VoiceRequestException>(() => voice.StartListeningAsync(CancellationToken.None));

        Assert.Equal(VoiceErrorCode.MicrophoneAccessDenied, error.Code);
        Assert.Equal(["m2"], _launcher.Last.MicrophonesAsked);
    }

    private async Task<SupervisorDictationVoice> StartVoiceAsync(WorkerScript script)
    {
        _launcher.DefaultScript = script;
        _supervisor.Start();
        await Eventually.TrueAsync(() => _supervisor.State == VoiceWorkerState.Ready, "the worker is ready");
        return new SupervisorDictationVoice(_supervisor, Files, new DictationVoiceOptions(() => null, () => _chosen));
    }
}
