using TextFlow.Core.Plugins;

namespace TextFlow.Core.Tests.Plugins;

public sealed class PluginHostTests
{
    private readonly List<Exception> _faults = [];

    [Fact]
    public async Task SetEnabled_ReachesOnlyThatPlugin()
    {
        var first = new FakePlugin("first");
        var second = new FakePlugin("second");
        var host = new PluginHost([first, second], _faults.Add);

        await host.SetEnabledAsync(first, enabled: true);

        Assert.True(host.Read(first).IsOn);
        Assert.False(host.Read(second).IsOn);
        Assert.Empty(_faults);
    }

    [Fact]
    public async Task PluginThatFailsToTurnOn_IsReported_AndTheOthersKeepWorking()
    {
        var broken = new FakePlugin("broken") { ToggleError = new InvalidOperationException("secret") };
        var healthy = new FakePlugin("healthy");
        var host = new PluginHost([broken, healthy], _faults.Add);

        await host.SetEnabledAsync(broken, enabled: true);
        await host.SetEnabledAsync(healthy, enabled: true);

        Assert.IsType<InvalidOperationException>(Assert.Single(_faults));
        Assert.False(host.Read(broken).IsOn);
        Assert.True(host.Read(healthy).IsOn);
    }

    [Fact]
    public void PluginWhoseStateCannotBeRead_ShowsAsUnavailable()
    {
        var broken = new FakePlugin("broken") { StateError = new InvalidOperationException() };
        var host = new PluginHost([broken], _faults.Add);

        var state = host.Read(broken);

        Assert.False(state.IsOn);
        Assert.False(state.CanToggle);
        Assert.NotNull(state.Message);
        Assert.Single(_faults);
    }

    [Fact]
    public void TwoPluginsWithTheSameKey_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new PluginHost([new FakePlugin("same"), new FakePlugin("same")], _faults.Add));
    }

    private sealed class FakePlugin(string key) : IPlugin
    {
        private bool _on;

        public event Action? Changed;

        public string Key => key;

        public string Title => key;

        public string Description => key;

        public string Glyph => "x";

        public Exception? ToggleError { get; init; }

        public Exception? StateError { get; init; }

        public PluginState State => StateError is null ? new PluginState(_on) : throw StateError;

        public Task SetEnabledAsync(bool enabled)
        {
            if (ToggleError is not null)
            {
                throw ToggleError;
            }

            _on = enabled;
            Changed?.Invoke();
            return Task.CompletedTask;
        }
    }
}
