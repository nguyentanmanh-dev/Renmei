using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;
using Renmei.Infrastructure.Security;
using Renmei.WebApi.Common;
using Renmei.WebApi.Controllers;
using Renmei.WebApi.Services;

namespace Renmei.Architecture.Tests;

public sealed class AuditLogIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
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

    private static HttpRequestMessage WithBearer(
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

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-004")]
    public async Task All_admin_write_endpoints_record_AuditLogs_and_GET_audit_logs_enforces_AdminOnly_filtering_and_immutability()
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var dbName = $"renmei-audit-e2e-{Guid.NewGuid()}";
        var rowVersionInterceptor = new InMemoryRowVersionInterceptor();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "renmei-api",
            ["Jwt:Audience"] = "renmei-clients",
            ["Jwt:SigningKey"] = signingKey,
            ["Auth:Tokens:AccessTokenMinutes"] = "15",
            ["Auth:Tokens:RefreshTokenDays"] = "7",
            ["Auth:Tokens:ReuseGraceSeconds"] = "10"
        });

        builder.Services.AddApplication();
        builder.Services.AddDbContext<ApplicationDbContext>(o =>
            o.UseInMemoryDatabase(dbName).AddInterceptors(rowVersionInterceptor));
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

        builder.Services.AddProblemDetails();
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(AuthController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, CurrentUser>();
        builder.Services.AddRenmeiAuthentication(builder.Configuration);
        builder.Services.AddRenmeiAuthorization();

        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();

        await app.StartAsync();

        const string password = "StrongPassword#2026";
        User admin;
        User editor;
        User learner;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<Renmei.Application.Abstractions.IPasswordHasher>();
            await db.Database.EnsureCreatedAsync();

            admin = new User("admin@renmei.vn", hasher.Hash(password), "Admin", DateTime.UtcNow, emailConfirmed: true);
            admin.AddRole(RoleIds.Admin);

            editor = new User("editor@renmei.vn", hasher.Hash(password), "Editor", DateTime.UtcNow, emailConfirmed: true);
            editor.AddRole(RoleIds.User);
            editor.AddRole(RoleIds.Editor);

            learner = new User("learner@renmei.vn", hasher.Hash(password), "Learner", DateTime.UtcNow, emailConfirmed: true);
            learner.AddRole(RoleIds.User);

            db.Users.AddRange(admin, editor, learner);
            await db.SaveChangesAsync();
        }

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        async Task<AuthResponseDto> LoginAsync(string email)
        {
            var r = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (await r.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions))!;
        }

        var adminAuth = await LoginAsync("admin@renmei.vn");
        var editorAuth = await LoginAsync("editor@renmei.vn");
        var learnerAuth = await LoginAsync("learner@renmei.vn");

        // 1. Editor thực hiện đủ 5 thao tác ghi trên AdminKanjiController
        var saveKanji = new SaveKanjiRequest(
            Character: "日",
            JlptLevel: 5,
            StrokeCount: 4,
            Radical: "日",
            MnemonicVi: "Hình mặt trời",
            MnemonicImageUrl: null,
            StrokeOrderAnimationUrl: null,
            AudioUrl: null,
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.On, "ニチ", "nichi")],
            Meanings: [new SaveMeaningRequest("vi", MeaningType.HanViet, "nhật", 0)],
            ExampleWords: [new SaveExampleWordRequest("日本", "にほん", "Nhật Bản", "日本へ行きます。")]);

        var createResp = await client.SendAsync(WithBearer(
            HttpMethod.Post,
            "/api/v1/admin/kanji",
            editorAuth.AccessToken,
            JsonContent.Create(saveKanji)));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var etag1 = createResp.Headers.ETag!.Tag;
        var createdKanji = (await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(JsonOptions))!;

        var updateResp = await client.SendAsync(WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/kanji/{createdKanji.Id}",
            editorAuth.AccessToken,
            JsonContent.Create(saveKanji with { MnemonicVi = "Mặt trời mọc buổi sớm" }),
            etag1));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var etag2 = updateResp.Headers.ETag!.Tag;

        var submitResp = await client.SendAsync(WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etag2));
        Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
        var etag3 = submitResp.Headers.ETag!.Tag;

        var publishResp = await client.SendAsync(WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/publish",
            editorAuth.AccessToken,
            ifMatch: etag3));
        Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
        var etag4 = publishResp.Headers.ETag!.Tag;

        var archiveResp = await client.SendAsync(WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/archive",
            editorAuth.AccessToken,
            ifMatch: etag4));
        Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);

        // 2. Admin thực hiện đủ 3 thao tác ghi trên AdminUserController
        var rolesResp = await client.SendAsync(WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{learner.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor]))));
        Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);

        var lockResp = await client.SendAsync(WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        var unlockResp = await client.SendAsync(WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Active" })));
        Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);

        // 3. Phân quyền chặt chẽ trên GET /api/v1/admin/audit-logs: Anonymous -> 401, User & Editor -> 403, Admin -> 200
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/admin/audit-logs")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/audit-logs", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/audit-logs", editorAuth.AccessToken))).StatusCode);

        // 4. Admin truy vấn toàn bộ 8 bản ghi AuditLog
        var allResp = await client.SendAsync(WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?page=1&pageSize=20",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
        var allLogs = (await allResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(JsonOptions))!;
        Assert.Equal(8, allLogs.TotalItems);

        var recordedActions = allLogs.Items.Select(x => x.Action).ToHashSet(StringComparer.Ordinal);
        var expectedActions = new HashSet<string>(StringComparer.Ordinal)
        {
            "CREATE_KANJI",
            "UPDATE_KANJI",
            "SUBMIT_REVIEW_KANJI",
            "PUBLISH_KANJI",
            "ARCHIVE_KANJI",
            "UPDATE_USER_ROLES",
            "LOCK_USER",
            "UNLOCK_USER"
        };
        Assert.Equal(expectedActions, recordedActions);

        // 5. Lọc theo entityType và actorUserId + kiểm tra tham số phân trang sai
        var kanjiLogsResp = await client.SendAsync(WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?entityType=Kanji",
            adminAuth.AccessToken));
        var kanjiLogs = (await kanjiLogsResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(JsonOptions))!;
        Assert.Equal(5, kanjiLogs.TotalItems);
        Assert.All(kanjiLogs.Items, item =>
        {
            Assert.Equal("Kanji", item.EntityType);
            Assert.Equal(editor.Id, item.ActorUserId);
        });

        var adminActorResp = await client.SendAsync(WithBearer(
            HttpMethod.Get,
            $"/api/v1/admin/audit-logs?actorUserId={admin.Id}",
            adminAuth.AccessToken));
        var adminActorLogs = (await adminActorResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(JsonOptions))!;
        Assert.Equal(3, adminActorLogs.TotalItems);
        Assert.All(adminActorLogs.Items, item =>
        {
            Assert.Equal("User", item.EntityType);
            Assert.Equal(admin.Id, item.ActorUserId);
        });

        var invalidPageResp = await client.SendAsync(WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?page=0",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageResp.StatusCode);

        // 6. FR-013 AC-02: Tuyệt đối không cung cấp PUT / PATCH / POST / DELETE trên /audit-logs
        foreach (var verb in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            var mutateCollection = await client.SendAsync(WithBearer(verb, "/api/v1/admin/audit-logs", adminAuth.AccessToken));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, mutateCollection.StatusCode);

            var mutateItem = await client.SendAsync(WithBearer(verb, "/api/v1/admin/audit-logs/1", adminAuth.AccessToken));
            Assert.Equal(HttpStatusCode.NotFound, mutateItem.StatusCode);
        }

        await app.StopAsync();
    }
}
