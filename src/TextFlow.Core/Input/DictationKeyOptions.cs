using System.Globalization;

namespace TextFlow.Core.Input;

/// <summary>
/// The hold-to-talk key and its thresholds (ADR-0003, V0.2 H2.2), as written in settings.json: a key name such as
/// "RCtrl", "F8", "Apps" or "0x7B", and the two thresholds of <see cref="HoldToTalk"/>. The key is never swallowed, so
/// keys that type something (letters, digits, Space, Enter, Esc…) are refused, and so is AltGr (Right Alt on the
/// Spanish layout).
/// </summary>
public sealed record DictationKeyOptions(uint VirtualKey, int HoldMs, int MinHoldMs)
{
    public const uint RightCtrl = 0xA3;
    public const int MinStartMs = 50;
    public const int MaxStartMs = 1_000;
    public const int MaxMinHoldMs = 3_000;

    private const uint LeftShift = 0xA0;
    private const uint RightShift = 0xA1;
    private const uint LeftCtrl = 0xA2;
    private const uint Apps = 0x5D;
    private const uint F1 = 0x70;
    private const int MaxFunctionKey = 24;

    public static DictationKeyOptions Default { get; } = new(RightCtrl, HoldToTalk.DefaultHoldMs, HoldToTalk.DefaultMinHoldMs);

    /// <summary>
    /// The keys Configuración offers (V0.2 H4.4): the ones that do little on their own, since the key is never swallowed.
    /// Not Shift (Windows opens Filter Keys after 8 s) nor Menú (it opens a menu on release); settings.json takes them.
    /// </summary>
    /// <param name="current">Added at the end when it is none of them (a hand-edited settings.json).</param>
    public static IReadOnlyList<uint> Choices(uint current)
    {
        uint[] offered = [RightCtrl, LeftCtrl, F1 + 7, F1 + 8]; // F8, F9
        return offered.Contains(current) ? offered : [.. offered, current];
    }

    /// <summary>An unknown or refused key falls back to Right Ctrl; the thresholds are clamped to a usable range.</summary>
    public static DictationKeyOptions From(string? key, int? holdMs, int? minHoldMs)
    {
        var hold = Math.Clamp(holdMs ?? HoldToTalk.DefaultHoldMs, MinStartMs, MaxStartMs);
        var minHold = Math.Clamp(minHoldMs ?? HoldToTalk.DefaultMinHoldMs, hold, MaxMinHoldMs);
        return new DictationKeyOptions(ParseKey(key) ?? RightCtrl, hold, minHold);
    }

    public static uint? ParseKey(string? text)
    {
        var name = text?.Trim().ToUpperInvariant().Replace(" ", string.Empty, StringComparison.Ordinal);
        uint? vk = name switch
        {
            null or "" => null,
            "RCTRL" or "CTRLDER" => RightCtrl,
            "LCTRL" or "CTRLIZQ" => LeftCtrl,
            "RSHIFT" or "SHIFTDER" => RightShift,
            "LSHIFT" or "SHIFTIZQ" => LeftShift,
            "APPS" or "MENU" or "MENÚ" => Apps,
            _ when name.StartsWith("0X", StringComparison.Ordinal) => ParseHex(name[2..]),
            _ when name.StartsWith('F') => ParseFunctionKey(name[1..]),
            _ => null,
        };

        return vk is { } key && IsAllowed(key) ? key : null;
    }

    public static string KeyName(uint vk) => vk switch
    {
        RightCtrl => "RCtrl",
        LeftCtrl => "LCtrl",
        RightShift => "RShift",
        LeftShift => "LShift",
        Apps => "Apps",
        >= F1 and < F1 + MaxFunctionKey => string.Create(CultureInfo.InvariantCulture, $"F{vk - F1 + 1}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"0x{vk:X2}"),
    };

    private static uint? ParseHex(string digits) =>
        uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var vk) && vk <= 0xFE ? vk : null;

    private static uint? ParseFunctionKey(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxFunctionKey
            ? F1 + (uint)(n - 1)
            : null;

    /// <summary>Keys that type text or edit it, mouse buttons, and Right Alt (AltGr) cannot be held to dictate.</summary>
    private static bool IsAllowed(uint vk) => vk is not (
        <= 0x07 // none and mouse buttons
        or >= 0x08 and <= 0x0D // Backspace, Tab, Clear, Enter
        or 0x1B // Esc
        or >= 0x20 and <= 0x2F // Space, navigation, Insert, Delete
        or >= 0x30 and <= 0x5A // digits and letters
        or >= 0x60 and <= 0x6F // numeric keypad
        or 0xA5 // Right Alt = AltGr
        or >= 0xBA and <= 0xE2); // punctuation (OEM keys)
}
