using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Workflow;

/// <summary>Provides a verified, transaction-local submission snapshot while round metadata is unavailable.</summary>
public sealed class EfCaseStatusWorkflowStore(ApplicationDbContext db, SubmittedQuestionnaireSource submissions)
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
            tasks.Select(row => new RoundTaskSnapshot(row.CaseId, row.AssignmentRound, row.TaskId,
                row.IsRequired, row.TaskStatus)).ToArray(),
            CurrentEffectiveRoundConfirmed: null, AssignmentRoundSealed: null);
    }

    public Task<bool> TryStageTransitionAsync(QuestionnaireSubmissionContext context, CaseStatusHistoryEntry history,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireTransaction();
        // No persisted effective-round or sealing source is configured. Never write a transition.
        return Task.FromResult(false);
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A caller-owned submission transaction is required.");
    }
}
