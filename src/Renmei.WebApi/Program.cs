using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Infrastructure;
using Renmei.WebApi.Common;
using Renmei.WebApi.Logging;
using Renmei.WebApi.Services;
using Serilog;
using Serilog.Formatting.Compact;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", SerilogExtensions.ApplicationName)
    .Destructure.With<SensitiveDataDestructuringPolicy>()
    .WriteTo.Console(new RenderedCompactJsonFormatter())
    .CreateLogger();

try
{
    Log.Information("Starting {Application} host.", SerilogExtensions.ApplicationName);

    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddSerilog((services, lc) =>
        lc.ConfigureRenmeiLogger(builder.Configuration, builder.Environment, services));

    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddProblemDetails(options =>
    {
        options.CustomizeProblemDetails = ctx =>
        {
            if (CorrelationIdMiddleware.GetCorrelationId(ctx.HttpContext) is { Length: > 0 } correlationId)
            {
                ctx.ProblemDetails.Extensions["correlationId"] = correlationId;
            }
        };
    });
    builder.Services.AddHealthChecks();
    builder.Services.AddOpenApi();
    builder.Services.AddControllers()
        .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, CurrentUser>();
    builder.Services.AddSingleton(TimeProvider.System);

    builder.Services.AddRenmeiAuthentication(builder.Configuration);
    builder.Services.AddRenmeiAuthorization();

    var app = builder.Build();

    using (var scope = app.Services.CreateScope())
    {
        if (app.Environment.IsDevelopment())
        {
            var db = scope.ServiceProvider.GetRequiredService<Renmei.Infrastructure.Persistence.ApplicationDbContext>();
            await db.Database.MigrateAsync();
        }

        await scope.ServiceProvider.GetRequiredService<IDataSeeder>().SeedAsync();
    }

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseRenmeiRequestLogging();
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    if (app.Environment.IsDevelopment()) app.MapOpenApi();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapHealthChecks("/health");
    app.MapControllers();
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "{Application} host terminated unexpectedly.", SerilogExtensions.ApplicationName);
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

public partial class Program
{
}
