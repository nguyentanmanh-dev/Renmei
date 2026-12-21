using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace Renmei.AdminWeb.Auth;

public sealed class AdminAuthenticationStateProvider : AuthenticationStateProvider, IDisposable
{
    private static readonly AuthenticationState AnonymousState =
        new(new ClaimsPrincipal(new ClaimsIdentity()));

    private readonly IAdminAuthService _authService;

    public AdminAuthenticationStateProvider(IAdminAuthService authService)
    {
        ArgumentNullException.ThrowIfNull(authService);
        _authService = authService;
        _authService.SessionChanged += OnSessionChanged;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var session = await _authService.GetValidSessionAsync();
        return session is null
            ? AnonymousState
            : new AuthenticationState(JwtTokenParser.BuildClaimsPrincipal(session));
    }

    public void Dispose()
    {
        _authService.SessionChanged -= OnSessionChanged;
    }

    private void OnSessionChanged(AdminAuthSession? session)
    {
        var nextState = session is null
            ? AnonymousState
            : new AuthenticationState(JwtTokenParser.BuildClaimsPrincipal(session));

        NotifyAuthenticationStateChanged(Task.FromResult(nextState));
    }
}
