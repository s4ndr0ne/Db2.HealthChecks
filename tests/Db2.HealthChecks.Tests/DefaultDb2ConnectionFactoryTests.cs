using System.Data.Common;
using Db2.HealthChecks;

namespace Db2.HealthChecks.Tests;

public class DefaultDb2ConnectionFactoryTests
{
    [Fact]
    public void CreateConnection_WithProviderFactory_UsesFactoryAndSetsConnectionString()
    {
        const string connectionString = "Server=test;Database=test;";
        var options = new Db2HealthCheckOptions
        {
            ProviderFactory = new FakeDbProviderFactory(),
            ConnectionString = connectionString
        };

        using var connection = DefaultDb2ConnectionFactory.CreateConnection(options);

        Assert.IsType<SuccessfulDbConnection>(connection);
        Assert.Equal(connectionString, connection.ConnectionString);
    }

    [Fact]
    public void CreateConnection_WithRegisteredProviderInvariant_UsesRegisteredFactory()
    {
        var invariantName = "Db2.HealthChecks.Tests." + Guid.NewGuid().ToString("N");
        const string connectionString = "Server=test;Database=test;";
        DbProviderFactories.RegisterFactory(invariantName, new FakeDbProviderFactory());

        try
        {
            var options = new Db2HealthCheckOptions
            {
                ProviderInvariantName = invariantName,
                ConnectionString = connectionString
            };

            using var connection = DefaultDb2ConnectionFactory.CreateConnection(options);

            Assert.IsType<SuccessfulDbConnection>(connection);
            Assert.Equal(connectionString, connection.ConnectionString);
        }
        finally
        {
            DbProviderFactories.UnregisterFactory(invariantName);
        }
    }
}
