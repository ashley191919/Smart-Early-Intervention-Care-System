using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed class EfFollowUpTaskStore(ApplicationDbContext db) : IFollowUpTaskStore
{
    private IQueryable<CaseRecord> ScopedCase(CaseTrackingAccess a) => db.Cases.AsNoTracking()
        .Where(c => c.CaseId == a.CaseId && c.OrganizationId == a.OrganizationId);
    private IQueryable<FollowUpTask> Records(CaseTrackingAccess a, DateOnly today, string? status)
    {
        var cases = ScopedCase(a);
        var rows = db.Set<FollowUpTask>().AsNoTracking().Where(t => t.CaseId == a.CaseId && cases.Any(c => c.CaseId == t.CaseId));
        if (status is not null) rows = rows.Where(t => t.Status == status);
        // Match case-detail.js: priority/overdue ranks apply to pending tasks, then all dates/IDs.
        return rows.OrderByDescending(t => t.Status == "PENDING")
            .ThenByDescending(t => t.Status == "PENDING" && t.Priority == "HIGH")
            .ThenByDescending(t => t.Status == "PENDING" && t.DueDate < today)
            .ThenBy(t => t.DueDate).ThenBy(t => t.FollowUpTaskId);
    }
    public async Task<IReadOnlyList<FollowUpTask>?> ListAsync(CaseTrackingAccess access, DateOnly today, string? status, int skip, int take, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.ReadFollowUpTasks);
        if (!await ScopedCase(access).AnyAsync(ct)) return null;
        return await Records(access, today, status).Skip(skip).Take(take).ToArrayAsync(ct);
    }
    public async Task<IFollowUpTaskTransaction?> OpenAsync(CaseTrackingAccess access, CancellationToken ct)
    {
        ContactRecordService.ValidateAccess(access, CaseTrackingOperation.WriteFollowUpTasks);
        if (db.ChangeTracker.HasChanges() || db.ChangeTracker.Entries<FollowUpTask>().Any())
            throw new InvalidOperationException("Follow-up write requires a clean unit of work without tracked tasks.");
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var cases = await db.Cases.FromSqlInterpolated(
                $"SELECT * FROM cases WHERE case_id = {access.CaseId.ToString()} AND organization_id = {access.OrganizationId.ToString()} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct);
            if (cases.Count == 0) { await tx.DisposeAsync(); return null; }
            return new Transaction(db, tx, access);
        }
        catch { await tx.DisposeAsync(); throw; }
    }
    private sealed class Transaction(ApplicationDbContext db, IDbContextTransaction tx, CaseTrackingAccess access) : IFollowUpTaskTransaction
    {
        private bool committed;
        private FollowUpTask? task;
        private readonly HashSet<object> owned = [];
        public async Task<FollowUpTask?> FindAsync(Guid id, CancellationToken ct)
        {
            var rows = await db.Set<FollowUpTask>().FromSqlInterpolated(
                $"SELECT * FROM follow_up_tasks WHERE follow_up_task_id = {id.ToString()} AND case_id = {access.CaseId.ToString()} FOR UPDATE").ToArrayAsync(ct);
            task = rows.SingleOrDefault(); if (task is not null) owned.Add(task); return task;
        }
        public async Task<ContactRecord?> SourceAsync(Guid id, CancellationToken ct)
        {
            var rows = await db.Set<ContactRecord>().FromSqlInterpolated(
                $"SELECT * FROM contact_records WHERE contact_record_id = {id.ToString()} AND case_id = {access.CaseId.ToString()} FOR UPDATE")
                .AsNoTracking().ToArrayAsync(ct);
            return rows.SingleOrDefault();
        }
        public async Task<FollowUpTask?> FindBySourceAsync(Guid id, CancellationToken ct)
        {
            var rows = await db.Set<FollowUpTask>().FromSqlInterpolated(
                $"SELECT * FROM follow_up_tasks WHERE source_contact_record_id = {id.ToString()} AND case_id = {access.CaseId.ToString()} FOR UPDATE").ToArrayAsync(ct);
            foreach (var row in rows) owned.Add(row);
            return rows.SingleOrDefault(); // Includes all terminal tasks: never recycle a source.
        }
        public void Add(FollowUpTask value)
        {
            if (task is not null || value.CaseId != access.CaseId || value.CreatedByUserId != access.ActorUserId || value.Revision != 1)
                throw new InvalidOperationException("Invalid new follow-up scope.");
            task = value; owned.Add(value); db.Set<FollowUpTask>().Add(value);
        }
        public async Task CommitAsync(CancellationToken ct)
        {
            if (committed || task is null || task.CaseId != access.CaseId || task.UpdatedByUserId != access.ActorUserId ||
                db.ChangeTracker.Entries().Any(e => (e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) && !owned.Contains(e.Entity)))
                throw new InvalidOperationException("Save only the scoped follow-up task; unrelated mutations are forbidden.");
            try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); committed = true; }
            catch (DbUpdateConcurrencyException)
            { throw new FollowUpTaskOperationException("REVISION_CONFLICT", "待辦已更新，請重新載入。", 409); }
            catch (DbUpdateException e) when (e.InnerException is MySqlException { Number: 1062 } m && m.Message.Contains("uq_follow_up_tasks_source", StringComparison.OrdinalIgnoreCase))
            { throw new FollowUpTaskOperationException("SOURCE_CONTACT_ALREADY_LINKED", "此聯絡紀錄已有後續待辦。", 409); }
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
