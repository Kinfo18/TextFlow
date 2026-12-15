using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;

namespace TextFlow.App.Dictation;

/// <summary>
/// Design check (V0.2 H3): <c>TextFlow.exe --preview-orb[=light|dark|hold]</c> (hold: listening for 20 s, to measure) shows the dictation ORB in each state for a
/// moment on the foreground monitor and exits; its bounds go to <c>%TEMP%\textflow-orb-preview.txt</c> so a capture can
/// be cropped to the ORB alone. No hook, no microphone, no sound.
/// </summary>
internal static class OrbPreview
{
    private const string Argument = "--preview-orb";
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(1600);

    public static bool TryShow(string[] args)
    {
        var flag = args.FirstOrDefault(a => a.StartsWith(Argument, StringComparison.OrdinalIgnoreCase));
        if (flag is null)
        {
            return false;
        }

        var orb = new DictationOrb();
        orb.ApplyTheme(flag.EndsWith("dark", StringComparison.OrdinalIgnoreCase) ? AppTheme.Dark
            : flag.EndsWith("light", StringComparison.OrdinalIgnoreCase) ? AppTheme.Light
            : AppTheme.System);
        orb.Prime();

        var placement = OrbPlacement.ForForeground();
        var bounds = placement.Bounds(OrbWindow.SizeDip, OrbWindow.SizeDip, 20);
        var width = bounds.Width + (int)Math.Round(430 * placement.Scale); // the orb and room for the island beside it
        File.WriteAllText(
            Path.Combine(Path.GetTempPath(), "textflow-orb-preview.txt"),
            FormattableString.Invariant($"{bounds.X},{bounds.Y},{width},{bounds.Height}"));

        DictationOrbMessage[] states =
        [
            DictationOrbMessage.Listening,
            DictationOrbMessage.LimitNear,
            DictationOrbMessage.LimitReached,
            DictationOrbMessage.Processing,
            DictationOrbMessage.For(new DictationOutcome(DictationStatus.Inserted, null))! with { Visible = Timeout.InfiniteTimeSpan },
            DictationOrbMessage.For(new DictationOutcome(DictationStatus.Empty, null))! with { Visible = Timeout.InfiniteTimeSpan },
            DictationOrbMessage.For(new DictationOutcome(DictationStatus.Failed, null, DictationFailure.Voice, VoiceErrorCode.NoMicrophone))!
                with { Visible = Timeout.InfiniteTimeSpan },
        ];

        if (flag.Contains("hold", StringComparison.OrdinalIgnoreCase))
        {
            states = [DictationOrbMessage.Listening]; // measure: keep listening for a while
            OrbWindow.ForceAnimation = true;
        }

        var index = 0;
        orb.Show(states[0], placement);
        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = states.Length == 1 ? TimeSpan.FromSeconds(20) : Step;
        timer.Tick += (_, _) =>
        {
            if (++index < states.Length)
            {
                orb.Show(states[index], placement);
            }
            else
            {
                timer.Stop();
                Microsoft.UI.Xaml.Application.Current.Exit();
            }
        };
        timer.Start();
        return true;
    }
}
