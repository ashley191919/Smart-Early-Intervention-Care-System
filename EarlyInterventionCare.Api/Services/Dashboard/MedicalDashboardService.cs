using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Dashboard;

public sealed record DashboardSnapshot(DashboardSummary Summary, DashboardReminders Reminders);
public sealed record DashboardSummary(string SnapshotId, DateTime GeneratedAtUtc, int Total, IReadOnlyDictionary<string, int> ByStatus);
public sealed record DashboardReminders(string SnapshotId, DateTime GeneratedAtUtc, string Filter, int TotalCount,
    string? NextCursor, IReadOnlyList<DashboardReminder> Items, int Page, int PageSize, int TotalPages, string SnapshotToken);
public sealed record DashboardReminder(string ReminderId, Guid CaseId, string CaseCode, string DisplayName,
    string CaseStatus, string CasePriority, string Kind, string Title, string UpdatedAtUtc, DateOnly? AssessmentDate,
    DateOnly? DueDate);

public sealed class MedicalDashboardService(ApplicationDbContext db, CaseOperationAuthorizer access,
    IDataProtectionProvider protection, TimeProvider clock)
{
    public const string ReadPermission = "case.dashboard.read";
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
    private static readonly TimeSpan CursorLifetime = TimeSpan.FromMinutes(5);
    private readonly IDataProtector cursors = protection.CreateProtector("EarlyCare.MedicalDashboard.Cursor.v1");

    public async Task<DashboardSnapshot> ReadAsync(string filter, int pageSize, string? cursor, CancellationToken ct,
        int? page = null, string? snapshot = null)
    {
        if (!CaseListFilter.IsValid(filter) || pageSize is < 1 or > 20 || page is < 1 or > 100000 ||
            (page.HasValue && cursor is not null) || (snapshot is not null && !page.HasValue))
            throw Invalid();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var scope = await access.AuthorizeReadScopeAsync(ReadPermission, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var continuation = cursor is not null ? GetCursor(cursor, false) :
            snapshot is not null ? GetCursor(snapshot, true) : null;
        if (continuation is not null && (continuation.Actor != scope.Actor.UserId ||
            continuation.Tenant != scope.Actor.OrganizationId || continuation.Role != scope.Actor.Role ||
            continuation.Filter != filter || continuation.PageSize != pageSize))
            throw Invalid();
        if (continuation is not null && (continuation.GeneratedAtUtc > now ||
            now - continuation.GeneratedAtUtc >= CursorLifetime))
            throw Expired();

        var cases = scope.Cases.Where(c => c.CaseId != CoreDevelopmentSeed.CaseId);
        var caseRows = await cases.OrderBy(c => c.CaseId)
            .Select(c => new CaseStatusKey(c.CaseId, c.CaseStatus)).ToArrayAsync(ct);
        var counts = CaseStatusPolicy.ValidStatuses.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
        foreach (var row in caseRows)
        {
            if (!counts.ContainsKey(row.Status))
                throw new CaseAccessException("DASHBOARD_UNAVAILABLE", 503, "暫時無法讀取儀表板。");
            counts[row.Status]++;
        }

        var selectedCases = CaseListFilter.Apply(cases, filter);
        var rows = await ReadSourcesAsync(selectedCases, TimeZoneInfo.ConvertTimeFromUtc(now, Taipei), ct);
        var reminders = rows.Select(row => new DashboardReminder($"{row.Kind}:{row.SourceId:D}", row.CaseId,
                row.CaseCode, CaseGuardianService.MaskName(row.ChildName), row.CaseStatus, "NORMAL", row.Kind, row.Title,
                DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                row.AssessmentDate, row.DueDate))
            .DistinctBy(row => row.ReminderId, StringComparer.Ordinal)
            .OrderByDescending(row => row.UpdatedAtUtc, StringComparer.Ordinal)
            .ThenBy(row => row.ReminderId, StringComparer.Ordinal).ToArray();
        // Compare fresh scoped contents before paging. The encrypted cursor carries no case or reminder rows.
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { caseRows, reminders })));
        if (continuation is not null && (continuation.Fingerprint != fingerprint ||
            (cursor is not null && continuation.Offset >= reminders.Length)))
            throw Expired();

        var snapshotId = continuation?.SnapshotId ?? Guid.NewGuid().ToString("N");
        var generated = continuation?.GeneratedAtUtc ?? now;
        var offset = page.HasValue ? (page.Value - 1) * pageSize : continuation?.Offset ?? 0;
        var items = reminders.Skip(offset).Take(pageSize).ToArray();
        var end = offset + items.Length;
        var next = end < reminders.Length ? cursors.Protect(JsonSerializer.Serialize(new DashboardCursor(
            scope.Actor.UserId, scope.Actor.OrganizationId, scope.Actor.Role, filter, pageSize, end, snapshotId, generated, fingerprint))) : null;
        var snapshotToken = cursors.Protect(JsonSerializer.Serialize(new DashboardCursor(
            scope.Actor.UserId, scope.Actor.OrganizationId, scope.Actor.Role, filter, pageSize, 0, snapshotId, generated, fingerprint)));
        await tx.CommitAsync(ct);
        return new(new(snapshotId, generated, caseRows.Length, counts),
            new(snapshotId, generated, filter, reminders.Length, next, items,
                page ?? offset / pageSize + 1, pageSize, (int)((reminders.LongLength + pageSize - 1) / pageSize), snapshotToken));
    }

    private async Task<IReadOnlyList<ReminderSource>> ReadSourcesAsync(IQueryable<CaseRecord> cases, DateTime localNow,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(localNow);
        var time = TimeOnly.FromDateTime(localNow);
        var appointments = await (
            from item in db.Set<Appointment>().AsNoTracking()
            join record in cases on item.CaseId equals record.CaseId
            where item.Status == "SCHEDULED" &&
                (item.AssessmentDate > today || item.AssessmentDate == today && item.AssessmentTime >= time)
            select new ReminderSource(item.AppointmentId, record.CaseId, record.CaseCode, record.ChildName, record.CaseStatus,
                "APPOINTMENT", "評估預約", item.UpdatedAtUtc, item.AssessmentDate, null)).ToListAsync(ct);
        var followUps = await (
            from item in db.Set<FollowUpTask>().AsNoTracking()
            join record in cases on item.CaseId equals record.CaseId
            where item.Status == "PENDING"
            select new ReminderSource(item.FollowUpTaskId, record.CaseId, record.CaseCode, record.ChildName, record.CaseStatus,
                "FOLLOW_UP", "後續待辦", item.UpdatedAtUtc, null, item.DueDate)).ToListAsync(ct);
        var questionnaires = await (
            from item in db.QuestionnaireTasks.AsNoTracking()
            join record in cases on item.CaseId equals record.CaseId
            join form in db.Questionnaires.AsNoTracking() on item.QuestionnaireId equals form.QuestionnaireId
            where (item.TaskStatus == "PENDING" || item.TaskStatus == "IN_PROGRESS") &&
                (item.RespondentRole == "PARENT" || item.RespondentRole == "TEACHER")
            select new ReminderSource(item.TaskId, record.CaseId, record.CaseCode, record.ChildName, record.CaseStatus,
                "QUESTIONNAIRE", form.Title, item.UpdatedAtUtc, null, null)).ToListAsync(ct);
        appointments.AddRange(followUps);
        appointments.AddRange(questionnaires);
        return appointments;
    }

    private DashboardCursor GetCursor(string cursor, bool snapshot)
    {
        if (cursor.Length is 0 or > 2000) throw Invalid();
        try
        {
            var parsed = JsonSerializer.Deserialize<DashboardCursor>(cursors.Unprotect(cursor));
            return parsed is { GeneratedAtUtc.Kind: DateTimeKind.Utc } &&
                (snapshot ? parsed.Offset == 0 : parsed.Offset > 0) ? parsed : throw Invalid();
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            throw Invalid();
        }
    }

    private static CaseAccessException Invalid() => new("INVALID_INPUT", 400, "請確認篩選與分頁參數。");
    private static CaseAccessException Expired() => new("CURSOR_EXPIRED", 409, "資料已更新，請重新查詢。");
    private sealed record CaseStatusKey(Guid Id, string Status);
    private sealed record ReminderSource(Guid SourceId, Guid CaseId, string CaseCode, string ChildName, string CaseStatus,
        string Kind, string Title, DateTime UpdatedAtUtc, DateOnly? AssessmentDate, DateOnly? DueDate);
    private sealed record DashboardCursor(Guid Actor, Guid Tenant, string Role, string Filter, int PageSize, int Offset,
        string SnapshotId, DateTime GeneratedAtUtc, string Fingerprint);
}
