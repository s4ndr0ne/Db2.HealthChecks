using Db2.HealthChecks;

namespace Db2.HealthChecks.Tests;

public class ProviderSmokeTests
{
    private static readonly string[] ProviderAssemblyFiles =
    {
        "IBM.Data.Db2.dll",
        "IBM.Data.DB2.dll",
        "IBM.Data.DB2.Core.dll"
    };

    [Fact]
    public void DefaultFactory_CreatesConnectionFromInstalledDb2Provider()
    {
        var providerAssemblyExists = ProviderAssemblyFiles.Any(fileName =>
            File.Exists(Path.Combine(AppContext.BaseDirectory, fileName)));

        Assert.SkipUnless(
            providerAssemblyExists,
            "The IBM Db2 provider package does not provide an assembly for this target framework.");

        const string connectionString = "Server=localhost:50000;Database=TEST;UID=test;PWD=test;";
        var options = new Db2HealthCheckOptions
        {
            ConnectionString = connectionString,
            ProviderInvariantName = "Db2.HealthChecks.Tests.Missing." + Guid.NewGuid().ToString("N")
        };

        using var connection = DefaultDb2ConnectionFactory.CreateConnection(options);

        Assert.Equal(connectionString, connection.ConnectionString);
    }
}
