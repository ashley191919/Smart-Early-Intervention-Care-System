using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Workflow;

// Only test-local synthetic storage. Never registered in the API or used as trusted round metadata.
// Staging/commit/rollback here are memory operations, not evidence of MySQL transaction behavior.
var checks = 0;
void Check(bool value, string message)
{
    checks++;
    if (!value) throw new Exception(message);
}

async Task Throws<T>(Func<Task> action, string message) where T : Exception
{
    try { await action(); }
    catch (T) { Check(true, message); return; }
    throw new Exception("Expected " + typeof(T).Name + ": " + message);
}

(FakeStore Store, CaseStatusWorkflowService Service) Fixture(string status = CaseStatusPolicy.WaitingForm,
    bool submittedTaskRequired = true, params string[] otherRequiredStatuses)
{
    var context = new QuestionnaireSubmissionContext(Guid.NewGuid(), 2, Guid.NewGuid(), Guid.NewGuid(), "server-trace");
    var tasks = new List<RoundTaskSnapshot>
    {
        new(context.CaseId, context.AssignmentRound, context.TaskId, submittedTaskRequired, RoundCompletionEvaluator.Submitted)
    };
    tasks.AddRange(otherRequiredStatuses.Select(value => new RoundTaskSnapshot(context.CaseId,
        context.AssignmentRound, Guid.NewGuid(), true, value)));
    var store = new FakeStore(context, status, tasks);
    return (store, new CaseStatusWorkflowService(store, new FixedClock()));
}

void CheckUnchanged(FakeStore store, CaseStatusWorkflowResult result, CaseStatusWorkflowDecision expected, string reason)
{
    Check(result.Decision == expected && result.ReasonCode == reason, reason);
    Check(result.OldStatus == store.Status && result.NewStatus == store.Status && result.HistoryId is null &&
        store.StagedHistories.Count == 0 && store.StageCalls == 0 && store.CommitCalls == 0,
        "unapplied outcome leaves Case and History unchanged, without committing");
}

foreach (var value in new[] { RoundCompletionEvaluator.Pending, RoundCompletionEvaluator.InProgress })
{
    var f = Fixture(otherRequiredStatuses: [value]);
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.NoAction, "REQUIRED_QUESTIONNAIRES_NOT_COMPLETE");
}

{
    var f = Fixture(otherRequiredStatuses: [RoundCompletionEvaluator.Submitted]);
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    Check(result.Decision == CaseStatusWorkflowDecision.TransitionApplied &&
        result.OldStatus == CaseStatusPolicy.WaitingForm && result.NewStatus == CaseStatusPolicy.FormCompleted,
        "confirmed and sealed complete round stages only WAITING_FORM to FORM_COMPLETED");
    var history = f.Store.StagedHistories.Single();
    Check(result.HistoryId == history.HistoryId && result.CaseId == history.CaseId &&
        result.AssignmentRound == f.Store.Context.AssignmentRound,
        "applied result references the History actually staged in the same fake transaction");
    Check(history.TriggerSource == CaseStatusHistoryPolicy.QuestionnaireCompletion &&
        history.ChangedByUserId is null && history.OldStatus == CaseStatusPolicy.WaitingForm &&
        history.NewStatus == CaseStatusPolicy.FormCompleted && history.ChangedAtUtc == FixedClock.Now.UtcDateTime &&
        history.ChangedAtUtc.Kind == DateTimeKind.Utc && f.Store.UpdatedAtUtc == history.ChangedAtUtc,
        "History policy supplies the system trigger, UTC timestamp and matching Case timestamp");
    Check(f.Store.CommitCalls == 0 && f.Store.CommittedHistories.Count == 0 &&
        f.Store.PersistedStatus == CaseStatusPolicy.WaitingForm,
        "TransitionApplied is staged only and never commits the caller transaction");
    f.Store.CommitByCaller();
    Check(f.Store.PersistedStatus == CaseStatusPolicy.FormCompleted && f.Store.CommittedHistories.Count == 1,
        "only the fake outer coordinator commits both staged changes");
}

