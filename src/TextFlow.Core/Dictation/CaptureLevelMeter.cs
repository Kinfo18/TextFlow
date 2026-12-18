using TextFlow.Core.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>
/// The live microphone level of the orb (V0.2 H3.2): asks for it every <see cref="Interval"/> between
/// <see cref="Start"/> and <see cref="Stop"/>. Decoration: whatever goes wrong only ends the metering, never the phrase.
/// </summary>
/// <param name="read">Loudest sample since the last call, 0–1.</param>
/// <param name="show">Any thread. How much the orb should move, 0–1; null when the level is not known any more.</param>
public sealed class CaptureLevelMeter(
    Func<CancellationToken, Task<double>> read, Action<float?> show, TimeProvider? time = null) : IDisposable
{
    /// <summary>15 a second: follows syllables.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(66);

    // On a logarithmic scale, as the ear hears: room noise stays still, a normal voice moves the orb well.
    private const double QuietDb = -40; // 0.01, the peak under which a phrase counts as silence
    private const double LoudDb = -10;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private CancellationTokenSource? _running;

    /// <summary>Returns at once; a metering already running is replaced.</summary>
    public void Start()
    {
        var running = new CancellationTokenSource();
        Interlocked.Exchange(ref _running, running)?.Cancel();
        _ = Task.Run(() => RunAsync(running.Token));
    }

    public void Stop() => Interlocked.Exchange(ref _running, null)?.Cancel();

    public void Dispose() => Stop();

    /// <summary>How much a peak (0–1) should move the orb, 0–1.</summary>
    public static float ToMotion(double peak) =>
        peak <= 0 ? 0 : (float)Math.Clamp(((20 * Math.Log10(peak)) - QuietDb) / (LoudDb - QuietDb), 0, 1);

    private async Task RunAsync(CancellationToken stop)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval, _time);
            do
            {
                var peak = await read(stop).ConfigureAwait(false);
                if (stop.IsCancellationRequested)
                {
                    return;
                }

                show(ToMotion(peak));
            }
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception ex) when (ex is VoiceRequestException or VoiceWorkerUnavailableException or TimeoutException
            or InvalidDataException)
        {
            if (!stop.IsCancellationRequested)
            {
                show(null); // the worker went away; the phrase itself reports it
            }
        }
    }
}
