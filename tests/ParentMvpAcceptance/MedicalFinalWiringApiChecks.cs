using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using Microsoft.EntityFrameworkCore;

internal static class MedicalFinalWiringApiChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient manager, HttpClient medical, HttpClient anonymous,
        Guid caseId, Guid foreignId, User actor, Role managerRole, Role medicalRole,
        string managerCsrf, string medicalCsrf, Action<bool, string> check)
    {
        var root = $"/api/cases/{caseId}";
        var now = DateTime.UtcNow;
        QuestionnaireVersion Version(string code)
        {
            var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = code, Title = "Synthetic",
                CreatedAtUtc = now };
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form.QuestionnaireId,
                RespondentRole = "PARENT", VersionNumber = "1", VersionStatus = "PUBLISHED", CreatedAtUtc = now, PublishedAtUtc = now,
                DefinitionSnapshot = """{"title":"Synthetic","questions":[{"questionId":"q1","text":"Synthetic","type":"singleChoice","required":true,"options":[{"value":"yes","label":"Yes"}]}]}""" };
            db.AddRange(form, version);
            return version;
        }
        var form = Version("WIRE_API");
        var extra = Version("WIRE_API_EXTRA");
        await db.SaveChangesAsync();
        object Assign(Guid version, int round) => new { questionnaireVersionId = version, respondentRole = "PARENT",
            assignmentRound = round, isRequired = true };
        const string reason = "Synthetic cancellation";
        object Cancel() => new { reason };
        async Task<JsonElement> Post(HttpClient client, string path, object input, string? csrf, int expected, string label,
            string? code = null)
        {
            using var response = await MedicalEntryChecks.SendAsync(client, HttpMethod.Post, path, input,
                StaffAcceptanceChecks.Origin, csrf);
            var body = await response.Content.ReadAsStringAsync();
            var passed = (int)response.StatusCode == expected && (code is null || body.Contains('"' + code + '"'));
            check(passed, $"{label}: HTTP {(int)response.StatusCode}");
            if (!passed) throw new InvalidOperationException($"Expected {expected}: {label}. {body}");
            return expected < 300 ? JsonSerializer.Deserialize<JsonElement>(body) : default;
        }

        await Post(anonymous, root + "/tasks", Assign(form.QuestionnaireVersionId, 1), null, 401, "anonymous assignment denied");
        await Post(manager, root + "/tasks", Assign(form.QuestionnaireVersionId, 1), managerCsrf, 403, "manager needs form.assign");
        check(!await db.QuestionnaireTasks.AnyAsync(), "denials create no tasks");
        var permission = new Permission { Id = Guid.NewGuid(), Name = "form.assign" };
        db.Permissions.Add(permission);
        db.RolePermissions.AddRange(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id },
            new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
        await db.SaveChangesAsync();
        await Post(medical, root + "/tasks", Assign(form.QuestionnaireVersionId, 1), medicalCsrf, 404, "medical role cannot assign");
        await Post(manager, $"/api/cases/{foreignId}/tasks", Assign(form.QuestionnaireVersionId, 1), managerCsrf, 404, "foreign assignment denied");
        await Post(manager, root + "/tasks", Assign(form.QuestionnaireVersionId, 1), null, 403, "assignment enforces CSRF");
        await Post(manager, root + "/tasks", Assign(form.QuestionnaireVersionId, 2), managerCsrf, 409, "cannot assign another round", "ROUND_NOT_CURRENT");
        async Task<Guid> Create(Guid version, int round) =>
            (await Post(manager, root + "/tasks", Assign(version, round), managerCsrf, 201, "managed assignment"))
                .GetProperty("taskId").GetGuid();
        var historical = await Create(form.QuestionnaireVersionId, 1);
        await Post(manager, root + "/assessment-round/next", new { expectedRevision = 0 }, managerCsrf, 200, "open second round");
        var pending = await Create(form.QuestionnaireVersionId, 2);
        var submitted = await Create(extra.QuestionnaireVersionId, 2);
        await db.QuestionnaireTasks.Where(t => t.TaskId == submitted).ExecuteUpdateAsync(set =>
            set.SetProperty(t => t.TaskStatus, "SUBMITTED").SetProperty(t => t.SubmittedAtUtc, now));
        string CancelRoute(Guid id) => $"{root}/tasks/{id}/cancel";
        await Post(manager, CancelRoute(historical), Cancel(), managerCsrf, 409, "historical task cannot be cancelled", "ROUND_NOT_CURRENT");
        await Post(manager, CancelRoute(submitted), Cancel(), managerCsrf, 409, "submitted task cannot be cancelled", "TASK_NOT_CANCELLABLE");
        await Post(manager, root + "/assessment-round/confirm", new { expectedRevision = 1 }, managerCsrf, 200, "confirm second round");
        await Post(manager, CancelRoute(pending), Cancel(), managerCsrf, 409, "confirmed round must be reopened", "ROUND_ASSIGNMENT_CLOSED");
        await Post(manager, root + "/assessment-round/reopen", new { expectedRevision = 2 }, managerCsrf, 200, "reopen second round");

        // Release both requests independently; the Case row lock decides the legal ordering.
        var confirmTask = MedicalEntryChecks.SendAsync(manager, HttpMethod.Post, root + "/assessment-round/confirm",
            new { expectedRevision = 3 }, StaffAcceptanceChecks.Origin, managerCsrf);
        var cancelTask = MedicalEntryChecks.SendAsync(manager, HttpMethod.Post, CancelRoute(pending),
            Cancel(), StaffAcceptanceChecks.Origin, managerCsrf);
        using var confirmation = await confirmTask;
        using var cancellation = await cancelTask;
        var cancellationBody = await cancellation.Content.ReadAsStringAsync();
        var cancelled = (int)cancellation.StatusCode == 200;
        check((int)confirmation.StatusCode == 200 && (cancelled ||
            (int)cancellation.StatusCode == 409 && cancellationBody.Contains("ROUND_ASSIGNMENT_CLOSED")),
            "concurrent confirmation and cancellation serialize");
        var record = await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == pending);
        check(cancelled ? record.TaskStatus == "CANCELLED" && record.CancelledByUserId == actor.Id &&
            record.CancellationReason == reason && record.CancelledAtUtc.HasValue : record.TaskStatus == "PENDING",
            "concurrent result matches preserved cancellation audit");
        if (!cancelled)
        {
            await Post(manager, root + "/assessment-round/reopen", new { expectedRevision = 4 }, managerCsrf, 200, "reopen after winning confirmation");
            var result = await Post(manager, CancelRoute(pending), Cancel(), managerCsrf, 200, "cancel while reopened");
            check(result.GetProperty("cancelledByUserId").GetGuid() == actor.Id &&
                result.GetProperty("cancellationReason").GetString() == reason, "cancellation response retains audit");
        }
        else check(JsonDocument.Parse(cancellationBody).RootElement.GetProperty("cancelledByUserId").GetGuid() == actor.Id,
            "cancellation response retains audit");

        foreach (var status in new[] { "FORM_COMPLETED", "COMPLETED" })
        {
            await db.Cases.Where(c => c.CaseId == caseId).ExecuteUpdateAsync(set => set.SetProperty(c => c.CaseStatus, status));
            await Post(manager, CancelRoute(submitted), Cancel(), managerCsrf, 409, $"terminal case {status} rejects cancellation", "ROUND_STATUS_LOCKED");
        }
        check(await db.QuestionnaireTasks.AsNoTracking().CountAsync() == 3 &&
            await db.QuestionnaireTasks.AsNoTracking().AnyAsync(t => t.TaskId == historical && t.TaskStatus == "PENDING"),
            "rejected HTTP calls create no extra tasks and preserve historical rows");
    }
}
