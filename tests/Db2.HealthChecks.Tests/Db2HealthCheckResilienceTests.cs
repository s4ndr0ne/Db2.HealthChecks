using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Db2.HealthChecks.Tests;

public class Db2HealthCheckResilienceTests
{
    [Fact]
    public async Task ProviderCancellation_IsNotReportedAsTimeout()
    {
        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.ConnectionFactory = _ => new ProviderCancellingDbConnection();
            options.IncludeExceptionDetails = true;
        });

        var entry = report.Entries["db2"];
        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.DoesNotContain("Timed out", entry.Description);
        Assert.IsType<OperationCanceledException>(entry.Exception);
    }

    [Fact]
    public async Task OperationIgnoringCancellation_IsBoundedByHardTimeout()
    {
        var connection = new CancellationIgnoringDbConnection();
        var stopwatch = Stopwatch.StartNew();

        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.ConnectionFactory = _ => connection;
            options.Timeout = TimeSpan.FromMilliseconds(50);
        });

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"Probe took {stopwatch.Elapsed}.");
        Assert.Equal(HealthStatus.Unhealthy, report.Status);
        Assert.Contains("Timed out", report.Entries["db2"].Description);
        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public async Task DisposeFailure_DoesNotReplaceSuccessfulResult()
    {
        var connection = new SuccessfulDbConnection
        {
            DisposeException = new InvalidOperationException("Dispose failed.")
        };

        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.ConnectionFactory = _ => connection;
        });

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public async Task OperationIgnoringCancellation_PropagatesCallerCancellationPromptly()
    {
        var connection = new CancellationIgnoringDbConnection();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks().AddDb2Check("db2", options =>
        {
            options.ConnectionFactory = _ => connection;
            options.Timeout = Timeout.InfiniteTimeSpan;
        });

        await using var provider = services.BuildServiceProvider();
        var registration = provider
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>()
            .Value
            .Registrations
            .Single();
        var healthCheck = registration.Factory(provider);
        using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            healthCheck.CheckHealthAsync(
                new HealthCheckContext { Registration = registration },
                cancellationTokenSource.Token));

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"Cancellation took {stopwatch.Elapsed}.");
        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public async Task AsyncConnectionFactory_ReceivesCancellationToken()
    {
        var connection = new SuccessfulDbConnection();
        var cancellationToken = CancellationToken.None;

        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.AsyncConnectionFactory = (_, token) =>
            {
                cancellationToken = token;
                return Task.FromResult<System.Data.Common.DbConnection>(connection);
            };
        });

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.True(cancellationToken.CanBeCanceled);
        Assert.Equal(1, connection.ExecuteScalarCount);
    }

    [Fact]
    public async Task AsyncConnectionFactory_LateConnectionIsDisposedAfterTimeout()
    {
        var connection = new SuccessfulDbConnection();
        var connectionSource = new TaskCompletionSource<System.Data.Common.DbConnection>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var report = await HealthCheckTestRunner.RunAsync(options =>
        {
            options.AsyncConnectionFactory = (_, _) => connectionSource.Task;
            options.Timeout = TimeSpan.FromMilliseconds(30);
        });

        Assert.Contains("Timed out", report.Entries["db2"].Description);

        connectionSource.SetResult(connection);
        await connection.DisposedTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(connection.WasDisposed);
    }

    [Fact]
    public void AddDb2Check_WithBothFactories_Throws()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();

        Assert.Throws<InvalidOperationException>(() =>
            services.AddHealthChecks().AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new SuccessfulDbConnection();
                options.AsyncConnectionFactory = (_, _) =>
                    Task.FromResult<System.Data.Common.DbConnection>(new SuccessfulDbConnection());
            }));
    }

    [Fact]
    public void AddDb2Check_WithTimeoutAboveSupportedMaximum_Throws()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            services.AddHealthChecks().AddDb2Check("db2", options =>
            {
                options.ConnectionFactory = _ => new SuccessfulDbConnection();
                options.Timeout = TimeSpan.FromDays(50);
            }));
    }
}
