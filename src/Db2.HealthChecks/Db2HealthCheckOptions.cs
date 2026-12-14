using System.Data.Common;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Db2.HealthChecks;

/// <summary>
/// Options used by the Db2 health check.
/// </summary>
public sealed class Db2HealthCheckOptions
{
    /// <summary>
    /// Default lightweight Db2 probe query.
    /// </summary>
    public const string DefaultQuery = "SELECT 1 FROM SYSIBM.SYSDUMMY1";

    /// <summary>
    /// Db2 connection string used by the default connection factory.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Query executed after the connection is opened.
    /// </summary>
    public string Query { get; set; } = DefaultQuery;

    /// <summary>
    /// Maximum duration for asynchronous connection, open, and query operations.
    /// Arbitrary synchronous code in <see cref="ConnectionFactory"/> cannot be forcibly aborted.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// DbCommand.CommandTimeout value, in seconds. Set to null to leave provider default.
    /// </summary>
    public int? CommandTimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// Failure status reported when the check fails.
    /// </summary>
    public HealthStatus FailureStatus { get; set; } = HealthStatus.Unhealthy;

    /// <summary>
    /// Tags used when registering the health check.
    /// </summary>
    public IEnumerable<string> Tags { get; set; } = new[] { "db2" };

    /// <summary>
    /// Description returned when the check succeeds.
    /// </summary>
    public string HealthyDescription { get; set; } = "DB2 connection successful.";

    /// <summary>
    /// Description returned when the check fails.
    /// </summary>
    public string UnhealthyDescription { get; set; } = "DB2 connection failed.";

    /// <summary>
    /// Include the caught exception in HealthCheckResult. Disable for endpoints where details may be exposed.
    /// </summary>
    public bool IncludeExceptionDetails { get; set; }

    /// <summary>
    /// Disposes the DbConnection after each health check. Keep true unless the factory returns an externally owned connection.
    /// </summary>
    public bool DisposeConnection { get; set; } = true;

    /// <summary>
    /// Optional connection factory. Prefer this for dependency injection, dynamic secrets, or tests.
    /// </summary>
    public Func<IServiceProvider, DbConnection>? ConnectionFactory { get; set; }

    /// <summary>
    /// Optional asynchronous connection factory. Prefer this for asynchronous secret retrieval,
    /// dependency injection, or tests. The supplied token honors the configured timeout.
    /// </summary>
    public Func<IServiceProvider, CancellationToken, Task<DbConnection>>? AsyncConnectionFactory { get; set; }

    /// <summary>
    /// Optional ADO.NET provider factory. When set, ConnectionString is still required.
    /// </summary>
    public DbProviderFactory? ProviderFactory { get; set; }

    /// <summary>
    /// ADO.NET provider invariant name used with DbProviderFactories. Default is IBM.Data.Db2.
    /// </summary>
    public string ProviderInvariantName { get; set; } = "IBM.Data.Db2";

    /// <summary>
    /// Minimum interval between real Db2 probes. When greater than <see cref="TimeSpan.Zero" />,
    /// successful and failed results are cached and reused without opening a new connection.
    /// Use this to avoid overloading Db2 when probes are frequent (for example Kubernetes
    /// readiness probes every few seconds). The cache is local to the process and to the
    /// registration; it is not shared between application replicas. Default is
    /// <see cref="TimeSpan.Zero" /> (disabled).
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.Zero;

    internal static TimeSpan MaxSupportedTimeout { get; } = TimeSpan.FromMilliseconds(uint.MaxValue - 2);

    internal Db2HealthCheckOptions CreateSnapshot()
    {
        return new Db2HealthCheckOptions
        {
            ConnectionString = ConnectionString,
            Query = Query,
            Timeout = Timeout,
            CommandTimeoutSeconds = CommandTimeoutSeconds,
            FailureStatus = FailureStatus,
            Tags = Tags?.ToArray() ?? Array.Empty<string>(),
            HealthyDescription = HealthyDescription,
            UnhealthyDescription = UnhealthyDescription,
            IncludeExceptionDetails = IncludeExceptionDetails,
            DisposeConnection = DisposeConnection,
            ConnectionFactory = ConnectionFactory,
            AsyncConnectionFactory = AsyncConnectionFactory,
            ProviderFactory = ProviderFactory,
            ProviderInvariantName = ProviderInvariantName,
            CacheDuration = CacheDuration
        };
    }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Query))
        {
            throw new ArgumentException("A Db2 health check query must be provided.", nameof(Query));
        }

        if (Timeout != System.Threading.Timeout.InfiniteTimeSpan && Timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Timeout), Timeout, "Timeout must be positive or System.Threading.Timeout.InfiniteTimeSpan.");
        }

        if (Timeout != System.Threading.Timeout.InfiniteTimeSpan && Timeout > MaxSupportedTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Timeout),
                Timeout,
                $"Timeout must not exceed {MaxSupportedTimeout} or be System.Threading.Timeout.InfiniteTimeSpan.");
        }

        if (CommandTimeoutSeconds is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(CommandTimeoutSeconds), CommandTimeoutSeconds, "Command timeout must be positive when provided.");
        }

        if (CacheDuration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CacheDuration), CacheDuration, "Cache duration must be zero (disabled) or positive.");
        }

        if (ConnectionFactory is not null && AsyncConnectionFactory is not null)
        {
            throw new InvalidOperationException(
                "Configure only one of ConnectionFactory and AsyncConnectionFactory.");
        }

        if (ConnectionFactory is null && AsyncConnectionFactory is null && string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new InvalidOperationException(
                "ConnectionString must be provided unless ConnectionFactory or AsyncConnectionFactory is configured.");
        }
    }
}
