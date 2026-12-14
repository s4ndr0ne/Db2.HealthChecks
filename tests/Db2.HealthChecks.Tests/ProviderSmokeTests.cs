using Db2.HealthChecks;

namespace Db2.HealthChecks.Tests;

public class ProviderSmokeTests
{
    [Fact]
    public void DefaultFactory_CreatesConnectionFromInstalledDb2Provider()
    {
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
