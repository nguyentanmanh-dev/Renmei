using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;
using Renmei.Application.Features.Stats;
using Renmei.Application.Features.UserAdmin;

namespace Renmei.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IKanjiQueryService, KanjiQueryService>();
        services.AddScoped<IAdminKanjiService, AdminKanjiService>();
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IAuditLogQueryService, AuditLogQueryService>();
        services.AddScoped<IDailyQueueService, DailyQueueService>();
        services.AddScoped<IPlacementService, PlacementService>();
        services.AddScoped<ISm2EngineService, Sm2EngineService>();
        services.AddScoped<IStatsService, StatsService>();
        services.AddScoped<IStreakService, StreakService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IUserProfileService, UserProfileService>();
        return services;
    }
}