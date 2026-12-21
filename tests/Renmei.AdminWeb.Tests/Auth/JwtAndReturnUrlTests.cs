using System.Text;
using System.Text.Json;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Configuration;

namespace Renmei.AdminWeb.Tests.Auth;

internal static class FakeJwtFactory
{
    public static string CreateUnsignedStructuralJwt(
        Guid userId,
        DateTimeOffset expiresAtUtc,
        params string[] roles)
    {
        var headerJson = """{"alg":"HS256","typ":"JWT"}""";
        object roleClaimValue = roles.Length == 1 ? roles[0] : roles;

        var payloadObj = new Dictionary<string, object?>
        {
            ["sub"] = userId.ToString(),
            ["jti"] = Guid.NewGuid().ToString(),
            ["exp"] = expiresAtUtc.ToUnixTimeSeconds(),
            ["nbf"] = expiresAtUtc.AddMinutes(-15).ToUnixTimeSeconds(),
            ["role"] = roleClaimValue
        };

        var payloadJson = JsonSerializer.Serialize(payloadObj);
        return $"{ToBase64Url(headerJson)}.{ToBase64Url(payloadJson)}.signature-stub";
    }

    private static string ToBase64Url(string utf8)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(utf8))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

public sealed class JwtAndReturnUrlTests
{
    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public void JwtTokenParser_parses_single_role_multi_role_array_sub_jti_exp_and_rejects_malformed_tokens()
    {
        var userId = Guid.NewGuid();
        var exp = new DateTimeOffset(2026, 12, 21, 14, 0, 0, TimeSpan.Zero);

        var singleRoleJwt = FakeJwtFactory.CreateUnsignedStructuralJwt(userId, exp, "Admin");
        Assert.True(JwtTokenParser.TryParseJwtClaims(singleRoleJwt, out var parsedSingle));
        Assert.Equal(userId, parsedSingle.UserId);
        Assert.Equal(exp, parsedSingle.ExpiresAtUtc);
        Assert.Equal(["Admin"], parsedSingle.Roles);

        var multiRoleJwt = FakeJwtFactory.CreateUnsignedStructuralJwt(userId, exp, "User", "Editor", "Editor");
        Assert.True(JwtTokenParser.TryParseJwtClaims(multiRoleJwt, out var parsedMulti));
        Assert.Equal(["User", "Editor"], parsedMulti.Roles);

        Assert.False(JwtTokenParser.TryParseJwtClaims(null, out _));
        Assert.False(JwtTokenParser.TryParseJwtClaims("", out _));
        Assert.False(JwtTokenParser.TryParseJwtClaims("not-a-jwt", out _));
        Assert.False(JwtTokenParser.TryParseJwtClaims("a.!!!invalid-base64!!!.c", out _));
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void JwtTokenParser_BuildClaimsPrincipal_and_IsTokenExpiredOrNearExpiry_populate_standard_role_and_identity_claims()
    {
        var userId = Guid.NewGuid();
        var exp = new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
        var session = new AdminAuthSession(
            UserId: userId,
            Email: "editor@renmei.vn",
            DisplayName: "Biên Tập Viên",
            Roles: ["User", "Editor"],
            AccessToken: "a.b.c",
            RefreshToken: "r1",
            ExpiresAtUtc: exp);

        var principal = JwtTokenParser.BuildClaimsPrincipal(session);
        Assert.True(principal.Identity?.IsAuthenticated);
        Assert.Equal("Biên Tập Viên", principal.Identity?.Name);
        Assert.True(principal.IsInRole("Editor"));
        Assert.False(principal.IsInRole("Admin"));
        Assert.Equal("Editor", session.PrimaryRoleLabel);

        // Còn 5 phút (> skew 60s) -> chưa hết hạn
        Assert.False(JwtTokenParser.IsTokenExpiredOrNearExpiry(exp, exp.AddMinutes(-5), TimeSpan.FromSeconds(60)));
        // Còn 30 giây (<= skew 60s) -> cần làm mới chủ động
        Assert.True(JwtTokenParser.IsTokenExpiredOrNearExpiry(exp, exp.AddSeconds(-30), TimeSpan.FromSeconds(60)));
    }

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("   ", "/")]
    [InlineData("https://evil.example.com/phish", "/")]
    [InlineData("http://evil.example.com", "/")]
    [InlineData("//evil.example.com/kanji", "/")]
    [InlineData("/\\evil.example.com", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/login", "/")]
    [InlineData("/login?returnUrl=/kanji", "/")]
    [InlineData("/logout", "/")]
    [InlineData("/kanji", "/kanji")]
    [InlineData("/users?page=2", "/users?page=2")]
    public void ReturnUrlValidator_blocks_open_redirects_login_loops_and_allows_safe_relative_admin_paths(
        string? raw,
        string expected)
    {
        Assert.Equal(expected, ReturnUrlValidator.NormalizeSafeReturnUrl(raw));
    }

    [Fact]
    public void AdminApiOptionsValidator_rejects_invalid_urls_or_out_of_range_timeouts()
    {
        var validator = new AdminApiOptionsValidator();

        Assert.True(validator.Validate(null, new AdminApiOptions()).Succeeded);

        var bad = validator.Validate(null, new AdminApiOptions
        {
            BaseUrl = "ftp://invalid-host",
            TimeoutSeconds = 0,
            RefreshSkewSeconds = -5
        });
        Assert.True(bad.Failed);
    }
}
