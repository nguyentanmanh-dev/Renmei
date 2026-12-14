using System.Text.Json.Serialization;
using Renmei.Domain.Placement;

namespace Renmei.Application.Features.Placement;

public enum PlacementError
{
    Unauthorized,
    InvalidInput,
    QuestionBankNotReady,
    AttemptNotFound,
    AttemptForbidden,
    AttemptNotInProgress
}

public sealed record PlacementServiceResult<T>(
    T? Value,
    PlacementError? Error = null,
    string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public sealed record PlacementOptionDto(
    int Id,
    string Text);

public sealed record PlacementQuestionDto(
    int Id,
    int Level,
    string Prompt,
    IReadOnlyList<PlacementOptionDto> Options);

public sealed record PlacementAttemptDto(
    Guid AttemptId,
    IReadOnlyList<PlacementQuestionDto> Questions);

public sealed record PlacementAnswerItemRequest(
    [property: JsonRequired] int QuestionId,
    [property: JsonRequired] int OptionId);

public sealed record PlacementSubmitRequest(
    IReadOnlyList<PlacementAnswerItemRequest>? Answers);

public sealed record PlacementResultDto(
    int Score,
    int Total,
    int SuggestedLevel,
    bool IsOfficialAssessment = false,
    string Note = PlacementPolicy.NonOfficialAssessmentDisclaimer);

public sealed record ChooseLevelRequest(
    [property: JsonRequired] int Level);
