using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure;
using Renmei.Infrastructure.Persistence;
using Renmei.WebApi.Controllers;
using Renmei.WebApi.Services;

namespace Renmei.Architecture.Tests;

public sealed class AuthAndAuditControllerUnitTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private sealed class StubHttpContextAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed class StubCurrentUser(Guid? userId, string? ipAddress = "127.0.0.1") : ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => ipAddress;
    }

    private sealed class FakeAuthService : IAuthService
    {
        public Func<RegisterCommand, AuthResult<Guid>> OnRegister { get; set; } =
            _ => new(Guid.NewGuid());

        public Func<string, string, AuthResult<User>> OnAuthenticate { get; set; } =
            (email, _) => new(new User(email, "hash", "Learner", FixedNow, true));

        public Task<AuthResult<Guid>> RegisterAsync(RegisterCommand command, CancellationToken ct)
            => Task.FromResult(OnRegister(command));

        public Task<AuthResult<User>> AuthenticateAsync(string email, string password, CancellationToken ct)
            => Task.FromResult(OnAuthenticate(email, password));
    }

    private sealed class FakeTokenService : ITokenService
    {
        public List<string> RevokedTokens { get; } = [];

        public Func<User, AuthResponseDto> OnIssue { get; set; } =
            u => new AuthResponseDto(
                "jwt-access-token",
                "raw-refresh-token-43-characters-placeholder-1",
                900,
                new UserProfileDto(u.Id, u.Email, u.DisplayName, ["User"]));

        public Func<string, AuthResult<AuthResponseDto>> OnRefresh { get; set; } =
            _ => new(default, AuthError.InvalidRefreshToken);

        public Task<AuthResponseDto> IssueAsync(User user, CancellationToken ct)
            => Task.FromResult(OnIssue(user));

        public Task<AuthResult<AuthResponseDto>> RefreshAsync(string rawToken, CancellationToken ct)
            => Task.FromResult(OnRefresh(rawToken));

        public Task RevokeAsync(string rawToken, CancellationToken ct)
        {
            RevokedTokens.Add(rawToken);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdminUserService : IAdminUserService
    {
        public PagedResult<AdminUserDto> NextPage { get; set; } = new([], 1, 20, 0);
        public AdminUserResult<AdminUserDto> NextRoleResult { get; set; } = new(default, AdminUserError.NotFound, "Missing");
        public AdminUserResult<AdminUserDto> NextStatusResult { get; set; } = new(default, AdminUserError.NotFound, "Missing");
        public AdminUserResult<AdminUserDto> NextDeleteResult { get; set; } = new(default, AdminUserError.NotFound, "Missing");

        public Task<PagedResult<AdminUserDto>> ListAsync(ListAdminUsersRequest request, CancellationToken ct)
            => Task.FromResult(NextPage);

        public Task<AdminUserResult<AdminUserDto>> UpdateRolesAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken ct)
            => Task.FromResult(NextRoleResult);

        public Task<AdminUserResult<AdminUserDto>> UpdateStatusAsync(Guid userId, UpdateUserStatusRequest request, CancellationToken ct)
            => Task.FromResult(NextStatusResult);

        public Task<AdminUserResult<AdminUserDto>> DeleteAsync(Guid userId, CancellationToken ct)
            => Task.FromResult(NextDeleteResult);
    }

    private sealed class FakeAuditLogQueryService : IAuditLogQueryService
    {
        public ListAuditLogsRequest? CapturedRequest { get; private set; }
        public PagedResult<AuditLogDto> NextResult { get; set; } = new([], 1, 20, 0);

        public Task<PagedResult<AuditLogDto>> ListAsync(ListAuditLogsRequest request, CancellationToken ct)
        {
            CapturedRequest = request;
            return Task.FromResult(NextResult);
        }
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-013")]
    public void CurrentUser_extracts_UserId_from_sub_or_NameIdentifier_and_reads_RemoteIpAddress_safely()
    {
        var expectedId = Guid.NewGuid();

        // 1. Ưu tiên claim "sub"
        var subCtx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", expectedId.ToString())]))
        };
        subCtx.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.15");

        var subUser = new CurrentUser(new StubHttpContextAccessor(subCtx));
        Assert.Equal(expectedId, subUser.UserId);
        Assert.Equal("203.0.113.15", subUser.IpAddress);

        // 2. Fallback sang ClaimTypes.NameIdentifier
        var nameIdCtx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, expectedId.ToString())]))
        };
        var nameIdUser = new CurrentUser(new StubHttpContextAccessor(nameIdCtx));
        Assert.Equal(expectedId, nameIdUser.UserId);
        Assert.Null(nameIdUser.IpAddress);

        // 3. Claim không phải GUID hoặc HttpContext = null -> trả về null an toàn
        var invalidClaimCtx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "not-a-guid")]))
        };
        Assert.Null(new CurrentUser(new StubHttpContextAccessor(invalidClaimCtx)).UserId);
        Assert.Null(new CurrentUser(new StubHttpContextAccessor(null)).UserId);
        Assert.Null(new CurrentUser(new StubHttpContextAccessor(null)).IpAddress);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task AuthController_maps_Register_Login_Refresh_and_Logout_outcomes_to_expected_responses()
    {
        var auth = new FakeAuthService();
        var tokens = new FakeTokenService();
        var sut = new AuthController(auth, tokens);

        // 1. Register: 201 Created, 409 auth-email-taken, 400 auth-invalid-input
        var newId = Guid.NewGuid();
        auth.OnRegister = _ => new(newId);
        var created = Assert.IsType<CreatedResult>(await sut.Register(new RegisterRequest("a@renmei.vn", "Pass1234", "A"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);

        auth.OnRegister = _ => new(default, AuthError.EmailTaken);
        var emailTaken = Assert.IsType<ObjectResult>(await sut.Register(new RegisterRequest("a@renmei.vn", "Pass1234", null), CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, emailTaken.StatusCode);
        Assert.Equal("auth-email-taken", Assert.IsType<ProblemDetails>(emailTaken.Value).Type);

        auth.OnRegister = _ => new(default, AuthError.InvalidInput);
        var invalidInput = Assert.IsType<ObjectResult>(await sut.Register(new RegisterRequest("bad", "short", null), CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, invalidInput.StatusCode);
        Assert.Equal("auth-invalid-input", Assert.IsType<ProblemDetails>(invalidInput.Value).Type);

        // 2. Login: 200 OK, 403 auth-account-locked, 401 auth-invalid-credentials
        var activeUser = new User("a@renmei.vn", "hash", "A", FixedNow, true);
        auth.OnAuthenticate = (_, _) => new(activeUser);
        var loginOk = Assert.IsType<OkObjectResult>(await sut.Login(new LoginRequest("a@renmei.vn", "Pass1234"), CancellationToken.None));
        Assert.Equal(activeUser.Id, Assert.IsType<AuthResponseDto>(loginOk.Value).User.Id);

        auth.OnAuthenticate = (_, _) => new(default, AuthError.AccountLocked);
        var locked = Assert.IsType<ObjectResult>(await sut.Login(new LoginRequest("a@renmei.vn", "Pass1234"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, locked.StatusCode);
        Assert.Equal("auth-account-locked", Assert.IsType<ProblemDetails>(locked.Value).Type);

        auth.OnAuthenticate = (_, _) => new(default, AuthError.InvalidCredentials);
        var badCreds = Assert.IsType<ObjectResult>(await sut.Login(new LoginRequest("a@renmei.vn", "Wrong"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status401Unauthorized, badCreds.StatusCode);
        Assert.Equal("auth-invalid-credentials", Assert.IsType<ProblemDetails>(badCreds.Value).Type);

        // 3. Refresh & Logout
        tokens.OnRefresh = _ => new(default, AuthError.InvalidRefreshToken);
        var refreshFail = Assert.IsType<ObjectResult>(await sut.Refresh(new RefreshRequest("expired"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status401Unauthorized, refreshFail.StatusCode);
        Assert.Equal("auth-invalid-refresh", Assert.IsType<ProblemDetails>(refreshFail.Value).Type);

        var expectedDto = new AuthResponseDto("new-jwt", "new-refresh", 900, new UserProfileDto(activeUser.Id, activeUser.Email, "A", ["User"]));
        tokens.OnRefresh = _ => new(expectedDto);
        var refreshOk = Assert.IsType<OkObjectResult>(await sut.Refresh(new RefreshRequest("valid"), CancellationToken.None));
        Assert.Same(expectedDto, refreshOk.Value);

        var logoutRes = await sut.Logout(new RefreshRequest("token-to-revoke"), CancellationToken.None);
        Assert.IsType<NoContentResult>(logoutRes);
        Assert.Equal(["token-to-revoke"], tokens.RevokedTokens);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    public async Task MeController_returns_401_when_missing_or_inactive_and_returns_sorted_profile_when_active()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"me-controller-unit-{Guid.NewGuid()}")
            .Options;

        User activeUser;
        User lockedUser;
        await using (var seed = new ApplicationDbContext(options))
        {
            await seed.Database.EnsureCreatedAsync();

            activeUser = new User("active@renmei.vn", "hash", "Học Viên", FixedNow, true);
            activeUser.AddRole(RoleIds.Editor);
            activeUser.AddRole(RoleIds.User);

            lockedUser = new User("locked@renmei.vn", "hash", "Bị Khóa", FixedNow, true);
            lockedUser.AddRole(RoleIds.User);
            lockedUser.UpdateStatusByAdmin(UserStatus.Locked, Guid.NewGuid());

            seed.Users.AddRange(activeUser, lockedUser);
            await seed.SaveChangesAsync();
        }

        await using var db = new ApplicationDbContext(options);

        // Chưa có UserId -> 401
        var unauthRes = await new MeController(new StubCurrentUser(null), db).GetMe(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(unauthRes.Result);

        // User không tồn tại -> 401
        var missingRes = await new MeController(new StubCurrentUser(Guid.NewGuid()), db).GetMe(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(missingRes.Result);

        // User bị khóa (!CanSignIn) -> 401
        var lockedRes = await new MeController(new StubCurrentUser(lockedUser.Id), db).GetMe(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(lockedRes.Result);

        // User đang hoạt động -> 200 kèm danh sách role sắp xếp theo Id
        var okRes = await new MeController(new StubCurrentUser(activeUser.Id), db).GetMe(CancellationToken.None);
        var okObj = Assert.IsType<OkObjectResult>(okRes.Result);
        var profile = Assert.IsType<UserProfileDto>(okObj.Value);
        Assert.Equal(activeUser.Id, profile.Id);
        Assert.Equal("active@renmei.vn", profile.Email);
        Assert.Equal(["User", "Editor"], profile.Roles);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    public async Task AdminUserController_and_AdminAuditLogController_map_all_errors_and_queries_accurately()
    {
        var userSvc = new FakeAdminUserService();
        var userController = new AdminUserController(userSvc);
        var targetId = Guid.NewGuid();

        var expectedCases = new (AdminUserError Error, int ExpectedStatus, string ExpectedType)[]
        {
            (AdminUserError.NotFound, StatusCodes.Status404NotFound, "user-not-found"),
            (AdminUserError.ActorRequired, StatusCodes.Status401Unauthorized, "admin-actor-required"),
            (AdminUserError.SelfLockForbidden, StatusCodes.Status409Conflict, "admin-self-lock-forbidden"),
            (AdminUserError.SelfDeleteForbidden, StatusCodes.Status409Conflict, "admin-self-delete-forbidden"),
            (AdminUserError.SelfRoleChangeForbidden, StatusCodes.Status409Conflict, "admin-self-role-change-forbidden"),
            (AdminUserError.LastAdminProtected, StatusCodes.Status409Conflict, "admin-last-active-protected"),
            (AdminUserError.UserDeleted, StatusCodes.Status409Conflict, "user-deleted"),
            (AdminUserError.InvalidRoles, StatusCodes.Status400BadRequest, "invalid-roles"),
            (AdminUserError.InvalidStatus, StatusCodes.Status400BadRequest, "invalid-user-status")
        };

        foreach (var (err, status, type) in expectedCases)
        {
            userSvc.NextStatusResult = new(default, err, $"detail-{type}");
            var actionRes = await userController.UpdateStatus(targetId, new UpdateUserStatusRequest(UserStatus.Locked), CancellationToken.None);
            var objRes = Assert.IsType<ObjectResult>(actionRes.Result);
            Assert.Equal(status, objRes.StatusCode);

            var problem = Assert.IsType<ProblemDetails>(objRes.Value);
            Assert.Equal(type, problem.Type);
            Assert.Equal($"detail-{type}", problem.Detail);
        }

        userSvc.NextDeleteResult = new(default, AdminUserError.SelfDeleteForbidden, "self-delete-blocked");
        var delConflict = Assert.IsType<ObjectResult>((await userController.Delete(targetId, CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status409Conflict, delConflict.StatusCode);
        Assert.Equal("admin-self-delete-forbidden", Assert.IsType<ProblemDetails>(delConflict.Value).Type);

        // Thành công trên AdminAuditLogController
        var auditSvc = new FakeAuditLogQueryService
        {
            NextResult = new PagedResult<AuditLogDto>(
                [new AuditLogDto(101, targetId, "LOCK_USER", "User", targetId.ToString(), null, "10.0.0.1", FixedNow)],
                1,
                15,
                1)
        };
        var auditController = new AdminAuditLogController(auditSvc);
        var req = new ListAuditLogsRequest { ActorUserId = targetId, EntityType = "User", Page = 1, PageSize = 15 };

        var auditActionRes = await auditController.List(req, CancellationToken.None);
        var auditOk = Assert.IsType<OkObjectResult>(auditActionRes.Result);
        var page = Assert.IsType<PagedResult<AuditLogDto>>(auditOk.Value);

        Assert.Same(req, auditSvc.CapturedRequest);
        Assert.Single(page.Items);
        Assert.Equal("LOCK_USER", page.Items[0].Action);
    }

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData("", "renmei-clients", "VALID_32B")]
    [InlineData("renmei-api", "", "VALID_32B")]
    [InlineData("renmei-api", "renmei-clients", "")]
    [InlineData("renmei-api", "renmei-clients", "not-base64!")]
    [InlineData("renmei-api", "renmei-clients", "SHORT_16B")]
    public void AddInfrastructure_rejects_invalid_or_undersized_JwtOptions_and_sets_210k_PBKDF2_default(
        string issuer,
        string audience,
        string keyMode)
    {
        // Thiếu ConnectionStrings:Default -> ném InvalidOperationException ngay khi đăng ký
        var emptyConfig = new ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInfrastructure(emptyConfig));

        var signingKey = keyMode switch
        {
            "VALID_32B" => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "SHORT_16B" => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)),
            _ => keyMode
        };

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Server=(localdb)\\mssqllocaldb;Database=RenmeiTest;Trusted_Connection=True;",
                ["Jwt:Issuer"] = issuer,
                ["Jwt:Audience"] = audience,
                ["Jwt:SigningKey"] = signingKey
            })
            .Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(config);

        using var provider = services.BuildServiceProvider();

        // Mặc định PBKDF2-HMAC-SHA512 = 210.000 vòng theo ADR-004
        var hasherOptions = provider.GetRequiredService<IOptions<PasswordHasherOptions>>().Value;
        Assert.Equal(210_000, hasherOptions.IterationCount);

        Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<JwtOptions>>().Value);
    }
}
