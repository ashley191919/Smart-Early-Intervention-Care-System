using System.Security.Cryptography;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.DTOs.Workflow;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Services.CaseTracking;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using EarlyInterventionCare.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;

internal static class FollowUpWorkflowChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("This check requires a fresh isolated schema.");
        await db.GetService<IMigrator>().MigrateAsync("20261207140705_AddMedicalPersonnelQualifications");
        var baseline = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var now = DateTime.UtcNow;
        var org = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var managerRole = await db.Roles.Where(r => r.Name == "CASE_MANAGER").Select(r => r.Id).SingleAsync();
        var parentRole = await db.Roles.Where(r => r.Name == "PARENT").Select(r => r.Id).SingleAsync();
        var parent = Guid.NewGuid();
        User Account(Guid id, Guid role, string name) => new() { Id = id, OrganizationId = org, RoleId = role,
            Username = name, PasswordHash = "fixture-only", CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Organizations.Add(new() { Id = org, Code = "FOLLOW_WORKFLOW_SYNTH", Name = "Synthetic", Status = "ACTIVE" });
        db.Users.AddRange(Account(actor, managerRole, "follow-workflow-manager"), Account(parent, parentRole, "follow-workflow-parent"));
        db.Cases.Add(new() { CaseId = caseId, CaseCode = "SYNTH-FW", OrganizationId = org,
            CurrentAssignmentRound = null, ChildName = "Synthetic", BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", CaseStatus = "WAITING_FORM",
            CreatedAtUtc = now, UpdatedAtUtc = now });
        await db.GetService<IMigrator>().MigrateAsync("20261207143509_AddUniqueFollowUpSource");
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        check(baseline.Length == 10 && applied.Length == 11 && applied.Take(10).SequenceEqual(baseline) &&
            applied[^1].EndsWith("_AddUniqueFollowUpSource", StringComparison.Ordinal), "upgrade from migration ten to eleven");
        await db.Database.MigrateAsync();
        await db.SaveChangesAsync();

        var date = DateOnly.FromDateTime(now.AddDays(2)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var contactAccess = new CaseTrackingAccess(caseId, actor, org, CaseTrackingOperation.CreateContactRecord);
        var writeAccess = contactAccess with { Operation = CaseTrackingOperation.WriteFollowUpTasks };
        var service = new ContactRecordService(new EfContactRecordStore(db), TimeProvider.System);
        async Task<Guid> NewContact() => (await service.CreateAsync(contactAccess,
            new(date, "09:15", "PHONE", "PRIMARY_CONTACT", "NEEDS_FOLLOW_UP", "Synthetic contact"))).ContactRecordId;
        var source = await NewContact();
        var racingSource = await NewContact();
        CreateFollowUpTaskRequest TaskRequest(Guid? id) => new("Synthetic task", "CONTACT", date, "NORMAL", null, id);
        async Task<(Guid? Id, string? Error)> Create(Guid? id)
        {
            await using var writer = new ApplicationDbContext(options);
            var followUps = new FollowUpTaskService(new EfFollowUpTaskStore(writer), TimeProvider.System);
            try { return ((await followUps.CreateAsync(writeAccess, TaskRequest(id))).FollowUpTaskId, null); }
            catch (FollowUpTaskOperationException error) when (error.Status == 409) { return (null, error.Code); }
        }
        var first = await Create(source);
        check(first.Id.HasValue, "follow-up created with same-case source");
        check((await Create(source)).Error == "SOURCE_CONTACT_ALREADY_LINKED", "duplicate source returns 409");
        await using (var writer = new ApplicationDbContext(options))
            await new FollowUpTaskService(new EfFollowUpTaskStore(writer), TimeProvider.System)
                .CompleteAsync(writeAccess, first.Id!.Value, new(1));
        check((await Create(source)).Error == "SOURCE_CONTACT_ALREADY_LINKED", "completed follow-up still owns its source");

        var races = await Task.WhenAll(Create(racingSource), Create(racingSource));
        check(races.Count(x => x.Id.HasValue) == 1 && races.Count(x => x.Error == "SOURCE_CONTACT_ALREADY_LINKED") == 1,
            "concurrent creates yield one success and one source conflict");
        await using (var writer = new ApplicationDbContext(options))
            await new FollowUpTaskService(new EfFollowUpTaskStore(writer), TimeProvider.System)
                .CancelAsync(writeAccess, races.Single(x => x.Id.HasValue).Id!.Value, new(1));
        check((await Create(racingSource)).Error == "SOURCE_CONTACT_ALREADY_LINKED", "cancelled follow-up still owns its source");
        check((await Create(null)).Id.HasValue && (await Create(null)).Id.HasValue, "multiple independent NULL sources allowed");

        await using (var writer = new ApplicationDbContext(options))
        {
            writer.Add(new FollowUpTask { FollowUpTaskId = Guid.NewGuid(), CaseId = caseId,
                SourceContactRecordId = source, TaskName = "Duplicate fixture", TaskType = "CONTACT",
                DueDate = DateOnly.FromDateTime(now), Priority = "NORMAL", Status = "PENDING", Revision = 1,
                CreatedByUserId = actor, UpdatedByUserId = actor, CreatedAtUtc = now, UpdatedAtUtc = now });
            var rejected = false;
            try { await writer.SaveChangesAsync(); }
            catch (DbUpdateException error) when (error.InnerException is MySqlException { Number: 1062 } mysql &&
                mysql.Message.Contains("uq_follow_up_tasks_source", StringComparison.Ordinal)) { rejected = true; }
            check(rejected, "database unique index independently rejects duplicate source");
        }
        check(await db.Set<FollowUpTask>().CountAsync(t => t.CaseId == caseId && t.SourceContactRecordId == null) == 2 &&
            await db.Set<FollowUpTask>().CountAsync(t => t.CaseId == caseId && t.SourceContactRecordId != null) == 2,
            "terminal history and independent tasks persisted");

        await WorkflowChecks(db, check, caseId, parent, now);
    }

    private static async Task WorkflowChecks(ApplicationDbContext db, Action<bool, string> check, Guid caseId, Guid parent, DateTime now)
    {
        var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = "WF_SYNTH",
            Title = "Synthetic", CreatedAtUtc = now };
        db.Add(form);
        var grant = new TeacherGrant { GrantId = Guid.NewGuid(), CaseId = caseId, RespondentRole = "TEACHER",
            CodeHash = RandomNumberGenerator.GetBytes(32), GrantStatus = "USED", IssuedByUserId = parent,
            ConsentReferenceId = Guid.NewGuid(), CreatedAtUtc = now };
        db.Add(grant);
        QuestionnaireVersion Version(string role, string? alternateCode = null)
        {
            var questionnaire = form;
            if (alternateCode is not null)
            {
                questionnaire = new() { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = alternateCode,
                    Title = "Synthetic optional form", CreatedAtUtc = now };
                db.Add(questionnaire);
            }
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = questionnaire.QuestionnaireId,
                RespondentRole = role, VersionNumber = "1", VersionStatus = "PUBLISHED",
                DefinitionSnapshot = """{"title":"Synthetic","questions":[]}""", CreatedAtUtc = now };
            db.Add(version);
            return version;
        }
        QuestionnaireTask NewTask(QuestionnaireVersion version, uint round, bool required = true)
        {
            var task = new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = caseId, QuestionnaireId = version.QuestionnaireId,
                QuestionnaireVersionId = version.QuestionnaireVersionId, RespondentRole = version.RespondentRole,
                AssignmentRound = round, TaskStatus = "PENDING", IsRequired = required, CreatedAtUtc = now, UpdatedAtUtc = now };
            db.Add(task);
            if (task.RespondentRole == "TEACHER")
                db.Add(new TeacherGrantTask { GrantId = grant.GrantId, TaskId = task.TaskId, CaseId = caseId, RespondentRole = "TEACHER" });
            return task;
        }
        QuestionnaireSubmissionContext Submit(QuestionnaireTask task)
        {
            task.TaskStatus = "SUBMITTED";
            task.SubmittedAtUtc = now;
            var teacher = task.RespondentRole == "TEACHER";
            var response = new QuestionnaireResponse { ResponseId = Guid.NewGuid(), TaskId = task.TaskId,
                QuestionnaireVersionId = task.QuestionnaireVersionId, RespondentName = "Synthetic", AnswersJson = "[]",
                FilledOn = DateOnly.FromDateTime(now), SubmittedAtUtc = now, ParentAuthorUserId = teacher ? null : parent,
                SubmittedByGrantId = teacher ? grant.GrantId : null, PayloadHash = RandomNumberGenerator.GetBytes(32),
                IdempotencyKey = Guid.NewGuid() };
            db.Add(response);
            return new(caseId, task.AssignmentRound, task.TaskId, response.ResponseId, "synthetic-test");
        }

        var parentVersion = Version("PARENT");
        var teacherVersion = Version("TEACHER");
        var earlier = Submit(NewTask(parentVersion, 1));
        var currentParent = NewTask(parentVersion, 2);
        var currentTeacher = NewTask(teacherVersion, 2);
        var currentOptional = NewTask(Version("PARENT", "WF_SYNTH_OPTIONAL"), 2, false);
        var laterOptional = NewTask(parentVersion, 3, false);
        await db.SaveChangesAsync();
        var store = new EfCaseStatusWorkflowStore(db, new SubmittedQuestionnaireSource(db, new CaseAccessService(db)));
        var workflow = new CaseStatusWorkflowService(store, TimeProvider.System);
        async Task Reject(QuestionnaireSubmissionContext context, string label)
        {
            var rejected = false;
            try { await workflow.EvaluateAndApplyAsync(context); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected, label);
        }
        await Reject(earlier, "workflow requires caller-owned transaction");
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var parentSubmission = Submit(currentParent);
            await db.SaveChangesAsync();
            var parentRound = await store.ReadForSubmissionAsync(parentSubmission, default);
            check(parentRound.Tasks.Count == 3 &&
                RoundCompletionEvaluator.Evaluate(caseId, 2, parentRound.Tasks).Decision == RoundCompletionDecision.Incomplete,
                "current round includes both roles and excludes historical/later rounds");
            var parentResult = await workflow.EvaluateAndApplyAsync(parentSubmission);
            check(parentResult is { ReasonCode: "CURRENT_ROUND_NOT_CONFIRMED", HistoryId: null }, "parent submit gated");
            await Reject(parentSubmission with { ResponseId = Guid.NewGuid() }, "mismatched response rejected");
            await Reject(parentSubmission with { AssignmentRound = 1 }, "mismatched round rejected");

            var teacherSubmission = Submit(currentTeacher);
            await db.SaveChangesAsync();
            var teacherRound = await store.ReadForSubmissionAsync(teacherSubmission, default);
            check(RoundCompletionEvaluator.Evaluate(caseId, 2, teacherRound.Tasks).IsComplete,
                "second required role completes explicit round without later optional task");
            var teacherResult = await workflow.EvaluateAndApplyAsync(teacherSubmission);
            check(teacherResult is { ReasonCode: "CURRENT_ROUND_NOT_CONFIRMED", HistoryId: null }, "teacher submit gated");
            var earlierResult = await workflow.EvaluateAndApplyAsync(earlier);
            check(earlierResult is { ReasonCode: "CURRENT_ROUND_NOT_CONFIRMED", HistoryId: null }, "completed historical round cannot authorize transition");

            var optionalSubmission = Submit(laterOptional);
            await db.SaveChangesAsync();
            var optionalRound = await store.ReadForSubmissionAsync(optionalSubmission, default);
            check(RoundCompletionEvaluator.Evaluate(caseId, 3, optionalRound.Tasks).Decision == RoundCompletionDecision.NoRequiredTasks,
                "only-optional round is not complete");
            check(!CaseStatusPolicy.CanManuallyTransition("WAITING_FORM", "FORM_COMPLETED") &&
                !CaseStatusPolicy.CanManuallyTransition("WAITING_FORM", "COMPLETED"), "manual workflow cannot bypass verified completion");
            check(!db.ChangeTracker.HasChanges() && !await db.CaseStatusHistories.AnyAsync(h => h.CaseId == caseId),
                "gate stages neither Case nor status history");
            await tx.RollbackAsync();
        }
        check(await db.QuestionnaireResponses.AsNoTracking().CountAsync() == 1 &&
            await db.Cases.AsNoTracking().AnyAsync(c => c.CaseId == caseId && c.CaseStatus == "WAITING_FORM"),
            "caller rollback owns submission and leaves Case unchanged");
    }
}
