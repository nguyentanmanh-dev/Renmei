namespace Renmei.AdminWeb.Auth;

public interface IAdminAuthService
{
    event Action<AdminAuthSession?>? SessionChanged;

    Task<AdminLoginResult> LoginAsync(string email, string password, CancellationToken ct = default);

    Task<AdminAuthSession?> GetValidSessionAsync(CancellationToken ct = default);

    Task<AdminAuthSession?> TryRefreshSessionAsync(CancellationToken ct = default);

    Task LogoutAsync(CancellationToken ct = default);
}
