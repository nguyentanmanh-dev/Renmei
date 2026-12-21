using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace Renmei.AdminWeb.Auth;

public sealed record ParsedJwtToken(
    Guid? UserId,
    string? TokenId,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? NotBeforeUtc,
    IReadOnlyList<string> Roles);

public static class JwtTokenParser
{
    public const string AuthenticationType = "RenmeiJwt";

    private static readonly string[] RoleClaimKeys =
    [
        "role",
        "roles",
        ClaimTypes.Role
    ];

    public static bool TryParseJwtClaims(string? jwt, out ParsedJwtToken parsed)
    {
        parsed = new ParsedJwtToken(null, null, null, null, []);

        if (string.IsNullOrWhiteSpace(jwt))
        {
            return false;
        }

        var parts = jwt.Trim().Split('.');
        if (parts.Length != 3 || parts.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        if (!TryDecodeBase64Url(parts[1], out var payloadBytes))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            Guid? userId = null;
            if (TryGetString(root, "sub", out var subRaw) && Guid.TryParse(subRaw, out var parsedSub))
            {
                userId = parsedSub;
            }
            else if (TryGetString(root, ClaimTypes.NameIdentifier, out var nameIdRaw)
                     && Guid.TryParse(nameIdRaw, out var parsedNameId))
            {
                userId = parsedNameId;
            }

            TryGetString(root, "jti", out var jti);
            var expiresAt = TryGetUnixTimeSeconds(root, "exp");
            var notBefore = TryGetUnixTimeSeconds(root, "nbf");

            var roles = new List<string>();
            foreach (var roleKey in RoleClaimKeys)
            {
                if (!root.TryGetProperty(roleKey, out var prop))
                {
                    continue;
                }

                if (prop.ValueKind == JsonValueKind.String)
                {
                    var single = prop.GetString();
                    if (!string.IsNullOrWhiteSpace(single))
                    {
                        roles.Add(single.Trim());
                    }
                }
                else if (prop.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in prop.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            var val = item.GetString();
                            if (!string.IsNullOrWhiteSpace(val))
                            {
                                roles.Add(val.Trim());
                            }
                        }
                    }
                }
            }

            var distinctRoles = roles.Distinct(StringComparer.Ordinal).ToList();
            parsed = new ParsedJwtToken(userId, jti, expiresAt, notBefore, distinctRoles);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool IsTokenExpiredOrNearExpiry(
        DateTimeOffset expiresAtUtc,
        DateTimeOffset nowUtc,
        TimeSpan refreshSkew)
    {
        var effectiveSkew = refreshSkew < TimeSpan.Zero ? TimeSpan.Zero : refreshSkew;
        return nowUtc >= expiresAtUtc - effectiveSkew;
    }

    public static ClaimsPrincipal BuildClaimsPrincipal(AdminAuthSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, session.UserId.ToString()),
            new("sub", session.UserId.ToString()),
            new(ClaimTypes.Name, session.EffectiveDisplayName),
            new(ClaimTypes.Email, session.Email)
        };

        foreach (var role in session.Roles.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal))
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
            claims.Add(new Claim("role", role));
        }

        var identity = new ClaimsIdentity(
            claims,
            AuthenticationType,
            ClaimTypes.Name,
            ClaimTypes.Role);

        return new ClaimsPrincipal(identity);
    }

    private static bool TryGetString(JsonElement root, string propertyName, out string? value)
    {
        value = null;
        if (root.TryGetProperty(propertyName, out var el) && el.ValueKind == JsonValueKind.String)
        {
            value = el.GetString();
            return !string.IsNullOrWhiteSpace(value);
        }

        return false;
    }

    private static DateTimeOffset? TryGetUnixTimeSeconds(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (el.TryGetInt64(out var seconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        if (el.TryGetDouble(out var fractionalSeconds) && !double.IsNaN(fractionalSeconds) && !double.IsInfinity(fractionalSeconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(fractionalSeconds));
        }

        return null;
    }

    private static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        bytes = [];
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2:
                padded += "==";
                break;
            case 3:
                padded += "=";
                break;
            case 1:
                return false;
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return bytes.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
