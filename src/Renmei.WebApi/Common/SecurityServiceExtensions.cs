using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Users;

namespace Renmei.WebApi.Common;

public static class SecurityServiceExtensions
{
    public static IServiceCollection AddRenmeiAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        byte[] signingKeyBytes = [];
        if (!string.IsNullOrWhiteSpace(jwt.SigningKey))
        {
            try
            {
                signingKeyBytes = Convert.FromBase64String(jwt.SigningKey);
            }
            catch (FormatException)
            {
                /* ValidateOnStart() trong AddInfrastructure sẽ báo lỗi rõ khi khởi động */
            }
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            });

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .PostConfigure<IConfiguration>((bearerOptions, latestConfig) =>
            {
                var latestJwt = latestConfig.GetSection("Jwt").Get<JwtOptions>();
                if (latestJwt is null)
                {
                    return;
                }

                if (!string.IsNullOrWhiteSpace(latestJwt.Issuer))
                {
                    bearerOptions.TokenValidationParameters.ValidIssuer = latestJwt.Issuer;
                }

                if (!string.IsNullOrWhiteSpace(latestJwt.Audience))
                {
                    bearerOptions.TokenValidationParameters.ValidAudience = latestJwt.Audience;
                }

                if (!string.IsNullOrWhiteSpace(latestJwt.SigningKey))
                {
                    try
                    {
                        var latestKeyBytes = Convert.FromBase64String(latestJwt.SigningKey);
                        if (latestKeyBytes.Length > 0)
                        {
                            bearerOptions.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(latestKeyBytes);
                        }
                    }
                    catch (FormatException)
                    {
                        /* ValidateOnStart() trong AddInfrastructure sẽ báo lỗi rõ khi khởi động */
                    }
                }
            });

        return services;
    }

    public static IServiceCollection AddRenmeiAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.EditorOrAdmin, policy =>
                policy.RequireRole(RoleNames.Editor, RoleNames.Admin))
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
                policy.RequireRole(RoleNames.Admin));

        return services;
    }
}
