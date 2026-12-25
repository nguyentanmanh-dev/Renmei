using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Integration.Tests.Infrastructure;

public sealed class RenmeiWebApplicationFactory(SqlServerDatabaseFixture databaseFixture)
    : WebApplicationFactory<Program>
{
    public const string TestJwtIssuer = "renmei-api";
    public const string TestJwtAudience = "renmei-clients";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public AdjustableTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero));

    public string ConnectionString => databaseFixture.ConnectionString;

    public string JwtSigningKey => databaseFixture.JwtSigningKey;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString,
                ["Jwt:Issuer"] = TestJwtIssuer,
                ["Jwt:Audience"] = TestJwtAudience,
                ["Jwt:SigningKey"] = JwtSigningKey,
                ["Auth:Tokens:AccessTokenMinutes"] = "15",
                ["Auth:Tokens:RefreshTokenDays"] = "7",
                ["Auth:Tokens:ReuseGraceSeconds"] = "0",
                ["Security:PasswordHashing:IterationCount"] = "10000",
                ["LoggingOptions:ConsoleEnabled"] = "false",
                ["LoggingOptions:FileEnabled"] = "false",
                ["Seed:Admin:Email"] = "",
                ["Seed:Admin:Password"] = ""
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(ConnectionString));

            services.Configure<PasswordHasherOptions>(o => o.IterationCount = 10_000);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, bearer =>
            {
                bearer.TimeProvider = Clock;
                bearer.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, parameters) =>
                {
                    var now = Clock.GetUtcNow().UtcDateTime;
                    var skew = parameters.ClockSkew;
                    if (notBefore.HasValue && now + skew < notBefore.Value)
                    {
                        return false;
                    }

                    if (expires.HasValue && now - skew >= expires.Value)
                    {
                        return false;
                    }

                    return true;
                };
            });
        });
    }

    public HttpClient CreateBearerClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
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
        if (!string.IsNullOrWhiteSpace(ifMatch))
        {
            req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return req;
    }

    public async Task<User> SeedUserAsync(
        string email,
        string password,
        string timeZone = "UTC",
        int dailyNewCardGoal = 10,
        int? currentLevel = null,
        params int[] roleIds)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        var nowUtc = Clock.GetUtcNow().UtcDateTime;
        var user = new User(
            email: email,
            passwordHash: hasher.Hash(password),
            displayName: email.Split('@')[0],
            timeZone: timeZone,
            nowUtc: nowUtc,
            dailyNewCardGoal: dailyNewCardGoal);

        if (currentLevel.HasValue)
        {
            user.SetCurrentLevel(currentLevel.Value);
        }

        var effectiveRoles = roleIds.Length == 0 ? [RoleIds.User] : roleIds;
        foreach (var roleId in effectiveRoles.Distinct())
        {
            user.AddRole(roleId);
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task<AuthResponseDto> RegisterAndLoginAsync(
        HttpClient client,
        string email,
        string password,
        string? displayName = "Học Viên",
        string? timeZone = "Asia/Ho_Chi_Minh")
    {
        using var regResp = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest(email, password, displayName, timeZone));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        return await LoginAsync(client, email, password);
    }

    public async Task<AuthResponseDto> LoginAsync(HttpClient client, string email, string password)
    {
        using var loginResp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var dto = await loginResp.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions);
        Assert.NotNull(dto);
        Assert.False(string.IsNullOrWhiteSpace(dto.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(dto.RefreshToken));
        return dto;
    }

    public async Task<IReadOnlyList<int>> SeedPublishedKanjiBatchAsync(
        params (string Character, int JlptLevel, string HanViet, string KanaReading)[] specs)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var nowUtc = Clock.GetUtcNow().UtcDateTime;

        var source = await db.ContentSources.FirstOrDefaultAsync(s => s.Name == "KANJIDIC2_SQL_INT");
        if (source is null)
        {
            source = new ContentSource(
                name: "KANJIDIC2_SQL_INT",
                usage: "kanji-core",
                license: "CC BY-SA 4.0",
                createdAtUtc: nowUtc,
                url: "https://www.edrdg.org/wiki/index.php/KANJIDIC_Project",
                licenseUrl: "https://creativecommons.org/licenses/by-sa/4.0/",
                attributionText: "EDRDG KANJIDIC2",
                licenseCheckedAtUtc: nowUtc);

            db.ContentSources.Add(source);
            await db.SaveChangesAsync();
        }

        var createdKanji = new List<Kanji>(specs.Length);
        foreach (var (character, jlptLevel, hanViet, kanaReading) in specs)
        {
            var kanji = new Kanji(character, jlptLevel, source.Id, null, nowUtc);
            kanji.UpdateContent(
                jlptLevel: jlptLevel,
                strokeCount: 4,
                radical: character,
                mnemonicVi: $"Gợi nhớ chữ {hanViet}",
                imageUrl: $"https://cdn.renmei.app/media/n{jlptLevel}/image/{(int)character[0]:x4}.webp",
                animationUrl: $"https://cdn.renmei.app/media/n{jlptLevel}/stroke/{(int)character[0]:x4}.gif",
                audioUrl: $"https://cdn.renmei.app/media/n{jlptLevel}/audio/{(int)character[0]:x4}.mp3",
                sourceId: source.Id,
                by: null,
                nowUtc: nowUtc);

            kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, kanaReading, "reading", isPrimary: true, sortOrder: 0)]);
            kanji.ReplaceMeanings(
            [
                new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0, language: "vi"),
                new KanjiMeaning(0, MeaningType.Meaning, $"Nghĩa {hanViet}", isPrimary: true, sortOrder: 1, language: "vi")
            ]);
            kanji.ReplaceExampleWords(
            [
                new ExampleWord(0, $"{character}本", kanaReading, $"Ví dụ {hanViet}", source.Id, jlptLevel, null, 0, $"{character}を学びます。")
            ]);

            kanji.SubmitForReview(by: null, nowUtc: nowUtc);
            kanji.Publish(by: null, nowUtc: nowUtc);

            db.Kanji.Add(kanji);
            createdKanji.Add(kanji);
        }

        await db.SaveChangesAsync();
        return createdKanji.Select(k => k.Id).ToList();
    }

    public string CreateCustomAccessToken(
        Guid userId,
        DateTime issuedAtUtc,
        DateTime expiresAtUtc,
        params string[] roles)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(JwtSigningKey));
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("jti", Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = TestJwtIssuer,
            Audience = TestJwtAudience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = issuedAtUtc,
            NotBefore = issuedAtUtc,
            Expires = expiresAtUtc,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
