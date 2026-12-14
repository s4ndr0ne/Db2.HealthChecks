using System.Data;
using System.Data.Common;
using Db2.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Db2.HealthChecks.Tests;

public class Db2HealthChecksExtensionsTests
{
    [Fact]
    public void AddDb2Check_WithConnectionString_RegistersHealthCheck()
    {
        var services = new ServiceCollection();
        var builderMock = new Mock<IHealthChecksBuilder>();
        builderMock.Setup(b => b.Services).Returns(services);

        builderMock.Object.AddDb2Check(
            name: "my-db2-check",
            connectionString: "Server=myServerAddress;Database=myDataBase;",
            tags: new[] { "critical", "database" },
            timeout: TimeSpan.FromSeconds(2),
            commandTimeoutSeconds: 1);

        builderMock.Verify(b => b.Add(It.Is<HealthCheckRegistration>(r =>
            r.Name == "my-db2-check" &&
            r.FailureStatus == HealthStatus.Unhealthy &&
            r.Tags.Contains("critical") &&
            r.Tags.Contains("database")
        )), Times.Once);
    }

    [Fact]
    public async Task AddDb2Check_WithConnectionFactory_ReturnsHealthy()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new SuccessfulDbConnection();
                options.Query = "SELECT 1 FROM SYSIBM.SYSDUMMY1";
            });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var report = await healthCheckService.CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.Equal(HealthStatus.Healthy, report.Entries["db2"].Status);
    }

    [Fact]
    public async Task AddDb2Check_WithFailingConnectionFactory_ReturnsConfiguredFailureStatus()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new FailingDbConnection();
                options.FailureStatus = HealthStatus.Degraded;
            });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var report = await healthCheckService.CheckHealthAsync();

        Assert.Equal(HealthStatus.Degraded, report.Status);
        Assert.Equal(HealthStatus.Degraded, report.Entries["db2"].Status);
    }

    [Fact]
    public void AddDb2Check_WithoutConnectionStringOrFactory_Throws()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddHealthChecks().AddDb2Check("db2", options => { }));

        Assert.Contains("ConnectionString", exception.Message);
    }

    [Fact]
    public async Task AddDb2Check_DoesNotExposeExceptionDetailsByDefault()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new FailingDbConnection();
            });

        await using var provider = services.BuildServiceProvider();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Unhealthy, report.Entries["db2"].Status);
        Assert.Null(report.Entries["db2"].Exception);
    }

    [Fact]
    public async Task AddDb2Check_AppliesQueryAndCommandTimeout()
    {
        var connection = new SuccessfulDbConnection();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => connection;
                options.Query = "SELECT 42";
                options.CommandTimeoutSeconds = 7;
            });

        await using var provider = services.BuildServiceProvider();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.Equal("SELECT 42", connection.LastCommandText);
        Assert.Equal(7, connection.LastCommandTimeout);
    }

    [Fact]
    public async Task AddDb2Check_TimesOutAndDisposesConnection()
    {
        var connection = new BlockingDbConnection();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => connection;
                options.Timeout = TimeSpan.FromMilliseconds(20);
            });

        await using var provider = services.BuildServiceProvider();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Unhealthy, report.Status);
        Assert.Contains("Timed out", report.Entries["db2"].Description);
        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public async Task AddDb2Check_PropagatesCallerCancellation()
    {
        var connection = new BlockingDbConnection();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => connection;
                options.Timeout = Timeout.InfiniteTimeSpan;
            });

        await using var provider = services.BuildServiceProvider();
        var registration = provider
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value
            .Registrations
            .Single();
        var healthCheck = registration.Factory(provider);
        using var cancellationTokenSource = new CancellationTokenSource();
        var checkTask = healthCheck.CheckHealthAsync(
            new HealthCheckContext { Registration = registration },
            cancellationTokenSource.Token);

        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => checkTask);
        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public async Task AddDb2Check_WithCacheDuration_ReusesResultWithoutNewProbe()
    {
        var factoryCalls = 0;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ =>
                {
                    factoryCalls++;
                    return new SuccessfulDbConnection();
                };
                options.CacheDuration = TimeSpan.FromMinutes(1);
            });

        await using var provider = services.BuildServiceProvider();
        var healthCheckService = provider.GetRequiredService<HealthCheckService>();

        var first = await healthCheckService.CheckHealthAsync();
        var second = await healthCheckService.CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, first.Status);
        Assert.Equal(HealthStatus.Healthy, second.Status);
        Assert.Equal(1, factoryCalls);
    }

    [Fact]
    public void AddDb2Check_WithNegativeCacheDuration_Throws()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            services.AddHealthChecks().AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new SuccessfulDbConnection();
                options.CacheDuration = TimeSpan.FromSeconds(-1);
            }));
    }

}
