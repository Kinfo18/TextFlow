using TextFlow.Core.Voice;
using System.Text.Json;
using System.Text.Json.Serialization;
using TextFlow.Core.Dictation;

namespace TextFlow.App;

/// <summary>
/// Provisional settings file (<c>settings.json</c>) until SQLite <c>AppSetting</c> arrives in H2.
/// Holds paths and preferences only, never snippet content.
/// </summary>
/// <param name="ATextBackupPath">aText backup loaded as the library (H1.5, provisional until the importer in H2).</param>
/// <param name="ChimeVolume">0-1.</param>
/// <param name="SoundEnabled">Expansion chime on/off (H4.2); the volume is kept while it is off.</param>
/// <param name="PrefixTimeoutMs">Wait for an ambiguous trigger such as "dir1" while "dir12" exists (H4.3).</param>
/// <param name="ExcludedProcesses">Apps where TextFlow never expands, e.g. "chrome.exe" (H4.3); null means none.</param>
/// <param name="StartWithWindows">Kept in sync with the HKCU Run entry at every start (H1.3).</param>
/// <param name="PauseHotkey">Global pause/resume shortcut, e.g. "Ctrl+Shift+Alt+P" (H1.4); null or invalid uses the default.</param>
/// <param name="Theme">Window theme (H3.1).</param>
/// <param name="PaletteHotkey">Command palette shortcut (D11), e.g. "Ctrl+Shift+Alt+Space"; null or invalid uses the default.</param>
/// <param name="Window">Where the main window was when it last closed; null opens it at the default size.</param>
/// <param name="VoiceEnabled">Runs the voice worker (V0.2). Off until dictation is usable; no UI yet, edit settings.json.</param>
/// <param name="DictationKey">Key held to dictate (V0.2 H2.2): "RCtrl" (null), "LCtrl", "RShift", "F1".."F24", "Apps" or "0xVK".</param>
/// <param name="DictationHoldMs">Held this long with nothing else pressed, recording starts (ADR-0003).</param>
/// <param name="DictationMinHoldMs">Released sooner than this from the press, it was a tap: nothing is inserted.</param>
/// <param name="DictationWords">The user's words for dictation (V0.2 H2.4); null uses the default ones, empty none.</param>
/// <param name="Plugins">Plugins turned on or off by key (V0.2 H6.0); a missing one uses its default. Dictation is not here: <c>VoiceEnabled</c>.</param>
/// <param name="WordRules">«Mis reglas» (V0.2 H6.1): the user's own words to change or suggest; null means none.</param>
/// <param name="DictationEngine">Null until the user chooses: the GPU, or the CPU on a card with
/// little memory. With NVIDIA: the GPU, the GPU with the CPU as fallback (~671 MB more), or the
/// CPU only (V0.2 H4.2). Without NVIDIA the CPU is used anyway.</param>
/// <param name="DictationMicrophone">The microphone to dictate with (V0.2 H4.4); null, or unplugged, uses Windows' default.</param>
/// <param name="CheckerMoreMemory">Lets the checker's server use 768 MB for its data instead of 512 (2026-12-27).</param>
public sealed record AppSettings(
    string? ATextBackupPath = null,
    double ChimeVolume = 1.0,
    bool StartWithWindows = true,
    string? PauseHotkey = null,
    AppTheme Theme = AppTheme.System,
    bool SoundEnabled = true,
    int PrefixTimeoutMs = 600,
    IReadOnlyList<string>? ExcludedProcesses = null,
    string? PaletteHotkey = null,
    WindowPlacement? Window = null,
    bool VoiceEnabled = false,
    string? DictationKey = null,
    int DictationHoldMs = 150,
    int DictationMinHoldMs = 600,
    IReadOnlyList<string>? DictationWords = null,
    IReadOnlyDictionary<string, bool>? Plugins = null,
    IReadOnlyList<WordRule>? WordRules = null,
    DictationEngine? DictationEngine = null,
    DictationMicrophone? DictationMicrophone = null,
    bool CheckerMoreMemory = false)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Defaults when the file is missing; a corrupt file is reported, not silently replaced.</summary>
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"settings.json no es válido: {ex.Message}", ex);
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}

/// <summary>The main window's last place in physical pixels: its restored (not maximized) bounds, and whether it was maximized.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>Order matches the radio buttons in Configuración.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}
