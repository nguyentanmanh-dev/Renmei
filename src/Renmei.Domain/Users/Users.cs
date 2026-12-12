using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Users;

public class User
{
    public const int MinJlptLevel = 1;
    public const int MaxJlptLevel = 5;
    public const int DefaultStarterJlptLevel = MaxJlptLevel;

    private readonly List<UserRole> _roles = [];

    private User() { }

    public User(
        string email,
        string passwordHash,
        string? displayName,
        string timeZone,
        DateTime nowUtc,
        int dailyNewCardGoal = 10)
    {
        if (string.IsNullOrWhiteSpace(email)) throw new ArgumentException("Email is required.", nameof(email));
        if (string.IsNullOrWhiteSpace(passwordHash)) throw new ArgumentException("PasswordHash is required.", nameof(passwordHash));
        if (string.IsNullOrWhiteSpace(timeZone)) throw new ArgumentException("TimeZone is required.", nameof(timeZone));

        Id = Guid.NewGuid();
        Email = email.Trim();
        PasswordHash = passwordHash;
        DisplayName = displayName?.Trim();
        DailyNewCardGoal = dailyNewCardGoal;
        TimeZone = timeZone;
        Status = UserStatus.Active;
        EmailConfirmed = false;
        CreatedAt = nowUtc;
    }

    public Guid Id { get; private set; }
    public string Email { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public string? DisplayName { get; private set; }
    public int? CurrentLevel { get; private set; }
    public int DailyNewCardGoal { get; private set; }
    public string TimeZone { get; private set; } = null!;
    public UserStatus Status { get; private set; }
    public bool EmailConfirmed { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? LastLoginAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    public IReadOnlyCollection<UserRole> Roles => _roles;

    public User(
        string email,
        string passwordHash,
        string? displayName,
        DateTime nowUtc,
        bool emailConfirmed,
        string timeZone = "UTC")
        : this(email, passwordHash, displayName, timeZone, nowUtc)
    {
        EmailConfirmed = emailConfirmed;
    }

    public void AddRole(int roleId) => _roles.Add(new UserRole(Id, roleId));

    public bool HasRole(int roleId) => _roles.Any(r => r.RoleId == roleId);

    public void UpdateStatusByAdmin(UserStatus newStatus, Guid actorUserId)
    {
        if (actorUserId == Guid.Empty)
        {
            throw new DomainException("admin-actor-required", "Administrator identity is required.");
        }

        if (Id == actorUserId)
        {
            throw new DomainException(
                "admin-self-lock-forbidden",
                "Administrators cannot lock or change the status of their own account.");
        }

        if (Status == UserStatus.Deleted)
        {
            throw new DomainException("user-deleted", "Cannot change the status of a deleted user account.");
        }

        if (newStatus is not (UserStatus.Active or UserStatus.Locked))
        {
            throw new DomainException("user-invalid-status", $"Status '{newStatus}' is not supported for admin status updates.");
        }

        Status = newStatus;
    }

    public void ReplaceRolesByAdmin(IEnumerable<int> roleIds, Guid actorUserId)
    {
        ArgumentNullException.ThrowIfNull(roleIds);

        if (actorUserId == Guid.Empty)
        {
            throw new DomainException("admin-actor-required", "Administrator identity is required.");
        }

        if (Id == actorUserId)
        {
            throw new DomainException(
                "admin-self-role-change-forbidden",
                "Administrators cannot change their own roles.");
        }

        if (Status == UserStatus.Deleted)
        {
            throw new DomainException("user-deleted", "Cannot modify roles of a deleted user account.");
        }

        var distinctRoleIds = roleIds.Distinct().OrderBy(id => id).ToList();
        if (distinctRoleIds.Count == 0)
        {
            throw new DomainException("user-roles-empty", "A user account must have at least one role.");
        }

        _roles.RemoveAll(existing => !distinctRoleIds.Contains(existing.RoleId));
        foreach (var roleId in distinctRoleIds)
        {
            if (_roles.All(existing => existing.RoleId != roleId))
            {
                _roles.Add(new UserRole(Id, roleId));
            }
        }
    }

    public void SoftDelete(Guid actorUserId, DateTime nowUtc)
    {
        if (actorUserId == Guid.Empty)
        {
            throw new DomainException("user-actor-required", "Actor identity is required.");
        }

        if (Id == actorUserId && HasRole(RoleIds.Admin))
        {
            throw new DomainException(
                "admin-self-delete-forbidden",
                "Administrators cannot delete their own account.");
        }

        if (Status == UserStatus.Deleted)
        {
            return;
        }

        Status = UserStatus.Deleted;
        DeletedAt = nowUtc;
    }

    public TimeOnly? PreferredStudyTime { get; private set; }

    public int EffectiveJlptLevel => CurrentLevel ?? DefaultStarterJlptLevel;

    public void SetCurrentLevel(int level)
    {
        if (level is < MinJlptLevel or > MaxJlptLevel)
        {
            throw new DomainException(
                "user-invalid-level",
                $"JLPT level must be between {MinJlptLevel} (N1) and {MaxJlptLevel} (N5).");
        }

        CurrentLevel = level;
    }

    public bool IsKanjiLevelUnlocked(int kanjiJlptLevel)
    {
        if (kanjiJlptLevel is < MinJlptLevel or > MaxJlptLevel)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kanjiJlptLevel),
                $"Kanji JLPT level must be between {MinJlptLevel} and {MaxJlptLevel}.");
        }

        // Trong quy ước JLPT số nguyên 5..1 (N5 dễ nhất = 5, N1 khó nhất = 1):
        // Người học ở trình độ L được mở khóa các chữ từ N5 (5) tới đúng trình độ L (kanjiJlptLevel >= L).
        return kanjiJlptLevel >= EffectiveJlptLevel;
    }

    public void SetPreferredStudyTime(TimeOnly? value)
    {
        PreferredStudyTime = value;
    }

    public bool CanSignIn => Status == UserStatus.Active;

    public void RecordLogin(DateTime nowUtc)
    {
        LastLoginAt = nowUtc;
    }

    public void ChangePasswordHash(string newHash)
    {
        if (string.IsNullOrWhiteSpace(newHash))
        {
            throw new DomainException("auth-invalid-password-hash", "Password hash cannot be empty.");
        }

        PasswordHash = newHash;
    }
}