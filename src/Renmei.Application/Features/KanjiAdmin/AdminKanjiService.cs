using System.Globalization;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Kanji;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;

namespace Renmei.Application.Features.KanjiAdmin;

public sealed class AdminKanjiService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    TimeProvider? clock = null,
    IValidator<SaveKanjiRequest>? requestValidator = null) : IAdminKanjiService
{
    public const string DefaultSourceName = "Hình minh họa tự biên soạn";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IValidator<SaveKanjiRequest> _requestValidator = requestValidator ?? new SaveKanjiRequestValidator();

    public async Task<PagedResult<AdminKanjiSummaryDto>> ListAsync(ListAdminKanjiRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.Kanji.AsNoTracking();

        if (request.Level is { } level)
        {
            query = query.Where(k => k.JlptLevel == level);
        }

        if (request.Status is { } status)
        {
            query = query.Where(k => k.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(request.Q))
        {
            var term = NormalizeText(request.Q)!;
            query = term.EnumerateRunes().Count() == 1
                ? query.Where(k => k.Character == term)
                : query.Where(k => k.Meanings.Any(m => m.Text.Contains(term)));
        }

        var total = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(k => k.JlptLevel)
            .ThenBy(k => k.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(k => new AdminKanjiSummaryDto(
                k.Id,
                k.Character,
                k.JlptLevel,
                k.Status,
                k.Version,
                k.Meanings
                    .Where(m => m.Type == MeaningType.HanViet)
                    .OrderBy(m => m.SortOrder)
                    .ThenBy(m => m.Id)
                    .Select(m => m.Text)
                    .ToList(),
                k.MnemonicImageUrl != null && k.MnemonicImageUrl != "",
                k.StrokeOrderAnimationUrl != null && k.StrokeOrderAnimationUrl != "",
                k.AudioUrl != null && k.AudioUrl != ""))
            .ToListAsync(ct);

        return new PagedResult<AdminKanjiSummaryDto>(items, request.Page, request.PageSize, total);
    }

    public Task<KanjiAdminDetailDto?> GetDetailAsync(int id, CancellationToken ct)
        => db.Kanji.AsNoTracking()
            .Where(k => k.Id == id)
            .Select(k => new KanjiAdminDetailDto(
                k.Id,
                k.Character,
                k.JlptLevel,
                k.Status,
                k.Version,
                k.StrokeCount,
                k.Radical,
                k.MnemonicVi,
                k.MnemonicImageUrl,
                k.StrokeOrderAnimationUrl,
                k.AudioUrl,
                k.SourceId,
                k.CreatedBy,
                k.CreatedAt,
                k.UpdatedAt,
                k.PublishedAt,
                k.Readings
                    .OrderBy(x => x.Id)
                    .Select(x => new ReadingDto(x.Type, x.Reading, x.Romaji))
                    .ToList(),
                k.Meanings
                    .OrderBy(m => m.SortOrder)
                    .ThenBy(m => m.Id)
                    .Select(m => new MeaningDto(m.Language, m.Type, m.Text))
                    .ToList(),
                k.ExampleWords
                    .OrderBy(e => e.SortOrder)
                    .ThenBy(e => e.Id)
                    .Select(e => new ExampleWordDto(e.Word, e.Reading, e.MeaningVi, e.SentenceJa))
                    .ToList(),
                k.RowVersion,
                k.UpdatedBy,
                k.ReviewedBy,
                k.ReviewedAt))
            .FirstOrDefaultAsync(ct);

    public async Task<KanjiResult<KanjiAdminDetailDto>> CreateAsync(SaveKanjiRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return new(default, KanjiError.Invalid, validationError);
        }

        var sourceId = await ResolveSourceIdAsync(request.SourceId, ct);
        if (sourceId is null)
        {
            return new(default, KanjiError.SourceMissing, $"Content source '{DefaultSourceName}' or requested sourceId does not exist.");
        }

        var normalizedChar = NormalizeText(request.Character)!;
        if (await db.Kanji.AnyAsync(k => k.Character == normalizedChar, ct))
        {
            return new(default, KanjiError.Duplicate, $"Kanji '{normalizedChar}' already exists.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var kanji = new Domain.Content.Kanji(normalizedChar, request.JlptLevel, sourceId.Value, currentUser.UserId, nowUtc);
        kanji.UpdateContent(
            request.JlptLevel,
            request.StrokeCount,
            NormalizeText(request.Radical),
            NormalizeText(request.MnemonicVi),
            NormalizeText(request.MnemonicImageUrl),
            NormalizeText(request.StrokeOrderAnimationUrl),
            NormalizeText(request.AudioUrl),
            sourceId.Value,
            currentUser.UserId,
            nowUtc);

        ApplyChildren(kanji, request, sourceId.Value);

        try
        {
            await db.ExecuteInTransactionAsync(async token =>
            {
                db.Kanji.Add(kanji);
                await db.SaveChangesAsync(token);

                AddAuditLog("CREATE_KANJI", kanji.Id, new { kanji.Character, kanji.JlptLevel, status = kanji.Status.ToString() }, nowUtc);
                await db.SaveChangesAsync(token);
                return kanji.Id;
            }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            db.ClearChangeTracker();
            return new(default, KanjiError.Duplicate, $"Kanji '{normalizedChar}' already exists.");
        }
        catch
        {
            db.ClearChangeTracker();
            throw;
        }

        return new(await GetDetailAsync(kanji.Id, ct));
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> UpdateAsync(
        int id,
        byte[] expectedVersion,
        SaveKanjiRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var k = await db.Kanji
            .Include(x => x.Readings)
            .Include(x => x.Meanings)
            .Include(x => x.ExampleWords)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        if (!k.IsEditable)
        {
            return new(default, KanjiError.NotEditable, $"Kanji in status {k.Status} cannot be edited.");
        }

        var normalizedChar = NormalizeText(request.Character);
        if (!string.Equals(normalizedChar, k.Character, StringComparison.Ordinal))
        {
            return new(default, KanjiError.Invalid, "Character cannot be changed.");
        }

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return new(default, KanjiError.Invalid, validationError);
        }

        var sourceId = await ResolveSourceIdAsync(request.SourceId ?? k.SourceId, ct);
        if (sourceId is null)
        {
            return new(default, KanjiError.SourceMissing, "Content source does not exist.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var isAlreadyPublished = k.Status == KanjiStatus.Published;
        var priorVersion = k.Version;
        var snapshotJson = isAlreadyPublished ? KanjiRevisionSnapshot.SerializeEntity(k) : null;

        db.SetOriginalRowVersion(k, expectedVersion);

        k.UpdateContent(
            request.JlptLevel,
            request.StrokeCount,
            NormalizeText(request.Radical),
            NormalizeText(request.MnemonicVi),
            NormalizeText(request.MnemonicImageUrl),
            NormalizeText(request.StrokeOrderAnimationUrl),
            NormalizeText(request.AudioUrl),
            sourceId.Value,
            currentUser.UserId,
            nowUtc);

        ApplyChildren(k, request, sourceId.Value);

        if (isAlreadyPublished)
        {
            try
            {
                k.EnsureReadyForPublish();
            }
            catch (DomainException ex)
            {
                db.ClearChangeTracker();
                return MapDomainException(ex);
            }

            db.KanjiRevisions.Add(new KanjiRevision(k.Id, priorVersion, snapshotJson!, currentUser.UserId, nowUtc));
        }

        db.MarkAsModified(k);

        AddAuditLog("UPDATE_KANJI", k.Id, new { k.Character, k.JlptLevel, k.Version, status = k.Status.ToString() }, nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> SubmitReviewAsync(int id, byte[] expectedVersion, CancellationToken ct)
    {
        var k = await db.Kanji
            .Include(x => x.Readings)
            .Include(x => x.Meanings)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        db.SetOriginalRowVersion(k, expectedVersion);

        try
        {
            k.SubmitForReview(currentUser.UserId, nowUtc);
        }
        catch (DomainException ex)
        {
            db.ClearChangeTracker();
            return MapDomainException(ex);
        }

        db.MarkAsModified(k);
        AddAuditLog("SUBMIT_REVIEW_KANJI", k.Id, new { k.Character, status = k.Status.ToString() }, nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> ReturnToDraftAsync(
        int id,
        byte[] expectedVersion,
        string? reason,
        CancellationToken ct)
    {
        var normalizedReason = NormalizeText(reason);
        if (normalizedReason is { Length: > 500 })
        {
            return new(default, KanjiError.Invalid, "Reason cannot exceed 500 characters.");
        }

        var k = await db.Kanji.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        db.SetOriginalRowVersion(k, expectedVersion);

        try
        {
            k.ReturnToDraft(currentUser.UserId, nowUtc);
        }
        catch (DomainException ex)
        {
            db.ClearChangeTracker();
            return MapDomainException(ex);
        }

        db.MarkAsModified(k);
        AddAuditLog(
            "RETURN_DRAFT_KANJI",
            k.Id,
            new { k.Character, status = k.Status.ToString(), reason = normalizedReason },
            nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> PublishAsync(int id, byte[] expectedVersion, CancellationToken ct)
    {
        var k = await db.Kanji
            .Include(x => x.Readings)
            .Include(x => x.Meanings)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        db.SetOriginalRowVersion(k, expectedVersion);

        try
        {
            k.Publish(currentUser.UserId, nowUtc);
        }
        catch (DomainException ex)
        {
            db.ClearChangeTracker();
            return MapDomainException(ex);
        }

        db.MarkAsModified(k);
        AddAuditLog("PUBLISH_KANJI", k.Id, new { k.Character, k.Version, status = k.Status.ToString() }, nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> ArchiveAsync(int id, byte[] expectedVersion, CancellationToken ct)
    {
        var k = await db.Kanji.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        db.SetOriginalRowVersion(k, expectedVersion);
        k.Archive(currentUser.UserId, nowUtc);
        db.MarkAsModified(k);

        AddAuditLog("ARCHIVE_KANJI", k.Id, new { k.Character, status = k.Status.ToString() }, nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    public async Task<IReadOnlyList<KanjiRevisionDto>?> ListRevisionsAsync(int id, CancellationToken ct)
    {
        var exists = await db.Kanji.AsNoTracking().AnyAsync(k => k.Id == id, ct);
        if (!exists)
        {
            return null;
        }

        return await db.KanjiRevisions.AsNoTracking()
            .Where(r => r.KanjiId == id)
            .OrderByDescending(r => r.Version)
            .Select(r => new KanjiRevisionDto(
                r.Id,
                r.KanjiId,
                r.Version,
                r.ContentJson,
                r.CreatedBy,
                r.CreatedAt))
            .ToListAsync(ct);
    }

    public Task<KanjiRevisionDto?> GetRevisionAsync(int id, int version, CancellationToken ct)
    {
        if (id <= 0 || version < 1)
        {
            return Task.FromResult<KanjiRevisionDto?>(null);
        }

        return db.KanjiRevisions.AsNoTracking()
            .Where(r => r.KanjiId == id && r.Version == version)
            .Select(r => new KanjiRevisionDto(
                r.Id,
                r.KanjiId,
                r.Version,
                r.ContentJson,
                r.CreatedBy,
                r.CreatedAt))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<KanjiResult<KanjiAdminDetailDto>> RollbackToRevisionAsync(
        int id,
        int targetVersion,
        byte[] expectedVersion,
        string? reason,
        CancellationToken ct)
    {
        if (targetVersion < 1)
        {
            return new(default, KanjiError.Invalid, "Target revision version must be at least 1.");
        }

        var normalizedReason = NormalizeText(reason);
        if (normalizedReason is { Length: > 500 })
        {
            return new(default, KanjiError.Invalid, "Reason cannot exceed 500 characters.");
        }

        var k = await db.Kanji
            .Include(x => x.Readings)
            .Include(x => x.Meanings)
            .Include(x => x.ExampleWords)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (k is null)
        {
            return new(default, KanjiError.NotFound);
        }

        if (!k.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return new(default, KanjiError.PreconditionFailed, "RowVersion mismatch.");
        }

        if (!k.IsEditable)
        {
            return new(default, KanjiError.NotEditable, $"Kanji in status {k.Status} cannot be rolled back.");
        }

        var revision = await db.KanjiRevisions
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.KanjiId == id && r.Version == targetVersion, ct);

        if (revision is null)
        {
            return new(default, KanjiError.RevisionNotFound, $"Revision v{targetVersion} for Kanji #{id} was not found.");
        }

        if (!KanjiRevisionSnapshot.TryDeserialize(revision.ContentJson, out var snapshot) || snapshot is null)
        {
            return new(default, KanjiError.CorruptRevisionSnapshot, $"Revision v{targetVersion} contains invalid or corrupt JSON snapshot.");
        }

        var snapshotChar = NormalizeText(snapshot.Character);
        if (!string.Equals(snapshotChar, k.Character, StringComparison.Ordinal))
        {
            return new(default, KanjiError.CorruptRevisionSnapshot, $"Revision v{targetVersion} character mismatch.");
        }

        var resolvedSourceId = await ResolveSourceIdAsync(snapshot.SourceId, ct)
                               ?? await ResolveSourceIdAsync(k.SourceId, ct);
        if (resolvedSourceId is null)
        {
            return new(default, KanjiError.SourceMissing, "Content source referenced by revision does not exist.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var isAlreadyPublished = k.Status == KanjiStatus.Published;
        var priorVersion = k.Version;
        var priorSnapshotJson = isAlreadyPublished ? KanjiRevisionSnapshot.SerializeEntity(k) : null;

        db.SetOriginalRowVersion(k, expectedVersion);

        try
        {
            k.UpdateContent(
                snapshot.JlptLevel,
                snapshot.StrokeCount,
                NormalizeText(snapshot.Radical),
                NormalizeText(snapshot.MnemonicVi),
                NormalizeText(snapshot.MnemonicImageUrl),
                NormalizeText(snapshot.StrokeOrderAnimationUrl),
                NormalizeText(snapshot.AudioUrl),
                resolvedSourceId.Value,
                currentUser.UserId,
                nowUtc);

            ApplySnapshotChildren(k, snapshot, resolvedSourceId.Value);

            if (isAlreadyPublished)
            {
                k.EnsureReadyForPublish();
                db.KanjiRevisions.Add(new KanjiRevision(k.Id, priorVersion, priorSnapshotJson!, currentUser.UserId, nowUtc));
            }
        }
        catch (DomainException ex)
        {
            db.ClearChangeTracker();
            return MapDomainException(ex);
        }
        catch (ArgumentException ex)
        {
            db.ClearChangeTracker();
            return new(default, KanjiError.CorruptRevisionSnapshot, ex.Message);
        }

        db.MarkAsModified(k);
        AddAuditLog(
            "ROLLBACK_KANJI",
            k.Id,
            new
            {
                k.Character,
                fromVersion = priorVersion,
                rolledBackToVersion = targetVersion,
                newVersion = k.Version,
                status = k.Status.ToString(),
                reason = normalizedReason
            },
            nowUtc);

        if (!await TryCommitInTransactionAsync(ct))
        {
            return new(default, KanjiError.PreconditionFailed, "Concurrent modification detected.");
        }

        return new(await GetDetailAsync(id, ct));
    }

    private async Task<bool> TryCommitInTransactionAsync(CancellationToken ct)
    {
        try
        {
            await db.ExecuteInTransactionAsync(token => db.SaveChangesAsync(token), ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ClearChangeTracker();
            return false;
        }
        catch
        {
            db.ClearChangeTracker();
            throw;
        }
    }

    private void AddAuditLog(string action, int kanjiId, object details, DateTime nowUtc)
        => AuditLogRecorder.Stage(
            db,
            currentUser,
            action,
            "Kanji",
            kanjiId.ToString(CultureInfo.InvariantCulture),
            details,
            nowUtc);

    private static void ApplySnapshotChildren(Domain.Content.Kanji k, KanjiRevisionSnapshot snapshot, int defaultSourceId)
    {
        var readings = (snapshot.Readings ?? [])
            .Select((r, idx) => new KanjiReading(
                k.Id,
                r.Type,
                NormalizeText(r.Kana) ?? throw new ArgumentException("Snapshot reading Kana is required."),
                NormalizeText(r.Romaji),
                isPrimary: r.IsPrimary ?? (idx == 0),
                sortOrder: r.SortOrder ?? idx));
        k.ReplaceReadings(readings);

        var meanings = (snapshot.Meanings ?? [])
            .Select((m, idx) => new KanjiMeaning(
                k.Id,
                m.Type,
                NormalizeText(m.Text) ?? throw new ArgumentException("Snapshot meaning text is required."),
                isPrimary: m.IsPrimary ?? (m.SortOrder == 0),
                sortOrder: m.SortOrder,
                language: (NormalizeText(m.Language) ?? "vi").ToLowerInvariant()));
        k.ReplaceMeanings(meanings);

        var examples = (snapshot.ExampleWords ?? [])
            .Select((e, idx) => new ExampleWord(
                k.Id,
                NormalizeText(e.Word) ?? throw new ArgumentException("Snapshot example word is required."),
                NormalizeText(e.Reading) ?? throw new ArgumentException("Snapshot example reading is required."),
                NormalizeText(e.MeaningVi) ?? throw new ArgumentException("Snapshot example meaningVi is required."),
                e.SourceId is > 0 ? e.SourceId.Value : defaultSourceId,
                jlptLevel: e.JlptLevel,
                sourceRef: NormalizeText(e.SourceRef),
                sortOrder: e.SortOrder ?? idx,
                sentenceJa: NormalizeText(e.SentenceJa)));
        k.ReplaceExampleWords(examples);
    }

    private static KanjiResult<KanjiAdminDetailDto> MapDomainException(DomainException ex) => ex.Code switch
    {
        "kanji-invalid-status-transition" => new(default, KanjiError.InvalidStatusTransition, ex.Message),
        "kanji-incomplete-content" => new(default, KanjiError.IncompleteContent, ex.Message),
        "kanji-not-editable" => new(default, KanjiError.NotEditable, ex.Message),
        _ => new(default, KanjiError.Invalid, ex.Message)
    };

    private async Task<int?> ResolveSourceIdAsync(int? requestedSourceId, CancellationToken ct)
    {
        if (requestedSourceId is { } id)
        {
            var exists = await db.ContentSources.AnyAsync(s => s.Id == id, ct);
            return exists ? id : null;
        }

        return await db.ContentSources
            .Where(s => s.Name == DefaultSourceName)
            .Select(s => (int?)s.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static void ApplyChildren(Domain.Content.Kanji k, SaveKanjiRequest request, int sourceId)
    {
        var readings = (request.Readings ?? [])
            .Select(r => new KanjiReading(k.Id, r.Type, NormalizeText(r.Kana)!, NormalizeText(r.Romaji)));
        k.ReplaceReadings(readings);

        var meanings = (request.Meanings ?? [])
            .Select(m => new KanjiMeaning(
                k.Id,
                m.Type,
                NormalizeText(m.Text)!,
                isPrimary: m.SortOrder == 0,
                sortOrder: m.SortOrder,
                language: NormalizeText(m.Language)!.ToLowerInvariant()));
        k.ReplaceMeanings(meanings);

        var examples = (request.ExampleWords ?? [])
            .Select((e, idx) => new ExampleWord(
                k.Id,
                NormalizeText(e.Word)!,
                NormalizeText(e.Reading)!,
                NormalizeText(e.MeaningVi)!,
                sourceId,
                sortOrder: idx,
                sentenceJa: NormalizeText(e.SentenceJa)));
        k.ReplaceExampleWords(examples);
    }

    private string? ValidateRequest(SaveKanjiRequest r)
    {
        var result = _requestValidator.Validate(r);
        return result.IsValid ? null : result.Errors[0].ErrorMessage;
    }

    private static string? NormalizeText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim().Normalize(NormalizationForm.FormC);

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
        => ex.InnerException?.Message.Contains("2601", StringComparison.Ordinal) == true
           || ex.InnerException?.Message.Contains("2627", StringComparison.Ordinal) == true
           || ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
}
