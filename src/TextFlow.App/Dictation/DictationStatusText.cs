using System.Globalization;

namespace TextFlow.App.Dictation;

/// <summary>Dictation's state in words, the same in Configuración and in Complementos.</summary>
internal static class DictationStatusText
{
    /// <summary>The CPU model alone (V0.2 H4.2), for the fallback switch's text.</summary>
    public static long CpuModelMegabytes { get; } =
        TextFlow.Infrastructure.Voice.VoiceDownloads.CpuModel.Sum(file => file.Size) / 1_000_000;

    /// <param name="keyName">As <see cref="App.DictationKeyName"/> gives it.</param>
    public static string KeyLabel(string keyName) => keyName switch
    {
        "RCtrl" => "Ctrl derecho",
        "LCtrl" => "Ctrl izquierdo",
        "RShift" => "Mayús derecha",
        "LShift" => "Mayús izquierda",
        "Apps" => "Menú",
        _ => keyName,
    };

    public static string Description(string keyName) =>
        $"Mantén {KeyLabel(keyName)} y habla; al soltar, se escribe donde estabas";

    public static string Progress(DictationSetupStatus status) =>
        status.Unpacking
            ? "Preparando el motor para tu GPU…" // only the GPU pack is unpacked
            : status.Total > 0
                ? string.Create(CultureInfo.CurrentCulture, $"Descargando… {status.Done / 1_000_000:N0} de {status.Total / 1_000_000:N0} MB")
                : "Empezando la descarga…";

    /// <summary>Null when there is nothing to say; a download in progress has its own text (<see cref="Progress"/>).</summary>
    /// <param name="setup">Null when it could not be created (startup failed): then no download is announced.</param>
    public static string? Message(DictationSetupStatus status, DictationSetup? setup, string keyName)
    {
        var cpu = setup?.RunsOnCpu ?? false;
        return status.State switch
        {
            DictationSetupState.Off when setup is { Installed: false, RunsOnCpu: true, NoNvidia: false } => string.Create(
                CultureInfo.CurrentCulture,
                $"Al activarlo se descarga una sola vez el modelo de voz para el procesador (unos {setup.DownloadMegabytes:N0} MB)."),
            DictationSetupState.Off when setup is { Installed: false } => cpu
                ? string.Create(
                    CultureInfo.CurrentCulture,
                    $"Este equipo no tiene una tarjeta NVIDIA: el dictado irá por el procesador, más lento y algo menos preciso. Al activarlo se descarga una sola vez el modelo de voz (unos {setup.DownloadMegabytes:N0} MB).")
                : string.Create(
                    CultureInfo.CurrentCulture,
                    $"Al activarlo se descarga una sola vez el modelo de voz y el motor para tu GPU (unos {setup.DownloadMegabytes:N0} MB)."),
            DictationSetupState.Starting => "Iniciando…",
            DictationSetupState.Ready when cpu =>
                $"Listo, por el procesador: más lento y algo menos preciso. Mantén {KeyLabel(keyName)} mientras hablas.",
            DictationSetupState.Ready => $"Listo. Mantén {KeyLabel(keyName)} mientras hablas; un sonido y el orbe te dicen que ya escucha.",
            DictationSetupState.Failed => status.Error,
            _ => null,
        };
    }
}
