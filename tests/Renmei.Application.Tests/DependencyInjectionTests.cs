using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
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
    }
}
