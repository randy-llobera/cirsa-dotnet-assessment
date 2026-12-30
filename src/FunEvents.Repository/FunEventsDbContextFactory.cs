using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FunEvents.Repository;

public sealed class FunEventsDbContextFactory : IDesignTimeDbContextFactory<FunEventsDbContext>
{
    private const string ConnectionStringEnvironmentVariable = "ConnectionStrings__FunEvents";
    private const string LocalDevelopmentConnectionString =
        "Host=localhost;Port=5432;Database=FunEvents;Username=fun_events";

    public FunEventsDbContext CreateDbContext(string[] args)
    {
        var configuredConnectionString = Environment.GetEnvironmentVariable(
            ConnectionStringEnvironmentVariable);
        var connectionString = string.IsNullOrWhiteSpace(configuredConnectionString)
            ? LocalDevelopmentConnectionString
            : configuredConnectionString;

        var options = new DbContextOptionsBuilder<FunEventsDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new FunEventsDbContext(options);
    }
}
