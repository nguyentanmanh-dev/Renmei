using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Learning;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Placement;

public sealed class PlacementService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IDailyQueueService dailyQueueService,
    ILogger<PlacementService> logger,
    TimeProvider? clock = null,
    IValidator<PlacementSubmitRequest>? submitValidator = null,
    IValidator<ChooseLevelRequest>? chooseLevelValidator = null) : IPlacementService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IValidator<PlacementSubmitRequest> _submitValidator = submitValidator ?? new PlacementSubmitRequestValidator();
    private readonly IValidator<ChooseLevelRequest> _chooseLevelValidator = chooseLevelValidator ?? new ChooseLevelRequestValidator();

    public async Task<PlacementServiceResult<PlacementAttemptDto>> StartAttemptAsync(CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, PlacementError.Unauthorized, "Authenticated user identity is required.");
        }

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.CanSignIn)
        {
            return new(default, PlacementError.Unauthorized, "User account is inactive or not found.");
        }

        IReadOnlyList<PlacementQuestion> fixedQuestions;
        try
        {
            fixedQuestions = await LoadFixedQuestionSetAsync(ct);
        }
        catch (DomainException ex) when (ex.Code == "placement-bank-insufficient")
        {
            return new(default, PlacementError.QuestionBankNotReady, ex.Message);
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var attempt = await db.ExecuteInTransactionAsync(async token =>
        {
            var staleAttempts = await db.PlacementAttempts
                .Where(a => a.UserId == userId && a.Status == PlacementAttemptStatus.InProgress)
                .ToListAsync(token);

            foreach (var stale in staleAttempts)
            {
                stale.Abandon(nowUtc);
            }

            var created = new PlacementAttempt(userId, fixedQuestions.Count, nowUtc);
            db.PlacementAttempts.Add(created);
            await db.SaveChangesAsync(token);
            return created;
        }, ct);

        logger.LogInformation(
            "Started placement test attempt {AttemptId} with {TotalQuestions} fixed questions for user {UserId}.",
            attempt.Id,
            fixedQuestions.Count,
            userId);

        var questionDtos = fixedQuestions
            .Select(q => new PlacementQuestionDto(
                Id: q.Id,
                Level: q.JlptLevel,
                Prompt: q.Content,
                Options: q.Options
                    .OrderBy(o => o.Id)
                    .Select(o => new PlacementOptionDto(o.Id, o.OptionText))
                    .ToList()))
            .ToList();

        return new PlacementServiceResult<PlacementAttemptDto>(
            new PlacementAttemptDto(attempt.Id, questionDtos));
    }

    public async Task<PlacementServiceResult<PlacementResultDto>> SubmitAttemptAsync(
        Guid attemptId,
        PlacementSubmitRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _submitValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, PlacementError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, PlacementError.Unauthorized, "Authenticated user identity is required.");
        }

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.CanSignIn)
        {
            return new(default, PlacementError.Unauthorized, "User account is inactive or not found.");
        }

        var attempt = await db.PlacementAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct);

        if (attempt is null)
        {
            return new(default, PlacementError.AttemptNotFound, $"Placement attempt '{attemptId}' was not found.");
        }

        if (attempt.UserId != userId)
        {
            return new(default, PlacementError.AttemptForbidden, "You do not have permission to submit another user's placement attempt.");
        }

        if (attempt.Status != PlacementAttemptStatus.InProgress)
        {
            return new(
                default,
                PlacementError.AttemptNotInProgress,
                $"Placement attempt '{attemptId}' is already '{attempt.Status}' and cannot be submitted again.");
        }

        IReadOnlyList<PlacementQuestion> fixedQuestions;
        try
        {
            fixedQuestions = await LoadFixedQuestionSetAsync(ct);
        }
        catch (DomainException ex) when (ex.Code == "placement-bank-insufficient")
        {
            return new(default, PlacementError.QuestionBankNotReady, ex.Message);
        }

        if (fixedQuestions.Count != attempt.TotalQuestions)
        {
            return new(
                default,
                PlacementError.QuestionBankNotReady,
                "Active placement test bank changed while the attempt was in progress; please start a new attempt.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var selectedOptionMap = request.Answers!
            .ToDictionary(x => x.QuestionId, x => (int?)x.OptionId);

        PlacementEvaluationResult evaluation;
        try
        {
            evaluation = PlacementPolicy.Evaluate(attempt.Id, fixedQuestions, selectedOptionMap, nowUtc);
        }
        catch (DomainException ex) when (ex.Code is "placement-invalid-question" or "placement-invalid-option")
        {
            return new(default, PlacementError.InvalidInput, ex.Message);
        }

        // Kết quả bài test chỉ là "điểm bắt đầu gợi ý" (không phải đánh giá chính thức):
        // Hệ thống lưu kết quả & SuggestedLevel trên PlacementAttempt, KHÔNG tự ý khóa cứng hay ghi đè User.CurrentLevel.
        // Người học có toàn quyền tự chọn level bắt đầu N5–N1 qua PUT /api/v1/me/level (hoặc POST /api/v1/placement-test/skip).
        attempt.Complete(
            evaluation.Answers,
            evaluation.CorrectCount,
            evaluation.ScorePercentage,
            evaluation.SuggestedLevel,
            nowUtc);

        db.PlacementAttemptAnswers.AddRange(evaluation.Answers);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Completed placement attempt {AttemptId} for user {UserId}: score={Score}/{Total}, suggestedStartingLevel=N{SuggestedLevel} (non-official suggestion).",
            attempt.Id,
            userId,
            evaluation.CorrectCount,
            evaluation.TotalQuestions,
            evaluation.SuggestedLevel);

        return new PlacementServiceResult<PlacementResultDto>(
            new PlacementResultDto(
                Score: evaluation.CorrectCount,
                Total: evaluation.TotalQuestions,
                SuggestedLevel: evaluation.SuggestedLevel,
                IsOfficialAssessment: false,
                Note: PlacementPolicy.NonOfficialAssessmentDisclaimer));
    }

    public Task<PlacementServiceResult<UserProfileDto>> SkipPlacementAsync(CancellationToken ct = default)
        => ApplyUserSelectedLevelAsync(User.DefaultStarterJlptLevel, isSkipAction: true, ct);

    public async Task<PlacementServiceResult<UserProfileDto>> ChooseLevelAsync(
        ChooseLevelRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _chooseLevelValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, PlacementError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        return await ApplyUserSelectedLevelAsync(request.Level, isSkipAction: false, ct);
    }

    private async Task<PlacementServiceResult<UserProfileDto>> ApplyUserSelectedLevelAsync(
        int chosenLevel,
        bool isSkipAction,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, PlacementError.Unauthorized, "Authenticated user identity is required.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;

        var profile = await db.ExecuteInTransactionAsync<UserProfileDto?>(async token =>
        {
            var user = await db.Users
                .Include(u => u.Roles)
                .FirstOrDefaultAsync(u => u.Id == userId, token);

            if (user is null || !user.CanSignIn)
            {
                return null;
            }

            user.SetCurrentLevel(chosenLevel);

            var openAttempts = await db.PlacementAttempts
                .Where(a => a.UserId == userId && a.Status == PlacementAttemptStatus.InProgress)
                .ToListAsync(token);

            foreach (var openAttempt in openAttempts)
            {
                openAttempt.Abandon(nowUtc);
            }

            var candidateUntouched = await db.UserKanjiProgress
                .Where(p => p.UserId == userId
                            && p.State == KanjiProgressState.Learning
                            && p.LastReviewedAt == null
                            && p.Repetitions == 0
                            && p.LapseCount == 0)
                .ToListAsync(token);

            if (candidateUntouched.Count > 0)
            {
                var candidateKanjiIds = candidateUntouched
                    .Select(p => p.KanjiId)
                    .Distinct()
                    .ToList();

                var nonTargetKanjiIds = await db.Kanji
                    .AsNoTracking()
                    .Where(k => candidateKanjiIds.Contains(k.Id) && k.JlptLevel != chosenLevel)
                    .Select(k => k.Id)
                    .ToListAsync(token);

                if (nonTargetKanjiIds.Count > 0)
                {
                    var reviewedKanjiIdSet = (await db.ReviewLogs
                            .AsNoTracking()
                            .Where(r => r.UserId == userId && nonTargetKanjiIds.Contains(r.KanjiId))
                            .Select(r => r.KanjiId)
                            .Distinct()
                            .ToListAsync(token))
                        .ToHashSet();

                    var nonTargetSet = nonTargetKanjiIds.ToHashSet();
                    var removableUntouched = candidateUntouched
                        .Where(p => nonTargetSet.Contains(p.KanjiId) && !reviewedKanjiIdSet.Contains(p.KanjiId))
                        .ToList();

                    if (removableUntouched.Count > 0)
                    {
                        db.UserKanjiProgress.RemoveRange(removableUntouched);
                    }
                }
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

        if (profile is null)
        {
            return new(default, PlacementError.Unauthorized, "User account is inactive or not found.");
        }

        // Khởi tạo / cập nhật ngay hàng đợi học hằng ngày tương ứng cấp độ đã chọn (FR-002 AC-02 & AC-03)
        var queueInitResult = await dailyQueueService.GetTodayQueueAsync(ct);
        if (!queueInitResult.IsSuccess)
        {
            return queueInitResult.Error switch
            {
                LearningError.Unauthorized => new(default, PlacementError.Unauthorized, queueInitResult.Detail),
                _ => new(
                    default,
                    PlacementError.InvalidInput,
                    queueInitResult.Detail ?? "Failed to initialize daily study queue for selected JLPT level.")
            };
        }

        logger.LogInformation(
            "User {UserId} set starting JLPT level to N{ChosenLevel} (skip={IsSkip}).",
            userId,
            chosenLevel,
            isSkipAction);

        return new PlacementServiceResult<UserProfileDto>(profile);
    }

    private async Task<IReadOnlyList<PlacementQuestion>> LoadFixedQuestionSetAsync(CancellationToken ct)
    {
        var activeQuestions = await db.PlacementQuestions
            .AsNoTracking()
            .Include(q => q.Options)
            .Where(q => q.IsActive)
            .ToListAsync(ct);

        return PlacementPolicy.SelectFixedTestSet(activeQuestions);
    }
}
