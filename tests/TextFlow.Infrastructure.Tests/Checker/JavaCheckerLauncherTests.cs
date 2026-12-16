using System.Net;
using System.Net.Sockets;
using TextFlow.Core.Checker;
using TextFlow.Infrastructure.Checker;

namespace TextFlow.Infrastructure.Tests.Checker;

public sealed class JavaCheckerLauncherTests
{
    [Fact]
    public void Launch_WithTheirPortTaken_ThrowsPortBusy_WithoutNeedingJava()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var launcher = new JavaCheckerLauncher(CheckerFiles.In(Path.Combine(Path.GetTempPath(), "textflow-no-checker")), port);

        Assert.Throws<CheckerPortBusyException>(launcher.Launch);
    }
}
