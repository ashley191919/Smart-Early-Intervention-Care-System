using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Development;
using Microsoft.EntityFrameworkCore;

// Only called by the owned loopback synthetic harness, never registered in product Program.
internal static class StructuredFormsFixture
{
    public static async Task<Dictionary<string, Guid>> Install(ApplicationDbContext db, Guid caseId, Guid organization)
    {
        var result = new Dictionary<string, Guid>();
        var now = DateTime.UtcNow;
        if (!await db.Cases.AnyAsync(c => c.CaseId == CoreDevelopmentSeed.CaseId))
            db.Cases.Add(new() { CaseId = CoreDevelopmentSeed.CaseId, OrganizationId = organization, CaseCode = "CASE-DEMO-001", ChildName = "合成教師填答孩子", BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", CaseStatus = "WAITING_FORM", CreatedAtUtc = now, UpdatedAtUtc = now });
        foreach (var file in Directory.GetFiles("EarlyInterventionCare.Api/wwwroot/forms", "*.json").Where(x => !x.EndsWith("catalog.json")))
        {
            var snapshot = await File.ReadAllTextAsync(file);
            using var document = JsonDocument.Parse(snapshot); var root = document.RootElement;
            var code = root.GetProperty("questionnaireCode").GetString()!; var role = root.GetProperty("respondentRole").GetString()!;
            var questionnaire = await db.Questionnaires.SingleOrDefaultAsync(q => q.QuestionnaireCode == code);
            if (questionnaire == null) { questionnaire = new() { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = code, Title = root.GetProperty("title").GetString()!, CreatedAtUtc = now }; db.Add(questionnaire); }
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = questionnaire.QuestionnaireId, RespondentRole = role, VersionNumber = "local-forms-20261201", VersionStatus = "PUBLISHED", DefinitionSnapshot = snapshot, CreatedAtUtc = now, PublishedAtUtc = now };
            db.Add(version);
            var task = new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = role == "TEACHER" ? CoreDevelopmentSeed.CaseId : caseId, QuestionnaireId = questionnaire.QuestionnaireId, QuestionnaireVersionId = version.QuestionnaireVersionId, RespondentRole = role, AssignmentRound = 1, TaskStatus = "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now };
            db.Add(task); result.Add(code, task.TaskId);
            if(role=="TEACHER"){
                var parentTeacherTask=new QuestionnaireTask { TaskId=Guid.NewGuid(),CaseId=caseId,QuestionnaireId=questionnaire.QuestionnaireId,QuestionnaireVersionId=version.QuestionnaireVersionId,RespondentRole="TEACHER",AssignmentRound=1,TaskStatus="PENDING",CreatedAtUtc=now,UpdatedAtUtc=now };
                db.Add(parentTeacherTask);result.Add(code+"_PARENT",parentTeacherTask.TaskId);
            }
        }
        await db.SaveChangesAsync();return result;
    }
    internal static async Task AddSameCaseTeacherTasksAsync(ApplicationDbContext db, FixtureIds ids, Guid teacherTaskId)
    {
        var snapshot = await File.ReadAllTextAsync("EarlyInterventionCare.Api/wwwroot/forms/fjuh_school.json");
        using var definition = JsonDocument.Parse(snapshot);
        if (definition.RootElement.GetProperty("respondentRole").GetString() != "TEACHER")
            throw new InvalidOperationException("INVALID_TEACHER_FIXTURE_ROLE");

        var now = DateTime.UtcNow;
        var formId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.Questionnaires.Add(new Questionnaire { QuestionnaireId = formId,
            QuestionnaireCode = "FJUH_SCHOOL", Title = definition.RootElement.GetProperty("title").GetString()!, CreatedAtUtc = now });
        db.QuestionnaireVersions.Add(new QuestionnaireVersion { QuestionnaireVersionId = versionId, QuestionnaireId = formId,
            RespondentRole = "TEACHER", VersionNumber = "test-1", VersionStatus = "PUBLISHED", DefinitionSnapshot = snapshot,
            CreatedAtUtc = now, PublishedAtUtc = now });
        db.QuestionnaireTasks.AddRange(TaskFor(teacherTaskId, ids.Case), TaskFor(ids.ForeignTeacherTask, ids.ForeignCase));

        QuestionnaireTask TaskFor(Guid taskId, Guid caseId) => new()
        {
            TaskId = taskId, CaseId = caseId, QuestionnaireId = formId, QuestionnaireVersionId = versionId,
            RespondentRole = "TEACHER", TaskStatus = "PENDING", AssignmentRound = 1, CreatedAtUtc = now, UpdatedAtUtc = now
        };
    }

    public static async Task<object> SchoolInvitation(ApplicationDbContext db, Guid taskId)
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)); var now = DateTime.UtcNow;
        var grant = new TeacherGrant { GrantId = Guid.NewGuid(), CaseId = CoreDevelopmentSeed.CaseId, RespondentRole = "TEACHER", IsDevelopment = true, CodeHash = SHA256.HashData(Encoding.ASCII.GetBytes(code)), GrantStatus = "ACTIVE", CreatedAtUtc = now };
        db.Add(grant);db.TeacherGrantTasks.Add(new() { GrantId = grant.GrantId, TaskId = taskId, CaseId = grant.CaseId, RespondentRole = "TEACHER" });await db.SaveChangesAsync();
        return new { AuthorizationCode = code, TaskId = taskId };
    }
}
