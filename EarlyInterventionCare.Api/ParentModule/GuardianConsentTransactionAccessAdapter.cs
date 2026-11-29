using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Services.Questionnaires;

namespace EarlyInterventionCare.Api.ParentModule;

/// <summary>
/// UNREGISTERED preparation against 16's 36c15eb contract. Runs current eligibility
/// rejection checks in the caller's transaction, then ALWAYS denies authorization.
/// Persistent evidence, shared locks and the reviewed writer protocol are not implemented.
/// Do not replace this final denial with a successful return based on these checks alone.
/// </summary>
public sealed class GuardianConsentTransactionAccessAdapter(
    ApplicationDbContext db, IParentQuestionnaireAccess eligibility) : IParentTransactionAccessAdapter
{
    public async Task<ParentTransactionAccess> LockAndAuthorizeAsync(
        IParentQuestionnaireTransaction transaction, ClaimsPrincipal principal, Guid taskId,
        ParentAccessExpectation expectedAccess, bool writing, CancellationToken ct = default)
    {
        RequireTransaction(transaction, ct);
        var current = await eligibility.RequireInTransactionAsync(principal, taskId, writing, db, ct);
        CheckExpectation(principal, taskId, expectedAccess, current);
        // No coordination locks have been acquired. A complete-looking DTO is not proof.
        throw Unavailable();
    }

    public async Task RevalidateAsync(IParentQuestionnaireTransaction transaction, ClaimsPrincipal principal,
        ParentTransactionAccess access, CancellationToken ct = default)
    {
        RequireTransaction(transaction, ct);
        if (access is null || access.TaskId == Guid.Empty) throw Unavailable();
        var current = await eligibility.RequireInTransactionAsync(principal, access.TaskId, false, db, ct);
        CheckExpectation(principal, access.TaskId, access.Snapshot, current);
        // A constructed ParentTransactionAccess must never bypass the initial denial.
        throw Unavailable();
    }

    private void RequireTransaction(IParentQuestionnaireTransaction transaction, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (transaction is null || !ReferenceEquals(transaction.DbContext, db) || db.Database.CurrentTransaction is null)
            throw Unavailable();
        // Caller owns Begin/Commit/Rollback/disposal; this adapter does not stage writes.
    }

    private static void CheckExpectation(ClaimsPrincipal principal, Guid taskId,
        ParentAccessExpectation expected, ParentRequestContext current)
    {
        if (current is null || !ReferenceEquals(current.Principal, principal) || expected is null ||
            taskId == Guid.Empty || expected.ActorUserId == Guid.Empty || expected.OrganizationId == Guid.Empty ||
            expected.CaseId == Guid.Empty || expected.GuardianId == Guid.Empty || expected.ConsentId == Guid.Empty ||
            expected.DocumentVersionId == Guid.Empty) throw Unavailable();
        if (current.ActorUserId != expected.ActorUserId || current.OrganizationId != expected.OrganizationId ||
            current.CaseId != expected.CaseId || current.GuardianId != expected.GuardianId ||
            current.ConsentId != expected.ConsentId || current.DocumentVersionId != expected.DocumentVersionId)
            throw Changed();
        var evidence = current.Evidence;
        if (evidence is null || string.IsNullOrWhiteSpace(expected.EligibilityStamp)) throw Unavailable();
        try
        {
            if (ParentEligibilityEvidenceChecks.FindMissingCandidateFields(evidence).Count != 0) throw Unavailable();
        }
        catch (ArgumentException) { throw Unavailable(); }
        if (evidence.TaskId != taskId || !string.Equals(evidence.EligibilityStamp, expected.EligibilityStamp, StringComparison.Ordinal))
            throw Changed();
    }

    private static QuestionnaireWorkflowException Changed() => new("ACCESS_PRECHECK_CHANGED", "Parent eligibility changed.", 409);
    private static QuestionnaireWorkflowException Unavailable() => new("PARENT_ACCESS_NOT_INTEGRATED", "Parent transaction authorization is not integrated.", 503);
}
