using System.ComponentModel.DataAnnotations;

namespace Renmei.AdminWeb.Auth;

public sealed class AdminLoginInputModel
{
    [Required(ErrorMessage = "Vui lòng nhập địa chỉ Email quản trị.")]
    [EmailAddress(ErrorMessage = "Định dạng địa chỉ Email không hợp lệ.")]
    [StringLength(256, ErrorMessage = "Email không vượt quá 256 ký tự.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Mật khẩu phải từ 8 đến 128 ký tự.")]
    public string Password { get; set; } = string.Empty;
}

public sealed record ApiLoginRequest(string Email, string Password);

public sealed record ApiRefreshRequest(string RefreshToken);

public sealed record ApiUserProfileDto(
    Guid Id,
    string Email,
    string? DisplayName,
    IReadOnlyList<string>? Roles = null);

public sealed record ApiTokenResponseDto(
    string AccessToken,
    string RefreshToken,
    int ExpiresInSeconds,
    ApiUserProfileDto? User = null);

public sealed record AdminAuthSession(
    Guid UserId,
    string Email,
    string? DisplayName,
    IReadOnlyList<string> Roles,
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc)
{
    public string EffectiveDisplayName
        => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim() : Email;

    public string PrimaryRoleLabel
        => AdminAuthorizationPolicies.IsAdmin(Roles)
            ? AdminAuthorizationPolicies.RoleAdmin
            : AdminAuthorizationPolicies.HasPortalAccess(Roles)
                ? AdminAuthorizationPolicies.RoleEditor
                : AdminAuthorizationPolicies.RoleUser;
}

public enum AdminLoginError
{
    InvalidInput,
    InvalidCredentials,
    AccountLocked,
    ForbiddenRole,
    ApiUnavailable
}

public sealed record AdminLoginResult(
    bool IsSuccess,
    AdminAuthSession? Session = null,
    AdminLoginError? Error = null,
    string? ErrorMessage = null)
{
    public static AdminLoginResult Success(AdminAuthSession session)
        => new(true, session);

    public static AdminLoginResult Fail(AdminLoginError error, string message)
        => new(false, null, error, message);
}
