using Db2.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Testcontainers.Db2;

namespace Db2.HealthChecks.ConsoleApp;

public class Program
{
    public static async Task Main(string[] args)
    {
        await using var db2Container = new Db2Builder("icr.io/db2_community/db2:12.1.0.0")
            .WithDatabase("testdb")
            .WithUsername("db2admin")
            .WithPassword("your_password_here")
            .WithAcceptLicenseAgreement(true)
            .Build();

        await db2Container.StartAsync();
        var db2ConnectionString = db2Container.GetConnectionString();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddConsole());
        services.AddHealthChecks()
            .AddDb2Check("db2_check", db2ConnectionString);

        await using var serviceProvider = services.BuildServiceProvider();
        var healthCheckService = serviceProvider.GetRequiredService<HealthCheckService>();

        Console.WriteLine("Executing Health Check...");
        var report = await healthCheckService.CheckHealthAsync();

        Console.WriteLine($"Overall Status: {report.Status}");
        foreach (var entry in report.Entries)
        {
            Console.WriteLine($"Check: {entry.Key}");
            Console.WriteLine($" - Status: {entry.Value.Status}");
            Console.WriteLine($" - Description: {entry.Value.Description}");
            if (entry.Value.Exception is not null)
            {
                Console.WriteLine($" - Error: {entry.Value.Exception.Message}");
            }
        }
    }
}
