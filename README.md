# Db2.HealthChecks

[![.NET CI](https://github.com/s4ndr0ne/Db2.HealthChecks/actions/workflows/dotnet.yml/badge.svg)](https://github.com/s4ndr0ne/Db2.HealthChecks/actions/workflows/dotnet.yml)
[![CodeQL](https://github.com/s4ndr0ne/Db2.HealthChecks/actions/workflows/codeql.yml/badge.svg)](https://github.com/s4ndr0ne/Db2.HealthChecks/actions/workflows/codeql.yml)
[![NuGet](https://img.shields.io/nuget/v/s4ndr0ne.Db2.HealthChecks.svg)](https://www.nuget.org/packages/s4ndr0ne.Db2.HealthChecks)
[![NuGet downloads](https://img.shields.io/nuget/dt/s4ndr0ne.Db2.HealthChecks.svg)](https://www.nuget.org/packages/s4ndr0ne.Db2.HealthChecks)
[![License: MIT](https://img.shields.io/github/license/s4ndr0ne/Db2.HealthChecks.svg)](LICENSE)

**Db2.HealthChecks** integrates IBM Db2 probes with `Microsoft.Extensions.Diagnostics.HealthChecks`.

The package is designed to be portable and enterprise-friendly: it does not hard-code an OS-specific IBM driver dependency. Instead, it creates connections through an explicit connection factory, an ADO.NET `DbProviderFactory`, or the IBM Db2 provider loaded by the consuming application.

## Features

- ASP.NET Core / Worker Service health check integration.
- Default lightweight Db2 query: `SELECT 1 FROM SYSIBM.SYSDUMMY1`.
- Custom probe query support.
- Configurable timeout and command timeout, with a hard timeout guard for asynchronous probes.
- Optional per-process result caching with single-flight execution.
- Connection-string, `DbProviderFactory`, synchronous factory, or asynchronous factory setup.
- Logging through `Microsoft.Extensions.Logging` when logging is registered.
- Multi-target package: `netstandard2.0`, `net8.0`, and `net10.0`.
- SourceLink and deterministic build metadata for NuGet consumers.

## Supported platforms

The library itself is OS-independent. The actual runtime support depends on the IBM Db2 ADO.NET provider used by your application.

Typical provider packages:

| OS | Provider package |
| --- | --- |
| Windows | `Net.IBM.Data.Db2` |
| Linux | `Net.IBM.Data.Db2-lnx` |

> Note: the IBM provider must be installed by the consuming application. This avoids producing NuGet packages whose dependencies change depending on the OS used to pack the library. Verify that the selected provider package contains an asset compatible with your application's target framework.

### Linux native dependencies

When using `Net.IBM.Data.Db2-lnx`, the IBM native client also needs Linux shared libraries available at runtime. On Debian/Ubuntu-24-based images this typically means:

```bash
apt-get update && apt-get install -y libxml2 libaio1t64
```

The IBM package copies `clidriver` next to your build output. If `libdb2.so` is not found, ensure the `clidriver/lib` directory is visible to the process, for example via `LD_LIBRARY_PATH` in containerized workloads.

## Basic usage

Install this package and the appropriate IBM provider package for your deployment OS.

```csharp
builder.Services.AddHealthChecks()
    .AddDb2Check(
        name: "db2",
        connectionString: builder.Configuration.GetConnectionString("Db2")!,
        tags: new[] { "db", "db2", "ready" },
        timeout: TimeSpan.FromSeconds(5),
        commandTimeoutSeconds: 3);
```

## Advanced usage

Use the options overload for enterprise scenarios such as dynamic secrets, Key Vault integration, custom connection creation, or non-default failure status.

```csharp
builder.Services.AddHealthChecks()
    .AddDb2Check("db2", options =>
    {
        options.ConnectionString = builder.Configuration.GetConnectionString("Db2")!;
        options.Query = "SELECT 1 FROM SYSIBM.SYSDUMMY1";
        options.Timeout = TimeSpan.FromSeconds(5);
        options.CommandTimeoutSeconds = 3;
        options.FailureStatus = HealthStatus.Degraded;
        options.Tags = new[] { "db", "db2", "critical" };
    });
```

### Custom connection factory

```csharp
builder.Services.AddHealthChecks()
    .AddDb2Check("db2", options =>
    {
        options.ConnectionFactory = serviceProvider =>
        {
            var connectionString = serviceProvider
                .GetRequiredService<IConfiguration>()
                .GetConnectionString("Db2")!;

            // Requires the IBM provider package in the consuming application.
            return new IBM.Data.Db2.DB2Connection(connectionString);
        };
    });
```

### Asynchronous connection factory

Use `AsyncConnectionFactory` when retrieving credentials or creating the connection requires asynchronous I/O. The factory receives the health check's cancellation token.

```csharp
builder.Services.AddHealthChecks()
    .AddDb2Check("db2", options =>
    {
        options.AsyncConnectionFactory = async (serviceProvider, cancellationToken) =>
        {
            var connectionString = await GetConnectionStringAsync(cancellationToken);
            return new IBM.Data.Db2.DB2Connection(connectionString);
        };
    });
```

Configure either `ConnectionFactory` or `AsyncConnectionFactory`, not both.

### Provider factory

```csharp
builder.Services.AddHealthChecks()
    .AddDb2Check("db2", options =>
    {
        options.ProviderFactory = IBM.Data.Db2.DB2Factory.Instance;
        options.ConnectionString = builder.Configuration.GetConnectionString("Db2")!;
    });
```

## Probe caching

For frequently polled endpoints, `CacheDuration` can reduce load on Db2:

```csharp
options.CacheDuration = TimeSpan.FromSeconds(5);
```

Both healthy and failed results are cached. The cache is local to the current process and registration; it is not shared between application replicas. Concurrent probes for the same registration are coalesced so only one probe executes at a time.

## Timeout behavior

`Timeout` applies a cooperative cancellation deadline and a hard timeout guard to asynchronous connection creation, opening, and query execution. A synchronous `ConnectionFactory` is arbitrary user code and cannot be forcibly aborted; move blocking or remote work to `AsyncConnectionFactory` when it must observe the deadline. Connections are disposed after each probe by default, including timed-out probes.

## Kubernetes / production endpoints

Recommended pattern:

- `/health/live`: process liveness only, no database dependency.
- `/health/ready`: includes Db2 readiness check, internal/private endpoint.

Example:

```csharp
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});
```

Avoid exposing detailed health check output publicly. If needed, set:

```csharp
options.IncludeExceptionDetails = false;
```

## Compatibility notes

- `netstandard2.0` target: supports factory/reflection-based connection creation. `DbProviderFactories.GetFactory` is only used on targets where it is available.
- `net8.0` and `net10.0` targets: support `DbProviderFactories.GetFactory` with `ProviderInvariantName` as well as explicit factories.
- A `DbConnection` returned by `ConnectionFactory` or `AsyncConnectionFactory` is disposed after every check by default. Set `DisposeConnection = false` only when returning an externally owned connection.
- `IncludeExceptionDetails` defaults to `false`; enable it only on protected diagnostics endpoints.

The library deliberately does not bundle an IBM Db2 driver. Install the provider selected by the
consuming application, such as `Net.IBM.Data.Db2` on Windows or `Net.IBM.Data.Db2-lnx` on Linux.
The provider can be registered with `DbProviderFactories`, supplied through `ProviderFactory`, or
used by a custom `ConnectionFactory`. This keeps IBM driver versions, native dependencies, and
licensing under application control.

## Development

```bash
dotnet restore
dotnet build
dotnet test
dotnet pack src/Db2.HealthChecks/Db2.HealthChecks.csproj -c Release -o artifacts
pwsh ./eng/Validate-Package.ps1 -RepositoryRoot $PWD -ArtifactsDirectory "$PWD/artifacts"
```

The main test project runs on .NET 8 and .NET 10. A second test project executes the shared unit tests against the `netstandard2.0` library asset, so the conditional `netstandard2.0` implementation is exercised at runtime as well as compiled. The console sample is under `samples/Db2.HealthChecks.Console`.

## Security

Do not log or expose Db2 connection strings. See `SECURITY.md` for vulnerability reporting.
