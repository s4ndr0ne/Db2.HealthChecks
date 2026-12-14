using System.Reflection;
using System.Runtime.Versioning;
using Db2.HealthChecks;

namespace Db2.HealthChecks.NetStandard.Tests;

public class NetStandardAssetTests
{
    [Fact]
    public void Library_IsLoadedFromNetStandard20Asset()
    {
        var targetFramework = typeof(Db2HealthCheckOptions).Assembly
            .GetCustomAttribute<TargetFrameworkAttribute>();

        Assert.NotNull(targetFramework);
        Assert.Equal(".NETStandard,Version=v2.0", targetFramework.FrameworkName);
    }
}
