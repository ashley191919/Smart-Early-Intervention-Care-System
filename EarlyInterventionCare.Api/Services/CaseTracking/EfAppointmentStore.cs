using System.Data;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class EfAppointmentStore(ApplicationDbContext db) : IAppointmentStore
{
    private IQueryable<CaseRecord> ScopedCase(CaseTrackingAccess a) => db.Cases.AsNoTracking()
        .Where(c => c.CaseId == a.CaseId && c.OrganizationId == a.OrganizationId);
    private IQueryable<Appointment> Records(CaseTrackingAccess a)
    {
        var cases = ScopedCase(a);
        return db.Set<Appointment>().AsNoTracking().Where(x => x.CaseId == a.CaseId && cases.Any(c => c.CaseId == x.CaseId))
            .OrderByDescending(x => x.AssessmentDate).ThenByDescending(x => x.AssessmentTime).ThenByDescending(x => x.AppointmentId);
    }
    private IQueryable<AppointmentChange> Changes(CaseTrackingAccess a, Guid[] ids)
    {
        var appointments = Records(a);
        return db.Set<AppointmentChange>().AsNoTracking().Where(c => ids.Contains(c.AppointmentId) && appointments.Any(x => x.AppointmentId == c.AppointmentId))
            .OrderBy(c => c.AppointmentId).ThenBy(c => c.Revision);
    }
    public async Task<IReadOnlyList<AppointmentAggregate>?> ListAsync(CaseTrackingAccess access, int skip, int take, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.ReadAppointments);
        // Keep rows and full history on a single consistent read snapshot.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!await ScopedCase(access).AnyAsync(ct)) return null;
        var rows = await Records(access).Skip(skip).Take(take).ToArrayAsync(ct);
        var ids = rows.Select(x => x.AppointmentId).ToArray();
        var changes = ids.Length == 0 ? [] : await Changes(access, ids).ToArrayAsync(ct);
        var result = rows.Select(a => new AppointmentAggregate(a, changes.Where(c => c.AppointmentId == a.AppointmentId).ToArray())).ToArray();
        await tx.CommitAsync(ct); return result;
    }
    public async Task<IAppointmentTransaction?> OpenAsync(CaseTrackingAccess access, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteAppointments);
        if (db.ChangeTracker.HasChanges() || db.ChangeTracker.Entries<Appointment>().Any() || db.ChangeTracker.Entries<AppointmentChange>().Any())
            throw new InvalidOperationException("Appointment write requires a clean unit of work without tracked appointments.");
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // All appointment writers take this lock first, including create when no Appointment exists.
            var cases = await db.Cases.FromSqlInterpolated(
                $"SELECT * FROM cases WHERE case_id = {access.CaseId.ToString()} AND organization_id = {access.OrganizationId.ToString()} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct);
            if (cases.Count == 0) { await tx.DisposeAsync(); return null; }
            return new Transaction(db, tx, access);
        }
        catch { await tx.DisposeAsync(); throw; }
    }

    private sealed class Transaction(ApplicationDbContext db, IDbContextTransaction tx, CaseTrackingAccess access) : IAppointmentTransaction
    {
        private bool committed;
        private readonly HashSet<object> owned = [];
        private readonly List<AppointmentChange> changes = [];
        private Appointment? appointment;
        public async Task<Appointment?> FindActiveAsync(CancellationToken ct)
        {
            var rows = await db.Set<Appointment>().FromSqlInterpolated(
                $"SELECT * FROM appointments WHERE case_id = {access.CaseId.ToString()} AND status = 'SCHEDULED' FOR UPDATE").ToListAsync(ct);
            foreach (var a in rows) owned.Add(a);
            return rows.SingleOrDefault();
        }
        public async Task<Appointment?> FindAsync(Guid id, CancellationToken ct)
        {
            var rows = await db.Set<Appointment>().FromSqlInterpolated(
                $"SELECT * FROM appointments WHERE appointment_id = {id.ToString()} AND case_id = {access.CaseId.ToString()} FOR UPDATE").ToListAsync(ct);
            appointment = rows.SingleOrDefault();
            if (appointment is not null) owned.Add(appointment);
            return appointment;
        }
        public async Task<IReadOnlyList<AppointmentChange>> HistoryAsync(Guid id, CancellationToken ct)
        {
            if (appointment?.AppointmentId != id) throw new InvalidOperationException("Read history only for the locked scoped appointment.");
            return await db.Set<AppointmentChange>().AsNoTracking().Where(c => c.AppointmentId == id).OrderBy(c => c.Revision).ToArrayAsync(ct);
        }
        public void Add(Appointment a)
        {
            if (appointment is not null || a.CaseId != access.CaseId || a.CreatedByUserId != access.ActorUserId || a.Revision != 1)
                throw new InvalidOperationException("Invalid new appointment scope.");
            appointment = a; owned.Add(a); db.Set<Appointment>().Add(a);
        }
        public void AddChange(AppointmentChange c)
        {
            if (appointment is null || c.AppointmentId != appointment.AppointmentId || c.ChangedByUserId != access.ActorUserId || c.Revision != appointment.Revision)
                throw new InvalidOperationException("History does not match the locked appointment.");
            changes.Add(c); owned.Add(c); db.Set<AppointmentChange>().Add(c);
        }
        public async Task CommitAsync(CancellationToken ct)
        {
            if (committed || appointment is null || changes.Count != 1 || appointment.CaseId != access.CaseId ||
                appointment.UpdatedByUserId != access.ActorUserId || changes[0].ChangedAtUtc != appointment.UpdatedAtUtc ||
                db.ChangeTracker.Entries().Any(e => (e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) && !owned.Contains(e.Entity)))
                throw new InvalidOperationException("Appointment and one matching history must be saved together, without unrelated mutations.");
            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct); committed = true;
            }
            catch (DbUpdateConcurrencyException)
            { throw new AppointmentOperationException("REVISION_CONFLICT", "預約已更新，請重新載入。", 409); }
            catch (DbUpdateException e) when (e.InnerException is MySqlException { Number: 1062 } m && m.Message.Contains("uq_appointments_active_case", StringComparison.OrdinalIgnoreCase))
            { throw new AppointmentOperationException("ACTIVE_APPOINTMENT_EXISTS", "此個案已有有效預約。", 409); }
            catch (DbUpdateException e) when (e.InnerException is MySqlException { Number: 1062 } m && m.Message.Contains("uq_appointment_changes_revision", StringComparison.OrdinalIgnoreCase))
            { throw new AppointmentOperationException("REVISION_CONFLICT", "預約已更新，請重新載入。", 409); }
        }
        public async ValueTask DisposeAsync()
        {
            try { if (!committed) await tx.RollbackAsync(CancellationToken.None); }
            finally
            {
                try { await tx.DisposeAsync(); }
                finally { if (!committed) foreach (var item in owned) db.Entry(item).State = EntityState.Detached; }
            }
        }
    }
}
