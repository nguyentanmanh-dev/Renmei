using Renmei.Application.Features.Learning;

namespace Renmei.Application.Features.Stats;

public interface IStreakService
{
    Task<StatsResult<StreakStatusDto>> GetStreakAsync(CancellationToken ct = default);
}
