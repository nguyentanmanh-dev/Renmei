using System.Text.Json;
using System.Text.Json.Serialization;
using Renmei.Application.Abstractions;
using Renmei.Domain.Auditing;

namespace Renmei.Application.Features.Auditing;

public static class AuditLogRecorder
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Stage(
        IApplicationDbContext db,
        ICurrentUser currentUser,
        string action,
        string entityType,
        string entityId,
        object? details,
        DateTime createdAtUtc,
        Guid? explicitActorUserId = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(currentUser);

        var detailsJson = details is null ? null : JsonSerializer.Serialize(details, SerializerOptions);
        var actorId = explicitActorUserId ?? currentUser.UserId;

        db.AuditLogs.Add(new AuditLog(
            actorId,
            action,
            entityType,
            entityId,
            detailsJson,
            currentUser.IpAddress,
            createdAtUtc));
    }
}
