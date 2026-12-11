using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.CaseTracking;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAppointmentRequest(string? AssessmentDate, string? AssessmentTime, string? AssessmentType, string? Note);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateAppointmentRequest(string? AssessmentDate, string? AssessmentTime, string? AssessmentType, string? Note, uint? ExpectedRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelAppointmentRequest(uint? ExpectedRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AppointmentSnapshot(Guid AppointmentId, Guid CaseId, DateOnly AssessmentDate,
    string AssessmentTime, string AssessmentType, string? Note, string Status, uint Revision);

public sealed record AppointmentChangeDto(Guid ChangeId, Guid AppointmentId, string ChangeType,
    AppointmentSnapshot? Before, AppointmentSnapshot After, Guid ChangedByUserId, DateTime ChangedAtUtc, uint Revision);

public sealed record AppointmentDto(Guid AppointmentId, Guid CaseId, DateOnly AssessmentDate, string AssessmentTime,
    string AssessmentType, string? Note, string Status, uint Revision, Guid CreatedByUserId, DateTime CreatedAtUtc,
    Guid UpdatedByUserId, DateTime UpdatedAtUtc, IReadOnlyList<AppointmentChangeDto> History);

public sealed record CurrentAppointmentSummary(Guid AppointmentId, DateOnly AssessmentDate, TimeOnly AssessmentTime,
    string AssessmentType, string Status, uint Revision);
