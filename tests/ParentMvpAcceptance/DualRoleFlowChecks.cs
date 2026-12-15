using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Exports;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static class DualRoleFlowChecks
{
    internal static async Task RunAsync(IServiceProvider services, HttpClient client,
        DbContextOptions<ApplicationDbContext> options, FixtureIds ids, SyntheticParentOtpDelivery delivery,
        Action<bool, string> check)
    {
        static async Task<JsonElement> Read(HttpResponseMessage response, string label)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"{label}: HTTP {(int)response.StatusCode}; " +
                    (JsonDocument.Parse(text).RootElement.TryGetProperty("code", out var code) ? code.GetString() : "unknown"));
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        var caseId = Guid.NewGuid();
        var caseCode = "SYNTH-DUAL-" + caseId.ToString("N")[..12].ToUpperInvariant();
        var directory = Path.GetFullPath("EarlyInterventionCare.Api/wwwroot/forms");
        Dictionary<(string Code, string Role), (Guid Task, Guid Version)> assigned;
        await using (var db = new ApplicationDbContext(options))
        {
            var now = DateTime.UtcNow;
            db.Cases.Add(new CaseRecord { CaseId = caseId, OrganizationId = ids.Organization,
                CaseCode = caseCode, ChildName = "合成雙角色孩子", BirthDate = new(2022, 1, 1),
                Sex = "UNKNOWN", CaseStatus = "WAITING_FORM", CreatedAtUtc = now, UpdatedAtUtc = now });
            db.CaseGuardians.Add(new CaseGuardian { CaseId = caseId, GuardianId = ids.Guardian,
                Relationship = "MOTHER", IsPrimaryContact = true, LinkStatus = "ACTIVE", CreatedAtUtc = now });
            await db.SaveChangesAsync();
            check(await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (10, 0),
                "ten technical role versions imported to isolated case environment");
            db.ChangeTracker.Clear();
            var versions = await (from v in db.QuestionnaireVersions.AsNoTracking()
                join q in db.Questionnaires.AsNoTracking() on v.QuestionnaireId equals q.QuestionnaireId
                where v.VersionNumber.StartsWith("synth-")
                select new { q.QuestionnaireCode, v.QuestionnaireVersionId, v.RespondentRole }).ToListAsync();
            var service = new QuestionnaireService(new EfQuestionnaireStore(db), TimeProvider.System);
            var first = await service.AssignBatchAsync(caseId, ids.Organization,
                versions.Select(v => new AssignQuestionnaireRequest { QuestionnaireVersionId = v.QuestionnaireVersionId,
                    RespondentRole = v.RespondentRole, AssignmentRound = 1, IsRequired = true }).ToArray(), default);
            assigned = versions.ToDictionary(v => (v.QuestionnaireCode, v.RespondentRole), v =>
                (first.Items.Single(t => t.QuestionnaireVersionId == v.QuestionnaireVersionId).TaskId,
                    v.QuestionnaireVersionId));
            check(assigned.Count == 10 && assigned.Keys.GroupBy(k => k.Code).Count() == 5 &&
                assigned.Keys.GroupBy(k => k.Code).All(g => g.Count() == 2),
                "five codes each have parent and teacher tasks in the same round");
            var record = await db.Cases.SingleAsync(c => c.CaseId == caseId);
            record.AssignmentsConfirmedAtUtc = now;
            await db.SaveChangesAsync();
        }

        var challenge = await Read(await client.PostAsJsonAsync("/api/parent/auth/email/request",
            new { email = "parent@example.invalid" }), "synthetic parent OTP request");
        var otp = delivery.TakeForTest();
        var login = await Read(await client.PostAsJsonAsync("/api/parent/auth/email/verify",
            new { challengeId = challenge.GetProperty("challengeId").GetString(), code = otp }), "synthetic parent login");
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        using (var scope = services.CreateScope())
        {
            var invitation = await scope.ServiceProvider.GetRequiredService<ParentBindingService>()
                .IssueAsync(new(ids.Medical, ids.Organization, "CASE_MANAGER"), caseId, ids.Guardian, default);
            var code = JsonSerializer.SerializeToElement(invitation, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .GetProperty("invitationCode").GetString();
            await Read(await client.PostAsJsonAsync("/api/parent/bindings", new { invitationCode = code }), "new synthetic case binding");
        }
        var context = await Read(await client.GetAsync("/api/parent/consent/context"), "synthetic consent context");
        await Read(await client.PostAsJsonAsync("/api/parent/consent", new {
            documentVersionId = ids.Document, contentHash = context.GetProperty("document").GetProperty("contentHash").GetString(),
            caseId, dataUseDecision = "AGREED", teacherParticipation = "AGREED", requestId = Guid.NewGuid()
        }), "synthetic teacher participation consent");

        var parentTasks = await Read(await client.GetAsync($"/api/parent/cases/{caseId}/tasks"), "parent task list");
        check(parentTasks.GetArrayLength() == 5, "parent sees only five parent role tasks");
        foreach (var entry in assigned.Where(x => x.Key.Role == "PARENT"))
        {
            var route = $"/api/parent/tasks/{entry.Value.Task}";
            var definition = await Read(await client.GetAsync(route + "/questionnaire"), "parent definition " + entry.Key.Code);
            check(definition.GetProperty("questionnaireVersionId").GetGuid() == entry.Value.Version &&
                definition.GetProperty("schemaVersion").GetString() == "forms-v2", "parent loads assigned version " + entry.Key.Code);
            var answers = await AnswersAsync(options, entry.Value.Version);
            var input = new ParentTaskWriteInput(entry.Value.Version, "0", "合成家長",
                DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"), answers, null, "MOTHER");
            await Read(await client.PutAsJsonAsync(route + "/draft", input), "parent draft " + entry.Key.Code);
            var draft = await Read(await client.GetAsync(route + "/draft"), "parent draft read " + entry.Key.Code);
            check(draft.GetProperty("answers").GetArrayLength() == answers.Length, "parent draft preserved " + entry.Key.Code);
            using var request = new HttpRequestMessage(HttpMethod.Post, route + "/submit")
                { Content = JsonContent.Create(input with { ExpectedRevision = "1" }) };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            await Read(await client.SendAsync(request), "parent submit " + entry.Key.Code);
        }
        await using (var db = new ApplicationDbContext(options))
            check((await db.Cases.AsNoTracking().SingleAsync(c => c.CaseId == caseId)).CaseStatus == "WAITING_FORM",
                "all parent submissions alone do not complete teacher tasks");

        var grant = await Read(await client.PostAsJsonAsync($"/api/parent/cases/{caseId}/teacher-invitation", new { }),
            "parent issues teacher grant for current tasks");
        var codeValue = grant.GetProperty("authorizationCode").GetString();
        await using (var db = new ApplicationDbContext(options))
        {
            var grantId = grant.GetProperty("grantId").GetGuid();
            var linked = await db.TeacherGrantTasks.AsNoTracking().Where(t => t.GrantId == grantId)
                .Select(t => t.TaskId).ToListAsync();
            check(linked.Count == 5 && linked.All(id => assigned.Where(x => x.Key.Role == "TEACHER")
                .Any(x => x.Value.Task == id)), "grant contains only the five current teacher tasks");
            var exemplar = assigned.First(x => x.Key.Role == "TEACHER");
            db.QuestionnaireTasks.Add(new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = caseId,
                QuestionnaireId = (await db.QuestionnaireVersions.AsNoTracking()
                    .SingleAsync(v => v.QuestionnaireVersionId == exemplar.Value.Version)).QuestionnaireId,
                QuestionnaireVersionId = exemplar.Value.Version, RespondentRole = "TEACHER",
                AssignmentRound = 2, IsRequired = true, TaskStatus = "PENDING", CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = null;
        var verified = await client.PostAsJsonAsync("/api/teacher-workspace/verify", new { code = codeValue });
        await Read(verified, "teacher verifies scoped grant");
        var cookie = verified.Headers.GetValues("Set-Cookie").Last(x => x.StartsWith("EarlyCare.Teacher="))
            .Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var workspace = await Read(await client.GetAsync("/api/teacher-workspace/task"), "teacher workspace");
        check(workspace.GetProperty("questionnaires").GetArrayLength() == 5,
            "teacher workspace contains only the granted five role versions");
        var snapTaskId = assigned[("SNAP_IV", "TEACHER")].Task.ToString();
        var snapWorkspace = workspace.GetProperty("questionnaires").EnumerateArray()
            .Single(form => form.GetProperty("taskId").GetString() == snapTaskId);
        check(snapWorkspace.GetProperty("id").GetString() == snapTaskId &&
            snapWorkspace.GetProperty("definition").GetProperty("schemaVersion").GetString() == "forms-v2" &&
            snapWorkspace.GetProperty("versionId").GetString() == assigned[("SNAP_IV", "TEACHER")].Version.ToString(),
            "teacher SNAP-IV uses the assigned task and technical forms-v2 snapshot, not the legacy fixed form");
        await using (var db = new ApplicationDbContext(options))
        {
            var late = await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.CaseId == caseId &&
                t.AssignmentRound == 2);
            check((int)(await client.GetAsync($"/api/teacher-workspace/tasks/{late.TaskId}/draft")).StatusCode == 404,
                "existing grant does not cover a later teacher task");
        }
        var teacherItems = assigned.Where(x => x.Key.Role == "TEACHER").ToArray();
        for (var index = 0; index < teacherItems.Length; index++)
        {
            var entry = teacherItems[index];
            var route = $"/api/teacher-workspace/tasks/{entry.Value.Task}";
            var answers = await AnswersAsync(options, entry.Value.Version);
            var filledOn = DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd");
            var draft = new SaveQuestionnaireDraftRequest(entry.Value.Version, 0, "合成教師", filledOn, answers, null);
            await Read(await client.PutAsJsonAsync(route + "/draft", draft), "teacher draft " + entry.Key.Code);
            var saved = await Read(await client.GetAsync(route + "/draft"), "teacher draft read " + entry.Key.Code);
            check(saved.GetProperty("answers").GetArrayLength() == answers.Length, "teacher draft preserved " + entry.Key.Code);
            using var submit = new HttpRequestMessage(HttpMethod.Post, route + "/submit")
                { Content = JsonContent.Create(new QuestionnaireSubmission(entry.Value.Version, "合成教師", filledOn, answers, null)) };
            submit.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            await Read(await client.SendAsync(submit), "teacher submit " + entry.Key.Code);
            await using var db = new ApplicationDbContext(options);
            var status = (await db.Cases.AsNoTracking().SingleAsync(c => c.CaseId == caseId)).CaseStatus;
            check(status == (index == teacherItems.Length - 1 ? "FORM_COMPLETED" : "WAITING_FORM"),
                "current-round completion after teacher task " + entry.Key.Code);
        }
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var teacherTask = teacherItems[0].Value.Task;
        check((int)(await client.GetAsync($"/api/parent/tasks/{teacherTask}/questionnaire")).StatusCode == 404,
            "parent cannot load teacher definition or answers");
        check(!(await client.GetAsync($"/api/cases/{caseId}/tasks/{teacherTask}/teacher-result")).IsSuccessStatusCode,
            "parent cannot read teacher raw result");
        await using (var db = new ApplicationDbContext(options))
        {
            check(await db.QuestionnaireResponses.AsNoTracking().CountAsync(r =>
                assigned.Values.Select(x => x.Task).Contains(r.TaskId)) == 10, "ten real responses persisted");
            check(await db.CaseStatusHistories.AsNoTracking().CountAsync(h => h.CaseId == caseId &&
                h.NewStatus == "FORM_COMPLETED") == 1, "one automatic completion history entry");
            var mapper = new QuestionnaireExportMapper();
            var exporter = new ExcelExportService();
            foreach (var entry in assigned)
            {
                var task = await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == entry.Value.Task);
                var version = await db.QuestionnaireVersions.AsNoTracking().SingleAsync(v => v.QuestionnaireVersionId == entry.Value.Version);
                var form = await db.Questionnaires.AsNoTracking().SingleAsync(q => q.QuestionnaireId == version.QuestionnaireId);
                var response = await db.QuestionnaireResponses.AsNoTracking().SingleAsync(r => r.TaskId == task.TaskId);
                var file = exporter.Export(mapper.Map(caseId, caseCode, form, version, task, response));
                check(file.Content.Length > 1000 && file.Content[0] == 'P' && file.Content[1] == 'K',
                    "XLSX workbook for " + entry.Key.Code + "/" + entry.Key.Role);
            }
        }
    }

    private static async Task<QuestionnaireAnswer[]> AnswersAsync(DbContextOptions<ApplicationDbContext> options,
        Guid versionId)
    {
        await using var db = new ApplicationDbContext(options);
        var snapshot = await db.QuestionnaireVersions.AsNoTracking().SingleAsync(v => v.QuestionnaireVersionId == versionId);
        using var definition = JsonDocument.Parse(snapshot.DefinitionSnapshot);
        return StructuredFormsChecks.Answers(definition.RootElement);
    }
}
