using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Profile;

public sealed class UserProfileService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ILogger<UserProfileService> logger,
    TimeProvider? clock = null,
    IValidator<UpdateProfileRequest>? validator = null,
    IRefreshTokenStore? refreshTokenStore = null) : IUserProfileService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IValidator<UpdateProfileRequest> _validator = validator ?? new UpdateProfileRequestValidator();

    public async Task<ProfileResult<UserProfileDto>> UpdateMeAsync(
        UpdateProfileRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, ProfileError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, ProfileError.Unauthorized, "Authenticated user identity is required.");
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(_clock.GetUtcNow());

        var profile = await db.ExecuteInTransactionAsync<UserProfileDto?>(async token =>
        {
            var user = await db.Users
                .Include(u => u.Roles)
                .FirstOrDefaultAsync(u => u.Id == userId, token);

            if (user is null || !user.CanSignIn)
            {
                return null;
            }

            var previousTimeZone = user.TimeZone;

            if (request.DisplayName is not null)
            {
                user.SetDisplayName(request.DisplayName);
            }

            if (request.DailyNewCardGoal is { } goal)
            {
                user.SetDailyNewCardGoal(goal);
            }

            if (request.TimeZone is not null)
            {
                user.SetTimeZone(request.TimeZone);
            }

            if (request.PreferredStudyTime is not null)
            {
                var parsedTime = string.IsNullOrWhiteSpace(request.PreferredStudyTime)
                    ? (TimeOnly?)null
                    : TimeOnly.ParseExact(request.PreferredStudyTime.Trim(), "HH:mm", CultureInfo.InvariantCulture);
                user.SetPreferredStudyTime(parsedTime);
            }

            if (request.CurrentLevel is { } level)
            {
                user.SetCurrentLevel(level);
            }

            if (!string.Equals(previousTimeZone, user.TimeZone, StringComparison.Ordinal))
            {
                var newLocalStudyDate = StudyDateResolver.ResolveStudyDate(nowUtc, user.TimeZone);
                var untouchedNewCards = await db.UserKanjiProgress
                    .Where(p => p.UserId == userId
                                && p.State == KanjiProgressState.Learning
                                && p.LastReviewedAt == null
                                && p.Repetitions == 0
                                && p.LapseCount == 0)
                    .ToListAsync(token);

                foreach (var card in untouchedNewCards)
                {
                    card.RealignUntouchedNewCardDueDate(newLocalStudyDate);
                }

                logger.LogInformation(
                    "Updated TimeZone for user {UserId} from {PreviousTimeZone} to {NewTimeZone} (localStudyDate={LocalStudyDate}, realignedUntouchedCards={RealignedCount}).",
                    userId,
                    previousTimeZone,
                    user.TimeZone,
                    newLocalStudyDate,
                    untouchedNewCards.Count);
            }

            await db.SaveChangesAsync(token);

            var roleIds = user.Roles.Select(r => r.RoleId).Distinct().ToList();
            var roleNames = roleIds.Count == 0
                ? []
                : await db.Roles
                    .AsNoTracking()
                    .Where(r => roleIds.Contains(r.Id))
                    .OrderBy(r => r.Id)
                    .Select(r => r.Name)
                    .ToListAsync(token);

            return UserProfileDto.FromUser(user, roleNames);
        }, ct);

        return profile is null
            ? new(default, ProfileError.Unauthorized, "User account is inactive or not found.")
            : new(profile);
    }

    public async Task<ProfileResult<bool>> DeleteMyAccountAsync(CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(false, ProfileError.Unauthorized, "Authenticated user identity is required.");
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(_clock.GetUtcNow());

        return await db.ExecuteInTransactionAsync<ProfileResult<bool>>(async token =>
        {
            var user = await db.Users
                .Include(u => u.Roles)
                .FirstOrDefaultAsync(u => u.Id == userId, token);

            if (user is null || user.Status == UserStatus.Deleted)
            {
                return new(false, ProfileError.Unauthorized, "User account is inactive or not found.");
            }

            try
            {
                user.SoftDelete(userId, nowUtc);
            }
            catch (DomainException ex) when (ex.Code == "admin-self-delete-forbidden")
            {
                return new(false, ProfileError.AdminSelfDeleteForbidden, ex.Message);
            }

            var revokedCount = refreshTokenStore is not null
                ? await refreshTokenStore.RevokeAllActiveAsync(user.Id, nowUtc, token)
                : 0;

            await db.SaveChangesAsync(token);

            logger.LogInformation(
                "Soft-deleted user account {UserId} via self-service (revokedRefreshTokens={RevokedCount}).",
                userId,
                revokedCount);

            return new(true);
        }, ct);
    }
}
