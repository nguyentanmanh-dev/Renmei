namespace Renmei.Application.Features.Stats;

public interface IStatsService
{
    Task<StatsResult<StatsSummaryDto>> GetSummaryAsync(CancellationToken ct = default);
}
