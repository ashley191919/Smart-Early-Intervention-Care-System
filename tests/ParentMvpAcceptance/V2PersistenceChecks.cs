using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.ParentModule;
using Microsoft.EntityFrameworkCore;

internal static class V2PersistenceChecks
{
    internal static async Task VerifyAsync(DbContextOptions<ApplicationDbContext> options, string manifest,
        bool teacher, JsonSerializerOptions json, Action<bool, string> check)
    {
        var ids = await ReadManifestAsync<FixtureIds>(manifest, json);
        var taskId = ids.Task;
        if (teacher)
        {
            var forms = await ReadManifestAsync<Dictionary<string, Guid>>(Path.ChangeExtension(manifest, ".forms.json"), json);
            taskId = forms["FJUH_SCHOOL_PARENT"];
        }

        await VerifyCaseResponsesAsync(options, ids, taskId, teacher, check);
    }

    internal static async Task VerifyCaseResponsesAsync(DbContextOptions<ApplicationDbContext> options, FixtureIds ids,
        Guid taskId, bool teacher, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        var task = await db.QuestionnaireTasks.AsNoTracking().SingleOrDefaultAsync(t => t.TaskId == taskId);
        var rows = await db.QuestionnaireResponses.AsNoTracking().Where(r => r.TaskId == taskId)
            .Select(r => new { r.ParentAuthorUserId, r.SubmittedByGrantId, r.QuestionnaireVersionId, r.RespondentRelationship }).ToListAsync();
        check(task is not null && task.CaseId == ids.Case && task.TaskStatus == "SUBMITTED" &&
            task.RespondentRole == (teacher ? "TEACHER" : "PARENT"), "restart reads submitted Task with expected Case and role");
        check(rows.Count == 1, "restart reads exactly one Response");
        if (task is null || rows.Count != 1) return;

        var response = rows[0];
        check(task.QuestionnaireVersionId == response.QuestionnaireVersionId, "Response matches Task version");
        var consent = db.Set<ParentConsentRecord>().AsNoTracking().Where(c => c.ActorUserId == ids.Parent &&
            c.CaseId == ids.Case && c.OrganizationId == ids.Organization && c.DocumentVersionId == ids.Document &&
            c.DataUseDecision == "AGREED");
        if (!teacher)
        {
            check(response.ParentAuthorUserId == ids.Parent && response.SubmittedByGrantId == null &&
                response.RespondentRelationship == "GRANDPARENT", "restart reads expected parent author and relationship");
            check(await consent.AnyAsync(), "parent author, Case and approved Consent document are associated");
            return;
        }

        var grant = await db.TeacherGrants.AsNoTracking().SingleOrDefaultAsync(g => g.GrantId == response.SubmittedByGrantId);
        check(response.ParentAuthorUserId == null && grant is not null && grant.CaseId == ids.Case &&
            grant.IssuedByUserId == ids.Parent && !grant.IsDevelopment && grant.GrantStatus == "USED",
            "restart reads formal consumed Grant on Response");
        if (grant is null) return;

        check(await consent.AnyAsync(c => c.ConsentId == grant.ConsentReferenceId && c.TeacherParticipation == "AGREED"),
            "Grant references the expected teacher participation Consent");
        check(await db.TeacherGrantTasks.AsNoTracking().AnyAsync(link => link.GrantId == grant.GrantId &&
            link.TaskId == taskId && link.CaseId == ids.Case && link.RespondentRole == "TEACHER"), "Grant scope matches the formal teacher Task");
    }

    private static async Task<T> ReadManifestAsync<T>(string path, JsonSerializerOptions options) where T : class
    {
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("V2_PERSISTENCE_MANIFEST_MISSING_OR_UNSAFE");
        return JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path), options)
            ?? throw new InvalidOperationException("V2_PERSISTENCE_MANIFEST_INVALID");
    }
}
