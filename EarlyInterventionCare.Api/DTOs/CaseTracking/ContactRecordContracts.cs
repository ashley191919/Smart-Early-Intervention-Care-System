using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.CaseTracking;

// Strings enforce the exact yyyy-MM-dd / HH:mm wire contract and distinguish omitted midnight.
// Reject server-owned/unknown fields rather than silently accepting client-supplied audit data.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateContactRecordRequest(string? ContactDate, string? ContactTime,
    string? ContactMethod, string? ContactTarget, string? ContactResult, string? Note);

public sealed record ContactRecordDto(Guid ContactRecordId, Guid CaseId, DateOnly ContactDate,
    string ContactTime, string ContactMethod, string ContactTarget, string ContactResult, string Note,
    Guid CreatedByUserId, DateTime CreatedAtUtc, Guid UpdatedByUserId, DateTime UpdatedAtUtc);
