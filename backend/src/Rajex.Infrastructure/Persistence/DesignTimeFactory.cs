using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` tooling. Reads the connection string from RAJEX_DB; no credentials are stored here.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<RajexDbContext>
{
    public RajexDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("RAJEX_DB") ?? "Host=localhost;Database=rajex_design";
        var options = new DbContextOptionsBuilder<RajexDbContext>();
        Configure(options, cs);
        return new RajexDbContext(options.Options);
    }

    public static void Configure(DbContextOptionsBuilder b, string connectionString) =>
        b.UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history"))
         .UseSnakeCaseNamingConvention();
}
