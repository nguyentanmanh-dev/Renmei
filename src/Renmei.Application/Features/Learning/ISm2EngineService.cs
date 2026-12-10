namespace Renmei.Application.Features.Learning;

public interface ISm2EngineService
{
    Task<LearningResult<ReviewResultDto>> SubmitReviewAsync(ReviewRequest request, CancellationToken ct = default);
    Task<LearningResult<ReviewBatchResultDto>> SubmitBatchAsync(ReviewBatchRequest request, CancellationToken ct = default);
}
