using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.EntityFrameworkCore;

internal static class MedicalDashboardApiChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient managerClient, HttpClient evaluator,
        HttpClient anonymous, Guid caseId, Guid foreignId, User manager, User staff, Role managerRole, Role medicalRole,
        Action<bool, string> check)
    {
        const string root = "/api/medical/dashboard";
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now,
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei")));
        var states = new[] { "NEW", "TO_CONTACT", "APPOINTED", "WAITING_FORM", "FORM_COMPLETED", "COMPLETED" };
        var cases = new[] { caseId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (var i = 1; i < states.Length; i++)
            db.Cases.Add(new CaseRecord { CaseId = cases[i], OrganizationId = manager.OrganizationId,
                CaseCode = $"DASH-{i}", ChildName = "Private synthetic name", CaseStatus = states[i], BirthDate = new(2022, 1, 1),
                Sex = "UNKNOWN", CreatedAtUtc = now, UpdatedAtUtc = now });

        var sharedId = Guid.NewGuid(); // Distinct source kinds can use the same UUID.
        FollowUpTask Follow(Guid id, Guid target, string status) => new()
        {
            FollowUpTaskId = id, CaseId = target, TaskName = "Private synthetic note", TaskType = "CONTACT",
            DueDate = today.AddDays(-1), Priority = "HIGH", Status = status, Revision = 1,
            CreatedAtUtc = now, UpdatedAtUtc = now, CreatedByUserId = manager.Id, UpdatedByUserId = manager.Id
        };
        Appointment Appointment(Guid id, Guid target, DateOnly when, string status) => new()
        {
            AppointmentId = id, CaseId = target, AssessmentDate = when, AssessmentTime = new(9, 30),
            AssessmentType = "INITIAL", Status = status, Revision = 1, CreatedByUserId = manager.Id,
            UpdatedByUserId = manager.Id, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        var visibleFollowUp = Follow(sharedId, caseId, "PENDING");
        var secondFollowUp = Follow(Guid.NewGuid(), caseId, "PENDING");
        db.AddRange(visibleFollowUp, secondFollowUp, Follow(Guid.NewGuid(), cases[1], "COMPLETED"),
            Follow(Guid.NewGuid(), cases[4], "CANCELLED"), Follow(Guid.NewGuid(), cases[5], "PENDING"),
            Follow(Guid.NewGuid(), foreignId, "PENDING"), Appointment(sharedId, caseId, today.AddDays(1), "SCHEDULED"),
            Appointment(Guid.NewGuid(), cases[2], today.AddDays(-1), "SCHEDULED"),
            Appointment(Guid.NewGuid(), cases[4], today.AddDays(1), "CANCELLED"));
        var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = "DASH_SYNTH",
            Title = "Synthetic questionnaire", CreatedAtUtc = now };
        var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form.QuestionnaireId,
            RespondentRole = "PARENT", VersionNumber = "1", VersionStatus = "PUBLISHED", DefinitionSnapshot = "{}",
            CreatedAtUtc = now };
        db.AddRange(form, version);
        QuestionnaireTask FormTask(Guid target, string status) => new() { TaskId = Guid.NewGuid(), CaseId = target,
            QuestionnaireId = form.QuestionnaireId, QuestionnaireVersionId = version.QuestionnaireVersionId,
            RespondentRole = "PARENT", AssignmentRound = 1, TaskStatus = status, CreatedAtUtc = now, UpdatedAtUtc = now,
            SubmittedAtUtc = status == "SUBMITTED" ? now : null };
        db.AddRange(FormTask(cases[3], "IN_PROGRESS"), FormTask(cases[4], "SUBMITTED"));
        var profile = new MedicalPersonnelQualification { UserId = staff.Id, OrganizationId = staff.OrganizationId,
            DisplayName = "Synthetic doctor", ProfessionalType = "DOCTOR", Specialty = "Synthetic", QualifiedEvaluator = true };
        db.Add(profile);
        await db.SaveChangesAsync();

        var write = new AssignmentScope(caseId, manager.OrganizationId, manager.Id);
        await using (var tx = (await new EfAssignmentStore(db).OpenAsync(write, default))!)
        {
            await tx.StageAsync(new(caseId, manager.OrganizationId, 1,
                [new(Guid.NewGuid(), caseId, manager.OrganizationId, staff.Id, manager.Id, now, 1)]), default);
            await tx.CommitAsync(default);
        }

        async Task<JsonElement> Get(HttpClient client, string path, int expected, string label)
        {
            using var response = await client.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            var passed = (int)response.StatusCode == expected;
            check(passed, $"{label}, HTTP {(int)response.StatusCode}");
            if (!passed) throw new InvalidOperationException($"Expected {expected}: {label}. {body}");
            if (expected != 200) return default;
            check(response.Headers.CacheControl?.NoStore == true, "dashboard response is no-store");
            return JsonSerializer.Deserialize<JsonElement>(body);
        }

        await Get(anonymous, root, 401, "anonymous denied");
        await Get(managerClient, root, 403, "independent dashboard Permission required");
        var permission = new Permission { Id = Guid.NewGuid(), Name = "case.dashboard.read" };
        db.Permissions.Add(permission);
        db.RolePermissions.AddRange(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id },
            new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
        await db.SaveChangesAsync();
        await Get(managerClient, root + "?orgId=" + manager.OrganizationId, 400, "explicit organization override denied");
        await Get(managerClient, root + "?userId=" + staff.Id, 400, "explicit user override denied");
        await Get(managerClient, root + "?filter=high", 400, "unsupported filter denied");
        await Get(managerClient, root + "?pageSize=21", 400, "page size bounded");
        await Get(managerClient, root + "?cursor=", 400, "empty cursor denied");

        static JsonElement Reminders(JsonElement value) => value.GetProperty("reminders");
        static JsonElement Summary(JsonElement value) => value.GetProperty("summary");
        static int Count(JsonElement value) => Reminders(value).GetProperty("totalCount").GetInt32();
        static JsonElement[] Items(JsonElement value) => Reminders(value).GetProperty("items").EnumerateArray().ToArray();
        static string Id(JsonElement item) => item.GetProperty("reminderId").GetString()!;
        static string Next(JsonElement value) => Reminders(value).GetProperty("nextCursor").GetString()!;
        static string Page(string cursor, string filter = "all", int size = 2) =>
            $"{root}?filter={filter}&pageSize={size}&cursor={Uri.EscapeDataString(cursor)}";
        void CheckSummary(JsonElement value, int total)
        {
            var summary = Summary(value);
            var counts = summary.GetProperty("byStatus").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetInt32());
            check(counts.Keys.ToHashSet().SetEquals(states) && counts.Values.Sum() == total &&
                summary.GetProperty("total").GetInt32() == total && counts.Values.All(x => x is 0 or 1) &&
                summary.GetProperty("snapshotId").GetString() == Reminders(value).GetProperty("snapshotId").GetString() &&
                summary.GetProperty("generatedAtUtc").GetString() == Reminders(value).GetProperty("generatedAtUtc").GetString(),
                "snapshot summary matches six scoped statuses");
        }
        var all = await Get(managerClient, root, 200, "manager entire authorized snapshot");
        CheckSummary(all, 6);
        var allIds = Items(all).Select(Id).ToArray();
        check(Count(all) == 5 && allIds.Distinct().Count() == 5 &&
            allIds.Contains($"APPOINTMENT:{sharedId:D}") && allIds.Contains($"FOLLOW_UP:{sharedId:D}") &&
            allIds.Contains($"FOLLOW_UP:{secondFollowUp.FollowUpTaskId:D}"),
            "source-kind and real ID prevent accidental merging");
        check(Items(all).All(r => r.GetProperty("caseId").GetGuid() != foreignId &&
            r.GetProperty("displayName").GetString() == "P" + new string('○', "Private synthetic name".Length - 2) + "e" &&
            r.GetProperty("casePriority").GetString() == "NORMAL") &&
            !all.GetRawText().Contains("Private synthetic"), "foreign records, sensitive names and private notes excluded");
        foreach (var (filter, count) in new[] { ("pending-contact", 3), ("in-progress", 1), ("completed", 1) })
        {
            var filtered = await Get(managerClient, root + "?filter=" + filter, 200, "filter " + filter);
            CheckSummary(filtered, 6);
            check(Count(filtered) == count, "filter only changes reminder count");
        }

        var first = await Get(managerClient, root + "?pageSize=2", 200, "first page");
        var next = Next(first);
        await Get(managerClient, Page(next, filter: "in-progress"), 400, "cursor bound to filter");
        await Get(managerClient, Page(next, size: 1), 400, "cursor bound to page size");
        await Get(managerClient, Page((next[0] == 'X' ? "Y" : "X") + next[1..]), 400, "tampered cursor denied");
        await Get(evaluator, Page(next), 400, "cursor bound to staff actor");
        var second = await Get(managerClient, Page(next), 200, "second page");
        var third = await Get(managerClient, Page(Next(second)), 200, "third page");
        check(Count(second) == 5 && Count(third) == 5 &&
            Items(first).Concat(Items(second)).Concat(Items(third)).Select(Id).SequenceEqual(allIds) &&
            Summary(second).GetRawText() == Summary(first).GetRawText() &&
            Summary(third).GetRawText() == Summary(first).GetRawText() &&
            Reminders(third).GetProperty("nextCursor").ValueKind == JsonValueKind.Null,
            "pagination keeps stable content, totals and identity without duplicates");

        var restricted = await Get(evaluator, root + "?pageSize=2", 200, "assigned qualified evaluator only");
        CheckSummary(restricted, 1);
        check(Count(restricted) == 3 && Items(restricted).All(r => r.GetProperty("caseId").GetGuid() == caseId),
            "evaluator reminders follow the scoped assignments");
        profile.QualifiedEvaluator = false;
        await db.SaveChangesAsync();
        await Get(evaluator, Page(Next(restricted)), 409, "scope change expires saved cursor");
        var none = await Get(evaluator, root, 200, "unqualified evaluator gets empty snapshot");
        CheckSummary(none, 0);
        check(Count(none) == 0, "qualification withdrawal removes all reminders");
        visibleFollowUp.Status = "COMPLETED";
        await db.SaveChangesAsync();
        await Get(managerClient, Page(next), 409, "reminder change expires saved cursor");
    }
}
