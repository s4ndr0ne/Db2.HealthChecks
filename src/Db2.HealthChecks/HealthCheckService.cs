using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Db2.HealthChecks;

/// <summary>
/// Shared probe state for a single health check registration. A new <see cref="Db2HealthCheck"/>
/// instance is created per execution by the health check infrastructure, so caching and
/// single-flighting must live here to survive across probes. Lifetime is the application lifetime.
/// </summary>
internal sealed class Db2ProbeCache
{
    public readonly SemaphoreSlim Gate = new(1, 1);
    public HealthCheckResult? Result;
    public long Timestamp;
}

internal sealed class Db2ProbeTimeoutException : Exception
{
}

internal sealed class Db2HealthCheck : IHealthCheck
{
    private readonly Db2HealthCheckOptions _options;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<Db2HealthCheck>? _logger;
    private readonly Db2ProbeCache _cache;

    public Db2HealthCheck(
        Db2HealthCheckOptions options,
        IServiceProvider serviceProvider,
        Db2ProbeCache cache,
        ILogger<Db2HealthCheck>? logger = null)
    {
        _options = options;
        _serviceProvider = serviceProvider;
        _cache = cache;
        _logger = logger;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (_options.CacheDuration <= TimeSpan.Zero)
        {
            return await ProbeAsync(context, cancellationToken).ConfigureAwait(false);
        }

        await _cache.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetCachedResult(out var cachedResult))
            {
                _logger?.LogDebug("Db2 health check '{Name}' returning cached result.", context.Registration.Name);
                return cachedResult;
            }

            var result = await ProbeAsync(context, cancellationToken).ConfigureAwait(false);
            _cache.Result = result;
            _cache.Timestamp = Stopwatch.GetTimestamp();
            return result;
        }
        finally
        {
            _cache.Gate.Release();
        }
    }

    private bool TryGetCachedResult(out HealthCheckResult result)
    {
        if (_cache.Result is { } cachedResult && GetElapsedSince(_cache.Timestamp) < _options.CacheDuration)
        {
            result = cachedResult;
            return true;
        }

        result = default;
        return false;
    }

    private static TimeSpan GetElapsedSince(long timestamp)
    {
        var elapsed = Stopwatch.GetTimestamp() - timestamp;
        return TimeSpan.FromSeconds((double)elapsed / Stopwatch.Frequency);
    }

    private async Task<HealthCheckResult> ProbeAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        using var timeoutTokenSource = CreateTimeoutTokenSource(cancellationToken);
        var effectiveCancellationToken = timeoutTokenSource?.Token ?? cancellationToken;
        using var hardTimeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            hardTimeoutCancellation.CancelAfter(_options.Timeout);
        }

        var hardTimeoutTask = hardTimeoutCancellation.Token.CanBeCanceled
            ? Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, hardTimeoutCancellation.Token)
            : null;

        var connectionSlot = new ConnectionSlot();

        try
        {
            var connection = await WithHardTimeoutAsync(
                CreateConnectionAsync(effectiveCancellationToken, connectionSlot),
                hardTimeoutTask).ConfigureAwait(false);

            await WithHardTimeoutAsync(
                CheckConnectionAsync(connection, effectiveCancellationToken),
                hardTimeoutTask).ConfigureAwait(false);

            _logger?.LogDebug("Db2 health check '{Name}' completed successfully.", context.Registration.Name);
            return HealthCheckResult.Healthy(_options.HealthyDescription);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Db2ProbeTimeoutException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Db2ProbeTimeoutException ex)
        {
            _logger?.LogWarning(ex, "Db2 health check '{Name}' timed out after {Timeout}.", context.Registration.Name, _options.Timeout);
            return CreateTimeoutResult(ex);
        }
        catch (OperationCanceledException ex) when (
            timeoutTokenSource?.IsCancellationRequested == true && !cancellationToken.IsCancellationRequested)
        {
            _logger?.LogWarning(ex, "Db2 health check '{Name}' timed out after {Timeout}.", context.Registration.Name, _options.Timeout);
            return CreateTimeoutResult(ex);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Db2 health check '{Name}' failed.", context.Registration.Name);
            return CreateFailureResult(_options.UnhealthyDescription, ex);
        }
        finally
        {
            hardTimeoutCancellation?.Cancel();
            timeoutTokenSource?.Cancel();

            var abandonedConnection = connectionSlot.Abandon();
            if (_options.DisposeConnection && abandonedConnection is not null)
            {
                try
                {
                    await DisposeConnectionAsync(abandonedConnection).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Db2 health check '{Name}' failed to dispose the connection.", context.Registration.Name);
                }
            }
        }
    }

    private async Task<DbConnection> CreateConnectionAsync(
        CancellationToken cancellationToken,
        ConnectionSlot connectionSlot)
    {
        DbConnection? connection;

        if (_options.AsyncConnectionFactory is not null)
        {
            connection = await _options.AsyncConnectionFactory(_serviceProvider, cancellationToken).ConfigureAwait(false);
        }
        else if (_options.ConnectionFactory is not null)
        {
            connection = _options.ConnectionFactory(_serviceProvider);
        }
        else
        {
            connection = DefaultDb2ConnectionFactory.CreateConnection(_options);
        }

        if (connection is null)
        {
            throw new InvalidOperationException("The Db2 connection factory returned null.");
        }

        // The probe may have timed out while an asynchronous factory was still running.
        // If so, this connection has no owner and must be disposed here.
        if (connectionSlot.TrySet(connection) && _options.DisposeConnection)
        {
            try
            {
                await DisposeConnectionAsync(connection).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Db2 health check failed to dispose a late connection.");
            }
        }

        return connection;
    }

    private async Task CheckConnectionAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

