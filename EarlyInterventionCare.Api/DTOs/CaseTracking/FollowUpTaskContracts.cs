using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.CaseTracking;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateFollowUpTaskRequest(string? TaskName, string? TaskType, string? DueDate,
    string? Priority, string? Note, Guid? SourceContactRecordId);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateFollowUpTaskRequest(string? TaskName, string? TaskType, string? DueDate,
    string? Priority, string? Note, uint? ExpectedRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FollowUpTaskRevisionRequest(uint? ExpectedRevision);

public sealed record FollowUpTaskDto(Guid FollowUpTaskId, Guid CaseId, string TaskName, string TaskType,
    DateOnly DueDate, string Priority, string Status, string? Note, Guid? SourceContactRecordId, uint Revision,
    Guid CreatedByUserId, DateTime CreatedAtUtc, Guid UpdatedByUserId, DateTime UpdatedAtUtc, bool IsOverdue);
