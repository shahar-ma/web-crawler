// UrlCrawler API startup wiring.
//
// Registers the crawler infrastructure (EF Core/SQL Server, RabbitMQ) and the transactional
// outbox dispatcher, OpenTelemetry tracing and metrics, the three health endpoints
// (/health, /health/live, /health/ready), Swagger (Development, or when Swagger:Enabled is set),
// CORS for the configured origins, optional forwarded-headers handling behind a trusted proxy,
// and the per-client "create-job" rate limiter. The database schema is created/verified with
// retries before the app starts serving, then the job endpoints are mapped. The
// ConnectionStrings:CrawlerDb setting is required; startup fails fast without it.

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using UrlCrawler.Api;
using UrlCrawler.Infrastructure;
using UrlCrawler.Infrastructure.Telemetry;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("CrawlerDb")
    ?? throw new InvalidOperationException("Configure the ConnectionStrings:CrawlerDb setting before starting the API.");

builder.Services.AddCrawlerInfrastructure(connectionString);
builder.Services.AddOutboxDispatcher();
builder.Services.AddCrawlerTelemetry(builder.Configuration, "urlcrawler-api",
    tracing => tracing.AddAspNetCoreInstrumentation(),
    metrics => metrics.AddAspNetCoreInstrumentation());

// /health        database only (kept for the UI and existing probes)
// /health/live   process is up, no dependencies checked
// /health/ready  database and broker
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("sql-server", HealthStatus.Unhealthy, ["ready"])
    .AddCheck<RabbitMqHealthCheck>("rabbitmq", HealthStatus.Unhealthy, ["ready"]);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(_ =>
{
    _.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
    {
        Version = "v1",
        Title = "UrlCrawler.Api",
    });
});
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().WithMethods("GET", "POST")));

// Behind a reverse proxy (nginx in docker compose) the socket peer is the proxy, so per-client
// limits only work if the forwarded client address is honoured. Enable only behind a trusted proxy.
var forwardedHeaders = builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled");
if (forwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

var createJobPermits = builder.Configuration.GetValue<int?>("RateLimiting:CreateJobPermitsPerMinute") ?? 10;
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // One bucket per client address; a single global bucket would let one caller starve everyone.
    limiter.AddPolicy("create-job", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = createJobPermits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});
var app = builder.Build();

await InitializeDatabaseAsync(app);

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI(_ =>
    {
        _.SwaggerEndpoint("/swagger/v1/swagger.json", "UrlCrawler.Api V1");
    });
}

if (forwardedHeaders)
    app.UseForwardedHeaders();
app.UseCors();
app.UseRateLimiter();
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Name == "sql-server"
}).DisableRateLimiting();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableRateLimiting();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).DisableRateLimiting();
app.MapJobEndpoints();

#pragma warning disable S6966
app.Run();
#pragma warning restore S6966

static async Task InitializeDatabaseAsync(WebApplication app)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    await DatabaseInitializer.RetryAsync(
        cancellationToken => DatabaseInitializer.InitializeAsync(db, cancellationToken),
        logger,
        maxAttempts: 12,
        delay: TimeSpan.FromSeconds(5),
        app.Services.GetRequiredService<TimeProvider>(),
        CancellationToken.None);
}