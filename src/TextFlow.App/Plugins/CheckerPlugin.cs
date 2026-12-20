using System.Globalization;
using TextFlow.App.Checker;
using TextFlow.Core.Checker;
using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>«Corrector» (V0.2 H6.3): off by default. What it does is <see cref="CheckerSetup"/>.</summary>
internal sealed class CheckerPlugin : IPlugin
{
    public const string PluginKey = "checker";

    private readonly CheckerSetup _setup;

    public CheckerPlugin(CheckerSetup setup)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _setup.Changed += () => Changed?.Invoke(); // both live as long as the app
    }

    public event Action? Changed;

    public string Key => PluginKey;

    public string Title => "Corrector";

    public string Description => "Subraya errores y sugiere tus reglas mientras escribes en el navegador, sin enviar el texto a internet";

    public string Glyph => "\uF87B"; // CheckList

    public PluginState State => new(
        _setup.Status.Wanted, Message: Message(_setup.Status), NeedsAttention: NeedsAttention(_setup.Status));

    public Task SetEnabledAsync(bool enabled) => enabled ? _setup.EnableAsync() : _setup.DisableAsync();

    private bool NeedsAttention(CheckerSetupStatus status) => status.State switch
    {
        CheckerSetupState.Off => false,
        CheckerSetupState.Downloading or CheckerSetupState.Failed => true,
        _ => _setup.Server is CheckerState.Restarting or CheckerState.PortBusy or CheckerState.Faulted
            || (_setup.Server is CheckerState.Ready && !_setup.IsUsed),
    };

    private string? Message(CheckerSetupStatus status) => status.State switch
    {
        CheckerSetupState.Off => OffMessage(),
        CheckerSetupState.Downloading when status.Done >= status.Total && status.Total > 0 => "Preparando el corrector…",
        CheckerSetupState.Downloading => string.Create(
            CultureInfo.CurrentCulture, $"Descargando… {status.Done / 1_000_000:N0} de {status.Total / 1_000_000:N0} MB"),
        CheckerSetupState.Failed => status.Error,
        _ => ServerMessage(),
    };

    private string OffMessage()
    {
        const string needs = "Necesita la extensión gratuita LanguageTool en Chrome o Firefox.";
        return _setup.Installed || CheckerSetup.DownloadMegabytes is not { } size
            ? needs
            : string.Create(CultureInfo.CurrentCulture, $"{needs} Al activarlo se descarga una sola vez (unos {size:N0} MB).");
    }

    private string ServerMessage() => _setup.Server switch
    {
        CheckerState.Ready when _setup.IsUsed => string.Create(
            CultureInfo.CurrentCulture, $"Listo: ya ha revisado texto en este equipo ({_setup.MemoryBytes / 1_000_000:N0} MB de memoria)."),
        CheckerState.Ready =>
            "En marcha, pero todavía no ha recibido texto. Si la extensión ya te corrige, lo está enviando a internet: en sus ajustes avanzados elige «Servidor local».",
        CheckerState.Restarting => "Se detuvo. Volviendo a iniciarlo…",
        CheckerState.PortBusy => "Otro programa usa el puerto 8081, el que necesita la extensión. Cuando lo cierres, el corrector arrancará solo.",
        CheckerState.Faulted => "Falló varias veces seguidas. Desactívalo y actívalo para volver a intentarlo.",
        _ => "Iniciando…",
    };
}
