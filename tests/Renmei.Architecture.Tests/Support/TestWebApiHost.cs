using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Content;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;
using Renmei.Infrastructure.Security;
using Renmei.WebApi.Common;
using Renmei.WebApi.Controllers;
using Renmei.WebApi.ErrorHandling;
using Renmei.WebApi.Logging;
using Renmei.WebApi.Services;
using Microsoft.AspNetCore.Routing;
using Serilog;
using Serilog.Core;

namespace Renmei.Architecture.Tests.Support;

internal sealed class TestWebApiHost : IAsyncDisposable
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class InMemoryRowVersionInterceptor : SaveChangesInterceptor
    {
        private long _counter;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not null)
            {
                foreach (var entry in eventData.Context.ChangeTracker.Entries<Kanji>())
                {
                    if (entry.State is EntityState.Added or EntityState.Modified)
                    {
                        var bytes = new byte[8];
                        BinaryPrimitives.WriteInt64BigEndian(bytes, Interlocked.Increment(ref _counter));
                        entry.Property(x => x.RowVersion).CurrentValue = bytes;
                    }
                }
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private readonly WebApplication _app;

    public HttpClient Client { get; }
    public string SigningKey { get; }
    public IServiceProvider Services => _app.Services;

    private TestWebApiHost(WebApplication app, HttpClient client, string signingKey)
    {
        _app = app;
        Client = client;
        SigningKey = signingKey;
    }

    public static async Task<TestWebApiHost> StartAsync(
        ILogEventSink? logSink = null,
        Action<IEndpointRouteBuilder>? configureEndpoints = null,
        string environmentName = "Production",
        TimeProvider? clock = null)
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var dbName = $"renmei-test-host-{Guid.NewGuid()}";
        var rowVersionInterceptor = new InMemoryRowVersionInterceptor();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName
        });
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

        builder.Services.AddSerilog(
            (services, lc) =>
            {
                lc.ConfigureRenmeiLogger(builder.Configuration, builder.Environment, services);
                if (logSink is not null)
                {
                    lc.WriteTo.Sink(logSink);
                }
            },
            preserveStaticLogger: true);

        builder.Services.AddApplication();
        builder.Services.AddDbContext<ApplicationDbContext>(o =>
            o.UseInMemoryDatabase(dbName).AddInterceptors(rowVersionInterceptor));
        builder.Services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
        builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 10_000);
        builder.Services.AddSingleton<Renmei.Application.Abstractions.IPasswordHasher, IdentityPasswordHasher>();
        builder.Services.AddSingleton(clock ?? TimeProvider.System);
        builder.Services.AddOptions<Renmei.Application.Features.Auth.TokenOptions>()
            .Bind(builder.Configuration.GetSection("Auth:Tokens"));
        builder.Services.AddOptions<JwtOptions>()
            .Bind(builder.Configuration.GetSection("Jwt"));
        builder.Services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
        builder.Services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();

        builder.Services.AddRenmeiErrorHandling();
        builder.Services.AddHealthChecks();
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(AuthController).Assembly)
            .AddRenmeiValidation()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, CurrentUser>();
        builder.Services.AddRenmeiAuthentication(builder.Configuration);
        builder.Services.AddRenmeiAuthorization();

        var app = builder.Build();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseRenmeiRequestLogging();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHealthChecks("/health");
        app.MapControllers();
        configureEndpoints?.Invoke(app);

        await app.StartAsync();

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
        }

        var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        return new TestWebApiHost(app, client, signingKey);
    }

    public Task<User> SeedUserAsync(string email, string password, params int[] roleIds)
        => SeedUserWithTimeZoneAsync(email, password, "UTC", roleIds);

    public async Task<User> SeedUserWithTimeZoneAsync(
        string email,
        string password,
        string timeZone,
        params int[] roleIds)
    {
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<Renmei.Application.Abstractions.IPasswordHasher>();

        var user = new User(email, hasher.Hash(password), email, DateTime.UtcNow, emailConfirmed: true, timeZone: timeZone);
        foreach (var roleId in roleIds)
        {
            user.AddRole(roleId);
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task<AuthResponseDto> LoginAsync(string email, string password)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions);
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(body.RefreshToken));
        return body;
    }

    public string CreateCustomAccessToken(Guid userId, DateTime issuedAtUtc, DateTime expiresAtUtc, params string[] roles)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(SigningKey));
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("jti", Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = "renmei-api",
            Audience = "renmei-clients",
            Subject = new ClaimsIdentity(claims),
            IssuedAt = issuedAtUtc,
            NotBefore = issuedAtUtc,
            Expires = expiresAtUtc,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public static HttpRequestMessage WithBearer(
        HttpMethod method,
        string url,
        string accessToken,
        HttpContent? content = null,
        string? ifMatch = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (!string.IsNullOrEmpty(ifMatch))
        {
            req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return req;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
