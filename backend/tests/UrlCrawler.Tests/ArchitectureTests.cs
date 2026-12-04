using NetArchTest.Rules;
using UrlCrawler.Api;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests;

/// <summary>Executable layering rules: dependencies point inwards (Api/Worker -> Infrastructure -> Domain).</summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void Domain_does_not_depend_on_infrastructure_frameworks_or_hosts()
    {
        AssertNoDependencies(typeof(CrawlJob),
            "Microsoft.EntityFrameworkCore", "RabbitMQ.Client", "OpenTelemetry",
            "UrlCrawler.Infrastructure", "UrlCrawler.Api", "UrlCrawler.Worker");
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_hosts()
    {
        AssertNoDependencies(typeof(CrawlerDbContext), "UrlCrawler.Api", "UrlCrawler.Worker");
    }

    [Fact]
    public void Api_and_worker_do_not_depend_on_each_other()
    {
        AssertNoDependencies(typeof(DatabaseHealthCheck), "UrlCrawler.Worker");
        AssertNoDependencies(typeof(CrawlProcessor), "UrlCrawler.Api");
    }

    private static void AssertNoDependencies(Type anchor, params string[] forbidden)
    {
        var result = Types.InAssembly(anchor.Assembly)
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"{anchor.Assembly.GetName().Name} must not depend on {string.Join(", ", forbidden)}: " +
            string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }
}
