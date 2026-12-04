using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Renmei.WebApi.Logging;

public sealed class RenmeiLoggingOptions
{
    public const string SectionName = "LoggingOptions";

    public bool ConsoleEnabled { get; init; } = true;
    public bool ConsoleJson { get; init; } = true;
    public bool FileEnabled { get; init; }
    public string FilePath { get; init; } = "logs/renmei-api-.json";
    public int RetainedFileCountLimit { get; init; } = 14;
}

public static class SerilogExtensions
{
    public const string ApplicationName = "Renmei.WebApi";
    private const string DevConsoleOutputTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] [{CorrelationId}] {Message:lj} {Properties:j}{NewLine}{Exception}";

    public static LoggerConfiguration ConfigureRenmeiLogger(
        this LoggerConfiguration loggerConfiguration,
        IConfiguration configuration,
        IHostEnvironment environment,
        IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(loggerConfiguration);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var loggingOptions = configuration.GetSection(RenmeiLoggingOptions.SectionName).Get<RenmeiLoggingOptions>()
                             ?? new RenmeiLoggingOptions { ConsoleJson = !environment.IsDevelopment() };

        loggerConfiguration
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", ApplicationName)
            .Enrich.WithProperty("Environment", environment.EnvironmentName)
            .Destructure.With<SensitiveDataDestructuringPolicy>()
            .ReadFrom.Configuration(configuration);

        if (services is not null)
        {
            loggerConfiguration.ReadFrom.Services(services);
        }

        if (loggingOptions.ConsoleEnabled)
        {
            if (loggingOptions.ConsoleJson)
            {
                loggerConfiguration.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
            else
            {
                loggerConfiguration.WriteTo.Console(
                    outputTemplate: DevConsoleOutputTemplate,
                    formatProvider: CultureInfo.InvariantCulture);
            }
        }

        if (loggingOptions.FileEnabled && !string.IsNullOrWhiteSpace(loggingOptions.FilePath))
        {
            loggerConfiguration.WriteTo.File(
                new CompactJsonFormatter(),
                loggingOptions.FilePath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: loggingOptions.RetainedFileCountLimit,
                shared: true);
        }

        return loggerConfiguration;
    }

    public static IApplicationBuilder UseRenmeiRequestLogging(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseSerilogRequestLogging(options =>
        {
            options.Logger = app.ApplicationServices.GetService<Serilog.ILogger>();
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";

            options.GetLevel = static (httpContext, _, ex) =>
            {
                if (ex is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError)
                {
                    return LogEventLevel.Error;
                }

                if (httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                    && httpContext.Response.StatusCode < StatusCodes.Status400BadRequest)
                {
                    return LogEventLevel.Debug;
                }

                if (httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
                {
                    return LogEventLevel.Warning;
                }

                return LogEventLevel.Information;
            };

            options.EnrichDiagnosticContext = static (diagnosticContext, httpContext) =>
            {
                var correlationId = CorrelationIdMiddleware.GetCorrelationId(httpContext) ?? httpContext.TraceIdentifier;
                diagnosticContext.Set("CorrelationId", correlationId);

                if (Activity.Current?.TraceId.ToString() is { Length: > 0 } traceId)
                {
                    diagnosticContext.Set("TraceId", traceId);
                }

                if (httpContext.Connection.RemoteIpAddress?.ToString() is { Length: > 0 } clientIp)
                {
                    diagnosticContext.Set("ClientIp", clientIp);
                }

                if (httpContext.GetEndpoint()?.DisplayName is { Length: > 0 } endpointName)
                {
                    diagnosticContext.Set("EndpointName", endpointName);
                }

                var rawSub = httpContext.User.FindFirstValue("sub")
                             ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
                if (Guid.TryParse(rawSub, out var userId))
                {
                    diagnosticContext.Set("UserId", userId);
                }
            };
        });

        return app;
    }
}
