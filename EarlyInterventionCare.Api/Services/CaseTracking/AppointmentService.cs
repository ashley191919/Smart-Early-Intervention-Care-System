using System.Globalization;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class AppointmentOperationException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public sealed class AppointmentService(IAppointmentStore store, TimeProvider clock)
{
    private static readonly TimeZoneInfo Taiwan = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
    internal static bool IsType(string? value) => value is "INITIAL" or "FOLLOW_UP" or "OTHER" or "EARLY_INTERVENTION";
    private static AppointmentOperationException Invalid() => new("INVALID_INPUT", "請確認預約欄位、版本及分頁參數。", 400);
    private static AppointmentOperationException NotFound() => new("APPOINTMENT_NOT_FOUND", "找不到可存取的預約。", 404);
    private static AppointmentOperationException CaseNotFound() => new("CASE_NOT_FOUND", "找不到可存取的個案。", 404);
    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % 10)); // Match datetime(6) roundtrip precision.
    }
    private (DateOnly Date, TimeOnly Time, string Type, string? Note) Fields(string? date, string? time, string? type, string? note)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now(), Taiwan));
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
            day.Year < 1000 || day < today || !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ||
            !IsType(type) || note?.Length > 500) throw Invalid();
        return (day, at, type!, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
    }
    public async Task<IReadOnlyList<AppointmentDto>> ListAsync(CaseTrackingAccess access, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.ReadAppointments);
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100) throw Invalid();
        var result = await store.ListAsync(access, (page - 1) * pageSize, pageSize, ct) ?? throw CaseNotFound();
        return result.Select(AppointmentSnapshots.ToDto).ToArray();
    }
    public async Task<AppointmentDto> CreateAsync(CaseTrackingAccess access, CreateAppointmentRequest? request, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteAppointments);
        if (request is null) throw Invalid();
        var f = Fields(request.AssessmentDate, request.AssessmentTime, request.AssessmentType, request.Note);
        await using var tx = await store.OpenAsync(access, ct) ?? throw CaseNotFound();
        if (await tx.FindActiveAsync(ct) is not null)
            throw new AppointmentOperationException("ACTIVE_APPOINTMENT_EXISTS", "此個案已有有效預約。", 409);
        var now = Now();
        var a = new Appointment { AppointmentId = Guid.NewGuid(), CaseId = access.CaseId, AssessmentDate = f.Date,
            AssessmentTime = f.Time, AssessmentType = f.Type, Note = f.Note, Status = "SCHEDULED", Revision = 1,
            CreatedByUserId = access.ActorUserId, UpdatedByUserId = access.ActorUserId, CreatedAtUtc = now, UpdatedAtUtc = now };
        tx.Add(a);
        var change = Change(a, "CREATED", null, access.ActorUserId); tx.AddChange(change);
        var dto = AppointmentSnapshots.ToDto(new(a, [change]));
        await tx.CommitAsync(ct); return dto;
    }
    public async Task<AppointmentDto> UpdateAsync(CaseTrackingAccess access, Guid id, UpdateAppointmentRequest? request, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteAppointments);
        if (request is null || id == Guid.Empty || request.ExpectedRevision is null or 0) throw Invalid();
        var f = Fields(request.AssessmentDate, request.AssessmentTime, request.AssessmentType, request.Note);
        return await Mutate(access, id, request.ExpectedRevision.Value, "UPDATED", a =>
        { a.AssessmentDate = f.Date; a.AssessmentTime = f.Time; a.AssessmentType = f.Type; a.Note = f.Note; }, ct);
    }
    public async Task<AppointmentDto> CancelAsync(CaseTrackingAccess access, Guid id, CancelAppointmentRequest? request, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteAppointments);
        if (request?.ExpectedRevision is null or 0 || id == Guid.Empty) throw Invalid();
        return await Mutate(access, id, request.ExpectedRevision.Value, "CANCELLED", a => a.Status = "CANCELLED", ct);
    }
    private async Task<AppointmentDto> Mutate(CaseTrackingAccess access, Guid id, uint expected, string action, Action<Appointment> mutate, CancellationToken ct)
    {
        await using var tx = await store.OpenAsync(access, ct) ?? throw CaseNotFound();
        var a = await tx.FindAsync(id, ct) ?? throw NotFound();
        if (a.CaseId != access.CaseId || a.AppointmentId != id) throw NotFound();
        if (a.Revision != expected) throw new AppointmentOperationException("REVISION_CONFLICT", "預約已更新，請重新載入。", 409);
        if (a.Status != "SCHEDULED") throw new AppointmentOperationException("APPOINTMENT_NOT_SCHEDULED", "已取消的預約不可異動。", 409);
        if (a.Revision == uint.MaxValue) throw new AppointmentOperationException("REVISION_EXHAUSTED", "預約版本無法繼續更新。", 409);
        var history = await tx.HistoryAsync(id, ct);
        _ = AppointmentSnapshots.ToDto(new(a, history)); // Reject a corrupt chain before staging changes.
        var before = AppointmentSnapshots.Capture(a);
        mutate(a); a.Revision++; a.UpdatedAtUtc = Now(); a.UpdatedByUserId = access.ActorUserId;
        var change = Change(a, action, before, access.ActorUserId); tx.AddChange(change);
        var dto = AppointmentSnapshots.ToDto(new(a, history.Append(change).ToArray()));
        await tx.CommitAsync(ct); return dto;
    }
    private static AppointmentChange Change(Appointment a, string action, AppointmentSnapshot? before, Guid actor) => new()
    {
        ChangeId = Guid.NewGuid(), AppointmentId = a.AppointmentId, ChangeType = action, Revision = a.Revision,
        BeforeSnapshotJson = before is null ? null : AppointmentSnapshots.Write(before),
        AfterSnapshotJson = AppointmentSnapshots.Write(AppointmentSnapshots.Capture(a)), ChangedByUserId = actor, ChangedAtUtc = a.UpdatedAtUtc
    };
}
