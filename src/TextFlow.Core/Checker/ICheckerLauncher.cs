namespace TextFlow.Core.Checker;

/// <summary>Starts the checker's server process (V0.2 H6.3).</summary>
public interface ICheckerLauncher
{
    /// <exception cref="CheckerPortBusyException">Another program listens on the port.</exception>
    ICheckerProcess Launch();
}

/// <summary>A running checker server.</summary>
public interface ICheckerProcess : IDisposable
{
    /// <summary>Ends when the process does; never fails.</summary>
    Task Exited { get; }

    /// <summary>Null until <see cref="Exited"/> ends, or when it cannot be known.</summary>
    int? ExitCode { get; }

    /// <summary>Ends when somebody first asks it to check a text; stays pending if nobody does.</summary>
    Task Used { get; }

    /// <summary>Memory in use, in bytes; 0 when it is gone.</summary>
    long MemoryBytes { get; }

    /// <summary>Whether it answers requests. False when it does not, or not in time.</summary>
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken);

    void Kill();
}

/// <summary>The port the browser extension uses belongs to another program.</summary>
public sealed class CheckerPortBusyException : IOException
{
    public CheckerPortBusyException()
        : base("The checker's port is in use.")
    {
    }

    public CheckerPortBusyException(string message)
        : base(message)
    {
    }

    public CheckerPortBusyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
