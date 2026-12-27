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
        using var launcher = new JavaCheckerLauncher(NoChecker, port: port);

        Assert.Throws<CheckerPortBusyException>(launcher.Launch);
    }

    [Fact]
    public void MemoryLimit_FollowsTheSetting_AtEachStart()
    {
        var moreMemory = false;
        using var launcher = new JavaCheckerLauncher(NoChecker, () => moreMemory);

        Assert.Equal("-Xmx512m", MemoryLimit(launcher));
        moreMemory = true;
        Assert.Equal("-Xmx768m", MemoryLimit(launcher));
    }

    [Fact]
    public void MemoryLimit_WithoutASetting_IsTheNormalOne()
    {
        using var launcher = new JavaCheckerLauncher(NoChecker);

        Assert.Equal("-Xmx512m", MemoryLimit(launcher));
    }

    private static CheckerFiles NoChecker => CheckerFiles.In(Path.Combine(Path.GetTempPath(), "textflow-no-checker"));

    private static string MemoryLimit(JavaCheckerLauncher launcher) =>
        Assert.Single(launcher.StartInfo().ArgumentList, argument => argument.StartsWith("-Xmx", StringComparison.Ordinal));
}
