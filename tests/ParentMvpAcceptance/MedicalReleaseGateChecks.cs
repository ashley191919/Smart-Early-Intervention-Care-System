using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Email;
using Microsoft.EntityFrameworkCore;

internal static class MedicalReleaseGateChecks
{
    internal const string ParentEmail = "release-parent@example.invalid";
    internal const string OtherEmail = "release-other@example.invalid";

    internal static async Task RunAsync(ApplicationDbContext db, HttpClient manager, HttpClient medical, HttpClient parentClient,
        User managerUser, Role managerRole, Role medicalRole, Guid caseId, Guid foreignId, Guid foreignOrg,
        string managerCsrf, string medicalCsrf, SyntheticParentOtpDelivery delivery, Action<bool, string> check)
    {
        void Verify(bool passed, string label)
        {
            check(passed, label);
            if (!passed) throw new InvalidOperationException(label);
        }
        async Task<JsonElement> Send(HttpClient client, HttpMethod method, string url, int status, string label,
            object? body = null, string? csrf = null)
        {
            using var response = await MedicalEntryChecks.SendAsync(client, method, url, body, StaffAcceptanceChecks.Origin, csrf);
            Verify((int)response.StatusCode == status, $"{label}: expected {status}, got {(int)response.StatusCode}");
            return status < 300 ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        var root = $"/api/cases/{caseId}";
        var foreignRoot = $"/api/cases/{foreignId}";
        var now = DateTime.UtcNow;
        var org = managerUser.OrganizationId;
        var record = await db.Cases.SingleAsync(c => c.CaseId == caseId);
        record.ChildName = "Synthetic private child";
        record.NationalId = "A123456789";
        record.Address = "Synthetic private address";
        var parentRoleId = await db.Roles.Where(r => r.Name == "PARENT").Select(r => r.Id).SingleAsync();
        User Parent(string label, string email, Guid parentOrg) => new() { Id = Guid.NewGuid(), OrganizationId = parentOrg,
            RoleId = parentRoleId, Username = label, Status = "ACTIVE", PasswordHash = "synthetic-unused",
            Email = email, NormalizedEmail = email, CreatedAtUtc = now, UpdatedAtUtc = now };
        var parent = Parent("release-parent", ParentEmail, org);
        var outsider = Parent("release-other", OtherEmail, foreignOrg);
        db.AddRange(parent, outsider);
        var guardian = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = org,
            DisplayName = "Synthetic guardian", Phone = "0980000178", Email = ParentEmail, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.AddRange(guardian, new CaseGuardian { CaseId = caseId, GuardianId = guardian.GuardianId,
            IsPrimaryContact = true, Relationship = "MOTHER", CreatedAtUtc = now });
        async Task Grant(string code, params Role[] roles)
        {
            var permission = await db.Permissions.SingleOrDefaultAsync(x => x.Name == code);
            if (permission is null)
            {
                permission = new Permission { Id = Guid.NewGuid(), Name = code };
                db.Add(permission);
            }
            foreach (var role in roles) db.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
            await db.SaveChangesAsync();
        }
        await Grant("case.read", managerRole, medicalRole);
        var masked = await Send(manager, HttpMethod.Get, root, 200, "ordinary read");
        Verify(masked.GetProperty("childName").GetString() != record.ChildName &&
            masked.GetProperty("nationalId").ValueKind == JsonValueKind.Null &&
            masked.GetProperty("address").ValueKind == JsonValueKind.Null &&
            masked.GetProperty("primaryContact").GetProperty("email").ValueKind == JsonValueKind.Null &&
            masked.GetProperty("primaryContact").GetProperty("phone").GetString() != guardian.Phone, "ordinary response masks sensitive fields");
        await Send(medical, HttpMethod.Get, root, 404, "unassigned medical case read denied");
        await Send(manager, HttpMethod.Get, root + "/sensitive", 403, "management permission required");
        await Grant("case.update", managerRole, medicalRole);
        await Send(manager, HttpMethod.Get, root + "/sensitive", 403, "explicit sensitive permission required");
        await Grant("case.sensitive.read", managerRole);
        await Send(medical, HttpMethod.Get, root + "/sensitive", 403, "medical role has no sensitive grant");
        await Send(manager, HttpMethod.Get, foreignRoot + "/sensitive", 404, "foreign sensitive read denied");
        var disclosed = await Send(manager, HttpMethod.Get, root + "/sensitive", 200, "authorized sensitive read");
        Verify(disclosed.GetProperty("nationalId").GetString() == record.NationalId &&
            disclosed.GetProperty("primaryContact").GetProperty("email").GetString() == ParentEmail, "explicit path returns original values");
        var audit = await db.AuditLogs.AsNoTracking().Where(e => e.Action == "Case.SensitiveRead").ToArrayAsync();
        Verify(audit.Length == 1 && audit[0].ActorId == managerUser.Id.ToString() && audit[0].ResourceId == caseId.ToString() &&
            audit[0].Result == "Success" && audit[0].RequestCorrelationId.Length > 0, "only successful scoped disclosure writes metadata audit");

        await Grant("form.assign", managerRole, medicalRole);
        QuestionnaireVersion Version(string code, string role, string status = "PUBLISHED")
        {
            var form = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = code, Title = "Synthetic", CreatedAtUtc = now };
            var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form.QuestionnaireId,
                RespondentRole = role, VersionNumber = "1", VersionStatus = status, PublishedAtUtc = now, CreatedAtUtc = now,
                DefinitionSnapshot = """{"title":"Synthetic","instructions":"Synthetic","sourceReference":"Fixture","questions":[{"questionId":"q1","order":1,"type":"singleChoice","required":true,"text":"Question","options":[{"value":"yes","label":"Yes"}]}]}""" };
            db.AddRange(form, version);
            return version;
        }
        var parentVersion = Version("RELEASE_PARENT", "PARENT");
        var teacherVersion = Version("RELEASE_TEACHER", "TEACHER");
        var additional = Version("RELEASE_EXTRA", "PARENT");
        var retired = Version("RELEASE_RETIRED", "TEACHER", "RETIRED");
        await db.SaveChangesAsync();
        object Batch(params QuestionnaireVersion[] versions) => new { items = versions.Select(v => new
            { questionnaireVersionId = v.QuestionnaireVersionId, respondentRole = v.RespondentRole, assignmentRound = 1, isRequired = true }) };
        var batchRoute = root + "/tasks/batch";
        var payload = Batch(parentVersion, teacherVersion);
        await Send(medical, HttpMethod.Post, batchRoute, 404, "medical role cannot batch assign", payload, medicalCsrf);
        await Send(manager, HttpMethod.Post, foreignRoot + "/tasks/batch", 404, "cross-organization batch denied", payload, managerCsrf);
        await Send(manager, HttpMethod.Post, batchRoute, 403, "batch requires CSRF", payload);
        await Send(manager, HttpMethod.Post, batchRoute, 409, "retired version rejects entire batch", Batch(additional, retired), managerCsrf);
        Verify(!await db.QuestionnaireTasks.AnyAsync(), "denied and invalid batches persist nothing");
        var pair = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => MedicalEntryChecks.SendAsync(manager,
            HttpMethod.Post, batchRoute, payload, StaffAcceptanceChecks.Origin, managerCsrf)));
        using var first = pair[0];
        using var second = pair[1];
        Verify(pair.Select(x => (int)x.StatusCode).Order().SequenceEqual([200, 201]), "concurrent identical batch is created once and replayed");
        var replies = await Task.WhenAll(pair.Select(x => x.Content.ReadFromJsonAsync<JsonElement>()));
        var taskIds = replies[0].GetProperty("items").EnumerateArray().Select(x => x.GetProperty("taskId").GetGuid()).ToArray();
        Verify(replies[1].GetProperty("items").EnumerateArray().Select(x => x.GetProperty("taskId").GetGuid()).SequenceEqual(taskIds) &&
            await db.QuestionnaireTasks.AsNoTracking().CountAsync(t => t.CaseId == caseId && taskIds.Contains(t.TaskId)) == 2,
            "replay returns original parent and teacher task IDs");
        await Send(manager, HttpMethod.Post, batchRoute, 409, "partial overlap rejected", Batch(parentVersion, additional), managerCsrf);
        Verify(await db.QuestionnaireTasks.CountAsync() == 2, "partial overlap creates no additional task");

        var invite = root + $"/guardians/{guardian.GuardianId}/invitations";
        var eligibility = root + $"/guardians/{guardian.GuardianId}/invitation-eligibility";
        var wrongCase = Guid.NewGuid();
        db.Add(new CaseRecord { CaseId = wrongCase, OrganizationId = org, CaseCode = "RELEASE_UNRELATED",
            ChildName = "Synthetic other case", Sex = "UNKNOWN", BirthDate = new(2022, 1, 1), CreatedAtUtc = now, UpdatedAtUtc = now });
        await db.SaveChangesAsync();
        var unrelated = await Send(manager, HttpMethod.Get, $"/api/cases/{wrongCase}/guardians/{guardian.GuardianId}/invitation-eligibility",
            200, "unrelated case and guardian do not qualify");
        Verify(!unrelated.GetProperty("canIssue").GetBoolean(), "cross-case Guardian association denied");
        await Send(manager, HttpMethod.Post, foreignRoot + $"/guardians/{guardian.GuardianId}/invitations", 404,
            "foreign invitation denied", new { }, managerCsrf);
        var ambiguous = Parent("release-ambiguous", ParentEmail, foreignOrg);
        db.Add(ambiguous);
        await db.SaveChangesAsync();
        var ambiguousStatus = await Send(manager, HttpMethod.Get, eligibility, 200, "ambiguous OTP identity check");
        Verify(ambiguousStatus.GetProperty("reason").GetString() == "PARENT_ACCOUNT_UNAVAILABLE",
            "ambiguous mailbox is rejected before issuance");
        db.Remove(ambiguous);
        await db.SaveChangesAsync();
        var ready = await Send(manager, HttpMethod.Get, eligibility, 200, "primary Guardian eligibility");
        Verify(ready.GetProperty("canIssue").GetBoolean(), "approved synthetic mailbox has one eligible parent");
        var issued = await Send(manager, HttpMethod.Post, invite, 200, "issue invitation", new { }, managerCsrf);
        var code = issued.GetProperty("invitationCode").GetString();
        await Send(manager, HttpMethod.Post, invite, 409, "duplicate invitation rejected", new { }, managerCsrf);
        var active = await Send(manager, HttpMethod.Get, eligibility, 200, "recover active invitation status");
        Verify(active.GetProperty("reason").GetString() == "INVITATION_ALREADY_ACTIVE" &&
            !active.TryGetProperty("invitationCode", out _), "recheck reports expiry without revealing code");
        async Task SignIn(string email)
        {
            parentClient.DefaultRequestHeaders.Authorization = null;
            var response = await Send(parentClient, HttpMethod.Post, "/api/parent/auth/email/request", 200, "synthetic OTP requested", new { email });
            var challengeId = response.GetProperty("challengeId").GetString();
            var otp = delivery.TakeForTest();
            Verify(otp is not null, "synthetic OTP stays in the isolated delivery adapter");
            var session = await Send(parentClient, HttpMethod.Post, "/api/parent/auth/email/verify", 200, "synthetic OTP verified", new { challengeId, code = otp });
            parentClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        }
        const string bind = "/api/parent/bindings";
        await SignIn(OtherEmail);
        await Send(parentClient, HttpMethod.Post, bind, 404, "different verified parent cannot consume invitation", new { invitationCode = code });
        await SignIn(ParentEmail);
        await Send(parentClient, HttpMethod.Post, bind, 200, "eligible parent consumes invitation", new { invitationCode = code });
        await Send(parentClient, HttpMethod.Post, bind, 404, "bound invitation cannot be replayed", new { invitationCode = code });
        var saved = await db.ParentBindingInvitations.AsNoTracking().SingleAsync();
        Verify(saved.ConsumedByUserId == parent.Id && saved.ConsumedAtUtc.HasValue &&
            await db.Guardians.AsNoTracking().AnyAsync(g => g.GuardianId == guardian.GuardianId && g.ParentUserId == parent.Id) &&
            await db.CaseGuardians.AsNoTracking().AnyAsync(g => g.CaseId == caseId && g.GuardianId == guardian.GuardianId && g.BoundAtUtc != null),
            "invitation consumption and primary binding persist together");
    }
}
