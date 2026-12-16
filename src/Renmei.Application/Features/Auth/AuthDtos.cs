using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Auth;

public enum AuthError
{
    InvalidInput,
    EmailTaken,
    InvalidCredentials,
    AccountLocked,
    InvalidRefreshToken
}

public sealed record AuthResult<T>(T? Value, AuthError? Error = null, string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public sealed record RegisterCommand(
    string Email,
    string Password,
    string? DisplayName,
    string? TimeZone = null);

public sealed record RegisterRequest(
    [Required, StringLength(256)] string Email,
    [Required, StringLength(128, MinimumLength = 8)] string Password,
    [StringLength(100)] string? DisplayName,
    [StringLength(64)] string? TimeZone = null);

public sealed record LoginRequest(
    [Required, StringLength(256)] string Email,
    [Required, StringLength(128)] string Password);

public sealed record RefreshRequest(
    [Required, StringLength(256)] string RefreshToken);

public sealed record UserProfileDto(
    Guid Id,
    string Email,
    string? DisplayName,
    IReadOnlyList<string> Roles,
    int? CurrentLevel = null,
    int DailyNewCardGoal = 10,
    string TimeZone = "UTC",
    string? PreferredStudyTime = null,
    bool EmailConfirmed = false)
{
    public static UserProfileDto FromUser(User user, IReadOnlyList<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);

        return new UserProfileDto(
            Id: user.Id,
            Email: user.Email,
            DisplayName: user.DisplayName,
            Roles: roles,
            CurrentLevel: user.CurrentLevel,
            DailyNewCardGoal: user.DailyNewCardGoal,
            TimeZone: user.TimeZone,
            PreferredStudyTime: user.PreferredStudyTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
            EmailConfirmed: user.EmailConfirmed);
    }
}

public sealed record AuthResponseDto(
    string AccessToken,
    string RefreshToken,
    int ExpiresInSeconds,
    UserProfileDto User);