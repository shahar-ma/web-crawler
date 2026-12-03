using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace UrlCrawler.Infrastructure;

/// <summary>Design-time factory used by `dotnet ef`. Override the target with ConnectionStrings__CrawlerDb.</summary>
public sealed class CrawlerDbContextFactory : IDesignTimeDbContextFactory<CrawlerDbContext>
{
    public CrawlerDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__CrawlerDb")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=UrlCrawler;Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlServer(connectionString).Options;
        return new CrawlerDbContext(options);
    }
}
