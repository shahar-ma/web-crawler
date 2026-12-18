using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace UrlCrawler.Infrastructure.Telemetry;

/// <summary>Dependency-injection registration for OpenTelemetry tracing and metrics.</summary>
public static class TelemetryExtensions
{
    /// <summary>
    /// Registers OpenTelemetry tracing and metrics. Data is exported over OTLP only when
    /// Otlp:Endpoint (env Otlp__Endpoint) is set, so local runs stay quiet by default.
    /// </summary>
    /// <param name="services">The service collection to add registrations to.</param>
    /// <param name="configuration">Configuration read for the optional <c>Otlp:Endpoint</c> exporter endpoint.</param>
    /// <param name="serviceName">Service name reported in the OpenTelemetry resource (for example <c>urlcrawler-api</c>).</param>
    /// <param name="configureTracing">
    /// Optional callback to add host-specific tracing instrumentation (for example ASP.NET Core in
    /// the API). Invoked after the shared source and HttpClient/EF Core instrumentation are added.
    /// </param>
    /// <param name="configureMetrics">
    /// Optional callback to add host-specific metrics instrumentation. Invoked after the shared
    /// meter and HttpClient instrumentation are added.
    /// </param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    /// <remarks>
    /// Tracing always includes the <see cref="CrawlerTelemetry"/> source plus HttpClient and
    /// EF Core instrumentation; metrics include the shared meter plus HttpClient instrumentation.
    /// The OTLP exporter is added to both pipelines only when an endpoint is configured.
    /// </remarks>
    public static IServiceCollection AddCrawlerTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName,
        Action<TracerProviderBuilder>? configureTracing = null,
        Action<MeterProviderBuilder>? configureMetrics = null)
    {
        var endpoint = configuration["Otlp:Endpoint"];
        var export = !string.IsNullOrWhiteSpace(endpoint);

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource(CrawlerTelemetry.Name)
                    .AddHttpClientInstrumentation()
                    .AddEntityFrameworkCoreInstrumentation();
                configureTracing?.Invoke(tracing);
                if (export)
                    tracing.AddOtlpExporter(options => options.Endpoint = new Uri(endpoint!));
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(CrawlerTelemetry.Name)
                    .AddHttpClientInstrumentation();
                configureMetrics?.Invoke(metrics);
                if (export)
                    metrics.AddOtlpExporter(options => options.Endpoint = new Uri(endpoint!));
            });
        return services;
    }
}
