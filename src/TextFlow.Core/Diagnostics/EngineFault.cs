using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TextFlow.Core.Diagnostics;

/// <summary>
/// An event failed and was skipped; the engine keeps running. Says what failed and where, in names from the code only:
/// an exception's message may quote user content, so it is never kept (ADR-0006). Build it with <see cref="From"/>.
/// </summary>
/// <param name="HResult">Tells apart WinUI and COM errors, which often arrive with no stack at all.</param>
/// <param name="Site">Method that caught it.</param>
/// <param name="Stack">Where it was thrown and TextFlow's own methods on the way, innermost first.</param>
/// <param name="InnerTypes">Types of the inner exceptions, outermost first.</param>
public sealed record EngineFault(
    DateTimeOffset At,
    [property: SafeToLog] string ExceptionType,
    int HResult = 0,
    [property: SafeToLog] string Site = "",
    [property: SafeToLog] string Stack = "",
    [property: SafeToLog] string InnerTypes = "") : DiagnosticEvent(At)
{
    public const int MaxFrames = 8;

    private const int MaxInnerTypes = 4;
    private const string Separator = " < ";
    private const string OwnNamespace = "TextFlow";

    public static EngineFault From(DateTimeOffset at, Exception exception, [CallerMemberName] string site = "")
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new EngineFault(at, exception.GetType().Name, exception.HResult, site, StackOf(exception), InnerTypesOf(exception));
    }

    private static string StackOf(Exception exception)
    {
        var methods = new StackTrace(exception, fNeedFileInfo: false).GetFrames()
            .Select(frame => frame.GetMethod())
            .OfType<MethodBase>()
            .Where((method, index) => index == 0 || IsOwn(method))
            .Select(NameOf)
            .Take(MaxFrames);
        return string.Join(Separator, methods);
    }

    private static string InnerTypesOf(Exception exception)
    {
        var types = new List<string>();
        for (var inner = exception.InnerException; inner is not null && types.Count < MaxInnerTypes; inner = inner.InnerException)
        {
            types.Add(inner.GetType().Name);
        }

        return string.Join(Separator, types);
    }

    private static bool IsOwn(MethodBase method) =>
        method.DeclaringType?.Namespace?.StartsWith(OwnNamespace, StringComparison.Ordinal) == true;

    /// <summary>
    /// "Type.Method" as in the source: async methods, lambdas and local functions live in generated types and methods
    /// called <c>&lt;Method&gt;…</c>.
    /// </summary>
    private static string NameOf(MethodBase method)
    {
        var name = SourceName(method.Name);
        var type = method.DeclaringType;
        while (type is { DeclaringType: { } outer } && type.Name.StartsWith('<'))
        {
            name = SourceName(type.Name) is { Length: > 0 } generatedFrom ? generatedFrom : name;
            type = outer;
        }

        return type is null ? name : $"{type.Name}.{name}";
    }

    private static string SourceName(string name)
    {
        // An async lambda nests them: <<Method>b__0>d
        var start = name.LastIndexOf('<') + 1;
        var end = name.IndexOf('>', start);
        return start > 0 && end >= 0 ? name[start..end] : name;
    }
}
