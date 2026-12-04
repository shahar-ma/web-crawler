using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace UrlCrawler.Infrastructure.Telemetry;

public static class TelemetryExtensions
{
    /// <summary>
    /// Registers OpenTelemetry tracing and metrics. Data is exported over OTLP only when
    /// Otlp:Endpoint (env Otlp__Endpoint) is set, so local runs stay quiet by default.
    /// </summary>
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
