using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.UserAdmin;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Application.Tests.Features.Users;

public sealed class AdminUserServiceTests
{
    private sealed class ActorCurrentUser(Guid? userId, string? ipAddress = "10.0.0.5") : ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => ipAddress;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset FixedNow = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    private static async Task<(User Admin, User Learner)> SeedAdminAndLearnerAsync(TestDb db)
    {
        await using var ctx = db.NewContext();
        await ctx.Database.EnsureCreatedAsync();

        var admin = new User("admin@renmei.vn", "hash-admin", "Quản Trị", FixedNow.UtcDateTime.AddDays(-5), emailConfirmed: true);
        admin.AddRole(RoleIds.Admin);

        var learner = new User("learner@renmei.vn", "hash-user", "Học Viên", FixedNow.UtcDateTime.AddDays(-1), emailConfirmed: false);
        learner.AddRole(RoleIds.User);

        ctx.Users.AddRange(admin, learner);
        await ctx.SaveChangesAsync();
        return (admin, learner);
    }

    private static AdminUserService CreateSut(ApplicationDbContext ctx, Guid? actorUserId)
        => new(
            ctx,
            new RefreshTokenStore(ctx),
            new ActorCurrentUser(actorUserId),
            new FixedTimeProvider(FixedNow));

    private static TokenService CreateTokenService(ApplicationDbContext ctx)
    {
        var clock = new FixedTimeProvider(FixedNow);
        var jwtOpts = Options.Create(new JwtOptions
        {
            Issuer = "renmei-api",
            Audience = "renmei-clients",
            SigningKey = SigningKey
        });
        var tokOpts = Options.Create(new TokenOptions
        {
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7,
            ReuseGraceSeconds = 10
        });
        var generator = new JwtAccessTokenGenerator(jwtOpts, tokOpts, clock);
        return new TokenService(ctx, new RefreshTokenStore(ctx), generator, tokOpts, clock, NullLogger<TokenService>.Instance);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task ListAsync_returns_paginated_users_with_sorted_role_names()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        await using var ctx = db.NewContext();
        var sut = CreateSut(ctx, admin.Id);

        var page = await sut.ListAsync(new ListAdminUsersRequest { Page = 1, PageSize = 10 }, CancellationToken.None);

        Assert.Equal(2, page.TotalItems);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(learner.Id, page.Items[0].Id);
        Assert.Equal(["User"], page.Items[0].Roles);
        Assert.Equal(admin.Id, page.Items[1].Id);
        Assert.Equal(["Admin"], page.Items[1].Roles);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task UpdateStatusAsync_Lock_sets_Locked_revokes_all_active_refresh_tokens_and_records_audit_log()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        string learnerRefresh1;
        string learnerRefresh2;
        string adminRefresh;
        await using (var issueCtx = db.NewContext())
        {
            var tokens = CreateTokenService(issueCtx);
            learnerRefresh1 = (await tokens.IssueAsync(learner, CancellationToken.None)).RefreshToken;
            learnerRefresh2 = (await tokens.IssueAsync(learner, CancellationToken.None)).RefreshToken;
            adminRefresh = (await tokens.IssueAsync(admin, CancellationToken.None)).RefreshToken;
        }

        await using (var actCtx = db.NewContext())
        {
            var sut = CreateSut(actCtx, admin.Id);
            var res = await sut.UpdateStatusAsync(
                learner.Id,
                new UpdateUserStatusRequest(UserStatus.Locked),
                CancellationToken.None);

            Assert.True(res.IsSuccess);
            Assert.Equal(UserStatus.Locked, res.Value!.Status);
        }

        await using var verifyCtx = db.NewContext();
        var updatedLearner = await verifyCtx.Users.SingleAsync(u => u.Id == learner.Id);
        Assert.Equal(UserStatus.Locked, updatedLearner.Status);

        var learnerTokens = await verifyCtx.RefreshTokens.Where(t => t.UserId == learner.Id).ToListAsync();
        Assert.Equal(2, learnerTokens.Count);
        Assert.All(learnerTokens, t => Assert.Equal(FixedNow.UtcDateTime, t.RevokedAt));

        var adminToken = await verifyCtx.RefreshTokens.SingleAsync(t => t.UserId == admin.Id);
        Assert.Null(adminToken.RevokedAt);

        var verifyTokenService = CreateTokenService(verifyCtx);
        Assert.Equal(AuthError.InvalidRefreshToken, (await verifyTokenService.RefreshAsync(learnerRefresh1, CancellationToken.None)).Error);
        Assert.Equal(AuthError.InvalidRefreshToken, (await verifyTokenService.RefreshAsync(learnerRefresh2, CancellationToken.None)).Error);
        Assert.True((await verifyTokenService.RefreshAsync(adminRefresh, CancellationToken.None)).IsSuccess);

        var audit = await verifyCtx.AuditLogs.SingleAsync();
        Assert.Equal("LOCK_USER", audit.Action);
        Assert.Equal("User", audit.EntityType);
        Assert.Equal(learner.Id.ToString(), audit.EntityId);
        Assert.Equal(admin.Id, audit.ActorUserId);
        Assert.Equal("10.0.0.5", audit.IpAddress);
        Assert.Contains("\"revokedRefreshTokens\":2", audit.DetailsJson, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    public async Task UpdateStatusAsync_Unlock_restores_Active_status_and_records_audit_log()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        await using (var lockCtx = db.NewContext())
        {
            await CreateSut(lockCtx, admin.Id).UpdateStatusAsync(
                learner.Id,
                new UpdateUserStatusRequest(UserStatus.Locked),
                CancellationToken.None);
        }

        await using (var unlockCtx = db.NewContext())
        {
            var res = await CreateSut(unlockCtx, admin.Id).UpdateStatusAsync(
                learner.Id,
                new UpdateUserStatusRequest(UserStatus.Active),
                CancellationToken.None);

            Assert.True(res.IsSuccess);
            Assert.Equal(UserStatus.Active, res.Value!.Status);
        }

        await using var verifyCtx = db.NewContext();
        var audits = await verifyCtx.AuditLogs.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, audits.Count);
        Assert.Equal("UNLOCK_USER", audits[1].Action);
    }

