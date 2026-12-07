using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Services.Cases;

namespace EarlyInterventionCare.Api.Services.Workflow;

/// <summary>
/// A server-side, transaction-local view of a verified submission and its entire explicit round.
/// Null confirmation flags mean trusted round metadata is unavailable; never bind this from HTTP.
/// The Task collection must include all roles, not only the submitting grant's Tasks.
/// </summary>
public sealed record CaseStatusWorkflowSnapshot(Guid CaseId, uint AssignmentRound, Guid TaskId,
    Guid ResponseId, string CaseStatus, IReadOnlyList<RoundTaskSnapshot> Tasks,
    bool? CurrentEffectiveRoundConfirmed, bool? AssignmentRoundSealed);

/// <summary>
/// Future persistence adapter for the Submit coordinator's existing scoped DbContext/transaction.
/// There is deliberately no EF implementation, BeginTransaction, SaveChanges, or Commit method here.
/// </summary>
public interface ICaseStatusWorkflowStore
{
    /// <summary>
    /// Require an active caller-owned transaction and verify the persisted Response/Task/Case/round
    /// associations. Re-read current CaseStatus, trusted round metadata and the whole explicit round.
    /// Coordinate serialization/current reads with all submitting roles, assignment and manual writes;
    /// keep protection until the caller commits or rolls back. Do not return stale tracked values.
    /// Throw on absent transaction, missing records, mismatches, or inability to obtain a safe snapshot.
    /// Missing round metadata is represented by null flags, never inferred from MAX(AssignmentRound).
    /// </summary>
    Task<CaseStatusWorkflowSnapshot> ReadForSubmissionAsync(QuestionnaireSubmissionContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// In the SAME caller-owned transaction, stage the expected old-to-new CaseStatus, UpdatedAtUtc
    /// and one History entry atomically. Recheck the expected old status under the read protection;
    /// a concurrency conflict is an error, not a successful outcome. Do not begin, save or commit a
    /// transaction, use another DbContext, or swallow failures. Never create duplicate History.
    /// Return true ONLY after both Case and History mutations are staged. Return false ONLY when
    /// this adapter cannot stage the change yet and has made no mutations (integration unavailable).
    /// A failure after any mutation must propagate so the coordinator can roll back/discard tracking.
    /// ResponseId is diagnostic context, not a newly approved persisted History deduplication key.
    /// </summary>
    Task<bool> TryStageTransitionAsync(QuestionnaireSubmissionContext context,
        CaseStatusHistoryEntry history, CancellationToken cancellationToken);
}
