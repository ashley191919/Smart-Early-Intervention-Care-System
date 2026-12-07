using System.Globalization;
using System.Text.Json;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

/// <summary>Version-1 typed business snapshots; no client-supplied history or arbitrary JSON fields.</summary>
internal static class AppointmentSnapshots
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static AppointmentSnapshot Capture(Appointment a) => new(a.AppointmentId, a.CaseId, a.AssessmentDate,
        a.AssessmentTime.ToString("HH:mm", CultureInfo.InvariantCulture), a.AssessmentType, a.Note, a.Status, a.Revision);
    internal static string Write(AppointmentSnapshot s) => JsonSerializer.Serialize(s, Json);
    private static AppointmentOperationException Invalid() => new("APPOINTMENT_HISTORY_INCONSISTENT", "預約歷程資料不一致。", 500);
    private static AppointmentSnapshot Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw Invalid();
        try
        {
            var s = JsonSerializer.Deserialize<AppointmentSnapshot>(json, Json);
            if (s is null || s.AppointmentId == Guid.Empty || s.CaseId == Guid.Empty || s.Revision == 0 || s.AssessmentDate.Year < 1000 ||
                !TimeOnly.TryParseExact(s.AssessmentTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
                !AppointmentService.IsType(s.AssessmentType) || s.Status is not ("SCHEDULED" or "CANCELLED") || s.Note?.Length > 500) throw Invalid();
            return s;
        }
        catch (JsonException) { throw Invalid(); }
    }
    internal static AppointmentDto ToDto(AppointmentAggregate aggregate)
    {
        var a = aggregate.Appointment;
        var changes = aggregate.Changes.OrderBy(c => c.Revision).ToArray();
        if (a.Revision == 0 || (ulong)changes.Length != a.Revision || a.CreatedByUserId == Guid.Empty || a.UpdatedByUserId == Guid.Empty) throw Invalid();
        var result = new List<AppointmentChangeDto>(); AppointmentSnapshot? previous = null;
        foreach (var c in changes)
        {
            var before = c.BeforeSnapshotJson is null ? null : Read(c.BeforeSnapshotJson);
            var after = Read(c.AfterSnapshotJson);
            if (c.ChangeId == Guid.Empty || c.ChangedByUserId == Guid.Empty || c.AppointmentId != a.AppointmentId ||
                c.Revision != (uint)result.Count + 1 || after.AppointmentId != a.AppointmentId || after.CaseId != a.CaseId ||
                after.Revision != c.Revision || before != previous) throw Invalid();
            if (c.Revision == 1)
            {
                if (c.ChangeType != "CREATED" || before is not null || after.Status != "SCHEDULED" ||
                    c.ChangedByUserId != a.CreatedByUserId || c.ChangedAtUtc != a.CreatedAtUtc) throw Invalid();
            }
            else
            {
                if (before?.Status != "SCHEDULED" || c.ChangeType is not ("UPDATED" or "CANCELLED")) throw Invalid();
                if (c.ChangeType == "UPDATED" && after.Status != "SCHEDULED") throw Invalid();
                if (c.ChangeType == "CANCELLED" && (after.Status != "CANCELLED" ||
                    before != (after with { Status = "SCHEDULED", Revision = before.Revision }))) throw Invalid();
            }
            result.Add(new(c.ChangeId, c.AppointmentId, c.ChangeType, before, after, c.ChangedByUserId,
                DateTime.SpecifyKind(c.ChangedAtUtc, DateTimeKind.Utc), c.Revision));
            previous = after;
        }
        if (previous != Capture(a) || changes[^1].ChangedByUserId != a.UpdatedByUserId || changes[^1].ChangedAtUtc != a.UpdatedAtUtc) throw Invalid();
        return new(a.AppointmentId, a.CaseId, a.AssessmentDate, a.AssessmentTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            a.AssessmentType, a.Note, a.Status, a.Revision, a.CreatedByUserId, DateTime.SpecifyKind(a.CreatedAtUtc, DateTimeKind.Utc),
            a.UpdatedByUserId, DateTime.SpecifyKind(a.UpdatedAtUtc, DateTimeKind.Utc), result.AsReadOnly());
    }
}