#if NETSTANDARD2_0
        using var command = connection.CreateCommand();
#else
        await using var command = connection.CreateCommand();
#endif
        command.CommandText = _options.Query;

        if (_options.CommandTimeoutSeconds.HasValue)
        {
            command.CommandTimeout = _options.CommandTimeoutSeconds.Value;
        }

        await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> WithHardTimeoutAsync<T>(Task<T> operation, Task? hardTimeoutTask)
    {
        if (hardTimeoutTask is null)
        {
            return await operation.ConfigureAwait(false);
        }

        var completedTask = await Task.WhenAny(operation, hardTimeoutTask).ConfigureAwait(false);
        if (!ReferenceEquals(completedTask, operation))
        {
            ObserveLateCompletion(operation);
            throw new Db2ProbeTimeoutException();
        }

        return await operation.ConfigureAwait(false);
    }

    private static async Task WithHardTimeoutAsync(Task operation, Task? hardTimeoutTask)
    {
        if (hardTimeoutTask is null)
        {
            await operation.ConfigureAwait(false);
            return;
        }

        var completedTask = await Task.WhenAny(operation, hardTimeoutTask).ConfigureAwait(false);
        if (!ReferenceEquals(completedTask, operation))
        {
            ObserveLateCompletion(operation);
            throw new Db2ProbeTimeoutException();
        }

        await operation.ConfigureAwait(false);
    }

    private static void ObserveLateCompletion(Task task)
    {
        _ = task.ContinueWith(
            static completedTask => _ = completedTask.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private HealthCheckResult CreateTimeoutResult(Exception exception)
    {
        return CreateFailureResult(
            $"{_options.UnhealthyDescription} Timed out after {_options.Timeout}.",
            exception);
    }

    private HealthCheckResult CreateFailureResult(string description, Exception exception)
    {
        return new HealthCheckResult(
            _options.FailureStatus,
            description,
            _options.IncludeExceptionDetails ? exception : null);
    }

    private static Task DisposeConnectionAsync(DbConnection connection)
    {
#if NETSTANDARD2_0
        connection.Dispose();
        return Task.CompletedTask;
#else
        return connection.DisposeAsync().AsTask();
#endif
    }

    private CancellationTokenSource? CreateTimeoutTokenSource(CancellationToken cancellationToken)
    {
        if (_options.Timeout == System.Threading.Timeout.InfiniteTimeSpan)
        {
            return null;
        }

        var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutTokenSource.CancelAfter(_options.Timeout);
        return timeoutTokenSource;
    }

    private sealed class ConnectionSlot
    {
        private readonly object _sync = new();
        private DbConnection? _connection;
        private bool _abandoned;

        public bool TrySet(DbConnection connection)
        {
            lock (_sync)
            {
                if (!_abandoned)
                {
                    _connection = connection;
                    return false;
                }

                return true;
            }
        }

        public DbConnection? Abandon()
        {
            lock (_sync)
            {
                _abandoned = true;
                var connection = _connection;
                _connection = null;
                return connection;
            }
        }
    }
}
