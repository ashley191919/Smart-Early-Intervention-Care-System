using System.Net;
using System.Net.Http.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

internal static class GuardianDirectoryAccessChecks
{
    public static async Task RunAsync(ApplicationDbContext db, CaseGuardianService service, HttpClient client,
        CaseActor staff, CaseActor outsider, Action<bool, string> check)
    {
        var local = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = staff.OrganizationId,
            DisplayName = "合成清單聯絡人", Phone = "0980000040", Revision = 3 };
        var foreign = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = outsider.OrganizationId,
            DisplayName = "外院合成清單聯絡人", Phone = "0980000041" };
        db.Guardians.AddRange(local, foreign);
        await db.SaveChangesAsync();
        var rows = await service.ContactListAsync(staff, 1, 100);
        check(rows.Any(g => g.GuardianId == local.GuardianId && g.Revision == 3) &&
            rows.All(g => g.GuardianId != foreign.GuardianId), "case-manager contact directory stays organization scoped");
        foreach (var role in new[] { "ADMIN", "MEDICAL_STAFF", "PARENT", "TEACHER", "UNKNOWN" })
        {
            try { await service.ContactListAsync(staff with { Role = role }, 1, 100); throw new Exception("Unexpected contact access"); }
            catch (CaseAccessException error) { check(error.Status == 403 && error.Code == "FORBIDDEN", "directory service rejects " + role); }
        }
        void As(Guid? userId)
        {
            client.DefaultRequestHeaders.Remove("X-Test-User");
            if (userId is not null) client.DefaultRequestHeaders.Add("X-Test-User", userId.ToString());
        }
        As(staff.UserId);
        using (var allowed = await client.GetAsync("/api/guardians?page=1&pageSize=100"))
        {
            var directory = await allowed.Content.ReadFromJsonAsync<ParentProfileDto[]>() ?? throw new Exception("Missing directory array");
            check(allowed.StatusCode == HttpStatusCode.OK && directory.Any(g => g.GuardianId == local.GuardianId) &&
                directory.All(g => g.GuardianId != foreign.GuardianId), "HTTP directory allows database CASE_MANAGER and excludes foreign contacts");
        }
        foreach (var role in new[] { "ADMIN", "MEDICAL_STAFF", "PARENT", "TEACHER" })
        {
            var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
            // No parent Email proof: role rejection must not load parent-only identity fields.
            var user = new User { Id = Guid.NewGuid(), RoleId = roleId, OrganizationId = staff.OrganizationId,
                Username = "directory-" + Guid.NewGuid().ToString("N"), PasswordHash = "test-only-not-a-password" };
            db.Users.Add(user); await db.SaveChangesAsync();
            As(user.Id);
            using var denied = await client.GetAsync("/api/guardians?page=1&pageSize=100");
            var body = await denied.Content.ReadAsStringAsync();
            check(denied.StatusCode == HttpStatusCode.Forbidden && body.Contains("\"FORBIDDEN\""),
                "HTTP organization-wide directory rejects database " + role);
            check(!body.Contains(local.GuardianId.ToString()) && !body.Contains(local.Phone) && !body.Contains("guardianId"),
                "HTTP denied directory reveals no contact metadata for " + role);
        }
        As(outsider.UserId);
        using (var allowed = await client.GetAsync("/api/guardians?page=1&pageSize=100"))
        {
            var directory = await allowed.Content.ReadFromJsonAsync<ParentProfileDto[]>() ?? throw new Exception("Missing directory array");
            check(allowed.StatusCode == HttpStatusCode.OK && directory.Any(g => g.GuardianId == foreign.GuardianId) &&
                directory.All(g => g.GuardianId != local.GuardianId), "foreign case manager sees only its own directory");
        }
        As(null);
        check((await client.GetAsync("/api/guardians")).StatusCode == HttpStatusCode.Unauthorized, "HTTP anonymous directory request is 401");
        As(Guid.NewGuid());
        using (var absent = await client.GetAsync("/api/guardians"))
            check(absent.StatusCode == HttpStatusCode.Unauthorized && (await absent.Content.ReadAsStringAsync()).Contains("UNAUTHENTICATED"),
                "HTTP nonexistent account cannot read directory");
        await db.Users.Where(u => u.Id == staff.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "DISABLED"));
        try
        {
            As(staff.UserId);
            using var disabled = await client.GetAsync("/api/guardians");
            check(disabled.StatusCode == HttpStatusCode.Unauthorized &&
                (await disabled.Content.ReadAsStringAsync()).Contains("UNAUTHENTICATED"), "HTTP disabled case manager is 401");
        }
        finally { await db.Users.Where(u => u.Id == staff.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "ACTIVE")); }
        As(staff.UserId);
        check((await client.GetAsync("/api/guardians?page=0")).StatusCode == HttpStatusCode.BadRequest,
            "allowed directory still validates pagination");
    }
}
