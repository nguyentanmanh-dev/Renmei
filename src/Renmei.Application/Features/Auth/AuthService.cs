using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Auth;

public sealed class AuthService(
    IApplicationDbContext db,
    IPasswordHasher hasher,
    TimeProvider clock,
    ILogger<AuthService> logger,
    IValidator<RegisterCommand>? registerValidator = null) : IAuthService
{
    private readonly Lazy<string> _dummyHash = new(() => hasher.Hash("dummy-password-not-used-for-timing"));
    private readonly IValidator<RegisterCommand> _registerValidator = registerValidator ?? new RegisterCommandValidator();

    public async Task<AuthResult<Guid>> RegisterAsync(RegisterCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await _registerValidator.ValidateAsync(command, ct);
        if (!validation.IsValid)
        {
            return new(default, AuthError.InvalidInput);
        }

        var email = NormalizeEmail(command.Email);
        var displayName = string.IsNullOrWhiteSpace(command.DisplayName) ? null : command.DisplayName.Trim();

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return new(default, AuthError.EmailTaken);
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(clock.GetUtcNow());
        var passwordHash = hasher.Hash(command.Password);
        var normalizedTimeZone = string.IsNullOrWhiteSpace(command.TimeZone)
            ? StudyDateResolver.DefaultTimeZoneId
            : StudyDateResolver.NormalizeTimeZoneId(command.TimeZone);

        var user = new User(email, passwordHash, displayName, nowUtc, emailConfirmed: false, timeZone: normalizedTimeZone);
        user.AddRole(RoleIds.User);

        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return new(default, AuthError.EmailTaken);
        }

        logger.LogInformation("Registered new user account {UserId}.", user.Id);
        return new(user.Id);
    }

    public async Task<AuthResult<User>> AuthenticateAsync(string email, string password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password) || password.Length > 128)
        {
            hasher.Verify(_dummyHash.Value, "dummy-input");
            return new(default, AuthError.InvalidCredentials);
        }

        var normalizedEmail = NormalizeEmail(email);
        var user = await db.Users
            .Include(u => u.Roles)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null)
        {
            hasher.Verify(_dummyHash.Value, password);
            return new(default, AuthError.InvalidCredentials);
        }

        var check = hasher.Verify(user.PasswordHash, password);
        if (check == PasswordCheck.Failed)
        {
            return new(default, AuthError.InvalidCredentials);
        }

        if (!user.CanSignIn)
        {
            logger.LogWarning("Sign-in blocked for inactive user account {UserId}.", user.Id);
            return new(default, AuthError.AccountLocked);
        }

        if (check == PasswordCheck.SuccessRehashNeeded)
        {
            user.ChangePasswordHash(hasher.Hash(password));
        }

        user.RecordLogin(clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);

        return new(user);
    }

    private static string NormalizeEmail(string? email)
        => string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
        => ex.InnerException?.Message.Contains("2601", StringComparison.Ordinal) == true
           || ex.InnerException?.Message.Contains("2627", StringComparison.Ordinal) == true
           || ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
}