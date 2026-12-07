using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

internal static class TeacherInvitationScopeChecks
{
    internal static async Task RunAsync(HttpClient client, DbContextOptions<ApplicationDbContext> options,
        FixtureIds ids, Action<bool, string> check)
    {
        var route = $"/api/parent/cases/{ids.Case}/teacher-invitation";
        var parent = client.DefaultRequestHeaders.Authorization;
        async Task<JsonElement> Read(HttpResponseMessage response)
        {
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        static Guid[] TaskIds(JsonElement value) => value.GetProperty("taskIds").EnumerateArray().Select(t => t.GetGuid()).ToArray();
        void UseTeacher(string cookie)
        {
            client.DefaultRequestHeaders.Authorization = null;
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", cookie);
        }
        static string Cookie(HttpResponseMessage response) =>
            response.Headers.GetValues("Set-Cookie").Last(header => header.StartsWith("EarlyCare.Teacher=", StringComparison.Ordinal)).Split(';')[0];

        using var declined = await client.PostAsync(route, null);
        check(declined.StatusCode == HttpStatusCode.Forbidden, "teacher consent is required even for bodyless invitations");
        var context = await Read(await client.GetAsync(route));
        await Read(await client.PostAsJsonAsync($"/api/parent/cases/{ids.Case}/teacher-participation",
            new { consentId = context.GetProperty("consentId").GetGuid(), expectedParticipation = "DECLINED", teacherParticipation = "AGREED" }));
        using var empty = await client.PostAsync(route, null);
        check(empty.StatusCode == HttpStatusCode.NotFound, "no eligible teacher task means no invitation");
        using var foreign = await client.PostAsync($"/api/parent/cases/{ids.ForeignCase}/teacher-invitation", null);
        check(foreign.StatusCode == HttpStatusCode.NotFound, "foreign case invitation is denied");
        client.DefaultRequestHeaders.Authorization = null;
        using var anonymous = await client.PostAsync(route, null);
        check(anonymous.StatusCode == HttpStatusCode.Unauthorized, "anonymous invitation is denied");
        client.DefaultRequestHeaders.Authorization = parent;

        await using var db = new ApplicationDbContext(options);
        check(!await db.TeacherGrants.AnyAsync(), "denials create no empty or cross-case grant");
        var version = await StructuredFormsFixture.AddTeacherVersionAsync(db, ids);
        await db.SaveChangesAsync();
        var questionnaire = new QuestionnaireService(new EfQuestionnaireStore(db), TimeProvider.System);
        Task<Guid> Assign(int round) => questionnaire.AssignAsync(ids.Case, new AssignQuestionnaireRequest
        {
            AssignmentRound = round, QuestionnaireVersionId = version, RespondentRole = "TEACHER", IsRequired = false
        }, formal: true);
        var first = await Assign(1);
        var cancelled = await Assign(2);
        await db.QuestionnaireTasks.Where(t => t.TaskId == cancelled)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.TaskStatus, "CANCELLED"));

        var firstGrant = await Read(await client.PostAsync(route, null));
        check(TaskIds(firstGrant).SequenceEqual([first]), "bodyless invitation selects the active same-case teacher task only");
        check(firstGrant.GetProperty("qrCodeDataUrl").GetString()!.StartsWith("data:image/png;base64,", StringComparison.Ordinal),
            "invitation includes the existing QR result");
        using var verification = await client.PostAsJsonAsync("/api/teacher-workspace/verify",
            new { code = firstGrant.GetProperty("authorizationCode").GetString() });
        verification.EnsureSuccessStatusCode();
        var oldCookie = Cookie(verification);
        UseTeacher(oldCookie);
        var later = await Assign(3);
        var workspace = await Read(await client.GetAsync("/api/teacher-workspace/task"));
        check(workspace.GetProperty("questionnaires").EnumerateArray().Select(item => item.GetProperty("taskId").GetGuid())
            .SequenceEqual([first]), "a later assignment does not expand the existing workspace scope");
        foreach (var forbidden in new[] { ids.Task, ids.ForeignTeacherTask, later, cancelled })
        {
            using var denied = await client.GetAsync($"/api/teacher-workspace/tasks/{forbidden}/draft");
            check(denied.StatusCode == HttpStatusCode.NotFound, "teacher draft is masked outside the persisted grant scope");
        }

        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Authorization = parent;
        using var teacherAsParent = await client.GetAsync($"/api/parent/tasks/{first}/draft");
        check(teacherAsParent.StatusCode == HttpStatusCode.NotFound, "parent cannot read teacher draft through a parent route");
        using var teacherAnswersAsParent = await client.GetAsync($"/api/cases/{ids.Case}/tasks/{first}/parent-result");
        check(teacherAnswersAsParent.StatusCode == HttpStatusCode.Forbidden, "parent cannot access medical answers through the result route");
        var forgedGrant = await Read(await client.PostAsJsonAsync(route, new { taskIds = new[] { ids.Task, ids.ForeignTeacherTask } }));
        check(TaskIds(forgedGrant).ToHashSet().SetEquals([first, later]),
            "caller task IDs cannot override the eligible assigned teacher set");
        var oldGrantId = firstGrant.GetProperty("grantId").GetGuid();
        check(await db.TeacherGrantTasks.AsNoTracking().Where(link => link.GrantId == oldGrantId).Select(link => link.TaskId)
            .SingleAsync() == first, "grant replacement leaves original link history intact");
        UseTeacher(oldCookie);
        using var revoked = await client.GetAsync("/api/teacher-workspace/task");
        check(revoked.StatusCode == HttpStatusCode.Unauthorized, "new invitation revokes the previous teacher session");

        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Authorization = parent;
        context = await Read(await client.GetAsync(route));
        var json = context.GetRawText();
        check(!json.Contains("answers", StringComparison.OrdinalIgnoreCase) &&
            !json.Contains("observation", StringComparison.OrdinalIgnoreCase) &&
            !json.Contains("draft", StringComparison.OrdinalIgnoreCase), "parent invitation context exposes completion only");
    }
}
