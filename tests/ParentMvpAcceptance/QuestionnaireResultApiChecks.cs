using System.IO.Compression;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Authentication;
using Microsoft.EntityFrameworkCore;

internal static class QuestionnaireResultApiChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient managerClient, HttpClient staffClient,
        HttpClient noSessionClient, Guid caseId, Guid foreignId, User manager, Role managerRole, Role medicalRole,
        JwtTokenService tokens, Action<bool, string> check)
    {
        const string historical = "Historical synthetic question";
        const string observation = "Synthetic observation from response";
        const string privateName = "PRIVATE-NAME-DO-NOT-EXPORT";
        var now = DateTime.UtcNow;
        (await db.Cases.SingleAsync(c => c.CaseId == caseId)).ChildName = privateName;
        var parentRole = await db.Roles.SingleAsync(r => r.Name == "PARENT");
        var parent = new User { Id = Guid.NewGuid(), Username = "result-parent", OrganizationId = manager.OrganizationId,
            RoleId = parentRole.Id, PasswordHash = "fixture-only", CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Users.Add(parent);
        var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = "SYNTH_RESULT",
            Title = "Current catalog title", CreatedAtUtc = now };
        db.Questionnaires.Add(form);
        var grant = new TeacherGrant { GrantId = Guid.NewGuid(), CaseId = caseId, RespondentRole = "TEACHER",
            CodeHash = RandomNumberGenerator.GetBytes(32), GrantStatus = "USED", IssuedByUserId = parent.Id,
            ConsentReferenceId = Guid.NewGuid(), CreatedAtUtc = now, UsedAtUtc = now };
        db.TeacherGrants.Add(grant);
        QuestionnaireVersion Version(string role, string number, string state, string label, string schema = "forms-v2")
        {
            var definition = JsonSerializer.Serialize(new { schemaVersion = schema, title = label, respondentRole = role,
                questions = new[] { new { questionId = "q1", order = 1, text = label, type = "multiChoice", required = true,
                    options = new[] { new { value = "a", label = "Historical choice A" }, new { value = "b", label = "Historical choice B" } } } } });
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form.QuestionnaireId,
                RespondentRole = role, VersionNumber = number, VersionStatus = state, DefinitionSnapshot = definition,
                CreatedAtUtc = now, PublishedAtUtc = now };
            db.QuestionnaireVersions.Add(version);
            return version;
        }
        (Guid TaskId, Guid? ResponseId) TaskFor(QuestionnaireVersion version, uint round, bool submitted)
        {
            var teacher = version.RespondentRole == "TEACHER";
            var task = new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = caseId, QuestionnaireId = form.QuestionnaireId,
                QuestionnaireVersionId = version.QuestionnaireVersionId, RespondentRole = version.RespondentRole, AssignmentRound = round,
                TaskStatus = submitted ? "SUBMITTED" : "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now,
                SubmittedAtUtc = submitted ? now : null };
            db.QuestionnaireTasks.Add(task);
            if (!submitted) return (task.TaskId, null);
            if (teacher)
                db.TeacherGrantTasks.Add(new TeacherGrantTask { GrantId = grant.GrantId, TaskId = task.TaskId, CaseId = caseId, RespondentRole = "TEACHER" });
            var response = new QuestionnaireResponse { ResponseId = Guid.NewGuid(), TaskId = task.TaskId,
                QuestionnaireVersionId = version.QuestionnaireVersionId, RespondentName = "Synthetic respondent",
                FilledOn = DateOnly.FromDateTime(now), ParentAuthorUserId = teacher ? null : parent.Id,
                SubmittedByGrantId = teacher ? grant.GrantId : null, IdempotencyKey = Guid.NewGuid(),
                PayloadHash = RandomNumberGenerator.GetBytes(32), SubmittedAtUtc = now,
                AnswersJson = """[{"questionId":"q1","optionValue":"[\"b\",\"a\"]"}]""", Observation = observation };
            db.QuestionnaireResponses.Add(response);
            return (task.TaskId, response.ResponseId);
        }
        var old = Version("TEACHER", "v1", "RETIRED", historical);
        var latest = Version("TEACHER", "v2", "PUBLISHED", "Latest synthetic question");
        var teacherResult = TaskFor(old, 1, true);
        var pending = TaskFor(latest, 2, false);
        var unsupported = TaskFor(Version("TEACHER", "v0", "RETIRED", "Unsupported", "obsolete"), 3, true);
        var parentResult = TaskFor(Version("PARENT", "v1", "PUBLISHED", "Synthetic parent question"), 1, true);
        await db.SaveChangesAsync();

        async Task Grant(string name, params Role[] roles)
        {
            var permission = new Permission { Id = Guid.NewGuid(), Name = name };
            db.Permissions.Add(permission);
            db.RolePermissions.AddRange(roles.Select(role => new RolePermission { RoleId = role.Id, PermissionId = permission.Id }));
            await db.SaveChangesAsync();
        }
        async Task<JsonElement> Expect(HttpClient client, string path, int status, string label, string? code = null)
        {
            using var response = await client.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            var matches = (int)response.StatusCode == status && (code is null || body.Contains('"' + code + '"'));
            check(matches, $"{label}: expected {status}, got {(int)response.StatusCode}");
            if (!matches) throw new InvalidOperationException(label);
            return status == 200 ? JsonSerializer.Deserialize<JsonElement>(body) : default;
        }

        string Route(Guid task) => $"/api/cases/{caseId}/tasks/{task}";
        var teacherPath = Route(teacherResult.TaskId) + "/teacher-result";
        var parentPath = Route(parentResult.TaskId) + "/parent-result";
        var exportPath = Route(teacherResult.TaskId) + "/export.xlsx";
        await Expect(noSessionClient, teacherPath, 401, "anonymous teacher result");
        await Expect(managerClient, teacherPath, 403, "teacher result needs Permission");
        await Expect(managerClient, parentPath, 403, "parent result needs Permission");
        await Grant("questionnaire.result.read", managerRole, medicalRole);
        await Expect(managerClient, exportPath, 403, "result Permission alone cannot export", "FORBIDDEN");
        var result = await Expect(managerClient, teacherPath, 200, "authorized teacher result");
        check(result.GetProperty("questionnaireVersionId").GetGuid() == old.QuestionnaireVersionId &&
            result.GetProperty("versionNumber").GetString() == "v1" &&
            result.GetProperty("answers")[0].GetProperty("optionValue").GetString() == """["b","a"]""" &&
            result.GetProperty("observation").GetString() == observation, "historical version, raw answer and observation retained");
        var definition = await Expect(managerClient, teacherPath + "/definition", 200, "teacher historical definition");
        check(definition.GetProperty("questionnaireVersionId").GetGuid() == old.QuestionnaireVersionId &&
            definition.GetProperty("responseId").GetGuid() == teacherResult.ResponseId &&
            definition.GetProperty("definitionSnapshot").GetProperty("questions")[0].GetProperty("text").GetString() == historical,
            "historical snapshot returned instead of latest version");
        var parentDto = await Expect(managerClient, parentPath, 200, "existing parent result");
        check(parentDto.EnumerateObject().Count() == 6 && parentDto.GetProperty("responseId").GetGuid() == parentResult.ResponseId,
            "existing parent result DTO preserved");
        var parentDefinition = await Expect(managerClient, parentPath + "/definition", 200, "existing parent definition");
        check(parentDefinition.EnumerateObject().Count() == 5 && parentDefinition.GetProperty("responseId").GetGuid() == parentResult.ResponseId,
            "existing parent definition DTO preserved");
        await Expect(staffClient, teacherPath, 404, "medical staff without qualified assignment");
        await Expect(managerClient, Route(teacherResult.TaskId) + "/parent-result", 404, "teacher answers excluded from parent result");
        await Expect(managerClient, Route(pending.TaskId) + "/teacher-result", 404, "pending task has no result");
        await Expect(managerClient, $"/api/cases/{foreignId}/tasks/{teacherResult.TaskId}/teacher-result", 404, "foreign case result");
        noSessionClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            tokens.CreateParentOtpToken(parent.Id, parent.Username).AccessToken);
        await Expect(noSessionClient, teacherPath, 403, "parent cannot read medical teacher answers");
        await Expect(noSessionClient, teacherPath + "/definition", 403, "parent cannot read medical teacher definition");
        await Grant("form.export", managerRole, medicalRole);
        await db.RolePermissions.Where(p => p.RoleId == managerRole.Id &&
            p.Permission.Name == "questionnaire.result.read").ExecuteDeleteAsync();
        await Expect(managerClient, teacherPath, 403, "export Permission alone cannot read results");
        await Expect(noSessionClient, exportPath, 403, "parent cannot export teacher answers");
        await Expect(staffClient, exportPath, 404, "unqualified medical staff cannot export");
        await Expect(managerClient, $"/api/cases/{foreignId}/tasks/{teacherResult.TaskId}/export.xlsx", 404, "foreign case export", "TASK_NOT_FOUND");
        await Expect(managerClient, Route(pending.TaskId) + "/export.xlsx", 409, "pending export rejected", "TASK_NOT_SUBMITTED");
        await Expect(managerClient, Route(unsupported.TaskId) + "/export.xlsx", 422, "unsupported historical format rejected", "QUESTIONNAIRE_FORMAT_UNSUPPORTED");

        async Task Workbook(Guid taskId, string role, string writtenText)
        {
            using var download = await managerClient.GetAsync(Route(taskId) + "/export.xlsx?includeChildName=true");
            check(download.IsSuccessStatusCode, $"{role} XLSX downloaded; HTTP {(int)download.StatusCode}");
            if (!download.IsSuccessStatusCode) Console.WriteLine(await download.Content.ReadAsStringAsync());
            download.EnsureSuccessStatusCode();
            var disposition = download.Content.Headers.ContentDisposition;
            var name = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');
            check(download.Content.Headers.ContentType?.MediaType ==
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" &&
                disposition?.DispositionType == "attachment" && name?.StartsWith($"TRACK-API_SYNTH_RESULT_{role}_R1_vv1_") == true &&
                name.EndsWith(".xlsx", StringComparison.Ordinal),
                $"{role} attachment and existing filename rule");
            using var archive = new ZipArchive(new MemoryStream(await download.Content.ReadAsByteArrayAsync()));
            var entries = new List<string>();
            foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("xl/") && e.FullName.EndsWith(".xml")))
            {
                using var reader = new StreamReader(entry.Open());
                entries.Add(await reader.ReadToEndAsync());
            }
            var xml = string.Join("", entries);
            check(archive.GetEntry("xl/worksheets/sheet1.xml") is not null &&
                xml.Contains(writtenText) && xml.Contains("Historical choice A") && xml.Contains(observation) &&
                !xml.Contains(privateName) && !xml.Contains("Latest synthetic question"),
                $"{role} XLSX uses historical data and excludes child name even with query flag");
        }
        await Workbook(teacherResult.TaskId, "TEACHER", historical);
        await Workbook(parentResult.TaskId, "PARENT", "Synthetic parent question");
    }
}
