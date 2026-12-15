using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.EntityFrameworkCore;

internal static class MedicalCaseReadScopeChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient managerClient, HttpClient medicalClient,
        Guid caseId, Guid foreignCaseId, User manager, User staff, Role managerRole, Role medicalRole, Action<bool, string> check)
    {
        var another = new CaseRecord { CaseId = Guid.NewGuid(), CaseCode = "TRACK-UNASSIGNED",
            OrganizationId = manager.OrganizationId, ChildName = "Synthetic unassigned", Sex = "UNKNOWN",
            CaseStatus = "NEW", BirthDate = new(2022, 1, 1), CreatedAtUtc = DateTime.UtcNow.AddDays(1),
            UpdatedAtUtc = DateTime.UtcNow };
        db.Cases.Add(another);
        var now = DateTime.UtcNow;
        var profile = new MedicalPersonnelQualification { UserId = staff.Id, OrganizationId = staff.OrganizationId,
            DisplayName = "Synthetic therapist", ProfessionalType = "THERAPIST", Specialty = "Synthetic",
            QualifiedEvaluator = true };
        db.Add(profile);
        var guardian = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = manager.OrganizationId,
            DisplayName = "Synthetic guardian", Phone = "0900000001", Email = "sample.guardian@example.invalid",
            CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Guardians.Add(guardian);
        db.CaseGuardians.Add(new CaseGuardian { CaseId = caseId, GuardianId = guardian.GuardianId,
            Relationship = "GUARDIAN", IsPrimaryContact = true, CreatedAtUtc = now });
        await db.SaveChangesAsync();

        var store = new EfAssignmentStore(db);
        var scope = new AssignmentScope(caseId, manager.OrganizationId, manager.Id);
        var row = new AssignmentRecord(Guid.NewGuid(), caseId, manager.OrganizationId, staff.Id, manager.Id,
            now.AddTicks(-(now.Ticks % 10)), 1);
        var assigned = new AssignmentSnapshot(caseId, manager.OrganizationId, 1, [row]);
        async Task Write(AssignmentSnapshot snapshot)
        {
            await using var tx = await store.OpenAsync(scope, default) ?? throw new InvalidOperationException("Missing fixture case");
            await tx.StageAsync(snapshot, default);
            await tx.CommitAsync(default);
        }
        await Write(assigned);

        async Task Grant(string code)
        {
            var permission = new Permission { Id = Guid.NewGuid(), Name = code };
            db.Permissions.Add(permission);
            db.RolePermissions.AddRange(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id },
                new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
            await db.SaveChangesAsync();
        }

        async Task<JsonElement> Get(HttpClient client, string route, int expected, string label)
        {
            using var response = await client.GetAsync(route);
            var json = await response.Content.ReadAsStringAsync();
            var passed = (int)response.StatusCode == expected;
            check(passed, $"{label}, HTTP {(int)response.StatusCode}");
            if (!passed) throw new InvalidOperationException($"Expected {expected}: {label}. {json}");
            return expected == 200 ? JsonSerializer.Deserialize<JsonElement>(json) : default;
        }
        string Case(Guid id) => $"/api/cases/{id}";
        var current = Case(caseId);
        await Get(managerClient, "/api/cases", 403, "list requires case.read");
        await Get(managerClient, current, 403, "detail requires case.read");
        await Get(managerClient, "/api/guardians", 403, "guardian directory requires case.read");
        await Grant("case.read");
        var all = await Get(managerClient, "/api/cases", 200, "manager list");
        check(all.EnumerateArray().Select(c => c.GetProperty("caseId").GetGuid()).ToHashSet().SetEquals([caseId, another.CaseId]),
            "manager list contains exactly the same-tenant cases");
        await Get(managerClient, Case(another.CaseId), 200, "manager can view unassigned same-tenant detail");
        await Get(managerClient, Case(foreignCaseId), 404, "manager foreign case concealed");
        var directory = await Get(managerClient, "/api/guardians", 200, "manager case.read permits existing tenant contact directory");
        check(directory.EnumerateArray().Single().GetProperty("email").GetString() == "s***@example.invalid",
            "ordinary guardian directory returns only partial email mask");
        await Get(medicalClient, "/api/guardians", 403, "medical staff cannot list tenant-wide contacts");
        var firstPage = await Get(medicalClient, "/api/cases?page=1&pageSize=1", 200, "qualified evaluator first page");
        var secondPage = await Get(medicalClient, "/api/cases?page=2&pageSize=1", 200, "qualified evaluator second page");
        check(firstPage.EnumerateArray().Single().GetProperty("caseId").GetGuid() == caseId &&
            secondPage.GetArrayLength() == 0, "effective assignment is applied before pagination");
        var detail = await Get(medicalClient, current, 200, "qualified evaluator assigned case detail");
        check(detail.GetProperty("primaryContact").GetProperty("guardianId").GetGuid() == guardian.GuardianId,
            "case detail retains scoped primary Guardian DTO");
        check(detail.GetProperty("primaryContact").GetProperty("email").GetString() == "s***@example.invalid",
            "ordinary case detail returns only partial guardian email mask");
        await Get(medicalClient, Case(another.CaseId), 404, "unassigned direct case ID concealed");
        await Get(medicalClient, Case(foreignCaseId), 404, "foreign direct case ID concealed");
        await Get(medicalClient, current + "/tasks", 403, "case.read does not confer task access");
        await Get(medicalClient, current + "/tasks/completion", 403, "completion needs task.read");
        await Grant("questionnaire.task.read");
        foreach (var suffix in new[] { "/tasks", "/tasks/completion" })
        {
            await Get(managerClient, current + suffix, 200, "manager authorized" + suffix);
            await Get(medicalClient, current + suffix, 200, "evaluator authorized" + suffix);
            await Get(medicalClient, Case(another.CaseId) + suffix, 404, "unassigned denied" + suffix);
            await Get(managerClient, Case(foreignCaseId) + suffix, 404, "foreign denied" + suffix);
        }

        profile.QualifiedEvaluator = false;
        await db.SaveChangesAsync();
        var disabled = await Get(medicalClient, "/api/cases", 200, "inactive qualification list");
        check(disabled.GetArrayLength() == 0, "inactive qualification returns no cases");
        await Get(medicalClient, current, 404, "inactive qualification denies detail");
        await Get(medicalClient, current + "/tasks/completion", 404, "inactive qualification denies completion");
        profile.QualifiedEvaluator = true;
        await db.SaveChangesAsync();
        await Write(assigned with { Revision = 2, History = [row with { RevokedByUserId = manager.Id,
            RevokedAtUtc = row.AssignedAtUtc.AddSeconds(1), RevokedRevision = 2 }] });
        var revoked = await Get(medicalClient, "/api/cases", 200, "revoked assignment list");
        check(revoked.GetArrayLength() == 0, "revoked assignment returns no cases");
        await Get(medicalClient, current, 404, "revoked assignment denies detail");
        await Get(medicalClient, current + "/tasks", 404, "revoked assignment denies task list");
        await Get(medicalClient, current + "/tasks/completion", 404, "revoked assignment denies completion");
    }
}
