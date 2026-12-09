using System.Data;
using System.Net.Mail;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using Microsoft.EntityFrameworkCore;
namespace EarlyInterventionCare.Api.Services.Cases;
public sealed class CaseGuardianService(ApplicationDbContext db, CaseAccessService access, TimeProvider clock)
{
    DateTime Now => clock.GetUtcNow().UtcDateTime;
    static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
    public static CaseDto Dto(CaseRecord c) => new(c.CaseId, c.CaseCode, c.ChildName, c.BirthDate, c.Sex, c.NationalId, c.Address, c.CaseStatus, c.Revision, Utc(c.CreatedAtUtc), Utc(c.UpdatedAtUtc));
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
        return rows.Select(Dto).ToArray();
    }

    public async Task<CaseSearchPage> SearchAsync(MedicalCaseReadScope scope, CaseSearchQuery request, CancellationToken ct)
    {
        ValidatePage(request.Page, request.PageSize);
        if (!CaseListFilter.IsValid(request.Filter))
            throw new CaseAccessException("INVALID_FILTER", 400, "請確認個案篩選條件。");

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
        var rows = await cases.OrderByDescending(c => c.UpdatedAtUtc).ThenBy(c => c.CaseId)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(rows.Select(Dto).ToArray(), totalCount, request.Page, request.PageSize);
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

        return await db.Guardians.AsNoTracking()
            .Where(guardian => guardian.OrganizationId == actor.OrganizationId)
            .OrderBy(guardian => guardian.GuardianId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(guardian => new GuardianDirectoryDto(
                guardian.GuardianId, guardian.DisplayName, guardian.Phone, guardian.Email, guardian.Revision))
            .ToListAsync(ct);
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
        return Dto(c) with { PrimaryContact = guardian is null ? null :
            new(guardian.GuardianId, guardian.DisplayName, guardian.Phone, guardian.Email,
                link!.Relationship, true, link.LinkStatus, guardian.Revision) };
    }
    public async Task<CaseDto> DetailAsync(MedicalCaseReadScope scope, Guid caseId, CancellationToken ct = default)
    {
        var c = await scope.Cases.SingleOrDefaultAsync(c => c.CaseId == caseId, ct) ?? throw Missing();
        var primary = await (from link in db.CaseGuardians.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianId equals guardian.GuardianId
            where link.CaseId == caseId && link.LinkStatus == "ACTIVE" && link.RevokedAtUtc == null && link.IsPrimaryContact &&
                guardian.OrganizationId == scope.Actor.OrganizationId && scope.Cases.Any(record => record.CaseId == link.CaseId)
            select new GuardianDto(guardian.GuardianId, guardian.DisplayName, guardian.Phone,
                guardian.Email, link.Relationship, true, link.LinkStatus, guardian.Revision))
            .SingleOrDefaultAsync(ct);
        return Dto(c) with { PrimaryContact = primary };
    }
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

        record.ChildName = name;
        record.BirthDate = birthDate;
        record.Sex = input.Sex;
        if (input.HasAddress) record.Address = OptionalText(input.Address);
        record.Revision++;
        record.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Dto(record) with { NationalId = null };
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
