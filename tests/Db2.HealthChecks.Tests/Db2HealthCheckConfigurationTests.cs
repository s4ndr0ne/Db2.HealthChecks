using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Db2.HealthChecks.Tests;

public class Db2HealthCheckConfigurationTests
{
    [Fact]
    public async Task AddDb2Check_SnapshotsOptionsAndTagsAtRegistration()
    {
        var tags = new[] { "original" };
        Db2HealthCheckOptions? capturedOptions = null;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check("db2", options =>
        {
            capturedOptions = options;
            options.ConnectionFactory = _ => new SuccessfulDbConnection();
            options.HealthyDescription = "original-description";
            options.Tags = tags;
        });

        capturedOptions!.ConnectionFactory = _ => new FailingDbConnection();
        capturedOptions.HealthyDescription = "mutated-description";
        capturedOptions.FailureStatus = HealthStatus.Degraded;
        tags[0] = "mutated";

        await using var provider = services.BuildServiceProvider();
        var registration = provider
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value
            .Registrations
            .Single();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Contains("original", registration.Tags);
        Assert.DoesNotContain("mutated", registration.Tags);
        Assert.Equal(HealthStatus.Healthy, report.Entries["db2"].Status);
        Assert.Equal("original-description", report.Entries["db2"].Description);
        Assert.Equal(HealthStatus.Unhealthy, registration.FailureStatus);
    }

    [Fact]
    public async Task AddDb2Check_WithExceptionDetailsEnabled_IncludesException()
    {
        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.ConnectionFactory = _ => new FailingDbConnection();
            options.IncludeExceptionDetails = true;
        });

        var exception = Assert.IsType<InvalidOperationException>(report.Entries["db2"].Exception);
        Assert.Equal("Cannot connect.", exception.Message);
    }

    [Fact]
    public async Task AddDb2Check_WithDisposeConnectionDisabled_LeavesConnectionOpen()
    {
        var connection = new SuccessfulDbConnection();

        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.ConnectionFactory = _ => connection;
            options.DisposeConnection = false;
        });

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.False(connection.WasDisposed);
    }
}
