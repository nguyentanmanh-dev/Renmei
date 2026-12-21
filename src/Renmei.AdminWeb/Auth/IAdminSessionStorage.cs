namespace Renmei.AdminWeb.Auth;

public interface IAdminSessionStorage
{
    AdminAuthSession? CurrentSession { get; }

    ValueTask<AdminAuthSession?> LoadAsync(CancellationToken ct = default);

    ValueTask SaveAsync(AdminAuthSession session, CancellationToken ct = default);

    ValueTask ClearAsync(CancellationToken ct = default);
}
