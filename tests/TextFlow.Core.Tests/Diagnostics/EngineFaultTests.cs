using System.Text.Json;
using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Tests.Diagnostics;

/// <summary>A fault says where it happened (code names, HRESULT) and never what the user wrote (ADR-0006).</summary>
public class EngineFaultTests
{
    private const string Secret = "texto privado del usuario";
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void From_KeepsTypeHResultAndTheMethodThatRecordedIt()
    {
        var fault = EngineFault.From(T0, new ArgumentException(Secret));

        Assert.Equal(T0, fault.At);
        Assert.Equal("ArgumentException", fault.ExceptionType);
        Assert.Equal(unchecked((int)0x80070057), fault.HResult);
        Assert.Equal(nameof(From_KeepsTypeHResultAndTheMethodThatRecordedIt), fault.Site);
        Assert.Equal("", fault.Stack); // never thrown, like the ones WinUI hands over
    }

    [Fact]
    public void From_ListsTheThrowingMethodsInnermostFirst()
    {
        var fault = EngineFault.From(T0, Catch(Outer));

        Assert.StartsWith("EngineFaultTests.Thrower < EngineFaultTests.Outer", fault.Stack, StringComparison.Ordinal);
    }

    [Fact]
    public async Task From_NamesAsyncMethodsAndLambdasAsInTheSource()
    {
        var fault = EngineFault.From(T0, await Assert.ThrowsAsync<InvalidOperationException>(AsyncOuter));
        Func<int> lambda = () => throw new InvalidOperationException(Secret);
        var fromLambda = EngineFault.From(T0, Catch(() => lambda()));

        Assert.Contains("EngineFaultTests.AsyncOuter", fault.Stack, StringComparison.Ordinal);
        Assert.StartsWith($"EngineFaultTests.{nameof(From_NamesAsyncMethodsAndLambdasAsInTheSource)}", fromLambda.Stack, StringComparison.Ordinal);
        Assert.DoesNotContain("MoveNext", fault.Stack, StringComparison.Ordinal);
    }

    [Fact]
    public void From_KeepsTheTypesOfInnerExceptions()
    {
        var fault = EngineFault.From(T0, new InvalidOperationException(Secret, new IOException(Secret, new TimeoutException(Secret))));

        Assert.Equal("IOException < TimeoutException", fault.InnerTypes);
    }

    [Fact]
    public void From_NeverKeepsMessagesDataOrFileNames()
    {
        var thrown = Catch(() => throw new FileNotFoundException(Secret, Secret, new FormatException(Secret)) { Source = Secret, HelpLink = Secret });
        thrown.Data[Secret] = Secret;

        var json = JsonSerializer.Serialize(EngineFault.From(T0, thrown));

        Assert.DoesNotContain("privado", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void From_CapsTheStack()
    {
        var fault = EngineFault.From(T0, Catch(() => Recurse(100)));

        Assert.Equal(EngineFault.MaxFrames, fault.Stack.Split(" < ").Length);
    }

    private static Exception Catch(Action action) => Record.Exception(action)!;

    private static void Outer() => Thrower();

    private static void Thrower() => throw new InvalidOperationException(Secret);

    private static async Task AsyncOuter()
    {
        await Task.Yield();
        Thrower();
    }

    private static int Recurse(int depth) => depth == 0 ? throw new InvalidOperationException(Secret) : Recurse(depth - 1) + 1;
}
