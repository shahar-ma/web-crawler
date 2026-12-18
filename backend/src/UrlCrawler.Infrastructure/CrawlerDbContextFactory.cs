using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace UrlCrawler.Infrastructure;

/// <summary>Design-time factory used by `dotnet ef`. Override the target with ConnectionStrings__CrawlerDb.</summary>
public sealed class CrawlerDbContextFactory : IDesignTimeDbContextFactory<CrawlerDbContext>
{
    /// <summary>Creates a SQL Server-backed context for EF Core design-time tooling.</summary>
    /// <param name="args">Design-time arguments supplied by the EF tools; currently unused.</param>
    /// <returns>
    /// A context using the <c>ConnectionStrings__CrawlerDb</c> environment variable when set,
    /// otherwise a localdb database named <c>UrlCrawler</c> with integrated security.
    /// </returns>
    public CrawlerDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__CrawlerDb")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=UrlCrawler;Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlServer(connectionString).Options;
        return new CrawlerDbContext(options);
    }
}
