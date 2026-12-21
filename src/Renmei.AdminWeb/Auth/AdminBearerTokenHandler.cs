using System.Net;
using System.Net.Http.Headers;

namespace Renmei.AdminWeb.Auth;

public sealed class AdminBearerTokenHandler(
    IAdminAuthService authService) : DelegatingHandler
{
    public const string AuthenticatedHttpClientName = "RenmeiAdminApi";

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var session = await authService.GetValidSessionAsync(cancellationToken);
        if (session is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized || session is null)
        {
            return response;
        }

        var refreshed = await authService.TryRefreshSessionAsync(cancellationToken);
        if (refreshed is null || string.Equals(refreshed.AccessToken, session.AccessToken, StringComparison.Ordinal))
        {
            return response;
        }

        var retryRequest = await TryCloneHttpRequestAsync(request, cancellationToken);
        if (retryRequest is null)
        {
            return response;
        }

        response.Dispose();
        retryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        return await base.SendAsync(retryRequest, cancellationToken);
    }

    private static async Task<HttpRequestMessage?> TryCloneHttpRequestAsync(
        HttpRequestMessage original,
        CancellationToken ct)
    {
        var clone = new HttpRequestMessage(original.Method, original.RequestUri)
        {
            Version = original.Version,
            VersionPolicy = original.VersionPolicy
        };

        foreach (var header in original.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (original.Content is not null)
        {
            var bytes = await original.Content.ReadAsByteArrayAsync(ct);
            var contentClone = new ByteArrayContent(bytes);
            foreach (var header in original.Content.Headers)
            {
                contentClone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            clone.Content = contentClone;
        }

        return clone;
    }
}
