using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Db2.HealthChecks.Tests;

internal static class HealthCheckTestRunner
{
    public static async Task<HealthReport> RunAsync(
        Action<Db2HealthCheckOptions> configureOptions,
        string name = "db2")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check(name, configureOptions);

        await using var provider = services.BuildServiceProvider();
        return await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
    }
}
