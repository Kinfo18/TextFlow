using TextFlow.Core.Dictation;
using TextFlow.App;
using TextFlow.Core.Plugins;

namespace TextFlow.Core.Tests.Plugins;

public sealed class PluginSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"textflow-settings-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingKey_UsesThePluginsDefault(bool byDefault)
    {
        Assert.Equal(byDefault, PluginSettings.IsEnabled(null, "polish", byDefault));
        Assert.Equal(byDefault, PluginSettings.IsEnabled(new Dictionary<string, bool>(), "polish", byDefault));
    }

    [Fact]
    public void SavedValue_WinsOverTheDefault()
    {
        var saved = PluginSettings.With(null, "polish", enabled: false);

        Assert.False(PluginSettings.IsEnabled(saved, "polish", byDefault: true));
    }

    [Fact]
    public void With_LeavesTheOriginalAlone_AndKeepsTheOtherKeys()
    {
        var original = new Dictionary<string, bool> { ["from-a-newer-version"] = true };

        var changed = PluginSettings.With(original, "polish", enabled: true);

        Assert.Equal(["from-a-newer-version"], original.Keys);
        Assert.Equal(2, changed.Count);
        Assert.True(changed["from-a-newer-version"]);
    }

    [Fact]
    public void SettingsFile_FromBeforePlugins_LoadsTheSame()
    {
        File.WriteAllText(_path, """{ "ChimeVolume": 0.4, "Theme": "Dark", "VoiceEnabled": true, "DictationWords": ["OneView"] }""");

        var settings = AppSettings.Load(_path);

        Assert.Null(settings.Plugins);
        Assert.True(settings.VoiceEnabled);
        Assert.Equal((0.4, AppTheme.Dark), (settings.ChimeVolume, settings.Theme));
        Assert.Equal(["OneView"], settings.DictationWords!);
    }

    [Fact]
    public void SettingsFile_KeepsTheChosenMicrophone()
    {
        Assert.Null(AppSettings.Load(_path).DictationMicrophone);

        var microphone = new DictationMicrophone("{0.0.1.00000000}.{m2}", "Auriculares");
        new AppSettings(DictationMicrophone: microphone).Save(_path);

        Assert.Equal(microphone, AppSettings.Load(_path).DictationMicrophone);
    }

    [Fact]
    public void SettingsFile_KeepsPluginKeysItDoesNotKnow()
    {
        File.WriteAllText(_path, """{ "Plugins": { "from-a-newer-version": true } }""");

        var loaded = AppSettings.Load(_path);
        (loaded with { Plugins = PluginSettings.With(loaded.Plugins, "polish", enabled: false) }).Save(_path);
        var again = AppSettings.Load(_path);

        Assert.True(PluginSettings.IsEnabled(again.Plugins, "from-a-newer-version", byDefault: false));
        Assert.False(PluginSettings.IsEnabled(again.Plugins, "polish", byDefault: true));
    }
}
