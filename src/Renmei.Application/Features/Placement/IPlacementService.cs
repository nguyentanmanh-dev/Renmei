using Renmei.Application.Features.Auth;

namespace Renmei.Application.Features.Placement;

public interface IPlacementService
{
    Task<PlacementServiceResult<PlacementAttemptDto>> StartAttemptAsync(CancellationToken ct = default);

    Task<PlacementServiceResult<PlacementResultDto>> SubmitAttemptAsync(
        Guid attemptId,
        PlacementSubmitRequest request,
        CancellationToken ct = default);

    Task<PlacementServiceResult<UserProfileDto>> SkipPlacementAsync(CancellationToken ct = default);

    Task<PlacementServiceResult<UserProfileDto>> ChooseLevelAsync(
        ChooseLevelRequest request,
        CancellationToken ct = default);
}
