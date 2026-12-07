using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Services.Cases;

namespace EarlyInterventionCare.Api.Services.Workflow;

/// <summary>
/// Persistence-independent orchestration. Requires a trustworthy caller-transaction Store;
/// automatic transitions are gated until a trusted effective-round source is available.
/// </summary>
public sealed class CaseStatusWorkflowService : ICaseStatusWorkflowService
{
    private readonly ICaseStatusWorkflowStore _store;
    private readonly TimeProvider _clock;

    public CaseStatusWorkflowService(ICaseStatusWorkflowStore store, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        _store = store;
        _clock = clock;
    }

    public async Task<CaseStatusWorkflowResult> EvaluateAndApplyAsync(QuestionnaireSubmissionContext context,
        CancellationToken cancellationToken = default)
    {
        ValidateContext(context);
        cancellationToken.ThrowIfCancellationRequested();

        var snapshot = await _store.ReadForSubmissionAsync(context, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateSnapshot(context, snapshot);

        var completion = RoundCompletionEvaluator.Evaluate(context.CaseId, context.AssignmentRound,
            snapshot.Tasks);
        var submittedTask = snapshot.Tasks.SingleOrDefault(task => task.TaskId == context.TaskId);
        if (submittedTask is null || submittedTask.TaskStatus != RoundCompletionEvaluator.Submitted)
            throw new InvalidOperationException("The verified submission Task must be SUBMITTED in the round snapshot.");

        var decision = CaseQuestionnaireWorkflowPolicy.Decide(snapshot.CaseStatus, completion,
            snapshot.CurrentEffectiveRoundConfirmed == true, snapshot.AssignmentRoundSealed == true);

        if (decision.Decision == CaseQuestionnaireWorkflowDecision.PendingIntegration)
            return Unchanged(context, snapshot, CaseStatusWorkflowDecision.PendingIntegration, decision.ReasonCode);

        if (decision.Decision is CaseQuestionnaireWorkflowDecision.NoAction or CaseQuestionnaireWorkflowDecision.NotEligible)
            return Unchanged(context, snapshot, CaseStatusWorkflowDecision.NoAction, decision.ReasonCode);

        if (decision.Decision != CaseQuestionnaireWorkflowDecision.TransitionAllowed ||
            !CaseStatusPolicy.CanTransitionFromQuestionnaireCompletion(snapshot.CaseStatus, decision.TargetStatus))
            throw new InvalidOperationException("The Workflow policy returned an unsupported transition.");

        var history = CaseStatusHistoryPolicy.Create(context.CaseId, snapshot.CaseStatus,
            decision.TargetStatus, CaseStatusHistoryPolicy.QuestionnaireCompletion, null, _clock);
        cancellationToken.ThrowIfCancellationRequested();
        var staged = await _store.TryStageTransitionAsync(context, history, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!staged)
            return Unchanged(context, snapshot, CaseStatusWorkflowDecision.PendingIntegration,
                "WORKFLOW_WRITE_NOT_INTEGRATED");

        // The Store confirms both mutations are staged. Only the outer Submit coordinator commits.
        return new(context.CaseId, context.AssignmentRound, history.OldStatus, history.NewStatus,
            history.HistoryId, CaseStatusWorkflowDecision.TransitionApplied, decision.ReasonCode);
    }

    private static void ValidateContext(QuestionnaireSubmissionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CaseId == Guid.Empty || context.TaskId == Guid.Empty || context.ResponseId == Guid.Empty ||
            context.AssignmentRound == 0 || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw new ArgumentException("A submission requires non-empty Case/Task/Response IDs, a positive round and a server trace.",
                nameof(context));
    }

    private static void ValidateSnapshot(QuestionnaireSubmissionContext context, CaseStatusWorkflowSnapshot snapshot)
    {
        if (snapshot is null || snapshot.CaseId != context.CaseId || snapshot.AssignmentRound != context.AssignmentRound ||
            snapshot.TaskId != context.TaskId || snapshot.ResponseId != context.ResponseId)
            throw new InvalidOperationException("The Store snapshot does not match the verified submission context.");
        if (!CaseStatusPolicy.IsValid(snapshot.CaseStatus) || snapshot.Tasks is null || snapshot.Tasks.Any(task => task is null))
            throw new InvalidOperationException("The Store returned invalid Case or Task data.");
    }

    private static CaseStatusWorkflowResult Unchanged(QuestionnaireSubmissionContext context,
        CaseStatusWorkflowSnapshot snapshot, CaseStatusWorkflowDecision decision, string reasonCode) =>
        new(context.CaseId, context.AssignmentRound, snapshot.CaseStatus, snapshot.CaseStatus, null,
            decision, reasonCode);
}
