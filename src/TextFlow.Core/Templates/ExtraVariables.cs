using System.Globalization;
using System.Text.RegularExpressions;

namespace TextFlow.Core.Templates;

/// <summary>
/// The <c>{{tf.…}}</c> variables (V0.2 H6.4): greeting by the hour, weekday, month and a date some days away. The prefix
/// is reserved, so a field such as <c>{{saludo}}</c> keeps asking the user. Always in Spanish, whatever Windows uses.
/// </summary>
public static partial class ExtraVariables
{
    public const string Prefix = "tf.";

    private const int AfternoonHour = 12;
    private const int NightHour = 19;
    private const string DateFormat = "d 'de' MMMM 'de' yyyy";

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>"+3d", "-1d", "+2w", "+1m": days, weeks or months from today.</summary>
    [GeneratedRegex(@"^(?<amount>[+-][0-9]{1,4})(?<unit>[dwm])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Offset();

    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <returns>Null when there is no such variable or its argument makes no sense: then nothing may be inserted.</returns>
    public static string? Resolve(ExtraVariableSegment variable, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return (variable.Name.ToLowerInvariant(), variable.Argument) switch
        {
            ("saludo", null) => Greeting(now.Hour),
            ("dia" or "día", null) => now.ToString("dddd", Spanish),
            ("mes", null) => now.ToString("MMMM", Spanish),
            ("fecha", var offset) => Date(offset, now),
            _ => null,
        };
    }

    private static string Greeting(int hour) => hour switch
    {
        < AfternoonHour => "Buenos días",
        < NightHour => "Buenas tardes",
        _ => "Buenas noches",
    };

    private static string? Date(string? offset, DateTimeOffset now)
    {
        if (offset is null)
        {
            return Format(now);
        }

        var match = Offset().Match(offset);
        if (!match.Success)
        {
            return null;
        }

        var amount = int.Parse(match.Groups["amount"].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return Format(match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "d" => now.AddDays(amount),
            "w" => now.AddDays(amount * 7),
            _ => now.AddMonths(amount), // 31 January + 1 month is the last day of February
        });
    }

    private static string Format(DateTimeOffset date) => date.ToString(DateFormat, Spanish);
}
