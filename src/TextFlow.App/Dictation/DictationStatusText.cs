using System.Globalization;

namespace TextFlow.App.Dictation;

/// <summary>Dictation's state in words, the same in Configuración and in Complementos.</summary>
internal static class DictationStatusText
{
    /// <param name="keyName">As <see cref="App.DictationKeyName"/> gives it.</param>
    public static string KeyLabel(string keyName) => keyName == "RCtrl" ? "Ctrl derecho" : keyName;

    public static string Description(string keyName) =>
        $"Mantén {KeyLabel(keyName)} y habla; al soltar, se escribe donde estabas";

    public static string Progress(DictationSetupStatus status) =>
        status.Unpacking
            ? "Preparando el motor para tu GPU…"
            : status.Total > 0
                ? string.Create(CultureInfo.CurrentCulture, $"Descargando… {status.Done / 1_000_000:N0} de {status.Total / 1_000_000:N0} MB")
                : "Empezando la descarga…";

    /// <summary>Null when there is nothing to say; a download in progress has its own text (<see cref="Progress"/>).</summary>
    /// <param name="installed">The model and the GPU pack are already on disk.</param>
    public static string? Message(DictationSetupStatus status, bool installed, string keyName) => status.State switch
    {
        DictationSetupState.Off when !installed => string.Create(
            CultureInfo.CurrentCulture,
            $"Al activarlo se descarga una sola vez el modelo de voz y el motor para tu GPU (unos {DictationSetup.DownloadMegabytes:N0} MB)."),
        DictationSetupState.NeedsNvidia =>
            "El dictado necesita una tarjeta NVIDIA con un driver actualizado (CUDA 12). Este equipo no la tiene o el driver es antiguo.",
        DictationSetupState.Starting => "Iniciando…",
        DictationSetupState.Ready => $"Listo. Mantén {KeyLabel(keyName)} mientras hablas; un sonido y el orbe te dicen que ya escucha.",
        DictationSetupState.Failed => status.Error,
        _ => null,
    };
}