    [Theory]
    [Trait("Requirement", "FR-011")]
    [InlineData(UserStatus.Locked)]
    [InlineData(UserStatus.Active)]
    [InlineData(UserStatus.Deleted)]
    public async Task UpdateStatusAsync_rejects_when_admin_attempts_to_lock_or_modify_self(UserStatus attemptedStatus)
    {
        var db = new TestDb();
        var (admin, _) = await SeedAdminAndLearnerAsync(db);

        await using (var ctx = db.NewContext())
        {
            var sut = CreateSut(ctx, admin.Id);
            var res = await sut.UpdateStatusAsync(
                admin.Id,
                new UpdateUserStatusRequest(attemptedStatus),
                CancellationToken.None);

            Assert.False(res.IsSuccess);
            Assert.Equal(AdminUserError.SelfLockForbidden, res.Error);
        }

        await using var verifyCtx = db.NewContext();
        var persistedAdmin = await verifyCtx.Users.SingleAsync(u => u.Id == admin.Id);
        Assert.Equal(UserStatus.Active, persistedAdmin.Status);
        Assert.Empty(await verifyCtx.AuditLogs.ToListAsync());
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    public async Task UpdateRolesAsync_updates_roles_records_audit_log_and_applies_on_next_token_refresh()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        string initialRefreshToken;
        await using (var issueCtx = db.NewContext())
        {
            var initialAuth = await CreateTokenService(issueCtx).IssueAsync(learner, CancellationToken.None);
            Assert.Equal(["User"], initialAuth.User.Roles);
            initialRefreshToken = initialAuth.RefreshToken;
        }

        await using (var updateCtx = db.NewContext())
        {
            var res = await CreateSut(updateCtx, admin.Id).UpdateRolesAsync(
                learner.Id,
                new UpdateUserRolesRequest([RoleIds.Editor, RoleIds.User, RoleIds.Editor]),
                CancellationToken.None);

            Assert.True(res.IsSuccess);
            Assert.Equal(["User", "Editor"], res.Value!.Roles);
        }

        await using var refreshCtx = db.NewContext();
        var refreshed = await CreateTokenService(refreshCtx).RefreshAsync(initialRefreshToken, CancellationToken.None);
        Assert.True(refreshed.IsSuccess);
        Assert.Equal(["User", "Editor"], refreshed.Value!.User.Roles);

        var jwt = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler()
            .ReadJsonWebToken(refreshed.Value.AccessToken);
        Assert.Equal(["User", "Editor"], jwt.Claims.Where(c => c.Type == "role").Select(c => c.Value));

        var audit = await refreshCtx.AuditLogs.SingleAsync();
        Assert.Equal("UPDATE_USER_ROLES", audit.Action);
        Assert.Equal("User", audit.EntityType);
        Assert.Equal(learner.Id.ToString(), audit.EntityId);
        Assert.Equal(admin.Id, audit.ActorUserId);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task UpdateRolesAsync_rejects_when_admin_attempts_to_change_own_roles()
    {
        var db = new TestDb();
        var (admin, _) = await SeedAdminAndLearnerAsync(db);

        var attempts = new[]
        {
            new UpdateUserRolesRequest([RoleIds.User]),
            new UpdateUserRolesRequest([RoleIds.Editor]),
            new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor, RoleIds.Admin]),
            new UpdateUserRolesRequest([])
        };

