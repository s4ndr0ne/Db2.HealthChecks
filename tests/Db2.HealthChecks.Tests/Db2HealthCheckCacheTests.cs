using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Db2.HealthChecks.Tests;

public class Db2HealthCheckCacheTests
{
    [Fact]
    public async Task CacheDuration_CachesFailedResults()
    {
        var factoryCalls = 0;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check("db2", options =>
        {
            options.ConnectionFactory = _ =>
            {
                factoryCalls++;
                return new FailingDbConnection();
            };
            options.CacheDuration = TimeSpan.FromMinutes(1);
        });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var first = await healthCheckService.CheckHealthAsync();
        var second = await healthCheckService.CheckHealthAsync();

        Assert.Equal(HealthStatus.Unhealthy, first.Status);
        Assert.Equal(HealthStatus.Unhealthy, second.Status);
        Assert.Equal(1, factoryCalls);
    }

    [Fact]
    public async Task CacheDuration_ExpiredResultTriggersNewProbe()
    {
        var factoryCalls = 0;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check("db2", options =>
        {
            options.ConnectionFactory = _ =>
            {
                factoryCalls++;
                return new SuccessfulDbConnection();
            };
            options.CacheDuration = TimeSpan.FromMilliseconds(40);
        });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var first = await healthCheckService.CheckHealthAsync();
        await Task.Delay(100);
        var second = await healthCheckService.CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, first.Status);
        Assert.Equal(HealthStatus.Healthy, second.Status);
        Assert.Equal(2, factoryCalls);
    }

    [Fact]
    public async Task CacheDuration_ConcurrentCallsShareSingleProbe()
    {
        var factoryCalls = 0;
        var probeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new SuccessfulDbConnection
        {
            OpenAsyncOverride = async _ =>
            {
                probeStarted.TrySetResult();
                await releaseProbe.Task;
            }
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check("db2", options =>
        {
            options.ConnectionFactory = _ =>
            {
                Interlocked.Increment(ref factoryCalls);
                return connection;
            };
            options.CacheDuration = TimeSpan.FromMinutes(1);
        });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var firstProbe = healthCheckService.CheckHealthAsync();
        await probeStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var waitingProbes = Enumerable.Range(0, 8)
            .Select(_ => healthCheckService.CheckHealthAsync())
            .ToArray();

        releaseProbe.SetResult();
        var reports = await Task.WhenAll(waitingProbes.Append(firstProbe));

        Assert.All(reports, report => Assert.Equal(HealthStatus.Healthy, report.Status));
        Assert.Equal(1, factoryCalls);
    }
}