{
    var f = Fixture(submittedTaskRequired: false);
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.NoAction, "REQUIRED_QUESTIONNAIRES_NOT_COMPLETE");
}

{
    var f = Fixture(otherRequiredStatuses: [RoundCompletionEvaluator.Cancelled]);
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.PendingIntegration, "CANCELLATION_POLICY_REQUIRED");
}

foreach (bool? confirmed in new bool?[] { null, false })
{
    var f = Fixture(); f.Store.CurrentEffectiveRoundConfirmed = confirmed;
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.PendingIntegration, "CURRENT_ROUND_NOT_CONFIRMED");
}
foreach (bool? sealedRound in new bool?[] { null, false })
{
    var f = Fixture(); f.Store.AssignmentRoundSealed = sealedRound;
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.PendingIntegration, "ROUND_NOT_SEALED");
}

foreach (var (status, reason) in new[]
{
    (CaseStatusPolicy.FormCompleted, "ALREADY_FORM_COMPLETED"),
    (CaseStatusPolicy.Completed, "CASE_ALREADY_COMPLETED"),
    (CaseStatusPolicy.New, "CASE_NOT_WAITING_FOR_FORM"),
    (CaseStatusPolicy.ToContact, "CASE_NOT_WAITING_FOR_FORM"),
    (CaseStatusPolicy.Appointed, "CASE_NOT_WAITING_FOR_FORM")
})
{
    var f = Fixture(status);
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    CheckUnchanged(f.Store, result, CaseStatusWorkflowDecision.NoAction, reason);
}

{
    var f = Fixture();
    var first = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    var repeated = await f.Service.EvaluateAndApplyAsync(f.Store.Context with { CorrelationId = "another-server-trace" });
    Check(first.Decision == CaseStatusWorkflowDecision.TransitionApplied && repeated.Decision == CaseStatusWorkflowDecision.NoAction &&
        repeated.HistoryId is null && f.Store.ReadCalls == 2 && f.Store.StageCalls == 1 && f.Store.StagedHistories.Count == 1,
        "repeated event re-reads Case status and never stages another History, regardless of correlation ID");
    f.Store.CommitByCaller();
    f.Store.StartCallerTransaction();
    var afterCommit = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    Check(afterCommit.Decision == CaseStatusWorkflowDecision.NoAction && f.Store.StagedHistories.Count == 0 &&
        f.Store.CommittedHistories.Count == 1, "repeated event after caller commit also creates no new History");
}

{
    var f = Fixture(); f.Store.CanStage = false;
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    Check(result.Decision == CaseStatusWorkflowDecision.PendingIntegration && result.ReasonCode == "WORKFLOW_WRITE_NOT_INTEGRATED" &&
        result.HistoryId is null && result.NewStatus == CaseStatusPolicy.WaitingForm && f.Store.Status == CaseStatusPolicy.WaitingForm &&
        f.Store.StagedHistories.Count == 0 && f.Store.CommitCalls == 0,
        "a complete round without staging support cannot claim TransitionApplied or a proposed new status");
}

{
    var f = Fixture(); f.Store.ReadError = new IOException("Synthetic read failure");
    await Throws<IOException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "read failure propagates");
    Check(f.Store.StageCalls == 0 && f.Store.CommitCalls == 0, "read error never stages or commits");
}
{
    var f = Fixture(); f.Store.StageError = new IOException("Synthetic stage failure");
    await Throws<IOException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "write failure propagates");
    Check(f.Store.StagedHistories.Count == 0 && f.Store.Status == CaseStatusPolicy.WaitingForm && f.Store.CommitCalls == 0,
        "failed staging returns no successful transition");
}
{
    var f = Fixture(); f.Store.FailAfterStage = true;
    await Throws<IOException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "failure after mutation is not swallowed");
    f.Store.RollbackByCaller();
    Check(f.Store.PersistedStatus == CaseStatusPolicy.WaitingForm && f.Store.Status == CaseStatusPolicy.WaitingForm &&
        f.Store.StagedHistories.Count == 0 && f.Store.CommittedHistories.Count == 0 && f.Store.CommitCalls == 0,
        "outer fake coordinator discards uncommitted mutations after a propagated failure");
}

