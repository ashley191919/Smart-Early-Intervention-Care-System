using System.Globalization;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class FollowUpTaskOperationException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public sealed class FollowUpTaskService(IFollowUpTaskStore store, TimeProvider clock)
{
    private static readonly TimeZoneInfo Taiwan = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
    private static FollowUpTaskOperationException Invalid() => new("INVALID_INPUT", "請確認待辦欄位、版本及分頁參數。", 400);
    private static FollowUpTaskOperationException MissingCase() => new("CASE_NOT_FOUND", "找不到可存取的個案。", 404);
    private DateTime Now() { var utc = clock.GetUtcNow().UtcDateTime; return utc.AddTicks(-(utc.Ticks % 10)); }
    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now(), Taiwan));
    private static bool IsStatus(string? value) => value is "PENDING" or "COMPLETED" or "CANCELLED";
    private static (string Name, string Type, DateOnly Due, string Priority, string? Note) Fields(string? name, string? type, string? due, string? priority, string? note)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || type is not ("CONTACT" or "APPOINTMENT" or "FORM") ||
            !DateOnly.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day.Year < 1000 ||
            priority is not ("NORMAL" or "HIGH") || note?.Length > 500) throw Invalid();
        return (name.Trim(), type, day, priority, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
    }
    public async Task<IReadOnlyList<FollowUpTaskDto>> ListAsync(CaseTrackingAccess access, int page = 1, int pageSize = 20, string? status = null, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.ReadFollowUpTasks);
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 || status is not null && !IsStatus(status)) throw Invalid();
        var today = Today();
        var rows = await store.ListAsync(access, today, status, (page - 1) * pageSize, pageSize, ct) ?? throw MissingCase();
        if (rows.Any(r => r.CaseId != access.CaseId)) throw new FollowUpTaskOperationException("INTERNAL_ERROR", "無法完成此操作。", 500);
        return rows.Select(r => ToDto(r, today)).ToArray();
    }
    public async Task<FollowUpTaskDto> CreateAsync(CaseTrackingAccess access, CreateFollowUpTaskRequest? request, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteFollowUpTasks);
        if (request is null || request.SourceContactRecordId == Guid.Empty) throw Invalid();
        var f = Fields(request.TaskName, request.TaskType, request.DueDate, request.Priority ?? "NORMAL", request.Note);
        if (f.Due < Today()) throw Invalid();
        if (request.SourceContactRecordId is not null && f.Type != "CONTACT") throw SourceType();
        await using var tx = await store.OpenAsync(access, ct) ?? throw MissingCase();
        if (f.Due < Today()) throw Invalid(); // Validate again after waiting for the Case lock.
        if (request.SourceContactRecordId is Guid sourceId)
        {
            var source = await tx.SourceAsync(sourceId, ct);
            if (source is null || source.CaseId != access.CaseId || source.ContactRecordId != sourceId)
                throw new FollowUpTaskOperationException("SOURCE_CONTACT_NOT_FOUND", "找不到可使用的來源聯絡紀錄。", 404);
            if (source.ContactResult is not ("NO_ANSWER" or "NEEDS_FOLLOW_UP"))
                throw new FollowUpTaskOperationException("SOURCE_CONTACT_RESULT_NOT_ALLOWED", "此聯絡結果不能作為待辦來源。", 400);
            if (await tx.FindBySourceAsync(sourceId, ct) is not null)
                throw new FollowUpTaskOperationException("SOURCE_CONTACT_ALREADY_LINKED", "此聯絡紀錄已有後續待辦。", 409);
        }
        var now = Now();
        var task = new FollowUpTask { FollowUpTaskId = Guid.NewGuid(), CaseId = access.CaseId, TaskName = f.Name, TaskType = f.Type,
            DueDate = f.Due, Priority = f.Priority, Status = "PENDING", Note = f.Note, SourceContactRecordId = request.SourceContactRecordId,
            Revision = 1, CreatedByUserId = access.ActorUserId, UpdatedByUserId = access.ActorUserId, CreatedAtUtc = now, UpdatedAtUtc = now };
        tx.Add(task); var dto = ToDto(task, Today());
        await tx.CommitAsync(ct); return dto;
    }
    public async Task<FollowUpTaskDto> UpdateAsync(CaseTrackingAccess access, Guid id, UpdateFollowUpTaskRequest? request, CancellationToken ct = default)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteFollowUpTasks);
        if (request is null || request.ExpectedRevision is null or 0 || id == Guid.Empty) throw Invalid();
        var f = Fields(request.TaskName, request.TaskType, request.DueDate, request.Priority, request.Note);
        return await Mutate(access, id, request.ExpectedRevision.Value, task =>
        {
            if (f.Due < Today() && f.Due != task.DueDate) throw Invalid();
            if (task.SourceContactRecordId is not null && f.Type != "CONTACT") throw SourceType();
            task.TaskName = f.Name; task.TaskType = f.Type; task.DueDate = f.Due; task.Priority = f.Priority; task.Note = f.Note;
        }, ct);
    }
    public Task<FollowUpTaskDto> CompleteAsync(CaseTrackingAccess access, Guid id, FollowUpTaskRevisionRequest? request, CancellationToken ct = default)
        => Terminal(access, id, request, "COMPLETED", ct);
    public Task<FollowUpTaskDto> CancelAsync(CaseTrackingAccess access, Guid id, FollowUpTaskRevisionRequest? request, CancellationToken ct = default)
        => Terminal(access, id, request, "CANCELLED", ct);
    private async Task<FollowUpTaskDto> Terminal(CaseTrackingAccess access, Guid id, FollowUpTaskRevisionRequest? request, string status, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteFollowUpTasks);
        if (request?.ExpectedRevision is null or 0 || id == Guid.Empty) throw Invalid();
        return await Mutate(access, id, request.ExpectedRevision.Value, task => task.Status = status, ct);
    }
    private async Task<FollowUpTaskDto> Mutate(CaseTrackingAccess access, Guid id, uint expected, Action<FollowUpTask> mutate, CancellationToken ct)
    {
        await using var tx = await store.OpenAsync(access, ct) ?? throw MissingCase();
        var task = await tx.FindAsync(id, ct);
        if (task is null || task.CaseId != access.CaseId || task.FollowUpTaskId != id)
            throw new FollowUpTaskOperationException("FOLLOW_UP_TASK_NOT_FOUND", "找不到可存取的待辦。", 404);
        if (task.Revision != expected) throw new FollowUpTaskOperationException("REVISION_CONFLICT", "待辦已更新，請重新載入。", 409);
        if (task.Status != "PENDING") throw new FollowUpTaskOperationException("FOLLOW_UP_TASK_NOT_PENDING", "已完成或取消的待辦不可異動。", 409);
        if (task.Revision == uint.MaxValue) throw new FollowUpTaskOperationException("REVISION_EXHAUSTED", "待辦版本無法繼續更新。", 409);
        mutate(task); task.Revision++; task.UpdatedByUserId = access.ActorUserId; task.UpdatedAtUtc = Now();
        var dto = ToDto(task, Today());
        await tx.CommitAsync(ct); return dto;
    }
    private static FollowUpTaskOperationException SourceType() => new("SOURCE_CONTACT_REQUIRES_CONTACT", "來源聯絡紀錄只能連結聯絡類型待辦。", 400);
    public static FollowUpTaskDto ToDto(FollowUpTask t, DateOnly today) => new(t.FollowUpTaskId, t.CaseId, t.TaskName, t.TaskType,
        t.DueDate, t.Priority, t.Status, t.Note, t.SourceContactRecordId, t.Revision, t.CreatedByUserId,
        DateTime.SpecifyKind(t.CreatedAtUtc, DateTimeKind.Utc), t.UpdatedByUserId, DateTime.SpecifyKind(t.UpdatedAtUtc, DateTimeKind.Utc),
        t.Status == "PENDING" && t.DueDate < today);
}
