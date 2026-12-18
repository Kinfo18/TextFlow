using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;

namespace TextFlow.App.Pages;

/// <summary>Diagnóstico › Dictado (V0.2 H5.2).</summary>
public sealed partial class DiagnosticsPage
{
    /// <summary>V0.2 "listo" criteria (plan §Criterios): the text is in this soon after the release (p50, warm model).</summary>
    private const double DictationTargetMs = 2000;

    private static readonly Dictionary<DictationStatus, string> DictationNames = new()
    {
        [DictationStatus.Empty] = "No se oyó nada",
        [DictationStatus.NoTarget] = "Sin campo de texto",
        [DictationStatus.NotAllowed] = "App excluida o contraseña",
        [DictationStatus.TargetLost] = "Cambiaste de campo",
        [DictationStatus.Doubtful] = "Dudosos, para que los revises",
        [DictationStatus.Failed] = "Fallidos",
    };

    private static readonly Dictionary<string, string> RuntimeNames = new(StringComparer.Ordinal)
    {
        [VoiceRuntimes.Cuda12] = "Con la tarjeta gráfica",
        [VoiceRuntimes.ParakeetCpu] = "Con el procesador",
    };

    private void ShowDictation(DictationSummary summary)
    {
        Fill(DictationLines, summary.Phrases == 0
            ? [Line("Sin dictados este día", string.Empty)]
            :
            [
                Line("Dictados", Count(summary.Phrases)),
                Line("Escritos", Count(summary.Inserted)),
                .. summary.NotInserted.OrderByDescending(n => n.Value).Select(n => Line(
                    $"  {DictationNames[n.Key]}", Count(n.Value), n.Key == DictationStatus.Failed ? "CautionTextBrush" : null)),
                .. summary.TooQuiet > 0
                    ? [Line("  Voz demasiado baja: sube el micrófono", Count(summary.TooQuiet), "CautionTextBrush")]
                    : Array.Empty<Microsoft.UI.Xaml.UIElement>(),
            ]);

        Fill(DictationEngineLines,
        [
            Line($"Espera típica al soltar (objetivo < {DictationTargetMs / 1000:0} s)", Ms(summary.MedianMs),
                summary.MedianMs is > DictationTargetMs ? "CautionTextBrush" : null),
            Line("Lentos (95 %)", Ms(summary.P95Ms)),
            .. summary.Runtimes.OrderByDescending(r => r.Value)
                .Select(r => Line(RuntimeNames.GetValueOrDefault(r.Key, r.Key), Count(r.Value))),
            Line("Cargas del modelo", Count(summary.ColdStarts)),
            Line("Lo que tarda en cargar", Ms(summary.LoadMs)),
            Line("Fallos del motor de voz", Count(summary.VoiceFaults),
                summary.VoiceFaults == 0 ? "SystemFillColorSuccessBrush" : "CautionTextBrush"),
        ]);
    }
}
