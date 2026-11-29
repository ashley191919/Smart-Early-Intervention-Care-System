using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static class ParentTransactionAdapterChecks
{
    public static async Task RunAsync(ApplicationDbContext db, DbContextOptions<ApplicationDbContext> options,
        IParentQuestionnaireAccess eligibility, ParentRequestContext context, Guid taskId, Action<bool,string> check)
    {
        var adapter = new GuardianConsentTransactionAccessAdapter(db, eligibility);
        var expected = new ParentAccessExpectation(context.ActorUserId, context.OrganizationId, context.CaseId,
            context.GuardianId, context.ConsentId, context.DocumentVersionId, "TEST ONLY: not a trusted stamp");
        var principal = context.Principal;
        async Task Denied(Func<Task> action, string code, int status)
        {
            try { await action(); }
            catch (QuestionnaireWorkflowException e) { check(e.Code == code && e.Status == status, "adapter core denial " + code); return; }
            catch (CaseAccessException e) { check(e.Code == code && e.Status == status, "adapter current eligibility denial " + code); return; }
            throw new Exception("Transaction adapter unexpectedly authorized: " + code);
        }
        var services = new ServiceCollection(); services.AddParentV53();
        check(!services.Any(d => d.ServiceType == typeof(IParentTransactionAccessAdapter) || d.ServiceType == typeof(IParentTaskAccessAdapter)), "transaction adapters remain unregistered");
        check(services.Single(d => d.ServiceType == typeof(IParentQuestionnaireGateway)).ImplementationType == typeof(UnavailableParentQuestionnaireGateway), "HTTP gateway remains unavailable");
        var noTransaction = new ProbeTransaction(db);
        await Denied(() => adapter.LockAndAuthorizeAsync(noTransaction, principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
        check(db.Database.CurrentTransaction is null, "adapter never begins a transaction");
        var nullContext = new ProbeTransaction(null);
        await Denied(() => adapter.LockAndAuthorizeAsync(nullContext, principal, taskId, expected, false), "PARENT_ACCESS_NOT_INTEGRATED", 503);
        await using var otherDb = new ApplicationDbContext(options);
        await Denied(() => adapter.LockAndAuthorizeAsync(new ProbeTransaction(otherDb), principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
        var beforeDrafts = await db.QuestionnaireDrafts.CountAsync(); var beforeResponses = await db.QuestionnaireResponses.CountAsync();
        await using (var owned = await db.Database.BeginTransactionAsync())
        {
            var probe = new ProbeTransaction(db);
            foreach (var writing in new[] { true, false })
                await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, taskId, expected, writing), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            await Denied(() => adapter.RevalidateAsync(probe, principal, new(taskId, expected)), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            foreach (var mismatch in new[] { expected with { ActorUserId = Guid.NewGuid() }, expected with { OrganizationId = Guid.NewGuid() },
                expected with { CaseId = Guid.NewGuid() }, expected with { GuardianId = Guid.NewGuid() }, expected with { ConsentId = Guid.NewGuid() },
                expected with { DocumentVersionId = Guid.NewGuid() } })
            {
                await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, taskId, mismatch, true), "ACCESS_PRECHECK_CHANGED", 409);
                await Denied(() => adapter.RevalidateAsync(probe, principal, new(taskId, mismatch)), "ACCESS_PRECHECK_CHANGED", 409);
            }
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, taskId, expected with { GuardianId = Guid.Empty }, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, new ClaimsPrincipal(), taskId, expected, true), "UNAUTHENTICATED", 401);
            var duplicate = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", context.ActorUserId.ToString()), new Claim("userId", context.ActorUserId.ToString())], "synthetic"));
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, duplicate, taskId, expected, true), "UNAUTHENTICATED", 401);
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, Guid.NewGuid(), expected, true), "TASK_NOT_FOUND", 404);
            // Exercise both entry points with authoritative current database changes.
            await db.CaseGuardians.Where(l => l.CaseId == context.CaseId && l.GuardianId == context.GuardianId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAtUtc, (DateTime?)DateTime.UtcNow));
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "TASK_NOT_FOUND", 404);
            await Denied(() => adapter.RevalidateAsync(probe, principal, new(taskId, expected)), "TASK_NOT_FOUND", 404);
            await db.CaseGuardians.Where(l => l.CaseId == context.CaseId && l.GuardianId == context.GuardianId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAtUtc, (DateTime?)null));
            await db.Set<ParentConsentRecord>().Where(c => c.ConsentId == context.ConsentId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAtUtc, (DateTime?)DateTime.UtcNow));
            await Denied(() => adapter.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "CONSENT_REQUIRED", 403);
            await Denied(() => adapter.RevalidateAsync(probe, principal, new(taskId, expected)), "CONSENT_REQUIRED", 403);
            // Test-only rollback restores the fixture, not a production re-consent rule.
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { await adapter.LockAndAuthorizeAsync(probe, principal, taskId, expected, true, cancel.Token); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { check(true, "adapter propagates cancellation"); }
            check(ReferenceEquals(db.Database.CurrentTransaction, owned), "caller transaction remains active and unchanged after rejection");
            check(probe.Calls == 0, "adapter never locks Task, saves, commits or disposes the caller transaction");
            await owned.RollbackAsync();
        }
        check(await db.QuestionnaireDrafts.CountAsync() == beforeDrafts && await db.QuestionnaireResponses.CountAsync() == beforeResponses, "adapter preparation creates no draft or response");
        check(db.Database.CurrentTransaction is null, "caller disposal releases its own transaction");

        // Fully populated synthetic evidence still cannot unlock an unreviewed lock protocol.
        var evidence = new ParentEligibilityEvidence(ParentEligibilityEvidenceChecks.CandidateContractVersion, taskId,
            Guid.NewGuid(), 7, 8, 9, new string('A',64), "ACCOUNT", "ACCOUNT", new(1,2,3,4,5,6), expected.EligibilityStamp);
        var stub = new SuppliedEligibility(context with { Evidence = evidence });
        var prepared = new GuardianConsentTransactionAccessAdapter(db, stub);
        await using (var owned = await db.Database.BeginTransactionAsync())
        {
            var probe = new ProbeTransaction(db);
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            check(stub.Writing && ReferenceEquals(stub.Context, db) && ReferenceEquals(stub.Principal, principal), "forwards original principal, writing mode and exact scoped context");
            await Denied(() => prepared.RevalidateAsync(probe, principal, new(taskId, expected)), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            check(!stub.Writing, "revalidation performs current read eligibility without granting submitted writes");
            stub.Value = context with { Evidence = evidence with { EligibilityStamp = "different" } };
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "ACCESS_PRECHECK_CHANGED", 409);
            stub.Value = context with { Evidence = evidence with { TaskId = Guid.NewGuid() } };
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "ACCESS_PRECHECK_CHANGED", 409);
            stub.Value = context with { Evidence = evidence with { BindingGeneration = null } };
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            stub.Value = context with { Evidence = evidence with { ContractVersion = "unknown" } };
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            stub.Value = context with { Principal = new ClaimsPrincipal(principal), Evidence = evidence };
            await Denied(() => prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true), "PARENT_ACCESS_NOT_INTEGRATED", 503);
            stub.Value = context with { Evidence = evidence };
            stub.Failure = new TimeoutException("synthetic storage failure");
            try { await prepared.LockAndAuthorizeAsync(probe, principal, taskId, expected, true); throw new Exception("Storage failure ignored"); }
            catch (TimeoutException) { check(true, "storage failures propagate, never count as missing data or authorization"); }
            stub.Failure = null;
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            try { await prepared.RevalidateAsync(probe, principal, new(taskId, expected), cancelled.Token); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { check(true, "revalidation propagates cancellation before storage access"); }
            check(probe.Calls == 0 && ReferenceEquals(db.Database.CurrentTransaction, owned), "complete-looking evidence never transfers transaction ownership");
            await owned.RollbackAsync();
        }
        var deny = new DenyParentTransactionAccessAdapter();
        await Denied(() => deny.LockAndAuthorizeAsync(nullContext, principal, taskId, expected, false), "PARENT_ACCESS_NOT_INTEGRATED", 503);
        await Denied(() => deny.RevalidateAsync(nullContext, principal, new(taskId, expected)), "PARENT_ACCESS_NOT_INTEGRATED", 503);
    }

    private sealed class SuppliedEligibility(ParentRequestContext value) : IParentQuestionnaireAccess
    {
        public ParentRequestContext Value = value; public Exception? Failure;
        public ApplicationDbContext? Context; public ClaimsPrincipal? Principal; public bool Writing;
        public Task<ParentRequestContext> RequireAsync(ClaimsPrincipal p, Guid task, bool writing, ApplicationDbContext db, CancellationToken ct = default) => throw new Exception("Nontransactional precheck used");
        public Task<ParentRequestContext> RequireInTransactionAsync(ClaimsPrincipal p, Guid task, bool writing, ApplicationDbContext db, CancellationToken ct = default)
        { Context=db; Principal=p; Writing=writing; return Failure is null ? Task.FromResult(Value) : Task.FromException<ParentRequestContext>(Failure); }
    }
    private sealed class ProbeTransaction(ApplicationDbContext? db) : IParentQuestionnaireTransaction
    {
        public ApplicationDbContext? DbContext => db;
        public int Calls;
        private Exception Unexpected() { Calls++; return new Exception("Adapter must not own storage operations"); }
        public Task<QuestionnaireTask?> LockTaskAsync(Guid id,CancellationToken ct) => throw Unexpected();
        public Task<QuestionnaireVersion?> FindVersionAsync(Guid id,CancellationToken ct) => throw Unexpected();
        public Task<QuestionnaireDraft?> FindDraftAsync(Guid id,CancellationToken ct) => throw Unexpected();
        public Task<QuestionnaireResponse?> FindResponseAsync(Guid id,CancellationToken ct) => throw Unexpected();
        public Task<QuestionnaireResponse?> FindByKeyAsync(Guid id,Guid key,CancellationToken ct) => throw Unexpected();
        public void AddDraft(QuestionnaireDraft draft) => throw Unexpected();
        public void AddResponse(QuestionnaireResponse response) => throw Unexpected();
        public Task CommitAsync(CancellationToken ct) => throw Unexpected();
        public ValueTask DisposeAsync() => throw Unexpected();
    }
}
