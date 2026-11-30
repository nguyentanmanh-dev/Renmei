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
    }
}
