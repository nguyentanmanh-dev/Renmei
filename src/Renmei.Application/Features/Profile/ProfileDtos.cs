namespace Renmei.Application.Features.Profile;

public enum ProfileError
{
    Unauthorized,
    InvalidInput,
    AdminSelfDeleteForbidden
}

public sealed record ProfileResult<T>(
    T? Value,
    ProfileError? Error = null,
    string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public sealed record UpdateProfileRequest(
    string? DisplayName = null,
    int? DailyNewCardGoal = null,
    string? TimeZone = null,
    string? PreferredStudyTime = null,
    int? CurrentLevel = null);
