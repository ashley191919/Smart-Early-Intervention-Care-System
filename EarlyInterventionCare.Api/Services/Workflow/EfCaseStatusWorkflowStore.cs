using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Workflow;

/// <summary>Verifies and evaluates submissions under the caller-owned case lock.</summary>
public sealed class EfCaseStatusWorkflowStore(ApplicationDbContext db, SubmittedQuestionnaireSource submissions, TimeProvider? clock = null)
    : ICaseStatusWorkflowStore
{
    public async Task<CaseStatusWorkflowSnapshot> ReadForSubmissionAsync(QuestionnaireSubmissionContext context,
        CancellationToken cancellationToken)
    {
        RequireTransaction();

        var cases = await db.Cases.FromSqlInterpolated(
            $"SELECT * FROM cases WHERE case_id = {context.CaseId.ToString()} FOR UPDATE")
            .AsNoTracking().ToListAsync(cancellationToken);
        var record = cases.SingleOrDefault();
        if (record?.OrganizationId is not Guid organizationId)
            throw new InvalidOperationException("The submission must identify a case with an organization.");

        var tasks = await db.QuestionnaireTasks.FromSqlInterpolated(
            $"SELECT * FROM case_questionnaires WHERE case_id = {context.CaseId.ToString()} AND assignment_round = {context.AssignmentRound} FOR SHARE")
            .AsNoTracking().ToListAsync(cancellationToken);
        var task = tasks.SingleOrDefault(row => row.TaskId == context.TaskId);
        if (task is null || task.TaskStatus != RoundCompletionEvaluator.Submitted ||
            task.RespondentRole is not ("PARENT" or "TEACHER"))
            throw new InvalidOperationException("The submission does not identify a submitted task in this case and round.");

        var actor = new CaseActor(Guid.Empty, organizationId, string.Empty);
        var actual = await submissions.Query(actor, context.CaseId, context.TaskId, task.RespondentRole)
            .SingleOrDefaultAsync(cancellationToken);
        if (actual is null || actual.ResponseId != context.ResponseId)
            throw new InvalidOperationException("The submitted response does not match the task or its version.");

        return new(context.CaseId, context.AssignmentRound, context.TaskId, context.ResponseId, record.CaseStatus,
            tasks.Where(row => row.TaskStatus != RoundCompletionEvaluator.Cancelled).Select(row => new RoundTaskSnapshot(row.CaseId, row.AssignmentRound, row.TaskId,
                row.IsRequired, row.TaskStatus)).ToArray(),
            CurrentEffectiveRoundConfirmed: record.CurrentAssignmentRound == context.AssignmentRound,
            AssignmentRoundSealed: record.AssignmentsConfirmedAtUtc.HasValue);
    }

    public async Task<bool> TryStageTransitionAsync(QuestionnaireSubmissionContext context, CaseStatusHistoryEntry history,
        CancellationToken cancellationToken)
    {
        RequireTransaction();
        var record = await LockAsync(db, context.CaseId, cancellationToken);
        if (record is null || record.CaseStatus != history.OldStatus || record.CurrentAssignmentRound != context.AssignmentRound ||
            !record.AssignmentsConfirmedAtUtc.HasValue)
            throw new InvalidOperationException("The case or its confirmed round changed during evaluation.");
        Stage(record, history);
        return true;
    }

    public async Task EvaluateCurrentAsync(CaseRecord lockedCase, CancellationToken ct)
    {
        RequireTransaction();
        if (lockedCase.CurrentAssignmentRound is not uint round || lockedCase.CaseStatus != CaseStatusPolicy.WaitingForm ||
            !lockedCase.AssignmentsConfirmedAtUtc.HasValue)
            return;
        var tasks = await db.QuestionnaireTasks.AsNoTracking().Where(t => t.CaseId == lockedCase.CaseId &&
            t.AssignmentRound == round && t.TaskStatus != "CANCELLED").Select(t =>
                new RoundTaskSnapshot(t.CaseId, t.AssignmentRound, t.TaskId, t.IsRequired, t.TaskStatus)).ToArrayAsync(ct);
        var completion = RoundCompletionEvaluator.Evaluate(lockedCase.CaseId, round, tasks);
        var decision = CaseQuestionnaireWorkflowPolicy.Decide(lockedCase.CaseStatus, completion, true, true);
        if (decision.Decision == CaseQuestionnaireWorkflowDecision.TransitionAllowed)
            Stage(lockedCase, CaseStatusHistoryPolicy.Create(lockedCase.CaseId, lockedCase.CaseStatus, decision.TargetStatus,
                CaseStatusHistoryPolicy.QuestionnaireCompletion, null, clock ?? TimeProvider.System));
    }

    internal static async Task<CaseRecord?> LockAsync(ApplicationDbContext db, Guid caseId, CancellationToken ct) =>
        (await db.Cases.FromSqlInterpolated($"SELECT * FROM cases WHERE case_id = {caseId.ToString()} FOR UPDATE")
            .ToListAsync(ct)).SingleOrDefault();

    private void Stage(CaseRecord record, CaseStatusHistoryEntry history)
    {
        record.CaseStatus = history.NewStatus;
        record.UpdatedAtUtc = history.ChangedAtUtc;
        db.CaseStatusHistories.Add(new CaseStatusHistory { HistoryId = history.HistoryId, CaseId = history.CaseId,
            OldStatus = history.OldStatus, NewStatus = history.NewStatus, ChangedAtUtc = history.ChangedAtUtc,
            ChangedByUserId = history.ChangedByUserId, TriggerSource = history.TriggerSource });
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A caller-owned submission transaction is required.");
    }
}
