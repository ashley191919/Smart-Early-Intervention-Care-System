using System.Data;
using System.Net.Mail;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
namespace EarlyInterventionCare.Api.Services.Cases;
public sealed class CaseGuardianService(ApplicationDbContext db, CaseAccessService access, TimeProvider clock)
{
    public const string SensitiveReadPermission = "case.sensitive.read";
    DateTime Now => clock.GetUtcNow().UtcDateTime;
    static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
    public static CaseDto Dto(CaseRecord c) => new(c.CaseId, c.CaseCode, c.ChildName, c.BirthDate, c.Sex, c.NationalId, c.Address, c.CaseStatus, c.Revision, Utc(c.CreatedAtUtc), Utc(c.UpdatedAtUtc));
    internal static string MaskName(string value)
    {
        var name = value.Trim();
        return name.Length < 2 ? "○" : name[..1] + new string('○', Math.Max(1, name.Length - 2)) +
            (name.Length > 2 ? name[^1..] : "");
    }

    private static string MaskPhone(string phone) => phone.Length == 10 ? phone[..4] + "******" : "******";
    private static string? MaskNationalId(string? nationalId) => nationalId is null ? null :
        CaseFieldValidation.IsValidNationalId(nationalId)
            ? nationalId[..1] + "*******" + nationalId[^2..]
            : "**********";
    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || email.Contains('*') ||
            email.Any(char.IsControl) || !MailAddress.TryCreate(email, out var parsed) ||
            parsed.DisplayName.Length != 0 || !string.Equals(parsed.Address, email, StringComparison.Ordinal))
            return null;
        var at = email.LastIndexOf('@');
        return at > 0 && at < email.Length - 1 ? email[..1] + "***@" + email[(at + 1)..] : null;
    }
    private static readonly string[] TaiwanCities =
    [
        "臺北市", "台北市", "新北市", "桃園市", "臺中市", "台中市", "臺南市", "台南市", "高雄市",
        "基隆市", "新竹市", "嘉義市", "新竹縣", "苗栗縣", "彰化縣", "南投縣", "雲林縣",
        "嘉義縣", "屏東縣", "宜蘭縣", "花蓮縣", "臺東縣", "台東縣", "澎湖縣", "金門縣", "連江縣"
    ];
    private static string? MaskAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var value = address.Trim();
        if (value.Any(char.IsControl)) return "********";
        var city = TaiwanCities.FirstOrDefault(city => value.StartsWith(city, StringComparison.Ordinal));
        return city is null ? "********" : city + "********";
    }
    private static GuardianDto Mask(GuardianDto guardian) => guardian with
        { DisplayName = MaskName(guardian.DisplayName), Phone = MaskPhone(guardian.Phone), Email = MaskEmail(guardian.Email) };
    private static CaseDto Mask(CaseDto record) => record with
        { ChildName = MaskName(record.ChildName), NationalId = MaskNationalId(record.NationalId), Address = MaskAddress(record.Address),
            PrimaryContact = record.PrimaryContact is { } contact ? Mask(contact) : null };
    private static bool HasMask(string? value) => value?.IndexOfAny(['○', '●', '＊', '*', '•']) >= 0;
    static CaseAccessException Missing() => new("CASE_NOT_FOUND", 404, "找不到可存取的個案。");
    public static string NormalizePhone(string? value)
    {
        var p = (value ?? "").Trim().Replace(" ", "").Replace("-", "");
        if (p.StartsWith("+886")) p = "0" + p[4..];
        if (!System.Text.RegularExpressions.Regex.IsMatch(p, "^09[0-9]{8}$")) throw new CaseAccessException("INVALID_PHONE", 400, "請輸入有效的台灣手機號碼。");
        return p;
    }
    static string Name(string? s) { var n = (s ?? "").Trim(); if (n.Length is < 1 or > 100) throw new CaseAccessException("INVALID_NAME", 400, "請輸入姓名。"); return n; }
    void Validate(CaseInput input)
    {
        Name(input.ChildName);
        if (!CaseFieldValidation.IsValidNationalId(input.NationalId) || input.Address?.Trim().Length > 300) throw new CaseAccessException("INVALID_INPUT", 400, "請確認身分證字號檢查碼與地址長度。");
        var today = DateOnly.FromDateTime(Now.AddHours(8));
        if (input.BirthDate == default || input.BirthDate > today || input.BirthDate < today.AddYears(-120) || input.Sex is not ("MALE" or "FEMALE" or "UNKNOWN")) throw new CaseAccessException("INVALID_INPUT", 400, "請確認出生日期與性別。");
    }
    public async Task<IReadOnlyList<CaseDto>> ListAsync(MedicalCaseReadScope scope, int page = 1, int size = 20, CancellationToken ct = default)
    {
        ValidatePage(page, size);
        var rows = await scope.Cases.OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.CaseId).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return await MaskWithContactsAsync(rows, scope.Actor.OrganizationId, ct);
    }

    public async Task<CaseSearchPage> SearchAsync(MedicalCaseReadScope scope, CaseSearchQuery request, CancellationToken ct)
    {
        ValidatePage(request.Page, request.PageSize);
        if (!CaseListFilter.IsValid(request.Filter))
            throw new CaseAccessException("INVALID_FILTER", 400, "請確認個案篩選條件。");
        if (request.Sort is not ("default" or "newest" or "oldest" or "code"))
            throw new CaseAccessException("INVALID_SORT", 400, "請確認個案排序條件。");

        var cases = CaseListFilter.Apply(scope.Cases, request.Filter);
        if (request.Search?.Trim().ToLowerInvariant() is { Length: > 0 } term)
        {
            // Match the displayed name mask used by medical-api.js. Hidden name characters are not searchable.
            cases = cases.Select(c => new { Case = c, Name = c.ChildName.Trim() })
                .Select(x => new
                {
                    x.Case,
                    MaskedName = x.Name.Length < 2 ? "○" :
                        x.Name.Substring(0, 1) + (x.Name.Length == 2 ? "○" :
                            ApplicationDbContext.RepeatText("○", x.Name.Length - 2) +
                            x.Name.Substring(x.Name.Length - 1, 1))
                })
                .Where(x => EF.Functions.Collate(x.Case.CaseCode.ToLower(), "utf8mb4_bin").Contains(term) ||
                    EF.Functions.Collate(x.MaskedName.ToLower(), "utf8mb4_bin").Contains(term))
                .Select(x => x.Case);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var totalCount = await cases.CountAsync(ct);
        var sorted = request.Sort switch
        {
            "oldest" => cases.OrderBy(c => c.UpdatedAtUtc),
            "code" => cases.OrderBy(c => c.CaseCode),
            _ => cases.OrderByDescending(c => c.UpdatedAtUtc)
        };
        var rows = await sorted.ThenBy(c => c.CaseId)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        var items = await MaskWithContactsAsync(rows, scope.Actor.OrganizationId, ct);
        await transaction.CommitAsync(ct);
        return new(items, totalCount, request.Page, request.PageSize);
    }

    private static void ValidatePage(int page, int size)
    {
        if (page is < 1 or > 100000 || size is < 1 or > 100)
            throw new CaseAccessException("INVALID_PAGE", 400, "請確認頁碼。");
    }
    public async Task<IReadOnlyList<GuardianDirectoryDto>> ContactListAsync(
        CaseActor actor, int page, int pageSize, CancellationToken ct = default)
    {
        if (actor.Role != "CASE_MANAGER")
            throw new CaseAccessException("FORBIDDEN", 403, "無法查詢聯絡人清單。");
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new CaseAccessException("INVALID_PAGE", 400, "請確認頁碼。");

        var rows = await db.Guardians.AsNoTracking()
            .Where(guardian => guardian.OrganizationId == actor.OrganizationId)
            .OrderBy(guardian => guardian.GuardianId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(guardian => new GuardianDirectoryDto(
                guardian.GuardianId, guardian.DisplayName, guardian.Phone, guardian.Email, guardian.Revision))
            .ToListAsync(ct);
        return rows.Select(row => row with { DisplayName = MaskName(row.DisplayName),
            Phone = MaskPhone(row.Phone), Email = MaskEmail(row.Email) }).ToArray();
    }

    public async Task<CaseDto> CreateAsync(CaseActor actor, CaseCreateInput input, CancellationToken ct = default)
    {
        if (actor.Role != "CASE_MANAGER") throw new CaseAccessException("FORBIDDEN", 403, "無法執行此操作。");
        Validate(input);
        var existing = input.ExistingPrimaryContact;
        if (existing is not null && (input.PrimaryContact is not null ||
            existing.GuardianId == Guid.Empty || existing.Revision is null))
            throw new CaseAccessException("INVALID_PRIMARY_CONTACT", 400, "請擇一新增聯絡人或選用已確認的既有聯絡人與版本。");
        if (existing is not null) Relationship(existing.Relationship);
        // Keep the selected Guardian read stable until the new Case/link are committed.
        // This standalone create transaction is not the future parent Submit lock protocol.
        await using var transaction = existing is null ? null :
            await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var id = Guid.NewGuid();
        var now = Now;
        var c = new CaseRecord
        {
            CaseId = id, OrganizationId = actor.OrganizationId,
            CaseCode = "CASE-" + id.ToString("N").ToUpperInvariant(),
            ChildName = Name(input.ChildName), BirthDate = input.BirthDate, Sex = input.Sex,
            NationalId = input.NationalId, Address = OptionalText(input.Address),
            CaseStatus = "NEW", CreatedAtUtc = now, UpdatedAtUtc = now
        };
        GuardianContact? guardian = null;
        CaseGuardian? link = null;
        var newGuardian = false;
        if (existing is not null)
        {
            // Never reuse by phone, accept caller-supplied contact details, or infer binding.
            guardian = await db.Guardians.AsNoTracking().SingleOrDefaultAsync(g =>
                g.GuardianId == existing.GuardianId && g.OrganizationId == actor.OrganizationId, ct)
                ?? throw new CaseAccessException("GUARDIAN_NOT_FOUND", 404, "找不到可選用的聯絡人。");
            if (guardian.Revision != existing.Revision)
                throw new CaseAccessException("REVISION_CONFLICT", 409, "聯絡資料已更新，請重新確認後再建立個案。");
            link = new CaseGuardian
            {
                CaseId = id, GuardianId = guardian.GuardianId, Relationship = existing.Relationship,
                IsPrimaryContact = true, LinkStatus = "ACTIVE", CreatedAtUtc = now
            };
            db.CaseGuardians.Add(link);
        }
        else if (input.PrimaryContact is { } contact)
        {
            Relationship(contact.Relationship);
            var phone = NormalizePhone(contact.Phone);
            var email = OptionalEmail(contact.Email);
            var name = Name(contact.DisplayName);
            if (await db.Guardians.AnyAsync(g => g.OrganizationId == actor.OrganizationId && g.Phone == phone, ct))
                throw new CaseAccessException("CONTACT_ALREADY_EXISTS", 409, "此手機已有聯絡資料，請選擇既有照顧者共用。");
            guardian = new GuardianContact
            {
                GuardianId = Guid.NewGuid(), OrganizationId = actor.OrganizationId,
                DisplayName = name, Phone = phone, Email = email,
                CreatedAtUtc = now, UpdatedAtUtc = now
            };
            link = new CaseGuardian
            {
                CaseId = id, GuardianId = guardian.GuardianId, Relationship = contact.Relationship,
                IsPrimaryContact = true, LinkStatus = "ACTIVE", CreatedAtUtc = now
            };
            db.Guardians.Add(guardian);
            newGuardian = true;
            db.CaseGuardians.Add(link);
        }
        db.Cases.Add(c);
        try
        {
            // New contact: EF's implicit transaction. Reused contact: the explicit
            // transaction also covers the Guardian lookup and revision check above.
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch
        {
            db.Entry(c).State = EntityState.Detached;
            if (link is not null) db.Entry(link).State = EntityState.Detached;
            if (newGuardian && guardian is not null) db.Entry(guardian).State = EntityState.Detached;
            throw;
        }
        return Mask(Dto(c) with { PrimaryContact = guardian is null ? null :
            new(guardian.GuardianId, guardian.DisplayName, guardian.Phone, guardian.Email,
                link!.Relationship, true, link.LinkStatus, guardian.Revision) });
    }
    public async Task<CaseDto> DetailAsync(MedicalCaseReadScope scope, Guid caseId, CancellationToken ct = default)
        => Mask(await ReadDetailAsync(scope, caseId, ct));

    public async Task<CaseDto> ReadSensitiveAsync(MedicalCaseReadScope scope, Guid caseId, CancellationToken ct)
    {
        var record = await ReadDetailAsync(scope, caseId, ct);
        var eventId = Guid.NewGuid();
        db.AuditLogs.Add(new AuditRecord { EventId = eventId, OccurredAtUtc = Now, ActorType = "Staff",
            ActorId = scope.Actor.UserId.ToString(), Action = "Case.SensitiveRead", ResourceType = "Case",
            ResourceId = caseId.ToString(), Result = "Success",
            RequestCorrelationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? eventId.ToString("N") });
        await db.SaveChangesAsync(ct);
        return record;
    }

    private async Task<CaseDto> ReadDetailAsync(MedicalCaseReadScope scope, Guid caseId, CancellationToken ct)
    {
        var c = await scope.Cases.SingleOrDefaultAsync(c => c.CaseId == caseId, ct) ?? throw Missing();
        var primary = await PrimaryContacts(scope.Actor.OrganizationId, [caseId]).SingleOrDefaultAsync(ct);
        return Dto(c) with { PrimaryContact = primary?.Contact };
    }

    private async Task<IReadOnlyList<CaseDto>> MaskWithContactsAsync(IReadOnlyList<CaseRecord> rows, Guid organizationId,
        CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(row => row.CaseId).ToArray();
        var contacts = await PrimaryContacts(organizationId, ids)
            .ToDictionaryAsync(x => x.CaseId, x => x.Contact, ct);
        return rows.Select(row => Mask(Dto(row) with { PrimaryContact = contacts.GetValueOrDefault(row.CaseId) })).ToArray();
    }

    private IQueryable<PrimaryContactRow> PrimaryContacts(Guid organizationId, Guid[] caseIds) =>
            from link in db.CaseGuardians.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianId equals guardian.GuardianId
            where caseIds.Contains(link.CaseId) && link.LinkStatus == "ACTIVE" && link.RevokedAtUtc == null && link.IsPrimaryContact &&
                guardian.OrganizationId == organizationId
            select new PrimaryContactRow(link.CaseId, new GuardianDto(guardian.GuardianId, guardian.DisplayName,
                guardian.Phone, guardian.Email, link.Relationship, true, link.LinkStatus, guardian.Revision));

    private sealed record PrimaryContactRow(Guid CaseId, GuardianDto Contact);
    public async Task<CaseDto> UpdateAsync(CaseActor actor, Guid caseId, CaseUpdateInput input, CancellationToken ct)
    {
        var name = Name(input.ChildName);
        var today = DateOnly.FromDateTime(Now.AddHours(8));
        if (input.BirthDate is not { } birthDate || birthDate > today || birthDate < today.AddYears(-120) ||
            input.Sex is not ("MALE" or "FEMALE" or "UNKNOWN") || input.Address?.Length > 300 || input.Revision is null)
            throw new CaseAccessException("INVALID_INPUT", 400, "請確認個案基本資料。");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var locked = await db.Cases.FromSqlInterpolated(
            $"SELECT * FROM cases WHERE case_id = {caseId.ToString()} AND organization_id = {actor.OrganizationId.ToString()} FOR UPDATE")
            .ToListAsync(ct);
        var record = locked.SingleOrDefault() ?? throw Missing();
        if (record.Revision != input.Revision || record.Revision == uint.MaxValue)
            throw new CaseAccessException("REVISION_CONFLICT", 409, "資料版本已變更，請重新讀取。");
        if (HasMask(name) || HasMask(input.Address))
            throw new CaseAccessException("MASKED_INPUT", 400, "請使用未遮罩的原始資料。");
        var address = OptionalText(input.Address);
        if (input.ClearAddress && (!input.HasAddress || address is not null))
            throw new CaseAccessException("INVALID_INPUT", 400, "清除地址時請明確傳入空地址。");
        if (input.HasAddress && address is null && record.Address is not null && !input.ClearAddress)
            throw new CaseAccessException("ADDRESS_CLEAR_NOT_CONFIRMED", 400, "清除既有地址須明確確認。");

        record.ChildName = name;
        record.BirthDate = birthDate;
        record.Sex = input.Sex;
        if (input.HasAddress) record.Address = address;
        record.Revision++;
        record.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Mask(Dto(record));
    }

    public async Task<CaseDto> UpdatePrimaryContactAsync(CaseActor actor, Guid caseId,
        PrimaryContactUpdateInput input, CancellationToken ct)
    {
        Relationship(input.Relationship);
        if (HasMask(input.DisplayName) || HasMask(input.Email) || HasMask(input.Phone))
            throw new CaseAccessException("MASKED_INPUT", 400, "請使用未遮罩的原始資料。");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var record = await EfCaseStatusWorkflowStore.LockAsync(db, caseId, ct);
        if (record is null || record.OrganizationId != actor.OrganizationId) throw Missing();
        var link = await db.CaseGuardians.SingleOrDefaultAsync(x => x.CaseId == caseId && x.IsPrimaryContact &&
            x.LinkStatus == "ACTIVE" && x.RevokedAtUtc == null, ct)
            ?? throw new CaseAccessException("GUARDIAN_NOT_FOUND", 404, "找不到主要聯絡人。");
        var guardians = await db.Guardians.FromSqlInterpolated(
            $"SELECT * FROM guardians WHERE guardian_id = {link.GuardianId.ToString()} AND organization_id = {actor.OrganizationId.ToString()} FOR UPDATE")
            .ToListAsync(ct);
        var guardian = guardians.SingleOrDefault()
            ?? throw new CaseAccessException("GUARDIAN_NOT_FOUND", 404, "找不到主要聯絡人。");
        if (record.Revision != input.CaseRevision || guardian.Revision != input.GuardianRevision ||
            record.Revision == uint.MaxValue || guardian.Revision == uint.MaxValue)
            throw new CaseAccessException("REVISION_CONFLICT", 409, "資料版本已變更，請重新讀取。");
        var name = input.DisplayName is null ? guardian.DisplayName : Name(input.DisplayName);
        var phone = input.Phone is null ? guardian.Phone : NormalizePhone(input.Phone);
        var email = input.Email is null ? guardian.Email : OptionalEmail(input.Email);
        var identityChanged = phone != guardian.Phone || email != guardian.Email;
        var sharedDataChanged = identityChanged || name != guardian.DisplayName;
        if (sharedDataChanged)
        {
            if (await db.CaseGuardians.AnyAsync(x => x.GuardianId == guardian.GuardianId && x.CaseId != caseId &&
                x.LinkStatus == "ACTIVE" && x.RevokedAtUtc == null, ct))
                throw new CaseAccessException("GUARDIAN_SHARED", 409, "共用聯絡資料須以獨立流程變更。");
            if (identityChanged && (guardian.ParentUserId.HasValue || link.BoundAtUtc.HasValue))
                throw new CaseAccessException("GUARDIAN_IDENTITY_LOCKED", 409, "已綁定帳號須以驗證流程變更聯絡資訊。");
            var now = Now;
            if (identityChanged && await db.ParentBindingInvitations.AnyAsync(x => x.CaseId == caseId &&
                x.GuardianId == guardian.GuardianId && x.ConsumedAtUtc == null && x.RevokedAtUtc == null &&
                (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now), ct))
                throw new CaseAccessException("INVITATION_ALREADY_ACTIVE", 409, "請待有效邀請結束後變更聯絡資訊。");
            guardian.DisplayName = name;
            guardian.Phone = phone;
            guardian.Email = email;
            guardian.UpdatedAtUtc = now;
            guardian.Revision++;
        }
        if (sharedDataChanged || link.Relationship != input.Relationship)
        {
            link.Relationship = input.Relationship;
            record.Revision++;
            record.UpdatedAtUtc = Now;
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Mask(Dto(record) with { PrimaryContact = new(guardian.GuardianId, guardian.DisplayName,
            guardian.Phone, guardian.Email, link.Relationship, true, link.LinkStatus, guardian.Revision) });
    }

    public async Task<PrimaryParentBindingStatusDto> PrimaryBindingStatusAsync(CaseActor actor, Guid caseId, CancellationToken ct)
    {
        var primaryLinks =
            from link in db.CaseGuardians.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianId equals guardian.GuardianId
            where link.CaseId == caseId && link.IsPrimaryContact && link.LinkStatus == "ACTIVE" &&
                link.RevokedAtUtc == null && guardian.OrganizationId == actor.OrganizationId
            select new { link.CaseId, PrimaryGuardianId = (Guid?)link.GuardianId,
                Bound = link.BoundAtUtc != null && guardian.ParentUserId != null };
        var status = await (
            from record in access.TenantCases(actor)
            where record.CaseId == caseId
            join link in primaryLinks on record.CaseId equals link.CaseId into links
            from primary in links.DefaultIfEmpty()
            select new PrimaryParentBindingStatusDto(record.CaseId, primary.PrimaryGuardianId,
                primary.PrimaryGuardianId == null ? "NO_PRIMARY_CONTACT" : primary.Bound ? "BOUND" : "UNBOUND"))
            .SingleOrDefaultAsync(ct);
        return status ?? throw Missing();
    }

    static string? OptionalText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    static string? OptionalEmail(string? value)
    {
        var email = OptionalText(value);
        if (email is null) return null;

        if (email.Length > 254 || email.Any(char.IsControl) ||
            !MailAddress.TryCreate(email, out var parsed) ||
            parsed.DisplayName.Length != 0 || !string.Equals(parsed.Address, email, StringComparison.Ordinal))
            throw new CaseAccessException("INVALID_EMAIL", 400, "請輸入有效的電子郵件地址。");

        return email.ToLowerInvariant();
    }
    static void Relationship(string value)
    {
        if (value is not ("FATHER" or "MOTHER" or "GRANDPARENT" or "RELATIVE" or "GUARDIAN" or "CAREGIVER" or "OTHER")) throw new CaseAccessException("INVALID_RELATIONSHIP", 400, "請選擇照顧者關係。");
    }
}
