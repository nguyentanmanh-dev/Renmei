using Renmei.Application.Features.Auth;

namespace Renmei.Application.Features.Profile;

public interface IUserProfileService
{
    Task<ProfileResult<UserProfileDto>> UpdateMeAsync(
        UpdateProfileRequest request,
        CancellationToken ct = default);

    Task<ProfileResult<bool>> DeleteMyAccountAsync(
        CancellationToken ct = default);
}
