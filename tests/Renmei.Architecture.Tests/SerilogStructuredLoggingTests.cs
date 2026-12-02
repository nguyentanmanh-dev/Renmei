using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;
using Renmei.Infrastructure.Security;
using Renmei.WebApi.Common;
using Renmei.WebApi.Controllers;
using Renmei.WebApi.Logging;
using Renmei.WebApi.Services;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Renmei.Architecture.Tests;

public sealed class SerilogStructuredLoggingTests
{
    private sealed class InMemoryLogSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public IReadOnlyList<LogEvent> Events => _events.ToArray();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    private sealed record SimulatedChatPayload(Guid ConversationId, Guid SenderId, string MessageText);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void Domain_and_Application_do_not_reference_Serilog_directly()
    {
        var domainRefs = typeof(Renmei.Domain.AssemblyMarker).Assembly.GetReferencedAssemblies();
        var appRefs = typeof(Renmei.Application.DependencyInjection).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(domainRefs, r => r.Name?.StartsWith("Serilog", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(appRefs, r => r.Name?.StartsWith("Serilog", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Theory]
    [InlineData("req-2026-abc_123.01:99", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("bad\r\nheader-injection", false)]
    [InlineData("contains spaces", false)]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234", false)]
    public void CorrelationIdMiddleware_validates_incoming_header_safely(string? candidate, bool expected)
    {
        Assert.Equal(expected, CorrelationIdMiddleware.IsValidCorrelationId(candidate));
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-008")]
    public void SensitiveDataDestructuringPolicy_redacts_secrets_tokens_emails_and_chat_messages_in_json()
    {
        var sink = new InMemoryLogSink();
        using var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Destructure.With<SensitiveDataDestructuringPolicy>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        var loginReq = new LoginRequest("hocvien.bi.mat@renmei.vn", "SuperSecretPassword#2026");
        var authResp = new AuthResponseDto(
            "raw-jwt-access-token-secret",
            "raw-43-char-refresh-token-secret-value-1234",
            900,
            new UserProfileDto(Guid.Parse("11111111-1111-1111-1111-111111111111"), "hocvien.bi.mat@renmei.vn", "Minh Anh", ["User"]));
        var jwtOpts = new JwtOptions { Issuer = "renmei-api", Audience = "renmei-clients", SigningKey = "UltraSecretSigningKeyBase64==" };
        var chat = new SimulatedChatPayload(Guid.NewGuid(), Guid.NewGuid(), "Nội dung tin nhắn riêng tư không được ghi log");

        logger.Information("Destructure test {@Login} {@Auth} {@Jwt} {@Chat}", loginReq, authResp, jwtOpts, chat);

        var evt = Assert.Single(sink.Events);
        var formatter = new RenderedCompactJsonFormatter();
        using var sw = new StringWriter();
        formatter.Format(evt, sw);
        var json = sw.ToString();

        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Login").GetProperty("Email").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Login").GetProperty("Password").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Auth").GetProperty("AccessToken").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Auth").GetProperty("RefreshToken").GetString());
        Assert.Equal(
            900,
            parsed.RootElement.GetProperty("Auth").GetProperty("ExpiresInSeconds").GetInt32());
        Assert.Equal(
            "Minh Anh",
            parsed.RootElement.GetProperty("Auth").GetProperty("User").GetProperty("DisplayName").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Auth").GetProperty("User").GetProperty("Email").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Jwt").GetProperty("SigningKey").GetString());
        Assert.Equal(
            "renmei-api",
            parsed.RootElement.GetProperty("Jwt").GetProperty("Issuer").GetString());
        Assert.Equal(
            SensitiveDataDestructuringPolicy.RedactedPlaceholder,
            parsed.RootElement.GetProperty("Chat").GetProperty("MessageText").GetString());

        Assert.DoesNotContain("SuperSecretPassword#2026", json, StringComparison.Ordinal);
        Assert.DoesNotContain("hocvien.bi.mat@renmei.vn", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("raw-jwt-access-token-secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-43-char-refresh-token-secret-value-1234", json, StringComparison.Ordinal);
        Assert.DoesNotContain("UltraSecretSigningKeyBase64==", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Nội dung tin nhắn riêng tư", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task Request_logging_enriches_CorrelationId_and_UserId_suppresses_healthy_probes_and_emits_valid_ndjson()
    {
        var sink = new InMemoryLogSink();
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var dbName = $"renmei-serilog-tests-{Guid.NewGuid()}";

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "renmei-api",
            ["Jwt:Audience"] = "renmei-clients",
            ["Jwt:SigningKey"] = signingKey,
            ["Auth:Tokens:AccessTokenMinutes"] = "15",
            ["Auth:Tokens:RefreshTokenDays"] = "7",
            ["Auth:Tokens:ReuseGraceSeconds"] = "10",
            ["LoggingOptions:ConsoleEnabled"] = "false",
            ["LoggingOptions:FileEnabled"] = "false"
        });

        builder.Services.AddSerilog((services, lc) =>
            lc.ConfigureRenmeiLogger(builder.Configuration, builder.Environment, services)
              .WriteTo.Sink(sink));

        builder.Services.AddApplication();
        builder.Services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
        builder.Services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
        builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 10_000);
        builder.Services.AddSingleton<Renmei.Application.Abstractions.IPasswordHasher, IdentityPasswordHasher>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddOptions<Renmei.Application.Features.Auth.TokenOptions>()
            .Bind(builder.Configuration.GetSection("Auth:Tokens"));
        builder.Services.AddOptions<JwtOptions>()
            .Bind(builder.Configuration.GetSection("Jwt"));
        builder.Services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
        builder.Services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();

        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
            {
                if (CorrelationIdMiddleware.GetCorrelationId(ctx.HttpContext) is { Length: > 0 } cid)
                {
                    ctx.ProblemDetails.Extensions["correlationId"] = cid;
                }
            };
        });
        builder.Services.AddHealthChecks();
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(AuthController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, CurrentUser>();
        builder.Services.AddRenmeiAuthentication(builder.Configuration);
        builder.Services.AddRenmeiAuthorization();

        await using var app = builder.Build();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseRenmeiRequestLogging();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHealthChecks("/health");
        app.MapControllers();

        await app.StartAsync();
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
        }

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        // 1. Probe /health 200 OK -> hạ mức xuống Debug, không sinh log Information rác
        var healthResp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        Assert.True(healthResp.Headers.Contains(CorrelationIdMiddleware.HeaderName));

