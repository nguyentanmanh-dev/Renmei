using System.Security.Cryptography;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;
using Renmei.Application.Features.Stats;
using Renmei.Application.Features.UserAdmin;
using Renmei.Application.Tests.Support;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;
using Renmei.Infrastructure.Security;

namespace Renmei.Application.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public async Task AddApplication_registers_all_application_services_resolvable_from_container()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUser, StubCurrentUser>();
        services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton(Options.Create(new JwtOptions
        {
            Issuer = "renmei-api",
            Audience = "renmei-clients",
            SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))
        }));
        services.AddSingleton(Options.Create(new TokenOptions()));
        services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
        services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();

        var returned = services.AddApplication();
        Assert.Same(services, returned);

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<IAuthService>());
        Assert.NotNull(sp.GetRequiredService<ITokenService>());
        Assert.NotNull(sp.GetRequiredService<IKanjiQueryService>());
        Assert.NotNull(sp.GetRequiredService<IAdminKanjiService>());
        Assert.NotNull(sp.GetRequiredService<IAdminUserService>());
        Assert.NotNull(sp.GetRequiredService<IAuditLogQueryService>());
        Assert.NotNull(sp.GetRequiredService<IDailyQueueService>());
        Assert.NotNull(sp.GetRequiredService<IPlacementService>());
        Assert.NotNull(sp.GetRequiredService<ISm2EngineService>());
        Assert.NotNull(sp.GetRequiredService<IStatsService>());
        Assert.NotNull(sp.GetRequiredService<IStreakService>());
        Assert.NotNull(sp.GetRequiredService<IUserProfileService>());

        Assert.NotNull(sp.GetRequiredService<IValidator<RegisterRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<RegisterCommand>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<LoginRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<RefreshRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ListKanjiRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ListAdminKanjiRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ReturnDraftKanjiRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<SaveKanjiRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ListAdminUsersRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<UpdateUserRolesRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<UpdateUserStatusRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ListAuditLogsRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<StartLearningRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<PlacementAnswerItemRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<PlacementSubmitRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ChooseLevelRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<UpdateProfileRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ReviewRequest>>());
        Assert.NotNull(sp.GetRequiredService<IValidator<ReviewBatchRequest>>());
    }
}
