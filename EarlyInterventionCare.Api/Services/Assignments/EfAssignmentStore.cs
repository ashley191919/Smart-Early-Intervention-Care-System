using System.Data;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EarlyInterventionCare.Api.Services.Assignments;

public sealed class EfAssignmentStore(ApplicationDbContext db) : IAssignmentStore
{
    public async Task<AssignmentSnapshot?> ReadAsync(AssignmentScope scope, CancellationToken ct)
    {
        if (!await db.Cases.AsNoTracking().AnyAsync(c => c.CaseId == scope.CaseId &&
            c.OrganizationId == scope.OrganizationId, ct))
            return null;

        var set = await db.Set<AssessmentAssignmentSet>().AsNoTracking().Include(s => s.History)
            .SingleOrDefaultAsync(s => s.CaseId == scope.CaseId, ct);
        return set is null || set.OrganizationId == scope.OrganizationId ? Snapshot(scope, set) : null;
    }

    public async Task<IAssignmentTransaction?> OpenAsync(AssignmentScope scope, CancellationToken ct)
    {
        if (db.ChangeTracker.HasChanges() || db.ChangeTracker.Entries<AssessmentAssignmentSet>().Any() ||
            db.ChangeTracker.Entries<AssessmentAssignmentInterval>().Any())
            throw new InvalidOperationException("Assignment writes require a clean unit of work.");

        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            // Lock the existing Case even when the assignment set has not been created.
            var cases = await db.Cases.FromSqlInterpolated(
                $"SELECT * FROM cases WHERE case_id = {scope.CaseId.ToString()} AND organization_id = {scope.OrganizationId.ToString()} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct);
            if (cases.Count == 1)
            {
                var set = await db.Set<AssessmentAssignmentSet>().Include(s => s.History)
                    .SingleOrDefaultAsync(s => s.CaseId == scope.CaseId, ct);
                if (set is null || set.OrganizationId == scope.OrganizationId)
                    return new Write(db, transaction, scope, set);
                foreach (var interval in set.History)
                    db.Entry(interval).State = EntityState.Detached;
                db.Entry(set).State = EntityState.Detached;
            }
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }

        await transaction.DisposeAsync();
        return null;
    }

    private static AssignmentSnapshot Snapshot(AssignmentScope scope, AssessmentAssignmentSet? set) =>
        new(scope.CaseId, scope.OrganizationId, set?.Revision ?? 0,
            set?.History.Select(row => Record(scope, row)).ToArray() ?? []);

    private static AssignmentRecord Record(AssignmentScope scope, AssessmentAssignmentInterval row) =>
        new(row.AssignmentId, row.CaseId, scope.OrganizationId, row.EvaluatorUserId, row.AssignedByUserId,
            DateTime.SpecifyKind(row.AssignedAtUtc, DateTimeKind.Utc), row.AssignedRevision, row.RevokedByUserId,
            row.RevokedAtUtc is { } revoked ? DateTime.SpecifyKind(revoked, DateTimeKind.Utc) : null, row.RevokedRevision);

    private sealed class Write(ApplicationDbContext db, IDbContextTransaction transaction, AssignmentScope scope,
        AssessmentAssignmentSet? set) : IAssignmentTransaction
    {
        private AssignmentSnapshot? staged;
        private bool committed;

        public Task<AssignmentSnapshot> ReadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Snapshot(scope, set));
        }

        public async Task StageAsync(AssignmentSnapshot snapshot, CancellationToken ct)
        {
            var current = Snapshot(scope, set);
            if (staged is not null || snapshot.CaseId != scope.CaseId || snapshot.OrganizationId != scope.OrganizationId ||
                snapshot.Revision != checked(current.Revision + 1))
                throw new InvalidOperationException("Invalid assignment revision or scope.");

            var incoming = snapshot.History.ToDictionary(row => row.AssignmentId);
            var existing = current.History.ToDictionary(row => row.AssignmentId);
            foreach (var old in current.History)
            {
                if (!incoming.TryGetValue(old.AssignmentId, out var next) || (next != old &&
                    (!old.IsActive || next.IsActive || next.RevokedByUserId != scope.ActorUserId ||
                     next.RevokedRevision != snapshot.Revision ||
                     next != old with { RevokedAtUtc = next.RevokedAtUtc, RevokedByUserId = next.RevokedByUserId,
                         RevokedRevision = next.RevokedRevision })))
                    throw new InvalidOperationException("Assignment history can only be extended or revoked once.");
            }

            foreach (var row in incoming.Values.Where(row => !existing.ContainsKey(row.AssignmentId)))
            {
                if (row.CaseId != scope.CaseId || row.OrganizationId != scope.OrganizationId ||
                    row.AssignedByUserId != scope.ActorUserId || row.AssignedRevision != snapshot.Revision || !row.IsActive)
                    throw new InvalidOperationException("Invalid new assignment interval.");
            }

            var active = incoming.Values.Where(row => row.IsActive).Select(row => row.EvaluatorUserId).ToArray();
            if (active.Distinct().Count() != active.Length)
                throw new InvalidOperationException("Duplicate active evaluator.");
            foreach (var userId in active.Append(scope.ActorUserId).Distinct().Order())
            {
                // Hold tenant membership stable through commit. Historical intervals remain revocable.
                var users = await db.Users.FromSqlInterpolated(
                    $"SELECT * FROM users WHERE user_id = {userId.ToString()} AND organization_id = {scope.OrganizationId.ToString()} FOR UPDATE")
                    .AsNoTracking().ToListAsync(ct);
                if (users.Count != 1 || users[0].Status != "ACTIVE")
                    throw new AssignmentOperationException("INVALID_ASSIGNMENT_SCOPE", "分配人員不在有效院所範圍內。", 403);
            }
            staged = snapshot with { History = incoming.Values.ToArray() };
        }

        public async Task CommitAsync(CancellationToken ct)
        {
            if (committed || staged is null || db.ChangeTracker.HasChanges())
                throw new InvalidOperationException("Expected one staged assignment write and no other changes.");
            if (set is null)
            {
                set = new() { CaseId = scope.CaseId, OrganizationId = scope.OrganizationId };
                db.Add(set);
            }

            var existing = set.History.ToDictionary(row => row.AssignmentId);
            foreach (var row in staged.History)
            {
                if (!existing.TryGetValue(row.AssignmentId, out var entity))
                {
                    entity = new AssessmentAssignmentInterval { AssignmentId = row.AssignmentId, CaseId = row.CaseId,
                        EvaluatorUserId = row.EvaluatorUserId, AssignedByUserId = row.AssignedByUserId,
                        AssignedAtUtc = row.AssignedAtUtc, AssignedRevision = row.AssignedRevision };
                    set.History.Add(entity);
                }
                entity.RevokedAtUtc = row.RevokedAtUtc;
                entity.RevokedByUserId = row.RevokedByUserId;
                entity.RevokedRevision = row.RevokedRevision;
            }
            set.Revision = staged.Revision;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            try { await transaction.DisposeAsync(); }
            finally
            {
                if (set is not null)
                {
                    foreach (var row in set.History)
                        db.Entry(row).State = EntityState.Detached;
                    db.Entry(set).State = EntityState.Detached;
                }
            }
        }
    }
}
