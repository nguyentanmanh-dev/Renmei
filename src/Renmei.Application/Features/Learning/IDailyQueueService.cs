namespace Renmei.Application.Features.Learning;

public interface IDailyQueueService
{
    Task<LearningResult<DailyQueueDto>> StartLearningNewKanjiAsync(
        StartLearningRequest request,
        CancellationToken ct = default);

    Task<LearningResult<DailyQueueDto>> GetTodayQueueAsync(
        CancellationToken ct = default);
}
