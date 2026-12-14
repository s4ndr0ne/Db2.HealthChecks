using System.Data.Common;

namespace Db2.HealthChecks;

internal static class DefaultDb2ConnectionFactory
{
    private static readonly string[] Db2ConnectionTypeNames =
    {
        "IBM.Data.Db2.DB2Connection, IBM.Data.Db2",
        "IBM.Data.Db2.DB2Connection, IBM.Data.DB2",
        "IBM.Data.DB2.Core.DB2Connection, IBM.Data.DB2.Core"
    };

    public static DbConnection CreateConnection(Db2HealthCheckOptions options)
    {
        var failures = new List<Exception>();

        if (options.ProviderFactory is not null)
        {
            return CreateFromProviderFactory(options.ProviderFactory, options.ConnectionString!);
        }

        var providerConnection = TryCreateFromRegisteredProvider(
            options.ProviderInvariantName,
            options.ConnectionString!,
            failures);
        if (providerConnection is not null)
        {
            return providerConnection;
        }

        var reflectionConnection = TryCreateFromKnownDb2Types(options.ConnectionString!, failures);
        if (reflectionConnection is not null)
        {
            return reflectionConnection;
        }

        var innerException = failures.Count switch
        {
            0 => null,
            1 => failures[0],
            _ => new AggregateException(failures)
        };

        throw new InvalidOperationException(
            "Unable to create an IBM Db2 connection. Install and load the IBM Db2 ADO.NET provider " +
            "(for example Net.IBM.Data.Db2 on Windows or Net.IBM.Data.Db2-lnx on Linux), " +
            "or configure Db2HealthCheckOptions.ConnectionFactory / ProviderFactory.",
            innerException);
    }

    private static DbConnection CreateFromProviderFactory(DbProviderFactory providerFactory, string connectionString)
    {
        var connection = providerFactory.CreateConnection()
            ?? throw new InvalidOperationException("The configured DbProviderFactory returned null from CreateConnection().");

        connection.ConnectionString = connectionString;
        return connection;
    }

    private static DbConnection? TryCreateFromRegisteredProvider(
        string providerInvariantName,
        string connectionString,
        List<Exception> failures)
    {
#if NETSTANDARD2_0
        _ = providerInvariantName;
        _ = connectionString;
        _ = failures;
        return null;
#else
        if (string.IsNullOrWhiteSpace(providerInvariantName))
        {
            return null;
        }

        try
        {
            var factory = DbProviderFactories.GetFactory(providerInvariantName);
            return CreateFromProviderFactory(factory, connectionString);
        }
        catch (Exception ex)
        {
            failures.Add(ex);
            return null;
        }
#endif
    }

    private static DbConnection? TryCreateFromKnownDb2Types(string connectionString, List<Exception> failures)
    {
        foreach (var typeName in Db2ConnectionTypeNames)
        {
            Type? type;
            try
            {
                type = ResolveProviderType(typeName);
            }
            catch (Exception ex)
            {
                failures.Add(new InvalidOperationException($"Failed to load Db2 provider type '{typeName}'.", ex));
                continue;
            }

            if (type is null)
            {
                continue;
            }

            DbConnection? connection = null;
            try
            {
                connection = CreateUsingPreferredConstructor(type, connectionString);
                if (connection is null)
                {
                    failures.Add(new InvalidOperationException(
                        $"The Db2 provider type '{typeName}' did not create a DbConnection."));
                    continue;
                }

                connection.ConnectionString = connectionString;
                return connection;
            }
            catch (Exception ex)
            {
                connection?.Dispose();
                failures.Add(new InvalidOperationException(
                    $"Failed to create a Db2 connection using provider type '{typeName}'.",
                    ex));
            }
        }

        return null;
    }

    private static Type? ResolveProviderType(string assemblyQualifiedTypeName)
    {
        var type = Type.GetType(assemblyQualifiedTypeName, throwOnError: false);
        if (type is not null)
        {
            return type;
        }

        var separatorIndex = assemblyQualifiedTypeName.IndexOf(',');
        if (separatorIndex < 0)
        {
            return null;
        }

        var typeName = assemblyQualifiedTypeName.Substring(0, separatorIndex).Trim();
        var assemblyName = assemblyQualifiedTypeName.Substring(separatorIndex + 1).Split(',')[0].Trim();
        var assemblyPath = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");

        if (!File.Exists(assemblyPath))
        {
            return null;
        }

        var assembly = System.Reflection.Assembly.LoadFrom(assemblyPath);
        return assembly.GetType(typeName, throwOnError: false);
    }

    private static DbConnection? CreateUsingPreferredConstructor(Type type, string connectionString)
    {
        try
        {
            return Activator.CreateInstance(type) as DbConnection;
        }
        catch (MissingMethodException)
        {
            // Older providers may only expose the connection-string constructor.
            return Activator.CreateInstance(type, connectionString) as DbConnection;
        }
    }
}
