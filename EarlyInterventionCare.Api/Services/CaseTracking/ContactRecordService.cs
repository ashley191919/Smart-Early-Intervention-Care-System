using System.Globalization;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class ContactRecordOperationException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public sealed class ContactRecordService(IContactRecordStore store, TimeProvider clock)
{
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 100;
    public const int MaximumPage = 100000;
    public const string BusinessTimeZone = "Asia/Taipei";
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal) { "PHONE", "SMS", "OTHER" };
    private static readonly HashSet<string> Targets = new(StringComparer.Ordinal) { "PRIMARY_CONTACT", "OTHER_FAMILY" };
    private static readonly HashSet<string> Results = new(StringComparer.Ordinal) { "CONTACTED", "NO_ANSWER", "NEEDS_FOLLOW_UP" };
    private static ContactRecordOperationException Invalid() => new("INVALID_INPUT", "請確認聯絡紀錄欄位及分頁參數。", 400);

    internal static void ValidateAccess(CaseTrackingAccess access, CaseTrackingOperation operation)
    {
        if (access is null || access.CaseId == Guid.Empty || access.ActorUserId == Guid.Empty ||
            access.OrganizationId == Guid.Empty || access.Operation != operation)
            throw new ContactRecordOperationException("FORBIDDEN", "無法執行此操作。", 403);
    }

    public async Task<IReadOnlyList<ContactRecordDto>> ListAsync(CaseTrackingAccess access, int page = 1,
        int pageSize = DefaultPageSize, CancellationToken ct = default)
    {
        ValidateAccess(access, CaseTrackingOperation.ReadContactRecords);
        if (page is < 1 or > MaximumPage || pageSize is < 1 or > MaximumPageSize) throw Invalid();
        return await store.ListAsync(access, checked((page - 1) * pageSize), pageSize, ct)
            ?? throw new ContactRecordOperationException("CASE_NOT_FOUND", "找不到可存取的個案。", 404);
    }

    public async Task<ContactRecordDto> CreateAsync(CaseTrackingAccess access, CreateContactRecordRequest? request,
        CancellationToken ct = default)
    {
        ValidateAccess(access, CaseTrackingOperation.CreateContactRecord);
        if (request is null || !DateOnly.TryParseExact(request.ContactDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date.Year < 1000 ||
            !TimeOnly.TryParseExact(request.ContactTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
            !Methods.Contains(request.ContactMethod ?? "") || !Targets.Contains(request.ContactTarget ?? "") ||
            !Results.Contains(request.ContactResult ?? "") || string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 500)
            throw Invalid();
        // Match existing UI's outer trim only; never truncate or normalize internal CR/LF/Unicode.
        var now = clock.GetUtcNow().UtcDateTime;
        var record = new ContactRecord
        {
            ContactRecordId = Guid.NewGuid(), CaseId = access.CaseId, ContactDate = date, ContactTime = time,
            ContactMethod = request.ContactMethod!, ContactTarget = request.ContactTarget!, ContactResult = request.ContactResult!,
            Note = request.Note.Trim(), CreatedByUserId = access.ActorUserId, UpdatedByUserId = access.ActorUserId,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        return await store.CreateAsync(access, record, ct)
            ?? throw new ContactRecordOperationException("CASE_NOT_FOUND", "找不到可存取的個案。", 404);
    }

    public static ContactRecordDto ToDto(ContactRecord r) => new(r.ContactRecordId, r.CaseId, r.ContactDate,
        r.ContactTime.ToString("HH:mm", CultureInfo.InvariantCulture), r.ContactMethod, r.ContactTarget, r.ContactResult,
        r.Note, r.CreatedByUserId, DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc),
        r.UpdatedByUserId, DateTime.SpecifyKind(r.UpdatedAtUtc, DateTimeKind.Utc));
}