        // 2. Đăng ký + Đăng nhập kèm X-Correlation-Id
        const string email = "serilog.learner@renmei.vn";
        const string password = "SecretPassword#2026";
        var registerReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        {
            Content = JsonContent.Create(new RegisterRequest(email, password, "Learner"))
        };
        registerReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-register-01");
        var registerResp = await client.SendAsync(registerReq);
        Assert.Equal(HttpStatusCode.Created, registerResp.StatusCode);
        Assert.Equal("corr-register-01", registerResp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions))!;

        // 3. Request xác thực tới /api/v1/me -> log structured có UserId và CorrelationId
        var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        meReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-me-200");
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

        // 4. Request bị chặn 403 Forbidden -> log mức Warning và ProblemDetails trả kèm correlationId
        var forbiddenReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/users");
        forbiddenReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        forbiddenReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-forbidden-403");
        var forbiddenResp = await client.SendAsync(forbiddenReq);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
        var forbiddenJson = await forbiddenResp.Content.ReadAsStringAsync();
        using (var problemDoc = JsonDocument.Parse(forbiddenJson))
        {
            Assert.Equal("corr-forbidden-403", problemDoc.RootElement.GetProperty("correlationId").GetString());
        }

        await app.StopAsync();

        var events = sink.Events;
        Assert.DoesNotContain(events, e =>
            e.Properties.TryGetValue("RequestPath", out var p)
            && p.ToString().Contains("/health", StringComparison.OrdinalIgnoreCase));

        var meLog = Assert.Single(events, e =>
            e.Properties.TryGetValue("CorrelationId", out var cid)
            && cid is ScalarValue { Value: "corr-me-200" }
            && e.Properties.ContainsKey("StatusCode"));
        Assert.Equal(LogEventLevel.Information, meLog.Level);
        Assert.Equal(new ScalarValue(auth.User.Id), meLog.Properties["UserId"]);
        Assert.Equal(new ScalarValue(SerilogExtensions.ApplicationName), meLog.Properties["Application"]);

        var forbiddenLog = Assert.Single(events, e =>
            e.Properties.TryGetValue("CorrelationId", out var cid)
            && cid is ScalarValue { Value: "corr-forbidden-403" }
            && e.Properties.ContainsKey("StatusCode"));
        Assert.Equal(LogEventLevel.Warning, forbiddenLog.Level);

        // Mọi dòng log đều kết xuất thành NDJSON hợp lệ và tuyệt đối không chứa email/password/token
        var jsonFormatter = new RenderedCompactJsonFormatter();
        foreach (var logEvent in events)
        {
            using var writer = new StringWriter();
            jsonFormatter.Format(logEvent, writer);
            var line = writer.ToString();

            using var doc = JsonDocument.Parse(line);
            Assert.True(doc.RootElement.TryGetProperty("@t", out _));
            Assert.DoesNotContain(email, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(password, line, StringComparison.Ordinal);
            Assert.DoesNotContain(auth.AccessToken, line, StringComparison.Ordinal);
            Assert.DoesNotContain(auth.RefreshToken, line, StringComparison.Ordinal);
        }
    }
}
