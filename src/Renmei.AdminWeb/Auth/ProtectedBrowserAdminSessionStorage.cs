using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.JSInterop;

namespace Renmei.AdminWeb.Auth;

public sealed class ProtectedBrowserAdminSessionStorage(
    ProtectedSessionStorage protectedStorage) : IAdminSessionStorage
{
    public const string StorageKey = "renmei.admin.auth.v1";

    private AdminAuthSession? _cachedSession;
    private bool _hydratedFromBrowser;

    public AdminAuthSession? CurrentSession => _cachedSession;

    public async ValueTask<AdminAuthSession?> LoadAsync(CancellationToken ct = default)
    {
        if (_hydratedFromBrowser && _cachedSession is not null)
        {
            return _cachedSession;
        }

        try
        {
            var result = await protectedStorage.GetAsync<AdminAuthSession>(StorageKey);
            _hydratedFromBrowser = true;
            _cachedSession = result.Success ? result.Value : null;
            return _cachedSession;
        }
        catch (Exception ex) when (IsInteropUnavailableDuringPrerenderOrDisconnect(ex))
        {
            // Trong pha prerender tĩnh (trước khi circuit SignalR kết nối), JS interop chưa sẵn sàng -> trả phiên bộ nhớ tạm an toàn.
            return _cachedSession;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Khóa Data Protection đã xoay vòng hoặc payload hỏng -> dọn sạch phiên cũ.
            await ClearAsync(ct);
            return null;
        }
    }

    public async ValueTask SaveAsync(AdminAuthSession session, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        _cachedSession = session;
        _hydratedFromBrowser = true;

        try
        {
            await protectedStorage.SetAsync(StorageKey, session);
        }
        catch (Exception ex) when (IsInteropUnavailableDuringPrerenderOrDisconnect(ex))
        {
            // Đã giữ phiên trong bộ nhớ của circuit hiện tại.
        }
    }

    public async ValueTask ClearAsync(CancellationToken ct = default)
    {
        _cachedSession = null;
        _hydratedFromBrowser = true;

        try
        {
            await protectedStorage.DeleteAsync(StorageKey);
        }
        catch (Exception ex) when (IsInteropUnavailableDuringPrerenderOrDisconnect(ex))
        {
            // Bỏ qua khi circuit đã ngắt kết nối.
        }
    }

    private static bool IsInteropUnavailableDuringPrerenderOrDisconnect(Exception ex)
        => ex is InvalidOperationException or JSDisconnectedException or TaskCanceledException;
}
