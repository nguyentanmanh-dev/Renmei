using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Renmei.Application.Common;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.WebApi.Common;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/admin/kanji")]
[Authorize(Policy = AuthorizationPolicies.EditorOrAdmin)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminKanjiController(IAdminKanjiService service) : ControllerBase
{
    [HttpGet(Name = "adminListKanji")]
    [ProducesResponseType<PagedResult<AdminKanjiSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AdminKanjiSummaryDto>>> List(
        [FromQuery] ListAdminKanjiRequest request,
        CancellationToken ct)
        => Ok(await service.ListAsync(request, ct));

    [HttpGet("{id:int}", Name = "adminGetKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<KanjiAdminDetailDto>> Get(int id, CancellationToken ct)
    {
        var dto = await service.GetDetailAsync(id, ct);
        if (dto is null)
        {
            return NotFound();
        }

        Response.Headers.ETag = ETagHelper.ToETag(dto.RowVersion);
        return Ok(dto);
    }

    [HttpGet("{id:int}/revisions", Name = "adminGetKanjiRevisions")]
    [ProducesResponseType<IReadOnlyList<KanjiRevisionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<KanjiRevisionDto>>> GetRevisions(int id, CancellationToken ct)
    {
        var revisions = await service.ListRevisionsAsync(id, ct);
        return revisions is null ? NotFound() : Ok(revisions);
    }

    [HttpGet("{id:int}/revisions/{version:int}", Name = "adminGetKanjiRevision")]
    [ProducesResponseType<KanjiRevisionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<KanjiRevisionDto>> GetRevision(int id, int version, CancellationToken ct)
    {
        var revision = await service.GetRevisionAsync(id, version, ct);
        return revision is null ? NotFound() : Ok(revision);
    }

    [HttpPost("{id:int}/revisions/{version:int}/rollback", Name = "adminRollbackKanjiRevision")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> RollbackRevision(
        int id,
        int version,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RollbackKanjiRevisionRequest? body = null,
        CancellationToken ct = default)
    {
        if (!TryExtractIfMatch(out var rowVersion, out var problem))
        {
            return problem!;
        }

        var res = await service.RollbackToRevisionAsync(id, version, rowVersion, body?.Reason, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    [HttpPost(Name = "adminCreateKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<KanjiAdminDetailDto>> Post(SaveKanjiRequest body, CancellationToken ct)
    {
        var res = await service.CreateAsync(body, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return CreatedAtRoute("adminGetKanji", new { id = res.Value.Id }, res.Value);
    }

    [HttpPut("{id:int}", Name = "adminUpdateKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> Put(int id, SaveKanjiRequest body, CancellationToken ct)
    {
        if (!TryExtractIfMatch(out var version, out var problem))
        {
            return problem!;
        }

        var res = await service.UpdateAsync(id, version, body, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    [HttpPost("{id:int}/submit-review", Name = "adminSubmitReviewKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> SubmitReview(int id, CancellationToken ct)
    {
        if (!TryExtractIfMatch(out var version, out var problem))
        {
            return problem!;
        }

        var res = await service.SubmitReviewAsync(id, version, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    [HttpPost("{id:int}/return-draft", Name = "adminReturnDraftKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> ReturnToDraft(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ReturnDraftKanjiRequest? body = null,
        CancellationToken ct = default)
    {
        if (!TryExtractIfMatch(out var version, out var problem))
        {
            return problem!;
        }

        var res = await service.ReturnToDraftAsync(id, version, body?.Reason, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    [HttpPost("{id:int}/publish", Name = "adminPublishKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> Publish(int id, CancellationToken ct)
    {
        if (!TryExtractIfMatch(out var version, out var problem))
        {
            return problem!;
        }

        var res = await service.PublishAsync(id, version, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    [HttpPost("{id:int}/archive", Name = "adminArchiveKanji")]
    [ProducesResponseType<KanjiAdminDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<KanjiAdminDetailDto>> Archive(int id, CancellationToken ct)
    {
        if (!TryExtractIfMatch(out var version, out var problem))
        {
            return problem!;
        }

        var res = await service.ArchiveAsync(id, version, ct);
        if (!res.IsSuccess)
        {
            return MapError(res);
        }

        Response.Headers.ETag = ETagHelper.ToETag(res.Value!.RowVersion);
        return Ok(res.Value);
    }

    private bool TryExtractIfMatch(out byte[] version, out ActionResult? errorResult)
    {
        version = [];
        errorResult = null;

        if (!Request.Headers.ContainsKey("If-Match"))
        {
            errorResult = Problem(statusCode: 428, type: "precondition-required", title: "If-Match header is required.");
            return false;
        }

        if (!ETagHelper.TryParseIfMatch(Request.Headers.IfMatch, out version))
        {
            errorResult = Problem(statusCode: 400, type: "invalid-etag", title: "If-Match must be a single strong ETag.");
            return false;
        }

        return true;
    }

    private ActionResult MapError<T>(KanjiResult<T> res) => res.Error switch
    {
        KanjiError.NotFound => Problem(statusCode: 404, type: "kanji-not-found", title: "Kanji not found.", detail: res.Detail),
        KanjiError.RevisionNotFound => Problem(statusCode: 404, type: "kanji-revision-not-found", title: "Kanji revision not found.", detail: res.Detail),
        KanjiError.CorruptRevisionSnapshot => Problem(statusCode: 422, type: "kanji-revision-corrupt", title: "Kanji revision snapshot is invalid or corrupt.", detail: res.Detail),
        KanjiError.Duplicate => Problem(statusCode: 409, type: "kanji-duplicate", title: "Kanji already exists.", detail: res.Detail),
        KanjiError.NotEditable => Problem(statusCode: 409, type: "kanji-not-editable", title: "Kanji cannot be edited in its current status.", detail: res.Detail),
        KanjiError.InvalidStatusTransition => Problem(statusCode: 409, type: "kanji-invalid-status-transition", title: "Invalid kanji status transition.", detail: res.Detail),
        KanjiError.IncompleteContent => Problem(statusCode: 400, type: "kanji-incomplete-content", title: "Kanji is missing required content fields.", detail: res.Detail),
        KanjiError.PreconditionFailed => Problem(statusCode: 412, type: "precondition-failed", title: "ETag version mismatch.", detail: res.Detail),
        KanjiError.SourceMissing => Problem(statusCode: 400, type: "content-source-missing", title: "Default or specified content source is missing.", detail: res.Detail),
        _ => Problem(statusCode: 400, type: "validation-error", title: "Invalid kanji request.", detail: res.Detail)
    };
}