{
    var f = Fixture(); f.Store.ActiveTransaction = false;
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "missing caller transaction fails");
    Check(f.Store.StageCalls == 0, "Store cannot stage without caller transaction");
}

{
    var f = Fixture();
    foreach (var invalid in new[]
    {
        f.Store.Context with { CaseId = Guid.Empty },
        f.Store.Context with { TaskId = Guid.Empty },
        f.Store.Context with { ResponseId = Guid.Empty },
        f.Store.Context with { AssignmentRound = 0 },
        f.Store.Context with { CorrelationId = " \t" },
        f.Store.Context with { CorrelationId = null! }
    })
        await Throws<ArgumentException>(() => f.Service.EvaluateAndApplyAsync(invalid), "invalid context fails before Store read");
    await Throws<ArgumentNullException>(() => f.Service.EvaluateAndApplyAsync(null!), "null context fails");
    Check(f.Store.ReadCalls == 0 && f.Store.StageCalls == 0, "invalid inputs never access Store");
}

{
    var f = Fixture();
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context with { ResponseId = Guid.NewGuid() }),
        "Store verifies the submitted Response association");
    f.Store.SnapshotOverride = snapshot => snapshot with { CaseId = Guid.NewGuid() };
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "mismatched snapshot fails");
    f.Store.SnapshotOverride = snapshot => snapshot with { CaseStatus = "UNKNOWN" };
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "invalid persisted Case status fails");
    Check(f.Store.StageCalls == 0, "inconsistent Store data never stages a transition");
}

foreach (var transform in new Func<RoundTaskSnapshot, RoundTaskSnapshot>[]
{
    task => task with { CaseId = Guid.NewGuid() },
    task => task with { AssignmentRound = task.AssignmentRound + 1 },
    task => task with { TaskStatus = "UNKNOWN" }
})
{
    var f = Fixture(); f.Store.Tasks[0] = transform(f.Store.Tasks[0]);
    await Throws<ArgumentException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "evaluator rejects mixed or invalid Tasks");
    Check(f.Store.StageCalls == 0, "invalid Task snapshot never stages");
}
{
    var f = Fixture(); f.Store.Tasks.Add(f.Store.Tasks[0]);
    await Throws<ArgumentException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "duplicate Task IDs rejected");
    f.Store.Tasks.Clear();
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "submitted Task absent from round rejected");
    f.Store.Tasks.Add(new(f.Store.Context.CaseId, f.Store.Context.AssignmentRound, f.Store.Context.TaskId, true,
        RoundCompletionEvaluator.Pending));
    await Throws<InvalidOperationException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context), "event Task must already be SUBMITTED");
}

{
    var f = Fixture();
    f.Store.Tasks.Add(new(f.Store.Context.CaseId, f.Store.Context.AssignmentRound, Guid.NewGuid(), false, RoundCompletionEvaluator.Pending));
    var result = await f.Service.EvaluateAndApplyAsync(f.Store.Context);
    Check(result.Decision == CaseStatusWorkflowDecision.TransitionApplied, "non-required pending Task does not block completion");
}
{
    var f = Fixture(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
    await Throws<OperationCanceledException>(() => f.Service.EvaluateAndApplyAsync(f.Store.Context, cancellation.Token),
        "caller cancellation propagates before Store access");
    Check(f.Store.ReadCalls == 0, "cancelled call never reads or stages");
}

Console.WriteLine($"PASS: {checks} offline CaseStatusWorkflowService checks; fake staging only, no EF/database integration tested.");

sealed class FixedClock : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 10, 13, 8, 0, 0, TimeSpan.FromHours(8));
    public override DateTimeOffset GetUtcNow() => Now;
}

