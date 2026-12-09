using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.EntityFrameworkCore;

internal static class MedicalCaseSearchChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient managerClient, HttpClient evaluatorClient,
        Guid caseId, Guid foreignId, User manager, User staff, Role managerRole, Role medicalRole, Action<bool, string> check)
    {
        var origin = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
        var existing = await db.Cases.SingleAsync(c => c.CaseId == caseId);
        existing.ChildName = "蘇隱字芳";
        existing.CreatedAtUtc = existing.UpdatedAtUtc = origin;
        var foreign = await db.Cases.SingleAsync(c => c.CaseId == foreignId);
        foreign.ChildName = "蘇隱字芳";
        var fixtures = new[] { "TO_CONTACT", "APPOINTED", "WAITING_FORM", "FORM_COMPLETED", "COMPLETED" }
            .Select((status, index) => new CaseRecord
            {
                CaseId = Guid.Parse($"20000000-0000-4000-8000-{index + 1:D12}"),
                CaseCode = $"TRACK-FIX-{index}", OrganizationId = manager.OrganizationId,
                ChildName = index == 0 ? "蘇乙丙芳" : "Synthetic child", CaseStatus = status,
                BirthDate = new DateOnly(2022, 1, 1), Sex = "UNKNOWN",
                CreatedAtUtc = origin.AddDays(index + 1), UpdatedAtUtc = origin.AddDays(1)
            }).ToArray();
        db.Cases.AddRange(fixtures);
        db.Add(new MedicalPersonnelQualification { UserId = staff.Id, OrganizationId = staff.OrganizationId,
            ProfessionalType = "THERAPIST", QualifiedEvaluator = true, DisplayName = "Synthetic evaluator", Specialty = "Synthetic" });
        await db.SaveChangesAsync();

        var assignment = new AssignmentRecord(Guid.NewGuid(), caseId, manager.OrganizationId, staff.Id, manager.Id, origin, 1);
        await using (var tx = await new EfAssignmentStore(db).OpenAsync(
            new AssignmentScope(caseId, manager.OrganizationId, manager.Id), default) ?? throw new InvalidOperationException("Missing case"))
        {
            await tx.StageAsync(new AssignmentSnapshot(caseId, manager.OrganizationId, 1, [assignment]), default);
            await tx.CommitAsync(default);
        }

        async Task<JsonElement> Get(HttpClient client, string route, int expected = 200)
        {
            using var response = await client.GetAsync(route);
            var body = await response.Content.ReadAsStringAsync();
            if ((int)response.StatusCode != expected) throw new InvalidOperationException($"{route} returned {(int)response.StatusCode}: {body}");
            return JsonSerializer.Deserialize<JsonElement>(body);
        }
        async Task<CaseSearchPage> Search(HttpClient client, string parameters = "") =>
            (await Get(client, "/api/cases/search" + parameters)).Deserialize<CaseSearchPage>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        await Get(managerClient, "/api/cases/search", 403);
        check(true, "case search requires case.read");
        var permission = new Permission { Id = Guid.NewGuid(), Name = "case.read" };
        db.Permissions.Add(permission);
        db.RolePermissions.AddRange(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id },
            new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
        await db.SaveChangesAsync();

        var legacyPage = await Get(managerClient, "/api/cases?pageSize=1");
        var legacyOld = await Get(managerClient, "/api/cases?page=6&pageSize=1");
        check(legacyPage.ValueKind == JsonValueKind.Array &&
            legacyPage[0].GetProperty("caseId").GetGuid() == fixtures[^1].CaseId &&
            legacyOld[0].GetProperty("caseId").GetGuid() == caseId, "legacy route retains array DTO and original pagination");
        var across = await Search(managerClient, "?search=%20track-api%20&pageSize=1");
        check(across.TotalCount == 1 && across.Items.Single().CaseId == caseId && across.Page == 1 && across.PageSize == 1,
            "contains search precedes paging and trims case-insensitively");
        var masked = await Search(managerClient, "?search=" + Uri.EscapeDataString("蘇○○芳"));
        var hidden = await Search(managerClient, "?search=" + Uri.EscapeDataString("隱字"));
        check(masked.TotalCount == 2 && masked.Items.Any(x => x.CaseId == caseId) &&
            hidden.TotalCount == 0 && hidden.Items.Count == 0, "name search follows displayed mask and hides interior characters");
        foreach (var (filter, statuses) in new (string, string[])[]
                 {
                     ("all", ["NEW", "TO_CONTACT", "APPOINTED", "WAITING_FORM", "FORM_COMPLETED", "COMPLETED"]),
                     ("pending-contact", ["NEW", "TO_CONTACT"]),
                     ("in-progress", ["APPOINTED", "WAITING_FORM", "FORM_COMPLETED"]),
                     ("completed", ["COMPLETED"])
                 })
        {
            var result = await Search(managerClient, "?filter=" + filter);
            check(result.TotalCount == statuses.Length && result.Items.Select(c => c.CaseStatus).ToHashSet().SetEquals(statuses),
                "Dashboard status group " + filter);
        }
        var first = await Search(managerClient, "?pageSize=1");
        var second = await Search(managerClient, "?page=2&pageSize=1");
        var beyond = await Search(managerClient, "?page=7&pageSize=1");
        check(first.TotalCount == 6 && second.TotalCount == 6 && beyond.TotalCount == 6 &&
            first.Items.Single().CaseId == fixtures[0].CaseId && second.Items.Single().CaseId == fixtures[1].CaseId &&
            second.Page == 2 && second.PageSize == 1 && beyond.Items.Count == 0,
            "stable update order and total are independent of page size and range");
        var scoped = await Search(evaluatorClient, "?search=TRACK&pageSize=1");
        var unassigned = await Search(evaluatorClient, "?search=TRACK-FIX");
        var outOfTenant = await Search(managerClient, "?search=TRACK-OTHER");
        check(scoped.TotalCount == 1 && scoped.Items.Single().CaseId == caseId &&
            unassigned.TotalCount == 0 && outOfTenant.TotalCount == 0, "foreign and unassigned results do not contribute to count");
        foreach (var invalid in new[] { "filter=bad", "filter=", "page=0", "page=100001", "pageSize=101", "page=abc" })
            await Get(managerClient, "/api/cases/search?" + invalid, 400);
        check(true, "unsupported filter, invalid numbers and out-of-bounds pages return 400");
    }
}
