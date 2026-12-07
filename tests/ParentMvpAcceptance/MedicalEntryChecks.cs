using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

internal sealed record MedicalEntryResult(Guid CaseId, Guid GuardianId, string InvitationCode, HttpClient Session, string Csrf);

internal static class MedicalEntryChecks
{
    private const string Origin = StaffAcceptanceChecks.Origin;

    internal static async Task<MedicalEntryResult> RunAsync(TestServer server, DbContextOptions<ApplicationDbContext> options,
        FixtureIds ids, string password, string email, Action<bool, string> check)
    {
        void Require(bool ok, string label)
        {
            check(ok, label);
            if (!ok) throw new InvalidOperationException("MEDICAL_ENTRY_CHECK_FAILED: " + label);
        }

        async Task Expect(HttpClient client, string path, HttpStatusCode expected, string label, object? body = null,
            string? origin = Origin, string? csrf = null)
        {
            using var response = await SendAsync(client, body is null ? HttpMethod.Get : HttpMethod.Post, path, body, origin, csrf);
            Require(response.StatusCode == expected, $"{label} HTTP {(int)expected} (actual {(int)response.StatusCode})");
        }

        async Task<string> Login(HttpClient client, string organizationCode, string username, Guid userId, string role)
        {
            using var response = await SendAsync(client, HttpMethod.Post, "/api/auth/staff-session",
                new { organizationCode, username, password }, Origin);
            Require(response.StatusCode == HttpStatusCode.OK, "formal Staff login HTTP 200");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Require(body.GetProperty("userId").GetGuid() == userId && body.GetProperty("role").GetString() == role &&
                !body.EnumerateObject().Any(p => p.Name.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Equals("jwt", StringComparison.OrdinalIgnoreCase)), "login identity without JWT");
            using var me = await SendAsync(client, HttpMethod.Get, "/api/auth/me", null, null);
            Require(me.StatusCode == HttpStatusCode.OK, "Staff Cookie identity HTTP 200");
            var identity = await me.Content.ReadFromJsonAsync<JsonElement>();
            Require(identity.GetProperty("userId").GetGuid() == userId && identity.GetProperty("role").GetString() == role,
                "Staff Cookie resolves expected user and role");
            using var csrf = await SendAsync(client, HttpMethod.Get, "/api/auth/csrf", null, null);
            Require(csrf.StatusCode == HttpStatusCode.OK, "Staff Cookie CSRF HTTP 200");
            var token = (await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString();
            Require(!string.IsNullOrWhiteSpace(token), "Staff CSRF request token issued");
            return token!;
        }

        await using var db = new ApplicationDbContext(options);
        async Task<(int Cases, int Guardians, int Links, int Invitations)> Counts() =>
            (await db.Cases.CountAsync(), await db.Guardians.CountAsync(), await db.CaseGuardians.CountAsync(),
                await db.ParentBindingInvitations.CountAsync());

        using var anonymous = NewClient(server);
        using var staffOnly = NewClient(server);
        using var foreign = NewClient(server);
        var manager = NewClient(server);
        try
        {
            var baseline = await Counts();
            var input = new CaseCreateInput
            {
                ChildName = "Synthetic medical acceptance",
                NationalId = Enumerable.Range(0, 10).Select(d => $"A19999999{d}").Single(CaseFieldValidation.IsValidNationalId),
                BirthDate = new DateOnly(2022, 1, 1), Sex = "UNKNOWN",
                PrimaryContact = new PrimaryContactInput
                {
                    DisplayName = "Synthetic primary contact", Phone = "0980000081", Email = email, Relationship = "MOTHER"
                }
            };
            await Expect(anonymous, "/api/auth/staff-session", HttpStatusCode.Unauthorized, "wrong password",
                new { organizationCode = "PARENT_ACCEPTANCE", username = "acceptance-medical", password = password + "x" });
            await Expect(anonymous, "/api/cases", HttpStatusCode.Unauthorized, "anonymous create", input);
            var managerCsrf = await Login(manager, "PARENT_ACCEPTANCE", "acceptance-medical", ids.Medical, "CASE_MANAGER");
            var staffCsrf = await Login(staffOnly, "PARENT_ACCEPTANCE", "acceptance-medical-staff", ids.MedicalStaff, "MEDICAL_STAFF");
            var foreignCsrf = await Login(foreign, "PARENT_FOREIGN", "foreign-medical", ids.ForeignMedical, "CASE_MANAGER");

            await Expect(manager, "/api/cases", HttpStatusCode.Forbidden, "untrusted Origin", input, "https://other.invalid", managerCsrf);
            await Expect(manager, "/api/cases", HttpStatusCode.Forbidden, "missing CSRF", input);
            await Expect(manager, "/api/cases", HttpStatusCode.Forbidden, "invalid CSRF", input, csrf: "invalid");
            await Expect(staffOnly, "/api/cases", HttpStatusCode.Forbidden, "MEDICAL_STAFF cannot create", input, csrf: staffCsrf);
            Require(await Counts() == baseline, "denials preserve Case, Guardian, relationship and Invitation counts");

            var result = await StaffAcceptanceChecks.CreateCaseAndInviteAsync(manager, input, managerCsrf);
            Require(true, "formal Cookie create HTTP 201, matching Location and invitation HTTP 200");
            Require(await Counts() == (baseline.Cases + 1, baseline.Guardians + 1, baseline.Links + 1, baseline.Invitations + 1),
                "formal create and invitation produce exactly one row each");
            Require(await db.Cases.AnyAsync(c => c.CaseId == result.CaseId && c.OrganizationId == ids.Organization && c.CaseStatus == "NEW"),
                "created Case belongs to Staff organization");
            Require(await db.Guardians.AnyAsync(g => g.GuardianId == result.GuardianId && g.OrganizationId == ids.Organization && g.Email == email),
                "created Guardian belongs to Staff organization");
            Require(await db.CaseGuardians.AnyAsync(l => l.CaseId == result.CaseId && l.GuardianId == result.GuardianId &&
                l.LinkStatus == "ACTIVE" && l.IsPrimaryContact && l.RevokedAtUtc == null), "active primary relationship persisted");
            Require(await db.ParentBindingInvitations.AnyAsync(i => i.CaseId == result.CaseId && i.GuardianId == result.GuardianId &&
                i.IssuedByUserId == ids.Medical && i.ConsumedAtUtc == null && i.RevokedAtUtc == null), "active Invitation persisted for Staff issuer");

            var saved = await Counts();
            await Expect(foreign, $"/api/cases/{result.CaseId:D}", HttpStatusCode.NotFound, "cross-org Case detail");
            await Expect(foreign, "/api/cases", HttpStatusCode.NotFound, "cross-org Guardian reuse", new CaseCreateInput
            {
                ChildName = input.ChildName, NationalId = input.NationalId, BirthDate = input.BirthDate, Sex = input.Sex,
                ExistingPrimaryContact = new ExistingPrimaryContactInput
                { GuardianId = result.GuardianId, Revision = result.Revision, Relationship = "MOTHER" }
            }, csrf: foreignCsrf);
            await Expect(manager, $"/api/cases/{result.CaseId:D}/guardians/{result.GuardianId:D}/invitations",
                HttpStatusCode.Conflict, "duplicate Invitation", new { }, csrf: managerCsrf);
            await Expect(foreign, $"/api/cases/{result.CaseId:D}/tasks/completion", HttpStatusCode.NotFound, "cross-org completion");
            await Expect(anonymous, $"/api/cases/{result.CaseId:D}/tasks/completion", HttpStatusCode.Unauthorized, "anonymous completion");
            await Expect(staffOnly, $"/api/cases/{result.CaseId:D}/tasks/completion", HttpStatusCode.OK, "same-org medical completion");
            Require(await Counts() == saved, "cross-org and duplicate denials preserve all counts");
            return new(result.CaseId, result.GuardianId, result.InvitationCode, manager, managerCsrf);
        }
        catch { manager.Dispose(); throw; }
    }

    internal static async Task<Guid> AssignAsync(MedicalEntryResult medical, Guid versionId, string role,
        Action<bool, string> check)
    {
        var root = $"/api/cases/{medical.CaseId:D}";
        var forms = await medical.Session.GetFromJsonAsync<JsonElement>(root + "/questionnaire-versions");
        if (!forms.EnumerateArray().SelectMany(form => form.GetProperty("versions").EnumerateArray().ToArray())
            .Any(version => version.GetProperty("questionnaireVersionId").GetGuid() == versionId))
            throw new InvalidOperationException("PUBLISHED_VERSION_NOT_IN_ASSIGNMENT_CATALOG");

        var input = new { questionnaireVersionId = versionId, respondentRole = role, assignmentRound = 1, isRequired = true };
        using var denied = await SendAsync(medical.Session, HttpMethod.Post, root + "/tasks", input, Origin);
        check(denied.StatusCode == HttpStatusCode.Forbidden, $"{role} assignment requires CSRF");
        using var created = await SendAsync(medical.Session, HttpMethod.Post, root + "/tasks", input, Origin, medical.Csrf);
        if (created.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"FORMAL_ASSIGNMENT_FAILED: {role} HTTP {(int)created.StatusCode}");
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("taskId").GetGuid();
        if (role == "PARENT")
        {
            using var pendingDefinition = await medical.Session.GetAsync(root + $"/tasks/{id:D}/parent-result/definition");
            check(pendingDefinition.StatusCode == HttpStatusCode.NotFound, "pending task has no submitted definition");
        }
        using var duplicate = await SendAsync(medical.Session, HttpMethod.Post, root + "/tasks", input, Origin, medical.Csrf);
        check(duplicate.StatusCode == HttpStatusCode.Conflict, $"{role} duplicate formal assignment returns 409");

        var tasks = await medical.Session.GetFromJsonAsync<JsonElement>(root + "/tasks");
        check(tasks.EnumerateArray().Count(task => task.GetProperty("taskId").GetGuid() == id &&
            task.GetProperty("taskStatus").GetString() == "PENDING") == 1, $"{role} formal assignment is persisted");
        var completion = await medical.Session.GetFromJsonAsync<JsonElement>(root + "/tasks/completion");
        check(completion.GetProperty("requiredPendingCount").GetInt32() == tasks.GetArrayLength() &&
            !completion.GetProperty("allRequiredSubmitted").GetBoolean(), "formal completion counts required pending tasks");
        return id;
    }

    internal static HttpClient NewClient(TestServer server) =>
        new(new StaffCookieHandler(server.CreateHandler())) { BaseAddress = new Uri(Origin) };

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        object? body, string? origin, string? csrf = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (csrf is not null) request.Headers.Add("X-EarlyCare-CSRF", csrf);
        return await client.SendAsync(request);
    }

    private sealed class StaffCookieHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly CookieContainer cookies = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization is not null || request.RequestUri?.GetLeftPart(UriPartial.Authority) != Origin)
                throw new InvalidOperationException("STAFF_COOKIE_CLIENT_TARGET_REJECTED");
            var header = cookies.GetCookieHeader(request.RequestUri);
            if (header.Length != 0) request.Headers.Add("Cookie", header);
            var response = await base.SendAsync(request, cancellationToken);
            var path = request.RequestUri.AbsolutePath;
            if (response.StatusCode == HttpStatusCode.OK && path == "/api/auth/staff-session")
                StaffAcceptanceChecks.StoreCookie(response, cookies, StaffSessionCookieDefaults.Name);
            if (response.StatusCode == HttpStatusCode.OK && path == "/api/auth/csrf")
                StaffAcceptanceChecks.StoreCookie(response, cookies, "__Host-earlycare-csrf", allowExisting: true);
            return response;
        }
    }
}