        foreach (var attempt in attempts)
        {
            await using var ctx = db.NewContext();
            var res = await CreateSut(ctx, admin.Id).UpdateRolesAsync(admin.Id, attempt, CancellationToken.None);
            Assert.False(res.IsSuccess);
            Assert.Equal(AdminUserError.SelfRoleChangeForbidden, res.Error);
        }

        await using var verifyCtx = db.NewContext();
        var roles = await verifyCtx.UserRoles.Where(r => r.UserId == admin.Id).ToListAsync();
        Assert.Single(roles, r => r.RoleId == RoleIds.Admin);
        Assert.Empty(await verifyCtx.AuditLogs.ToListAsync());
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task UpdateRolesAsync_and_UpdateStatusAsync_protect_last_active_admin_and_validate_inputs()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);
        var externalActorId = Guid.NewGuid();

        await using var ctx = db.NewContext();
        var sut = CreateSut(ctx, externalActorId);

        var demoteLastAdmin = await sut.UpdateRolesAsync(
            admin.Id,
            new UpdateUserRolesRequest([RoleIds.User]),
            CancellationToken.None);
        Assert.Equal(AdminUserError.LastAdminProtected, demoteLastAdmin.Error);

        var lockLastAdmin = await sut.UpdateStatusAsync(
            admin.Id,
            new UpdateUserStatusRequest(UserStatus.Locked),
            CancellationToken.None);
        Assert.Equal(AdminUserError.LastAdminProtected, lockLastAdmin.Error);

        var emptyRoles = await sut.UpdateRolesAsync(
            learner.Id,
            new UpdateUserRolesRequest([]),
            CancellationToken.None);
        Assert.Equal(AdminUserError.InvalidRoles, emptyRoles.Error);

        var unknownRole = await sut.UpdateRolesAsync(
            learner.Id,
            new UpdateUserRolesRequest([RoleIds.User, 999]),
            CancellationToken.None);
        Assert.Equal(AdminUserError.InvalidRoles, unknownRole.Error);

        var missingUser = await sut.UpdateRolesAsync(
            Guid.NewGuid(),
            new UpdateUserRolesRequest([RoleIds.User]),
            CancellationToken.None);
        Assert.Equal(AdminUserError.NotFound, missingUser.Error);

        var invalidStatus = await sut.UpdateStatusAsync(
            learner.Id,
            new UpdateUserStatusRequest(UserStatus.Deleted),
            CancellationToken.None);
        Assert.Equal(AdminUserError.InvalidStatus, invalidStatus.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task ListAsync_filters_by_status_role_and_case_insensitive_search_query()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        User lockedEditor;
        await using (var seedCtx = db.NewContext())
        {
            lockedEditor = new User("editor.khoa@renmei.vn", "hash-ed", "Biên Tập Viên", FixedNow.UtcDateTime, emailConfirmed: true);
            lockedEditor.AddRole(RoleIds.User);
            lockedEditor.AddRole(RoleIds.Editor);
            lockedEditor.UpdateStatusByAdmin(UserStatus.Locked, admin.Id);
            seedCtx.Users.Add(lockedEditor);
            await seedCtx.SaveChangesAsync();
        }

        await using var ctx = db.NewContext();
        var sut = CreateSut(ctx, admin.Id);

        var lockedOnly = await sut.ListAsync(
            new ListAdminUsersRequest { Status = UserStatus.Locked },
            CancellationToken.None);
        var singleLocked = Assert.Single(lockedOnly.Items);
        Assert.Equal(lockedEditor.Id, singleLocked.Id);

        var editorRoleOnly = await sut.ListAsync(
            new ListAdminUsersRequest { Role = "editor" },
            CancellationToken.None);
        var singleEditor = Assert.Single(editorRoleOnly.Items);
        Assert.Equal(lockedEditor.Id, singleEditor.Id);

        var byQuery = await sut.ListAsync(
            new ListAdminUsersRequest { Q = "HỌC VIÊN" },
            CancellationToken.None);
        var matchedLearner = Assert.Single(byQuery.Items);
        Assert.Equal(learner.Id, matchedLearner.Id);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task DeleteAsync_soft_deletes_user_revokes_all_active_refresh_tokens_records_audit_log_and_blocks_self_or_last_admin()
    {
        var db = new TestDb();
        var (admin, learner) = await SeedAdminAndLearnerAsync(db);

        string learnerRefresh1;
        string learnerRefresh2;
        string adminRefresh;
        await using (var issueCtx = db.NewContext())
        {
            var tokens = CreateTokenService(issueCtx);
            learnerRefresh1 = (await tokens.IssueAsync(learner, CancellationToken.None)).RefreshToken;
            learnerRefresh2 = (await tokens.IssueAsync(learner, CancellationToken.None)).RefreshToken;
            adminRefresh = (await tokens.IssueAsync(admin, CancellationToken.None)).RefreshToken;
        }

        // 1. Chặn Admin tự xóa tài khoản của chính mình (AC-03)
        await using (var selfDeleteCtx = db.NewContext())
        {
            var selfRes = await CreateSut(selfDeleteCtx, admin.Id).DeleteAsync(admin.Id, CancellationToken.None);
            Assert.False(selfRes.IsSuccess);
            Assert.Equal(AdminUserError.SelfDeleteForbidden, selfRes.Error);
        }

        // 2. Chặn xóa Admin đang hoạt động cuối cùng
        await using (var lastAdminCtx = db.NewContext())
        {
            var lastAdminRes = await CreateSut(lastAdminCtx, Guid.NewGuid()).DeleteAsync(admin.Id, CancellationToken.None);
            Assert.False(lastAdminRes.IsSuccess);
            Assert.Equal(AdminUserError.LastAdminProtected, lastAdminRes.Error);
        }

        // 3. Xóa mềm tài khoản học viên -> Status = Deleted, thu hồi toàn bộ Refresh Token và ghi DELETE_USER
        await using (var deleteCtx = db.NewContext())
        {
            var delRes = await CreateSut(deleteCtx, admin.Id).DeleteAsync(learner.Id, CancellationToken.None);
            Assert.True(delRes.IsSuccess);
            Assert.Equal(UserStatus.Deleted, delRes.Value!.Status);
        }

        // 4. Gọi xóa lặp lại trên tài khoản đã xóa -> UserDeleted
        await using (var duplicateDeleteCtx = db.NewContext())
        {
            var dupRes = await CreateSut(duplicateDeleteCtx, admin.Id).DeleteAsync(learner.Id, CancellationToken.None);
            Assert.False(dupRes.IsSuccess);
            Assert.Equal(AdminUserError.UserDeleted, dupRes.Error);
        }

        await using var verifyCtx = db.NewContext();
        var deletedLearner = await verifyCtx.Users.SingleAsync(u => u.Id == learner.Id);
        Assert.Equal(UserStatus.Deleted, deletedLearner.Status);
        Assert.Equal(FixedNow.UtcDateTime, deletedLearner.DeletedAt);

        var verifyTokens = CreateTokenService(verifyCtx);
        Assert.Equal(AuthError.InvalidRefreshToken, (await verifyTokens.RefreshAsync(learnerRefresh1, CancellationToken.None)).Error);
        Assert.Equal(AuthError.InvalidRefreshToken, (await verifyTokens.RefreshAsync(learnerRefresh2, CancellationToken.None)).Error);
        Assert.True((await verifyTokens.RefreshAsync(adminRefresh, CancellationToken.None)).IsSuccess);

        var audit = await verifyCtx.AuditLogs.SingleAsync();
        Assert.Equal("DELETE_USER", audit.Action);
        Assert.Equal("User", audit.EntityType);
        Assert.Equal(learner.Id.ToString(), audit.EntityId);
        Assert.Contains("\"revokedRefreshTokens\":2", audit.DetailsJson, StringComparison.Ordinal);
    }
}
