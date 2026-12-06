using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

internal static class SubmittedQuestionnaireSourceChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, FixtureIds ids,
        Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        var now = DateTime.UtcNow;
        var versionId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var grantId = Guid.NewGuid();
        var responseId = Guid.NewGuid();
        db.QuestionnaireVersions.Add(new()
        {
            QuestionnaireVersionId = versionId, QuestionnaireId = ids.Questionnaire, RespondentRole = "TEACHER",
            VersionNumber = "source-old", VersionStatus = "RETIRED", CreatedAtUtc = now, PublishedAtUtc = now,
            DefinitionSnapshot = """{"title":"Historical synthetic version"}"""
        });
        db.QuestionnaireVersions.Add(new()
        {
            QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = ids.Questionnaire, RespondentRole = "TEACHER",
            VersionNumber = "source-new", VersionStatus = "PUBLISHED", CreatedAtUtc = now, PublishedAtUtc = now,
            DefinitionSnapshot = """{"title":"New synthetic version"}"""
        });
        db.QuestionnaireTasks.Add(new()
        {
            TaskId = taskId, CaseId = ids.Case, QuestionnaireId = ids.Questionnaire, QuestionnaireVersionId = versionId,
            RespondentRole = "TEACHER", AssignmentRound = 1, TaskStatus = "SUBMITTED", IsRequired = true,
            CreatedAtUtc = now, UpdatedAtUtc = now, SubmittedAtUtc = now
        });
        var grant = new TeacherGrant
        {
            GrantId = grantId, CaseId = ids.Case, RespondentRole = "TEACHER", GrantStatus = "USED",
            CodeHash = RandomNumberGenerator.GetBytes(32), IssuedByUserId = ids.Parent, ConsentReferenceId = Guid.NewGuid(),
            CreatedAtUtc = now, UsedAtUtc = now
        };
        db.TeacherGrants.Add(grant);
        db.TeacherGrantTasks.Add(new() { GrantId = grantId, TaskId = taskId, CaseId = ids.Case, RespondentRole = "TEACHER" });
        db.QuestionnaireResponses.Add(new()
        {
            ResponseId = responseId, TaskId = taskId, QuestionnaireVersionId = versionId, SubmittedByGrantId = grantId,
            IdempotencyKey = Guid.NewGuid(), PayloadHash = RandomNumberGenerator.GetBytes(32), RespondentName = "Synthetic teacher",
            FilledOn = DateOnly.FromDateTime(now), SubmittedAtUtc = now, Observation = "Synthetic observation",
            AnswersJson = """[{"questionId":"q1","optionValue":"A"}]"""
        });
        await db.SaveChangesAsync();

        var access = new CaseAccessService(db);
        var source = new SubmittedQuestionnaireSource(db, access);
        static ClaimsPrincipal Identity(Guid id) => new(new ClaimsIdentity([new("userId", id.ToString())], "Acceptance"));
        var staff = await access.MedicalActorAsync(Identity(ids.Medical));
        var otherOrganization = await access.MedicalActorAsync(Identity(ids.ForeignMedical));

        var row = await source.Query(staff, ids.Case, taskId, "TEACHER").SingleAsync();
        using var definition = JsonDocument.Parse(row.DefinitionSnapshot);
        using var answers = JsonDocument.Parse(row.AnswersJson);
        check(row.ResponseId == responseId && row.CaseId == ids.Case && row.QuestionnaireVersionId == versionId &&
            definition.RootElement.GetProperty("title").GetString() == "Historical synthetic version",
            "teacher source selects the submitted retired snapshot instead of the latest version");
        check(row.CaseCode == "SYNTHETIC-PARENT-ONLY" && row.QuestionnaireCode == "SYNTHETIC_PARENT" &&
            row.VersionNumber == "source-old" && row.AssignmentRound == 1,
            "internal source provides traceable export identifiers from the submitted version");
        check(answers.RootElement[0].GetProperty("optionValue").GetString() == "A" && row.Observation == "Synthetic observation",
            "teacher source preserves original answer values and observation for a future authorized adapter");
        check(!await source.Query(otherOrganization, ids.Case, taskId, "TEACHER").AnyAsync(), "cross-org read returns no source");
        check(!await source.Query(staff, Guid.NewGuid(), taskId, "TEACHER").AnyAsync(), "wrong Case/Task pair returns no source");
        check(!await source.Query(staff, ids.Case, taskId, "PARENT").AnyAsync(), "parent query cannot read a teacher response");
        check(!await source.Query(staff, ids.Case, ids.Task, "PARENT").AnyAsync(), "pending parent task has no submitted source");

        var parentTask = await db.QuestionnaireTasks.SingleAsync(task => task.TaskId == ids.Task);
        parentTask.TaskStatus = "SUBMITTED";
        parentTask.SubmittedAtUtc = now;
        db.QuestionnaireResponses.Add(new()
        {
            ResponseId = Guid.NewGuid(), TaskId = ids.Task, QuestionnaireVersionId = ids.Version,
            ParentAuthorUserId = ids.Parent, IdempotencyKey = Guid.NewGuid(), PayloadHash = RandomNumberGenerator.GetBytes(32),
            RespondentName = "Synthetic parent", FilledOn = DateOnly.FromDateTime(now), SubmittedAtUtc = now,
            AnswersJson = """[{"questionId":"q1","optionValue":"yes"}]"""
        });
        await db.SaveChangesAsync();
        var parent = source.Query(staff, ids.Case, ids.Task, "PARENT");
        var parentDefinition = await parent.Select(row => new { row.ResponseId, row.QuestionnaireVersionId, row.DefinitionSnapshot })
            .SingleAsync();
        check(parentDefinition.QuestionnaireVersionId == ids.Version, "parent result definition uses the same shared source");
        check((await parent.Select(row => row.AnswersJson).SingleAsync()).Contains("yes", StringComparison.Ordinal),
            "parent answer projection remains readable");
        check(!await source.Query(staff, ids.Case, ids.Task, "TEACHER").AnyAsync(), "teacher query cannot read a parent response");

        var parentDenied = false;
        try { await access.MedicalActorAsync(Identity(ids.Parent)); }
        catch (CaseAccessException ex) when (ex.Status == 403) { parentDenied = true; }
        check(parentDenied, "parent identity cannot resolve as Staff");

        var teacherTask = await db.QuestionnaireTasks.SingleAsync(task => task.TaskId == taskId);
        teacherTask.SubmittedAtUtc = now.AddSeconds(1);
        await db.SaveChangesAsync();
        check(!await source.Query(staff, ids.Case, taskId, "TEACHER").AnyAsync(),
            "a mismatched task and response submission time returns no source");
        teacherTask.SubmittedAtUtc = now;

        grant.IsDevelopment = true;
        await db.SaveChangesAsync();
        check(!await source.Query(staff, ids.Case, taskId, "TEACHER").AnyAsync(), "development grant cannot supply a formal teacher result");
    }
}
