using TextFlow.Core.Input;

namespace TextFlow.Core.Tests.Input;

/// <summary>V0.2 H2.2: the dictation key and its thresholds, as written in settings.json.</summary>
public sealed class DictationKeyOptionsTests
{
    [Fact]
    public void NothingConfigured_IsRightCtrl_150_600()
    {
        var options = DictationKeyOptions.From(null, null, null);

        Assert.Equal(DictationKeyOptions.Default, options);
        Assert.Equal(0xA3u, options.VirtualKey);
        Assert.Equal(150, options.HoldMs);
        Assert.Equal(600, options.MinHoldMs);
    }

    [Theory]
    [InlineData("RCtrl", 0xA3u)]
    [InlineData("ctrl der", 0xA3u)]
    [InlineData("LCtrl", 0xA2u)]
    [InlineData("RShift", 0xA1u)]
    [InlineData("F8", 0x77u)]
    [InlineData("f24", 0x87u)]
    [InlineData("Apps", 0x5Du)]
    [InlineData("0x7B", 0x7Bu)]
    public void KnownKeyNames_Parse(string name, uint vk)
    {
        Assert.Equal(vk, DictationKeyOptions.ParseKey(name));
    }

    /// <summary>The key is never swallowed: a held letter, Space or Enter would type into the field while dictating.</summary>
    [Theory]
    [InlineData("A")]
    [InlineData("0x41")]
    [InlineData("0x20")]
    [InlineData("0x0D")]
    [InlineData("0x1B")]
    [InlineData("0x31")]
    [InlineData("0xBC")]
    [InlineData("RAlt")]
    [InlineData("F25")]
    [InlineData("0x")]
    [InlineData("0x1FF")]
    [InlineData("")]
    public void KeysThatTypeOrAreAltGr_AreRefused(string name)
    {
        Assert.Null(DictationKeyOptions.ParseKey(name));
    }

    [Fact]
    public void UnknownKey_FallsBackToRightCtrl_KeepingTheThresholds()
    {
        var options = DictationKeyOptions.From("A", 200, 700);

        Assert.Equal(new DictationKeyOptions(0xA3, 200, 700), options);
    }

    [Fact]
    public void Thresholds_AreClamped_AndTheMinimumHoldNeverPrecedesTheStart()
    {
        Assert.Equal(new DictationKeyOptions(0x77, DictationKeyOptions.MinStartMs, DictationKeyOptions.MinStartMs),
            DictationKeyOptions.From("F8", 1, 0));
        Assert.Equal(new DictationKeyOptions(0x77, DictationKeyOptions.MaxStartMs, DictationKeyOptions.MaxMinHoldMs),
            DictationKeyOptions.From("F8", 99_999, 99_999));
        Assert.Equal(new DictationKeyOptions(0x77, 400, 400), DictationKeyOptions.From("F8", 400, 300));
    }

    [Theory]
    [InlineData(0xA3u, "RCtrl")]
    [InlineData(0x77u, "F8")]
    [InlineData(0x5Du, "Apps")]
    [InlineData(0xE9u, "0xE9")]
    public void KeyName_RoundTrips(uint vk, string name)
    {
        Assert.Equal(name, DictationKeyOptions.KeyName(vk));
        Assert.Equal(vk, DictationKeyOptions.ParseKey(name));
    }

    [Fact]
    public void Choices_AreValidKeys_WithRightCtrlFirst()
    {
        var choices = DictationKeyOptions.Choices(DictationKeyOptions.RightCtrl);

        Assert.Equal(["RCtrl", "LCtrl", "F8", "F9"], choices.Select(DictationKeyOptions.KeyName));
        Assert.All(choices, key => Assert.Equal(key, DictationKeyOptions.ParseKey(DictationKeyOptions.KeyName(key))));
    }

    [Fact]
    public void Choices_KeepAKeySetByHandInTheFile()
    {
        var f13 = DictationKeyOptions.ParseKey("F13")!.Value;

        Assert.Equal(f13, DictationKeyOptions.Choices(f13)[^1]);
    }
}
