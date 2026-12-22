using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Users;

namespace Renmei.Domain.Tests.Users;

public sealed class UserDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void UpdateStatusByAdmin_locks_and_unlocks_other_user()
    {
        var adminId = Guid.NewGuid();
        var user = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);
        user.AddRole(RoleIds.User);

        user.UpdateStatusByAdmin(UserStatus.Locked, adminId);
        Assert.Equal(UserStatus.Locked, user.Status);
        Assert.False(user.CanSignIn);

        user.UpdateStatusByAdmin(UserStatus.Active, adminId);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.True(user.CanSignIn);
    }

    [Theory]
    [Trait("Requirement", "FR-011")]
    [InlineData(UserStatus.Locked)]
    [InlineData(UserStatus.Active)]
    [InlineData(UserStatus.Deleted)]
    public void UpdateStatusByAdmin_throws_when_admin_attempts_to_modify_own_status(UserStatus attemptedStatus)
    {
        var admin = new User("admin@renmei.vn", "hash", "Admin", FixedNow, emailConfirmed: true);
        admin.AddRole(RoleIds.Admin);

        var ex = Assert.Throws<DomainException>(() => admin.UpdateStatusByAdmin(attemptedStatus, admin.Id));
        Assert.Equal("admin-self-lock-forbidden", ex.Code);
        Assert.Equal(UserStatus.Active, admin.Status);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void UpdateStatusByAdmin_throws_for_deleted_user_or_unsupported_status()
    {
        var adminId = Guid.NewGuid();
        var user = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);
        user.AddRole(RoleIds.User);

        var invalidStatusEx = Assert.Throws<DomainException>(() => user.UpdateStatusByAdmin(UserStatus.Deleted, adminId));
        Assert.Equal("user-invalid-status", invalidStatusEx.Code);

        user.SoftDelete(user.Id, FixedNow);
        var deletedEx = Assert.Throws<DomainException>(() => user.UpdateStatusByAdmin(UserStatus.Active, adminId));
        Assert.Equal("user-deleted", deletedEx.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void ReplaceRolesByAdmin_updates_roles_cleanly_and_deduplicates()
    {
        var adminId = Guid.NewGuid();
        var user = new User("editor@renmei.vn", "hash", "Editor", FixedNow, emailConfirmed: true);
        user.AddRole(RoleIds.User);
        user.AddRole(RoleIds.Admin);

        user.ReplaceRolesByAdmin([RoleIds.Editor, RoleIds.User, RoleIds.Editor], adminId);

        Assert.Equal(2, user.Roles.Count);
        Assert.True(user.HasRole(RoleIds.User));
        Assert.True(user.HasRole(RoleIds.Editor));
        Assert.False(user.HasRole(RoleIds.Admin));
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void ReplaceRolesByAdmin_throws_when_admin_attempts_to_change_own_roles()
    {
        var admin = new User("admin@renmei.vn", "hash", "Admin", FixedNow, emailConfirmed: true);
        admin.AddRole(RoleIds.Admin);

        var demoteEx = Assert.Throws<DomainException>(() => admin.ReplaceRolesByAdmin([RoleIds.User], admin.Id));
        Assert.Equal("admin-self-role-change-forbidden", demoteEx.Code);

        var modifyEx = Assert.Throws<DomainException>(() => admin.ReplaceRolesByAdmin([RoleIds.User, RoleIds.Editor, RoleIds.Admin], admin.Id));
        Assert.Equal("admin-self-role-change-forbidden", modifyEx.Code);

        Assert.Single(admin.Roles, r => r.RoleId == RoleIds.Admin);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void ReplaceRolesByAdmin_throws_when_roles_empty_or_user_deleted()
    {
        var adminId = Guid.NewGuid();
        var user = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);
        user.AddRole(RoleIds.User);

        var emptyEx = Assert.Throws<DomainException>(() => user.ReplaceRolesByAdmin([], adminId));
        Assert.Equal("user-roles-empty", emptyEx.Code);

        user.SoftDelete(user.Id, FixedNow);
        var deletedEx = Assert.Throws<DomainException>(() => user.ReplaceRolesByAdmin([RoleIds.Editor], adminId));
        Assert.Equal("user-deleted", deletedEx.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void SoftDelete_blocks_admin_from_deleting_self_and_allows_regular_user()
    {
        var admin = new User("admin@renmei.vn", "hash", "Admin", FixedNow, emailConfirmed: true);
        admin.AddRole(RoleIds.Admin);

        var ex = Assert.Throws<DomainException>(() => admin.SoftDelete(admin.Id, FixedNow));
        Assert.Equal("admin-self-delete-forbidden", ex.Code);
        Assert.Equal(UserStatus.Active, admin.Status);
        Assert.Null(admin.DeletedAt);

        var learner = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);
        learner.AddRole(RoleIds.User);
        learner.SoftDelete(learner.Id, FixedNow);
        Assert.Equal(UserStatus.Deleted, learner.Status);
        Assert.Equal(FixedNow, learner.DeletedAt);

        // Gọi SoftDelete lặp lại giữ nguyên dấu thời gian DeletedAt ban đầu
        learner.SoftDelete(learner.Id, FixedNow.AddHours(5));
        Assert.Equal(FixedNow, learner.DeletedAt);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void DeleteByAdmin_soft_deletes_other_account_and_blocks_self_delete_already_deleted_or_empty_actor()
    {
        var admin = new User("admin@renmei.vn", "hash", "Admin", FixedNow, emailConfirmed: true);
        admin.AddRole(RoleIds.Admin);

        var selfEx = Assert.Throws<DomainException>(() => admin.DeleteByAdmin(admin.Id, FixedNow));
        Assert.Equal("admin-self-delete-forbidden", selfEx.Code);
        Assert.Equal(UserStatus.Active, admin.Status);
        Assert.Null(admin.DeletedAt);

        var learner = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);
        learner.AddRole(RoleIds.User);

        var emptyActorEx = Assert.Throws<DomainException>(() => learner.DeleteByAdmin(Guid.Empty, FixedNow));
        Assert.Equal("admin-actor-required", emptyActorEx.Code);

        learner.DeleteByAdmin(admin.Id, FixedNow);
        Assert.Equal(UserStatus.Deleted, learner.Status);
        Assert.Equal(FixedNow, learner.DeletedAt);

        var alreadyDeletedEx = Assert.Throws<DomainException>(() => learner.DeleteByAdmin(admin.Id, FixedNow.AddMinutes(5)));
        Assert.Equal("user-deleted", alreadyDeletedEx.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public void Constructor_guards_required_fields_and_ChangePasswordHash_validates_non_empty_hash()
    {
        Assert.Throws<ArgumentException>(() => new User("", "hash", null, "UTC", FixedNow));
        Assert.Throws<ArgumentException>(() => new User("user@renmei.vn", "   ", null, "UTC", FixedNow));
        Assert.Throws<ArgumentException>(() => new User("user@renmei.vn", "hash", null, "", FixedNow));

        var user = new User("  user@renmei.vn  ", "initial-hash", "  Minh Anh  ", "Asia/Ho_Chi_Minh", FixedNow);
        Assert.Equal("user@renmei.vn", user.Email);
        Assert.Equal("Minh Anh", user.DisplayName);

        user.ChangePasswordHash("upgraded-hash");
        Assert.Equal("upgraded-hash", user.PasswordHash);

        var ex = Assert.Throws<DomainException>(() => user.ChangePasswordHash("   "));
        Assert.Equal("auth-invalid-password-hash", ex.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public void Admin_and_delete_operations_require_non_empty_actor_identity()
    {
        var user = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: false);
        user.AddRole(RoleIds.User);

        var statusEx = Assert.Throws<DomainException>(() => user.UpdateStatusByAdmin(UserStatus.Locked, Guid.Empty));
        Assert.Equal("admin-actor-required", statusEx.Code);

        var rolesEx = Assert.Throws<DomainException>(() => user.ReplaceRolesByAdmin([RoleIds.Editor], Guid.Empty));
        Assert.Equal("admin-actor-required", rolesEx.Code);

        Assert.Throws<ArgumentNullException>(() => user.ReplaceRolesByAdmin(null!, Guid.NewGuid()));

        var deleteEx = Assert.Throws<DomainException>(() => user.SoftDelete(Guid.Empty, FixedNow));
        Assert.Equal("user-actor-required", deleteEx.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-004")]
    public void EffectiveJlptLevel_SetCurrentLevel_and_IsKanjiLevelUnlocked_enforce_JLPT_5_to_1_progression_rules()
    {
        var user = new User("learner@renmei.vn", "hash", "Learner", FixedNow, emailConfirmed: true);

        // Mặc định khi chưa làm Placement Test: CurrentLevel = null -> EffectiveJlptLevel = 5 (N5)
        Assert.Null(user.CurrentLevel);
        Assert.Equal(5, user.EffectiveJlptLevel);
        Assert.True(user.IsKanjiLevelUnlocked(5));
        Assert.False(user.IsKanjiLevelUnlocked(4));
        Assert.False(user.IsKanjiLevelUnlocked(3));
        Assert.False(user.IsKanjiLevelUnlocked(2));
        Assert.False(user.IsKanjiLevelUnlocked(1));

        // Khi người học ở trình độ N3 (level = 3): mở khóa N5 (5), N4 (4), N3 (3); khóa N2 (2) và N1 (1)
        user.SetCurrentLevel(3);
        Assert.Equal(3, user.CurrentLevel);
        Assert.Equal(3, user.EffectiveJlptLevel);
        Assert.True(user.IsKanjiLevelUnlocked(5));
        Assert.True(user.IsKanjiLevelUnlocked(4));
        Assert.True(user.IsKanjiLevelUnlocked(3));
        Assert.False(user.IsKanjiLevelUnlocked(2));
        Assert.False(user.IsKanjiLevelUnlocked(1));

        // Khi đạt N1 (level = 1): mở khóa toàn bộ N5..N1
        user.SetCurrentLevel(1);
        for (var lvl = 1; lvl <= 5; lvl++)
        {
            Assert.True(user.IsKanjiLevelUnlocked(lvl));
        }

        var lowEx = Assert.Throws<DomainException>(() => user.SetCurrentLevel(0));
        Assert.Equal("user-invalid-level", lowEx.Code);
        var highEx = Assert.Throws<DomainException>(() => user.SetCurrentLevel(6));
        Assert.Equal("user-invalid-level", highEx.Code);

        Assert.Throws<ArgumentOutOfRangeException>(() => user.IsKanjiLevelUnlocked(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => user.IsKanjiLevelUnlocked(6));
    }
}
