using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class EfContactRecordStore(ApplicationDbContext db) : IContactRecordStore
{
    private IQueryable<CaseRecord> ScopedCase(CaseTrackingAccess access) => db.Cases.AsNoTracking()
        .Where(c => c.CaseId == access.CaseId && c.OrganizationId == access.OrganizationId);

    private IQueryable<ContactRecord> Records(CaseTrackingAccess access)
    {
        var cases = ScopedCase(access);
        return db.Set<ContactRecord>().AsNoTracking().Where(r => r.CaseId == access.CaseId && cases.Any(c => c.CaseId == r.CaseId))
            .OrderByDescending(r => r.ContactDate).ThenByDescending(r => r.ContactTime).ThenByDescending(r => r.ContactRecordId);
    }

    public async Task<IReadOnlyList<ContactRecordDto>?> ListAsync(CaseTrackingAccess access, int skip, int take, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.ReadContactRecords);
        if (!await ScopedCase(access).AnyAsync(ct)) return null;
        var rows = await Records(access).Skip(skip).Take(take).ToListAsync(ct);
        return rows.Select(ContactRecordService.ToDto).ToArray();
    }

    public async Task<ContactRecordDto?> CreateAsync(CaseTrackingAccess access, ContactRecord record, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.CreateContactRecord);
        if (record.CaseId != access.CaseId || record.CreatedByUserId != access.ActorUserId ||
            record.UpdatedByUserId != access.ActorUserId || record.UpdatedAtUtc != record.CreatedAtUtc)
            throw new InvalidOperationException("Contact audit identity does not match the server scope.");
        // Never flush another module's pending changes through this append-only endpoint.
        if (db.ChangeTracker.HasChanges()) throw new InvalidOperationException("Contact creation requires a clean unit of work.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Keep Case ownership stable until the contact INSERT commits; do not update the Case.
        var visible = await db.Cases.FromSqlInterpolated(
            $"SELECT * FROM cases WHERE case_id = {access.CaseId.ToString()} AND organization_id = {access.OrganizationId.ToString()} FOR UPDATE")
            .AsNoTracking().ToListAsync(ct);
        if (visible.Count == 0) return null;
        db.Set<ContactRecord>().Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ContactRecordService.ToDto(record);
        }
        catch
        {
            db.Entry(record).State = EntityState.Detached;
            throw;
        }
    }
}
