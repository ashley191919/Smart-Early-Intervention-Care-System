using EarlyInterventionCare.Api.Services.Dashboard;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using EarlyInterventionCare.Api.Services.Questionnaires;
using EarlyInterventionCare.Api.Services.Email;
using System.Security.Claims;
using System.Text;
using EarlyInterventionCare.Api.ParentModule;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Assignments;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Authorization;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

internal static class TrackingApiChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, Action<bool, string> check, bool caseEditOnly = false, bool resultsOnly = false, bool assignmentOnly = false, bool scopeOnly = false, bool dashboardOnly = false, bool wiringOnly = false, bool searchOnly = false, bool releaseGatesOnly = false, bool nationalIdMaskOnly = false, bool addressMaskOnly = false)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Tracking API checks require a fresh isolated schema.");
        if (assignmentOnly) await db.GetService<IMigrator>().MigrateAsync("20261207081054_AddAssessmentAssignments");
        else await db.Database.MigrateAsync();

        const string origin = StaffAcceptanceChecks.Origin;
        var now = DateTime.UtcNow;
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var hash = BCrypt.Net.BCrypt.HashPassword(password);
        var organization = new Organization { Id = Guid.NewGuid(), Code = "TRACK_API", Name = "Synthetic" };
        var foreign = new Organization { Id = Guid.NewGuid(), Code = "TRACK_FOREIGN", Name = "Synthetic" };
        var managerRole = await db.Roles.SingleAsync(r => r.Name == "CASE_MANAGER");
        var medicalRole = await db.Roles.SingleAsync(r => r.Name == "MEDICAL_STAFF");
        User Staff(string username, Organization org, Role role) => new() { Id = Guid.NewGuid(),
            Username = username, OrganizationId = org.Id, RoleId = role.Id, PasswordHash = hash,
            CreatedAtUtc = now, UpdatedAtUtc = now };
        var manager = Staff("track-manager", organization, managerRole);
        var staff = Staff("track-staff", organization, medicalRole);
        var caseId = Guid.NewGuid();
        var foreignId = Guid.NewGuid();
        CaseRecord Case(Guid id, string code, Organization org) => new() { CaseId = id, CaseCode = code,
            OrganizationId = org.Id, ChildName = "Synthetic", Sex = "UNKNOWN", CaseStatus = "NEW",
            BirthDate = new(2022, 1, 1), CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Organizations.AddRange(organization, foreign);
        db.Users.AddRange(manager, staff);
        db.Cases.AddRange(Case(caseId, "TRACK-API", organization), Case(foreignId, "TRACK-OTHER", foreign));
if (assignmentOnly)
        {
            var baseline = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            await db.GetService<IMigrator>().MigrateAsync("20261207140705_AddMedicalPersonnelQualifications");
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            check(baseline.Length == 9 && applied.Length == 10 && applied.Take(9).SequenceEqual(baseline) &&
                applied[^1].EndsWith("_AddMedicalPersonnelQualifications", StringComparison.Ordinal),
                "ninth-to-tenth migration");
            check(!await db.Set<MedicalPersonnelQualification>().AnyAsync(), "migration does not qualify existing staff");
            await db.Database.MigrateAsync();
        }

        await db.SaveChangesAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped(_ => new ApplicationDbContext(options));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<CaseAccessService>();
        builder.Services.AddScoped<CaseGuardianService>();
        if (assignmentOnly || scopeOnly || dashboardOnly || searchOnly) builder.Services.AddStaffAssignments();
        else
        {
            builder.Services.AddScoped<ICaseRelationshipSource, EfAssessmentCaseRelationshipSource>();
            builder.Services.AddSingleton<IAssignmentPersonnelDirectory, EmptyFixtureDirectory>();
        }
        builder.Services.AddStaffCaseOperations();
        if (dashboardOnly) builder.Services.AddScoped<MedicalDashboardService>();
        if (resultsOnly || releaseGatesOnly)
        {
            builder.Services.AddStaffQuestionnaireResults();
            builder.Services.AddScoped<ParentActorProvider>();
            builder.Services.AddScoped<ParentConsentService>();
            builder.Services.AddScoped<ParentTaskWorkflow>();
            builder.Services.AddScoped<ParentTeacherService>();
            builder.Services.AddScoped<ParentBindingService>();
            builder.Services.AddSingleton<QuestionnaireAnswerValidator>();
            builder.Services.Configure<ParentMvpOptions>(o => { o.Enabled = true; o.UseDynamicQuestionnaireTasks = true; });
        }
        builder.Services.AddControllers().AddApplicationPart(typeof(CaseContactRecordsController).Assembly);
        if (scopeOnly || wiringOnly || releaseGatesOnly)
        {
            builder.Services.AddStaffQuestionnaireResults();
            builder.Services.AddScoped<EarlyInterventionCare.Api.Services.Workflow.EfCaseStatusWorkflowStore>();
            builder.Services.AddScoped<AssessmentRoundService>();
            builder.Services.AddScoped<IQuestionnaireStore, EfQuestionnaireStore>();
            builder.Services.AddScoped<QuestionnaireService>();
            builder.Services.Configure<ParentMvpOptions>(o => { o.Enabled = true; o.UseDynamicQuestionnaireTasks = true; });
        }
        var delivery = new SyntheticParentOtpDelivery();
        if (releaseGatesOnly)
        {
            builder.Services.AddSingleton<IParentOtpDelivery>(delivery);
            builder.Services.AddScoped<IParentEmailVerification, EfParentEmailVerification>();
            builder.Services.AddScoped<ParentEmailAuthenticationService>();
            builder.Services.Configure<ParentMvpOptions>(o =>
            {
                o.SyntheticEmails = [MedicalReleaseGateChecks.ParentEmail, MedicalReleaseGateChecks.OtherEmail];
                o.OtpHmacKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            });
            builder.Services.AddRateLimiter(o =>
            {
                foreach (var name in new[] { "parent-binding", "parent-otp-request", "parent-otp-verify" })
                    o.AddConcurrencyLimiter(name, limiter => { limiter.PermitLimit = 10; limiter.QueueLimit = 0; });
            });
        }

        var jwt = new JwtOptions { Issuer = "tracking-api", Audience = "tracking-api", ExpirationMinutes = 5 };
        var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        builder.Services.AddSingleton(new JwtTokenService(jwt, key));
        StaffAcceptanceChecks.AddServices(builder.Services, jwt, key, origin);
        builder.Services.AddAuthorization(policy => policy.AddTrackingPermissionPolicies());
        await using var app = builder.Build();
        app.UseMiddleware<PermissionLookupExceptionMiddleware>();
        app.UseAuthentication();
        app.UseMiddleware<StaffCookieCsrfMiddleware>();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();

        using var anonymous = MedicalEntryChecks.NewClient(app.GetTestServer());
        using var current = MedicalEntryChecks.NewClient(app.GetTestServer());
        using var other = MedicalEntryChecks.NewClient(app.GetTestServer());
        async Task<string> Login(HttpClient client, User user)
        {
            using var login = await MedicalEntryChecks.SendAsync(client, HttpMethod.Post, "/api/auth/staff-session",
                new { organizationCode = organization.Code, username = user.Username, password }, origin, null);
            login.EnsureSuccessStatusCode();
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
            return csrf.GetProperty("requestToken").GetString()!;
        }
        var token = await Login(current, manager);
        var staffToken = await Login(other, staff);
        if (releaseGatesOnly)
        {
            using var parentClient = app.GetTestClient();
            parentClient.BaseAddress = new Uri(origin);
            await MedicalReleaseGateChecks.RunAsync(db, current, other, parentClient, manager, managerRole, medicalRole,
                caseId, foreignId, foreign.Id, token, staffToken, delivery, check);
            return;
        }
        async Task<JsonElement> Expect(HttpClient client, HttpMethod method, string path, int status,
            string label, object? body = null, string? csrf = null, string? code = null)
        {
            using var response = await MedicalEntryChecks.SendAsync(client, method, path, body, origin, csrf);
            var json = await response.Content.ReadAsStringAsync();
            var passed = (int)response.StatusCode == status && (code is null || json.Contains('"' + code + '"'));
            check(passed, $"{label} expected {status}, got {(int)response.StatusCode}");
            if (!passed) throw new InvalidOperationException(label);
            return string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<JsonElement>(json);
        }

        if (wiringOnly)
        {
            await MedicalFinalWiringApiChecks.RunAsync(db, current, other, anonymous, caseId, foreignId,
                manager, managerRole, medicalRole, token, staffToken, check);
            return;
        }

        var root = $"/api/cases/{caseId}";
        if (searchOnly)
        {
            await MedicalCaseSearchChecks.RunAsync(db, current, other, caseId, foreignId,
                manager, staff, managerRole, medicalRole, check);
            return;
        }

        if (dashboardOnly)
        {
            await MedicalDashboardApiChecks.RunAsync(db, current, other, anonymous, caseId, foreignId,
                manager, staff, managerRole, medicalRole, check);
            return;
        }

        if (scopeOnly)
        {
            await MedicalCaseReadScopeChecks.RunAsync(db, current, other, caseId, foreignId, manager, staff,
                managerRole, medicalRole, check);
            return;
        }

        if (assignmentOnly)
        {
            await AssignmentQualificationApiChecks.RunAsync(db, current, other, anonymous, caseId, foreignId,
                manager, staff, managerRole, medicalRole, token, staffToken, app.Services, check);
            return;
        }

        if (resultsOnly)
        {
            using var noCookies = app.GetTestClient();
            noCookies.BaseAddress = new Uri(origin);
            await QuestionnaireResultApiChecks.RunAsync(db, current, other, noCookies, caseId, foreignId,
                manager, managerRole, medicalRole, new JwtTokenService(jwt, key), check);
            return;
        }
        if (caseEditOnly || nationalIdMaskOnly || addressMaskOnly)
        {
            var bindingPath = root + "/parent-binding-status";
            var input = new Dictionary<string, object?> { ["childName"] = "Synthetic edited child",
                ["birthDate"] = "2022-04-01", ["sex"] = "FEMALE", ["revision"] = 0 };
            await Expect(anonymous, HttpMethod.Put, root, 401, "anonymous case update", input);
            await Expect(current, HttpMethod.Put, root, 403, "case.update required", input, token);
            await Expect(current, HttpMethod.Get, bindingPath, 403, "case.read required");

            foreach (var code in new[] { "case.update", "case.read" })
            {
                var permission = await db.Permissions.SingleOrDefaultAsync(p => p.Name == code);
                if (permission is null)
                {
                    permission = new Permission { Id = Guid.NewGuid(), Name = code };
                    db.Permissions.Add(permission);
                }
                db.RolePermissions.Add(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id });
                db.RolePermissions.Add(new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
            }
            var record = await db.Cases.SingleAsync(c => c.CaseId == caseId);
            record.Address = "Synthetic existing address";
            record.NationalId = "A123456789";
            await db.SaveChangesAsync();

            await Expect(other, HttpMethod.Put, root, 404, "medical staff cannot edit even with Permission",
                input, staffToken, "CASE_NOT_FOUND");
            await Expect(current, HttpMethod.Put, $"/api/cases/{foreignId}", 404, "cross-organization PUT", input, token);
            await Expect(current, HttpMethod.Get, $"/api/cases/{foreignId}/parent-binding-status", 404, "cross-organization binding status");
            await Expect(current, HttpMethod.Put, root, 403, "case PUT requires CSRF", input);
            foreach (var field in new[] { "nationalId", "organizationId", "caseStatus", "primaryContact", "role", "evaluatorUserIds" })
            {
                input[field] = null;
                await Expect(current, HttpMethod.Put, root, 400, $"reject extraneous {field}", input, token);
                input.Remove(field);
            }

            var updated = await Expect(current, HttpMethod.Put, root, 200, "revision zero update", input, token);
            await db.Entry(record).ReloadAsync();
            check(updated.GetProperty("revision").GetUInt32() == 1 && record.Address == "Synthetic existing address" &&
                updated.GetProperty("address").GetString() == "********" &&
                updated.GetProperty("nationalId").GetString() == "A*******89", "omit address retains value and response shields sensitive data");
            if (addressMaskOnly)
            {
                record.Address = "新北市測試區虛構路1號";
                await db.SaveChangesAsync();
                var cityRead = await Expect(current, HttpMethod.Get, root, 200, "recognized city address mask");
                check(cityRead.GetProperty("address").GetString() == "新北市********", "only recognized city is exposed");
                input["revision"] = 1;
                input["address"] = "新北市********";
                await Expect(current, HttpMethod.Put, root, 400, "masked address cannot be written back", input, token, "MASKED_INPUT");
                await db.Entry(record).ReloadAsync();
                check(record.Address == "新北市測試區虛構路1號" && record.Revision == 1,
                    "masked address rejection preserves stored address and revision");
                record.Address = "虛構地點99號";
                await db.SaveChangesAsync();
                var unknownRead = await Expect(current, HttpMethod.Get, root, 200, "unrecognized address mask");
                check(unknownRead.GetProperty("address").GetString() == "********", "unrecognized address reveals no fragment");
                record.Address = "  ";
                await db.SaveChangesAsync();
                var blankRead = await Expect(current, HttpMethod.Get, root, 200, "blank address mask");
                check(blankRead.GetProperty("address").ValueKind == JsonValueKind.Null, "blank address remains null");
                record.Address = null;
                await db.SaveChangesAsync();
                var missingAddressRead = await Expect(current, HttpMethod.Get, root, 200, "missing address mask");
                check(missingAddressRead.GetProperty("address").ValueKind == JsonValueKind.Null, "missing address remains null");
                return;
            }
            var ordinaryRead = await Expect(current, HttpMethod.Get, root, 200, "ordinary case read masks national ID");
            check(ordinaryRead.GetProperty("nationalId").GetString() == "A*******89", "ordinary case read returns partial national ID mask");
            record.NationalId = "MALFORMED";
            await db.SaveChangesAsync();
            var malformedRead = await Expect(current, HttpMethod.Get, root, 200, "malformed national ID is not disclosed");
            check(malformedRead.GetProperty("nationalId").GetString() == "**********", "malformed national ID is fully masked");
            record.NationalId = null;
            await db.SaveChangesAsync();
            var missingRead = await Expect(current, HttpMethod.Get, root, 200, "missing national ID remains missing");
            check(missingRead.GetProperty("nationalId").ValueKind == JsonValueKind.Null, "missing national ID stays null");
            record.NationalId = "A123456789";
            await db.SaveChangesAsync();
            if (nationalIdMaskOnly) return;
            await Expect(current, HttpMethod.Put, root, 409, "stale case revision", input, token, "REVISION_CONFLICT");
            input["revision"] = 1;
            input["address"] = null;
            await Expect(current, HttpMethod.Put, root, 400, "masked null cannot clear address", input, token, "ADDRESS_CLEAR_NOT_CONFIRMED");
            input["clearAddress"] = true;
            await Expect(current, HttpMethod.Put, root, 200, "explicit null clears address", input, token);
            await db.Entry(record).ReloadAsync();
            check(record is { Address: null, Revision: 2, NationalId: "A123456789", CaseStatus: "NEW", Sex: "FEMALE" } &&
                record.OrganizationId == organization.Id && record.ChildName == "Synthetic edited child",
                "allowed fields persisted and protected fields unchanged");

            async Task BindingState(Guid? guardianId, string state)
            {
                var body = await Expect(current, HttpMethod.Get, bindingPath, 200, "binding status query");
                check(body.EnumerateObject().Count() == 3 && body.GetProperty("caseId").GetGuid() == caseId &&
                    (guardianId.HasValue ? body.GetProperty("primaryGuardianId").GetGuid() == guardianId
                        : body.GetProperty("primaryGuardianId").ValueKind == JsonValueKind.Null) &&
                    body.GetProperty("bindingStatus").GetString() == state, $"primary contact status {state} and minimal response");
            }

            await BindingState(null, "NO_PRIMARY_CONTACT");
            const string email = "tracking-binding-parent@example.invalid";
            var parentRole = await db.Roles.SingleAsync(r => r.Name == "PARENT");
            var parent = Staff("tracking-binding-parent", organization, parentRole);
            parent.Email = email;
            parent.NormalizedEmail = email;
            parent.EmailVerifiedAtUtc = now;
            db.Users.Add(parent);
            var codes = new Dictionary<Guid, string>();
            async Task<Guid> Invite(bool primary)
            {
                var guardian = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = organization.Id,
                    DisplayName = "Synthetic guardian", Email = email, Phone = primary ? "0900000001" : "0900000002",
                    CreatedAtUtc = now, UpdatedAtUtc = now };
                var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                codes.Add(guardian.GuardianId, code);
                db.Guardians.Add(guardian);
                db.CaseGuardians.Add(new CaseGuardian { CaseId = caseId, GuardianId = guardian.GuardianId,
                    IsPrimaryContact = primary, Relationship = "GUARDIAN", CreatedAtUtc = now });
                db.ParentBindingInvitations.Add(new ParentBindingInvitation { InvitationId = Guid.NewGuid(),
                    CaseId = caseId, GuardianId = guardian.GuardianId, TargetPhone = guardian.Phone,
                    TargetEmailNormalized = email, CodeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))),
                    IssuedByUserId = manager.Id, CreatedAtUtc = now, ExpiresAtUtc = now.AddHours(1) });
                await db.SaveChangesAsync();
                return guardian.GuardianId;
            }
            var primaryId = await Invite(true);
            var secondaryId = await Invite(false);
            await BindingState(primaryId, "UNBOUND");

            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("userId", parent.Id.ToString()), new Claim(ClaimTypes.Role, "PARENT"),
                    new Claim("parent_auth", "email_otp")], "synthetic"));
            await using (var bindDb = new ApplicationDbContext(options))
            {
                var binder = new ParentBindingService(bindDb, new ParentActorProvider(bindDb),
                    Options.Create(new ParentMvpOptions()), TimeProvider.System);
                await binder.BindAsync(principal, codes[secondaryId], default);
                await BindingState(primaryId, "UNBOUND");
                await binder.BindAsync(principal, codes[primaryId], default);
            }
            await BindingState(primaryId, "BOUND");
            input["revision"] = 2;
            await Expect(current, HttpMethod.Put, root, 200, "Case PUT after binding", input, token);
            var guardians = await db.Guardians.AsNoTracking().Where(g => codes.Keys.Contains(g.GuardianId)).ToArrayAsync();
            check(guardians.Length == 2 && guardians.All(g => g.Revision == 1 && g.ParentUserId == parent.Id),
                "Case PUT preserves Guardian revisions and binding");
            return;
        }

        var contactPath = root + "/contact-records";
        var appointments = root + "/appointments";
        var tasks = root + "/follow-up-tasks";
        var statusPath = root + "/status";
        var history = root + "/status-history";
        var statusInput = new { newStatus = "TO_CONTACT", reason = "Synthetic reason" };

        await Expect(anonymous, HttpMethod.Get, contactPath, 401, "anonymous");
        await Expect(current, HttpMethod.Get, contactPath, 403, "missing tracking Permission");
        await Expect(current, HttpMethod.Patch, statusPath, 403, "missing status Permission", statusInput, token);
        var grants = new[] { "case.contact_record.read", "case.contact_record.create", "case.appointment.read",
            "case.appointment.write", "case.follow_up_task.read", "case.follow_up_task.write", "case.status.update",
            "case.status_history.read" };
        foreach (var code in grants)
        {
            var permission = await db.Permissions.SingleOrDefaultAsync(p => p.Name == code);
            if (permission is null)
            {
                permission = new Permission { Id = Guid.NewGuid(), Name = code };
                db.Permissions.Add(permission);
            }
            db.RolePermissions.Add(new RolePermission { RoleId = managerRole.Id, PermissionId = permission.Id });
            if (code == "case.contact_record.read")
                db.RolePermissions.Add(new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
        }
        await db.SaveChangesAsync();

        await Expect(other, HttpMethod.Get, contactPath, 404, "medical staff without assessment scope", code: "CASE_NOT_FOUND");
        await Expect(current, HttpMethod.Get, $"/api/cases/{foreignId}/appointments", 404, "cross-organization tracking", code: "CASE_NOT_FOUND");
        await Expect(current, HttpMethod.Get, $"/api/cases/{foreignId}/status-history", 404, "cross-organization history", code: "CASE_NOT_FOUND");
        await Expect(current, HttpMethod.Patch, $"/api/cases/{foreignId}/status", 404, "cross-organization status", statusInput, token, "CASE_NOT_FOUND");
        var today = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei"));
        var contact = new CreateContactRecordRequest(today.ToString("yyyy-MM-dd"), "09:15", "PHONE",
            "PRIMARY_CONTACT", "NEEDS_FOLLOW_UP", "Synthetic note");
        await Expect(current, HttpMethod.Post, contactPath, 403, "Staff Cookie write without CSRF", contact);
        var created = await Expect(current, HttpMethod.Post, contactPath, 201, "contact persisted", contact, token);
        var contactId = created.GetProperty("contactRecordId").GetGuid();
        var listed = await Expect(current, HttpMethod.Get, contactPath, 200, "contacts read");
        check(listed.EnumerateArray().Single().GetProperty("contactRecordId").GetGuid() == contactId, "persisted contact identity");

        var future = today.AddDays(2).ToString("yyyy-MM-dd");
        var appointment = new CreateAppointmentRequest(future, "10:00", "INITIAL", null);
        var writes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            MedicalEntryChecks.SendAsync(current, HttpMethod.Post, appointments, appointment, origin, token)));
        using var winner = writes.Single(response => (int)response.StatusCode == 201);
        using var duplicate = writes.Single(response => (int)response.StatusCode == 409);
        check((await duplicate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString() ==
            "ACTIVE_APPOINTMENT_EXISTS", "concurrent appointment creates allow exactly one scheduled appointment");
        var appointmentId = (await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("appointmentId").GetGuid();
        await Expect(current, HttpMethod.Put, $"{appointments}/{appointmentId}", 200, "appointment updated",
            new UpdateAppointmentRequest(future, "11:00", "INITIAL", null, 1), token);
        await Expect(current, HttpMethod.Put, $"{appointments}/{appointmentId}", 409, "stale appointment revision",
            new UpdateAppointmentRequest(future, "12:00", "INITIAL", null, 1), token, "REVISION_CONFLICT");
        var agenda = await Expect(current, HttpMethod.Get, appointments, 200, "appointment and history read");
        check(agenda.EnumerateArray().Single().GetProperty("history").GetArrayLength() == 2, "appointment history persisted");

        var task = await Expect(current, HttpMethod.Post, tasks, 201, "follow-up persisted",
            new CreateFollowUpTaskRequest("Synthetic follow-up", "CONTACT", future, "NORMAL", null, contactId), token);
        var taskId = task.GetProperty("followUpTaskId").GetGuid();
        await Expect(current, HttpMethod.Post, $"{tasks}/{taskId}/complete", 200, "follow-up completed", new FollowUpTaskRevisionRequest(1), token);
        var taskList = await Expect(current, HttpMethod.Get, tasks, 200, "follow-up read");
        check(taskList.EnumerateArray().Single().GetProperty("status").GetString() == "COMPLETED", "follow-up completion persisted");

        foreach (var invalid in new[] { "FORM_COMPLETED", "COMPLETED" })
            await Expect(current, HttpMethod.Patch, statusPath, 409, $"manual NEW to {invalid} denied",
                new { newStatus = invalid }, token, "INVALID_STATUS_TRANSITION");
        await Expect(current, HttpMethod.Patch, statusPath, 200, "manual legal status transition", statusInput, token);
        var statusHistory = await Expect(current, HttpMethod.Get, history, 200, "status history read");
        var item = statusHistory.GetProperty("items").EnumerateArray().Single();
        check(item.GetProperty("newStatus").GetString() == "TO_CONTACT" &&
            (!item.TryGetProperty("reason", out var reason) || reason.ValueKind == JsonValueKind.Null),
            "status history persisted and reason withheld");
        check(await db.Cases.AsNoTracking().AnyAsync(c => c.CaseId == caseId && c.CaseStatus == "TO_CONTACT"),
            "case status persisted");
    }

    internal sealed class EmptyFixtureDirectory : IAssignmentPersonnelDirectory
    {
        public Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AssignmentPersonnel>>([]);
        public Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AssignmentPersonnel>>([]);
    }
}