sealed class FakeStore(QuestionnaireSubmissionContext context, string initialStatus, List<RoundTaskSnapshot> tasks)
    : ICaseStatusWorkflowStore
{
    public QuestionnaireSubmissionContext Context { get; } = context;
    public string Status { get; private set; } = initialStatus;
    public string PersistedStatus { get; private set; } = initialStatus;
    public DateTime? UpdatedAtUtc { get; private set; }
    public List<RoundTaskSnapshot> Tasks { get; } = tasks;
    public bool? CurrentEffectiveRoundConfirmed { get; set; } = true;
    public bool? AssignmentRoundSealed { get; set; } = true;
    public bool ActiveTransaction { get; set; } = true;
    public bool CanStage { get; set; } = true;
    public bool FailAfterStage { get; set; }
    public Exception? ReadError { get; set; }
    public Exception? StageError { get; set; }
    public Func<CaseStatusWorkflowSnapshot, CaseStatusWorkflowSnapshot>? SnapshotOverride { get; set; }
    public List<CaseStatusHistoryEntry> StagedHistories { get; } = [];
    public List<CaseStatusHistoryEntry> CommittedHistories { get; } = [];
    public int ReadCalls { get; private set; }
    public int StageCalls { get; private set; }
    public int CommitCalls { get; private set; }

    private void RequireContext(QuestionnaireSubmissionContext supplied)
    {
        if (!ActiveTransaction) throw new InvalidOperationException("Synthetic caller transaction is absent.");
        if (supplied.CaseId != Context.CaseId || supplied.AssignmentRound != Context.AssignmentRound ||
            supplied.TaskId != Context.TaskId || supplied.ResponseId != Context.ResponseId)
            throw new InvalidOperationException("Synthetic submission association mismatch.");
    }

    public Task<CaseStatusWorkflowSnapshot> ReadForSubmissionAsync(QuestionnaireSubmissionContext supplied, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ReadCalls++;
        RequireContext(supplied);
        if (ReadError is not null) throw ReadError;
        var snapshot = new CaseStatusWorkflowSnapshot(Context.CaseId, Context.AssignmentRound, Context.TaskId,
            Context.ResponseId, Status, Tasks.ToArray(), CurrentEffectiveRoundConfirmed, AssignmentRoundSealed);
        return Task.FromResult(SnapshotOverride is null ? snapshot : SnapshotOverride(snapshot));
    }

    public Task<bool> TryStageTransitionAsync(QuestionnaireSubmissionContext supplied, CaseStatusHistoryEntry history, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        StageCalls++;
        RequireContext(supplied);
        if (StageError is not null) throw StageError;
        if (!CanStage) return Task.FromResult(false);
        if (history.CaseId != Context.CaseId || Status != history.OldStatus ||
            !CaseStatusPolicy.CanTransitionFromQuestionnaireCompletion(Status, history.NewStatus))
            throw new InvalidOperationException("Synthetic expected-status conflict.");
        // Pure in-memory staging: no CaseRecord or EF Entity is modified.
        StagedHistories.Add(history);
        Status = history.NewStatus;
        UpdatedAtUtc = history.ChangedAtUtc;
        if (FailAfterStage) throw new IOException("Synthetic failure after staging.");
        return Task.FromResult(true);
    }

    // These methods belong only to the synthetic OUTER coordinator in tests, not the Workflow Store interface.
    public void CommitByCaller()
    {
        if (!ActiveTransaction) throw new InvalidOperationException("No synthetic transaction to commit.");
        CommitCalls++;
        PersistedStatus = Status;
        CommittedHistories.AddRange(StagedHistories);
        StagedHistories.Clear();
        ActiveTransaction = false;
    }
    public void StartCallerTransaction()
    {
        Status = PersistedStatus;
        ActiveTransaction = true;
    }
    public void RollbackByCaller()
    {
        Status = PersistedStatus;
        UpdatedAtUtc = CommittedHistories.LastOrDefault()?.ChangedAtUtc;
        StagedHistories.Clear();
        ActiveTransaction = false;
    }
}
