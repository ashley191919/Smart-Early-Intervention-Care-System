using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using Microsoft.EntityFrameworkCore;

internal static class AssignmentQualificationApiChecks
{
    internal static async Task RunAsync(ApplicationDbContext db, HttpClient managerClient, HttpClient medicalClient,
        HttpClient anonymous, Guid caseId, Guid foreignCaseId, User manager, User doctor, Role managerRole,
        Role medicalRole, string managerCsrf, string medicalCsrf, IServiceProvider services, Action<bool, string> check)
    {
        var path = $"/api/cases/{caseId}/assessment-assignments";
        var foreignPath = $"/api/cases/{foreignCaseId}/assessment-assignments";
        var contacts = $"/api/cases/{caseId}/contact-records";
        async Task<JsonElement> Expect(HttpClient client, HttpMethod method, string uri, int expected,
            string label, object? body = null, string? csrf = null, string? code = null)
        {
            using var response = await MedicalEntryChecks.SendAsync(client, method, uri, body,
                StaffAcceptanceChecks.Origin, csrf);
            var json = await response.Content.ReadAsStringAsync();
            var passed = (int)response.StatusCode == expected && (code is null || json.Contains('"' + code + '"'));
            check(passed, $"{label}, HTTP {(int)response.StatusCode}");
            if (!passed) throw new InvalidOperationException($"Expected {expected}: {label}. {json}");
            return expected == 200 ? JsonSerializer.Deserialize<JsonElement>(json) : default;
        }

        async Task Grant(string code, params Role[] roles)
        {
            var permission = new Permission { Id = Guid.NewGuid(), Name = code };
            db.Permissions.Add(permission);
            db.RolePermissions.AddRange(roles.Select(r => new RolePermission { RoleId = r.Id, PermissionId = permission.Id }));
            await db.SaveChangesAsync();
        }

        await Expect(anonymous, HttpMethod.Get, path, 401, "anonymous denied");
        await Expect(managerClient, HttpMethod.Get, path, 403, "manager needs assignment read Permission");
        await Grant("case.assignment.read", managerRole, medicalRole);
        await Expect(medicalClient, HttpMethod.Get, path, 403, "medical role cannot manage assignment scopes");
        await Expect(managerClient, HttpMethod.Get, foreignPath, 404, "cross-organization assignment denied", code: "CASE_NOT_FOUND");
        await Expect(managerClient, HttpMethod.Put, path, 403, "read Permission does not confer manage",
            new { evaluatorUserIds = Array.Empty<Guid>(), expectedRevision = 0 }, managerCsrf);
        await Grant("case.assignment.manage", managerRole);
        await Grant("case.contact_record.read", managerRole, medicalRole);
        await Grant("case.contact_record.create", medicalRole); // Even an accidental grant cannot expand write scope.
        var empty = await Expect(managerClient, HttpMethod.Get, path + "/candidates", 200, "empty qualification directory");
        check(empty.GetArrayLength() == 0, "existing MEDICAL_STAFF is not automatically an evaluator");

        var foreignOrg = await db.Cases.Where(c => c.CaseId == foreignCaseId).Select(c => c.OrganizationId).SingleAsync();
        var now = DateTime.UtcNow;
        User Staff(string username, Guid org, string status = "ACTIVE") => new() { Id = Guid.NewGuid(), RoleId = medicalRole.Id,
            OrganizationId = org, Username = username, Status = status, PasswordHash = "synthetic",
            CreatedAtUtc = now, UpdatedAtUtc = now };
        var therapist = Staff("synth-therapist", manager.OrganizationId);
        var foreign = Staff("synth-foreign", foreignOrg!.Value);
        var inactive = Staff("synth-inactive", manager.OrganizationId, "DISABLED");
        var unqualified = Staff("synth-unqualified", manager.OrganizationId);
        db.Users.AddRange(therapist, foreign, inactive, unqualified);
        MedicalPersonnelQualification Profile(User user, string type, bool qualified = true) => new()
        {
            UserId = user.Id, OrganizationId = user.OrganizationId, DisplayName = user.Username,
            ProfessionalType = type, Specialty = "Synthetic specialty", QualifiedEvaluator = qualified
        };
        var doctorProfile = Profile(doctor, "DOCTOR");
        db.AddRange(doctorProfile, Profile(therapist, "THERAPIST"), Profile(foreign, "DOCTOR"),
            Profile(inactive, "THERAPIST"), Profile(unqualified, "DOCTOR", false));
        await db.SaveChangesAsync();

        var candidates = await Expect(managerClient, HttpMethod.Get, path + "/candidates", 200, "qualified same-tenant candidates");
        check(candidates.EnumerateArray().Select(x => x.GetProperty("professionalType").GetString()).ToHashSet()
            .SetEquals(["DOCTOR", "THERAPIST"]) && candidates.GetArrayLength() == 2 &&
            candidates.EnumerateArray().All(x => x.GetProperty("specialty").GetString() == "Synthetic specialty"),
            "candidate categories and specialties come from persisted trusted profiles");

        // Verify the effective Directory inside the same transaction type used by writes.
        await using (var scope = services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var tx = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            var directory = scope.ServiceProvider.GetRequiredService<IAssignmentPersonnelDirectory>();
            var entry = (await directory.FindAsync([doctor.Id], default)).Single();
            check(entry.UserId == doctor.Id && entry.QualifiedEvaluator, "transactional Directory resolves live qualification");
        }

        object Replace(Guid[] people, uint revision) => new { evaluatorUserIds = people, expectedRevision = revision };
        foreach (var invalid in new[] { foreign, inactive, unqualified })
            await Expect(managerClient, HttpMethod.Put, path, 400, "reject foreign/inactive/unqualified evaluator",
                Replace([invalid.Id], 0), managerCsrf, "INVALID_EVALUATOR");
        await Expect(medicalClient, HttpMethod.Get, contacts, 404, "qualified evaluator without assignment still denied");
        var set = await Expect(managerClient, HttpMethod.Put, path, 200, "assign doctor and therapist",
            Replace([doctor.Id, therapist.Id], 0), managerCsrf);
        check(set.GetProperty("revision").GetUInt32() == 1 && set.GetProperty("current").GetArrayLength() == 2,
            "multiple current assignments persisted at revision one");
        var assignmentId = set.GetProperty("current").EnumerateArray()
            .Single(row => row.GetProperty("evaluatorUserId").GetGuid() == doctor.Id).GetProperty("assignmentId").GetGuid();
        await Expect(managerClient, HttpMethod.Put, path, 409, "stale assignment revision",
            Replace([], 0), managerCsrf, "REVISION_CONFLICT");
        await Expect(medicalClient, HttpMethod.Get, contacts, 200, "qualified and assigned doctor may read Tracking");
        await Expect(medicalClient, HttpMethod.Get, $"/api/cases/{foreignCaseId}/contact-records", 404,
            "assigned doctor may not read another tenant");
        await Expect(medicalClient, HttpMethod.Post, contacts, 404, "assigned doctor cannot write Tracking",
            new { contactDate = "2026-12-01", contactTime = "09:15", contactMethod = "PHONE",
                contactTarget = "PRIMARY_CONTACT", contactResult = "NEEDS_FOLLOW_UP", note = "Synthetic" }, medicalCsrf);

        doctorProfile.QualifiedEvaluator = false;
        await db.SaveChangesAsync();
        await Expect(medicalClient, HttpMethod.Get, contacts, 404, "loss of qualification removes access before revocation");
        doctorProfile.QualifiedEvaluator = true;
        await db.SaveChangesAsync();
        await Expect(medicalClient, HttpMethod.Get, contacts, 200, "restored qualification with active assignment");
        await Expect(managerClient, HttpMethod.Post, $"{path}/{assignmentId}/revoke", 200, "revoke doctor",
            new { expectedRevision = 1 }, managerCsrf);
        await Expect(medicalClient, HttpMethod.Get, contacts, 404, "revoked assignment removes access");
        var zero = await Expect(managerClient, HttpMethod.Put, path, 200, "replace with zero evaluators",
            Replace([], 2), managerCsrf);
        check(zero.GetProperty("revision").GetUInt32() == 3 && zero.GetProperty("current").GetArrayLength() == 0,
            "all assignments removed at revision three");
        var history = await Expect(managerClient, HttpMethod.Get, path + "/history", 200, "persisted assignment history");
        check(history.GetProperty("history").GetArrayLength() == 2 &&
            history.GetProperty("history").EnumerateArray().All(item =>
                item.GetProperty("assignedByUserId").GetGuid() == manager.Id &&
                item.GetProperty("revokedByUserId").GetGuid() == manager.Id), "history retains trusted actor and revocation");
    }
}
