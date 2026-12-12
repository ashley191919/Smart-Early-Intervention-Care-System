using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using EarlyInterventionCare.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

internal static class AssessmentRoundChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Assessment round checks require a fresh schema.");
        await db.GetService<IMigrator>().MigrateAsync("20261207143509_AddUniqueFollowUpSource");
        var baseline = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var now = DateTime.UtcNow;
        var org = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var parent = Guid.NewGuid();
        const string email = "parent-07@example.invalid";
        var roles = await db.Roles.Where(r => r.Name == "CASE_MANAGER" || r.Name == "PARENT").ToDictionaryAsync(r => r.Name, r => r.Id);
        db.Organizations.Add(new() { Id = org, Code = "ROUND_SYNTH", Name = "Synthetic" });
        db.Users.AddRange(new User { Id = manager, OrganizationId = org, RoleId = roles["CASE_MANAGER"],
            Username = "round-manager", PasswordHash = "synthetic", CreatedAtUtc = now, UpdatedAtUtc = now },
            new User { Id = parent, OrganizationId = org, RoleId = roles["PARENT"], Username = "round-parent",
                PasswordHash = "synthetic", CreatedAtUtc = now, UpdatedAtUtc = now, Email = email,
                NormalizedEmail = email, EmailVerifiedAtUtc = now });
        QuestionnaireVersion Version(string code, string role)
        {
            var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = code,
                Title = "Synthetic", CreatedAtUtc = now };
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form.QuestionnaireId,
                RespondentRole = role, VersionNumber = "1", VersionStatus = "PUBLISHED", PublishedAtUtc = now, CreatedAtUtc = now,
                DefinitionSnapshot = """{"title":"Synthetic","instructions":"Synthetic only","sourceReference":"fixture","questions":[{"questionId":"q1","order":1,"type":"singleChoice","required":true,"text":"Question","options":[{"value":"yes","label":"Yes"}]}]}""" };
            db.AddRange(form, version);
            return version;
        }
        var p = Version("ROUND_PARENT", "PARENT");
        var t = Version("ROUND_TEACHER", "TEACHER");
        var optional = Version("ROUND_OPTIONAL", "TEACHER");
        var extra = Version("ROUND_EXTRA", "PARENT");
        await db.SaveChangesAsync();

        var simple = Guid.NewGuid();
        var ambiguous = Guid.NewGuid();
        foreach (var id in new[] { simple, ambiguous })
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO cases (case_id,case_code,organization_id,child_name,birth_date,sex,case_status,created_at_utc,updated_at_utc)
                VALUES ({id.ToString()},{id.ToString("N")},{org.ToString()},'Synthetic','2022-01-01','UNKNOWN','WAITING_FORM',{now},{now})
                """);
        foreach (var round in new[] { 1, 2 })
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO case_questionnaires (task_id,case_id,questionnaire_id,questionnaire_version_id,assignment_round,
                    respondent_role,is_required,task_status,created_at_utc,updated_at_utc)
                VALUES ({Guid.NewGuid().ToString()},{ambiguous.ToString()},{p.QuestionnaireId.ToString()},
                    {p.QuestionnaireVersionId.ToString()},{round},'PARENT',1,'PENDING',{now},{now})
                """);
        await db.Database.MigrateAsync();
        check(baseline.Length == 11 && (await db.Database.GetAppliedMigrationsAsync()).Count() == 12, "eleventh-to-twelfth migration");
        var migrated = await db.Cases.AsNoTracking().ToDictionaryAsync(c => c.CaseId);
        check(migrated[simple].CurrentAssignmentRound == 1 && migrated[ambiguous].CurrentAssignmentRound is null &&
            migrated.Values.All(c => c.AssignmentsConfirmedAtUtc is null), "first-round default and ambiguous legacy guard");

        var access = new CaseAccessService(db);
        var store = new EfCaseStatusWorkflowStore(db, new SubmittedQuestionnaireSource(db, access), TimeProvider.System);
        var workflow = new CaseStatusWorkflowService(store, TimeProvider.System);
        var rounds = new AssessmentRoundService(db, store, TimeProvider.System);
        var actor = new CaseActor(manager, org, "CASE_MANAGER");
        async Task Reject(Func<Task> run, string code)
        {
            try { await run(); check(false, "expected " + code); }
            catch (Exception error) when (error is CaseAccessException or QuestionnaireOperationException or QuestionnaireWorkflowException)
            {
                var actual = error switch { CaseAccessException x => x.Code, QuestionnaireOperationException x => x.Code,
                    QuestionnaireWorkflowException x => x.Code, _ => "" };
                check(actual == code, $"expected {code}, got {actual}");
            }
        }
        await Reject(() => rounds.ChangeAsync(actor, ambiguous, 0, AssessmentRoundAction.Confirm, default),
            "CURRENT_ROUND_UNCONFIRMED");
        await Reject(() => rounds.ChangeAsync(actor with { OrganizationId = Guid.NewGuid() }, simple, 0, AssessmentRoundAction.Confirm, default),
            "CASE_NOT_FOUND");
        var empty = await rounds.ChangeAsync(actor, simple, 0, AssessmentRoundAction.Confirm, default);
        check(empty.CaseStatus == "WAITING_FORM" && !empty.AllRequiredSubmitted, "empty confirmed round stays waiting");
        var reopened = await rounds.ChangeAsync(actor, simple, 1, AssessmentRoundAction.Reopen, default);
        check(reopened.AssignmentsConfirmedAtUtc is null, "reopen clears confirmation");
        var next = await rounds.ChangeAsync(actor, simple, 2, AssessmentRoundAction.OpenNext, default);
        check(next is { AssignmentRound: 2, Revision: 3 }, "open next round explicitly");
        var assignment = new QuestionnaireService(new EfQuestionnaireStore(db), TimeProvider.System);
        AssignQuestionnaireRequest Input(QuestionnaireVersion v, int round, bool required) =>
            new() { QuestionnaireVersionId = v.QuestionnaireVersionId, RespondentRole = v.RespondentRole, AssignmentRound = round, IsRequired = required };
        await Reject(() => assignment.AssignAsync(simple, Input(p, 1, true), formal: true), "ROUND_NOT_CURRENT");
        var batchInputs = new[] { Input(p, 2, true), Input(t, 2, true) };
        var batch = await assignment.AssignBatchAsync(simple, org, batchInputs, default);
        var parentTask = batch.Items[0].TaskId;
        var teacherTask = batch.Items[1].TaskId;
        var replay = await assignment.AssignBatchAsync(simple, org, batchInputs, default);
        check(!batch.Replayed && replay.Replayed && replay.Items.SequenceEqual(batch.Items), "batch replay returns the original tasks");
        await Reject(() => assignment.AssignBatchAsync(simple, org, [Input(p, 2, true), Input(extra, 2, true)], default),
            "ASSIGNMENT_EXISTS");
        check(!await db.QuestionnaireTasks.AnyAsync(task => task.CaseId == simple && task.QuestionnaireId == extra.QuestionnaireId),
            "partial overlap creates no tasks");
        var cancelTask = await assignment.AssignAsync(simple, Input(optional, 2, false), formal: true);

        var documentId = Guid.NewGuid();
        var guardian = Guid.NewGuid();
        db.Guardians.Add(new() { GuardianId = guardian, OrganizationId = org, ParentUserId = parent,
            DisplayName = "Synthetic", Phone = "0980000081", Email = email, CreatedAtUtc = now, UpdatedAtUtc = now });
        db.CaseGuardians.Add(new() { CaseId = simple, GuardianId = guardian, Relationship = "MOTHER",
            IsPrimaryContact = true, BoundAtUtc = now, CreatedAtUtc = now });
        const string content = "Synthetic consent only";
        var hash = ParentConsentService.Hash(content);
        db.Add(new ConsentDocumentVersion { DocumentVersionId = documentId, DocumentCode = "ROUND_SYNTH",
            Version = "1", Title = "Synthetic", Content = content, ContentHash = hash, ScopeCode = "CASE",
            ApprovalStatus = "APPROVED", ApprovalReference = "Synthetic acceptance",
            ApprovedAtUtc = now.AddDays(-1), EffectiveFromUtc = now.AddDays(-1) });
        await db.SaveChangesAsync();
        var parentPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("userId", parent.ToString()), new Claim(ClaimTypes.Role, "PARENT"), new Claim("parent_auth", "email_otp"),
             new Claim(JwtTokenService.ParentVerificationClaim, JwtTokenService.VerificationStamp(now))], "synthetic"));
        var settings = Options.Create(new ParentMvpOptions { Enabled = true, UseDynamicQuestionnaireTasks = true,
            DeliveryMode = "SyntheticAcceptanceHybrid", SyntheticEmails = [email] });
        var actorProvider = new ParentActorProvider(db);
        var consent = new ParentConsentService(db, actorProvider, Options.Create(new ParentModuleOptions
            { ConsentEnabled = true, DocumentVersionId = documentId, ScopeCode = "CASE" }), TimeProvider.System);
        var recorded = await consent.RecordAsync(parentPrincipal, new(documentId, hash, simple, "AGREED", "AGREED", Guid.NewGuid()));
        var grantId = Guid.NewGuid();
        var grant = new TeacherGrant { GrantId = grantId, CaseId = simple, RespondentRole = "TEACHER", GrantStatus = "ACTIVE",
            IssuedByUserId = parent, ConsentReferenceId = recorded.ConsentId, CodeHash = RandomNumberGenerator.GetBytes(32), CreatedAtUtc = now };
        var session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.AddRange(grant, new TeacherSession { GrantId = grantId, SessionHash = SHA256.HashData(Encoding.ASCII.GetBytes(session)),
            SessionStatus = "ACTIVE", CreatedAtUtc = now, LastSeenAtUtc = now, SessionExpiresAtUtc = now.AddHours(1) });
        foreach (var id in new[] { teacherTask, cancelTask })
            db.TeacherGrantTasks.Add(new() { GrantId = grantId, TaskId = id, CaseId = simple, RespondentRole = "TEACHER" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var confirmed = await rounds.ChangeAsync(actor, simple, 3, AssessmentRoundAction.Confirm, default);
        check(confirmed.RequiredTaskCount == 3 && !confirmed.AllRequiredSubmitted, "historical optional task counts in confirmed round");
        await Reject(() => assignment.AssignAsync(simple, Input(extra, 2, true), formal: true), "ROUND_ASSIGNMENT_CLOSED");
        await Reject(() => rounds.CancelAsync(actor, simple, cancelTask, "Synthetic", default), "ROUND_ASSIGNMENT_CLOSED");
        await rounds.ChangeAsync(actor, simple, 4, AssessmentRoundAction.Reopen, default);
        var cancelled = await rounds.CancelAsync(actor, simple, cancelTask, "Synthetic cancellation", default);
        check(cancelled.CancelledByUserId == manager && cancelled.TaskStatus == "CANCELLED" &&
            cancelled.CurrentRound.RequiredTaskCount == 2, "cancel retains actor, reason, timestamp and valid required count");
        await rounds.ChangeAsync(actor, simple, 5, AssessmentRoundAction.Confirm, default);
        var parents = new ParentTaskWorkflow(db, actorProvider, consent, new QuestionnaireAnswerValidator(), settings,
            TimeProvider.System, access, workflow);
        var teachers = new TeacherQuestionnaireWorkflowService(new EfTeacherQuestionnaireStore(db, workflow),
            new QuestionnaireAnswerValidator(), TimeProvider.System, new InMemoryAuditLogService(TimeProvider.System),
            new ParentTeacherService(db, actorProvider, consent, settings, TimeProvider.System));
        await Reject(() => teachers.GetDraftAsync(session, cancelTask), "TASK_NOT_FOUND");
        var day = DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd");
        var parentKey = Guid.NewGuid();
        var parentInput = new ParentTaskWriteInput(p.QuestionnaireVersionId, "0", "Synthetic parent", day,
            [new("q1", "yes")], null, "MOTHER");
        await parents.SubmitAsync(parentPrincipal, parentTask, parentKey, parentInput, default);
        check((await rounds.ReadAsync(simple, default)).CaseStatus == "WAITING_FORM", "parent submission alone cannot finish");
        db.ChangeTracker.Clear();
        var teacherInput = new QuestionnaireSubmission(t.QuestionnaireVersionId, "Synthetic teacher", day, [new("q1", "yes")], null);
        var teacherKey = Guid.NewGuid();
        await teachers.SubmitAsync(session, teacherTask, teacherKey, teacherInput, "synthetic", default);
        check((await rounds.ReadAsync(simple, default)) is { CaseStatus: "FORM_COMPLETED", AllRequiredSubmitted: true },
            "last teacher submission atomically completes confirmed round");
        db.ChangeTracker.Clear();
        check((await teachers.SubmitAsync(session, teacherTask, teacherKey, teacherInput, "synthetic", default)).Replayed &&
            await db.CaseStatusHistories.CountAsync(h => h.CaseId == simple) == 1, "replay leaves exactly one history row");
        await Reject(() => rounds.CancelAsync(actor, simple, teacherTask, "Synthetic", default), "ROUND_STATUS_LOCKED");
        await Reject(() => rounds.ChangeAsync(actor, simple, 6, AssessmentRoundAction.Reopen, default), "ROUND_STATUS_LOCKED");
        check(await db.QuestionnaireTasks.AsNoTracking().AnyAsync(q => q.TaskId == cancelTask &&
            q.CancelledByUserId == manager && q.CancelledAtUtc != null && q.CancellationReason == "Synthetic cancellation"),
            "cancellation audit data persists");

        async Task<(Guid Case, Guid Pending)> CreateDecisionCase(string code)
        {
            var id = Guid.NewGuid();
            db.Cases.Add(new() { CaseId = id, OrganizationId = org, CaseCode = code, ChildName = "Synthetic",
                BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", CaseStatus = "WAITING_FORM",
                CreatedAtUtc = now, UpdatedAtUtc = now });
            await db.SaveChangesAsync();
            var finishedId = await assignment.AssignAsync(id, Input(p, 1, true), formal: true);
            var task = await db.QuestionnaireTasks.SingleAsync(q => q.TaskId == finishedId);
            task.TaskStatus = "SUBMITTED";
            task.SubmittedAtUtc = now;
            db.QuestionnaireResponses.Add(new() { ResponseId = Guid.NewGuid(), TaskId = finishedId,
                QuestionnaireVersionId = p.QuestionnaireVersionId, ParentAuthorUserId = parent, SubmittedAtUtc = now,
                RespondentName = "Synthetic", FilledOn = DateOnly.FromDateTime(now), AnswersJson = "[]",
                IdempotencyKey = Guid.NewGuid(), PayloadHash = RandomNumberGenerator.GetBytes(32) });
            await db.SaveChangesAsync();
            var pending = await assignment.AssignAsync(id, Input(t, 1, code == "ROUND-CANCEL"), formal: true);
            return (id, pending);
        }

        var confirmCase = await CreateDecisionCase("ROUND-CONFIRM");
        check((await rounds.ChangeAsync(actor, confirmCase.Case, 0, AssessmentRoundAction.Confirm, default))
            is { CaseStatus: "WAITING_FORM", RequiredTaskCount: 2, RequiredSubmittedCount: 1 },
            "confirmation waits for a historical optional task");
        var cancelCase = await CreateDecisionCase("ROUND-CANCEL");
        await rounds.ChangeAsync(actor, cancelCase.Case, 0, AssessmentRoundAction.Confirm, default);
        await rounds.ChangeAsync(actor, cancelCase.Case, 1, AssessmentRoundAction.Reopen, default);
        check((await rounds.CancelAsync(actor, cancelCase.Case, cancelCase.Pending, "Synthetic", default)).CurrentRound
            is { CaseStatus: "WAITING_FORM", RequiredTaskCount: 1, RequiredSubmittedCount: 1 },
            "cancelling a pending task while reopened leaves the case waiting");
        check((await rounds.ChangeAsync(actor, cancelCase.Case, 2, AssessmentRoundAction.Confirm, default)).CaseStatus == "FORM_COMPLETED",
            "reconfirmation re-evaluates the remaining required tasks");
        check(await db.CaseStatusHistories.CountAsync(h => h.CaseId == cancelCase.Case &&
            h.TriggerSource == "QUESTIONNAIRE_COMPLETION") == 1, "cancellation adds one transition history");
    }
}
