using System.Net;
using System.Net.Http.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

internal static class CaseCreateIntegrationChecks
{
    private static CaseCreateInput Input(string phone, string? email = null, string? address = null,
        string relationship = "MOTHER") => new()
    {
        ChildName = "九欄合成孩子", NationalId = "A123456789", BirthDate = new(2022, 1, 1),
        Sex = "UNKNOWN", Address = address,
        PrimaryContact = new() { DisplayName = "合成聯絡人", Phone = phone, Email = email, Relationship = relationship }
    };

    public static async Task ServiceAsync(ApplicationDbContext db, DbContextOptions<ApplicationDbContext> options,
        CaseGuardianService service, CaseActor staff, CaseActor parent, CaseActor outsider, Action<bool, string> check)
    {
        var created = await service.CreateAsync(staff, Input("0980000001"));
        check(created.PrimaryContact is { Email: null, IsPrimaryContact: true } && created.Address is null,
            "nine-field create accepts omitted address/email and returns primary contact");
        await using (var fresh = new ApplicationDbContext(options))
        {
            var row = await fresh.Cases.AsNoTracking().SingleAsync(c => c.CaseId == created.CaseId);
            var link = await fresh.CaseGuardians.AsNoTracking().SingleAsync(l => l.CaseId == created.CaseId);
            var guardian = await fresh.Guardians.AsNoTracking().SingleAsync(g => g.GuardianId == link.GuardianId);
            check(row.Address is null && guardian.Email is null && row.OrganizationId == staff.OrganizationId &&
                guardian.OrganizationId == staff.OrganizationId, "new context reads all three persisted records and nullable fields");
            check(guardian.ParentUserId is null && link.BoundAtUtc is null && link.LinkStatus == "ACTIVE",
                "creating a primary contact does not grant parent access or complete binding");
        }
        var detail = await service.DetailAsync(staff, created.CaseId);
        check(detail.PrimaryContact?.GuardianId == created.PrimaryContact?.GuardianId &&
            detail.PrimaryContact?.Relationship == "MOTHER", "detail returns the persisted primary contact and relationship");
        await Denied(() => service.DetailAsync(outsider, created.CaseId), "CASE_NOT_FOUND", check);
        await Denied(() => service.DetailAsync(parent, created.CaseId), "CASE_NOT_FOUND", check);
        await Denied(() => service.CreateAsync(parent, Input("0980000002")), "FORBIDDEN", check);
        await Denied(() => service.CreateAsync(staff with { Role = "MEDICAL_STAFF" }, Input("0980000002")), "FORBIDDEN", check);
        await Denied(() => service.CreateAsync(staff with { Role = "ADMIN" }, Input("0980000002")), "FORBIDDEN", check);

        var blank = await service.CreateAsync(staff, Input("0980000002", "  ", "  "));
        check(blank.Address is null && blank.PrimaryContact?.Email is null, "blank optional fields normalize to null");
        var filled = await service.CreateAsync(staff, Input("+886980000003", " CONTACT@Example.Invalid ", " 合成地址 "));
        check(filled.Address == "合成地址" && filled.PrimaryContact?.Email == "contact@example.invalid" &&
            filled.PrimaryContact?.Phone == "0980000003", "provided contact/address values use existing normalization");

        var casesBefore = await db.Cases.CountAsync();
        var contactsBefore = await db.Guardians.CountAsync();
        await Denied(() => service.CreateAsync(staff, Input("0980000003")), "CONTACT_ALREADY_EXISTS", check);
        await Denied(() => service.CreateAsync(staff, Input("bad-phone")), "INVALID_PHONE", check);
        await Denied(() => service.CreateAsync(staff, Input("0980000004", "bad-email")), "INVALID_EMAIL", check);
        await Denied(() => service.CreateAsync(staff, Input("0980000004", relationship: "INVALID")), "INVALID_RELATIONSHIP", check);
        await Denied(() => service.CreateAsync(staff, Input("0980000004", address: new string('x', 301))), "INVALID_INPUT", check);
        check(await db.Cases.CountAsync() == casesBefore && await db.Guardians.CountAsync() == contactsBefore,
            "invalid or duplicate contacts never leave an orphan case");
        var separateOrganization = new EarlyInterventionCare.Api.Models.Authentication.Organization
        {
            Id = Guid.NewGuid(), Code = "NINE-FIELD-ORG", Name = "九欄隔離院所", Status = "ACTIVE"
        };
        db.Organizations.Add(separateOrganization);
        await db.SaveChangesAsync();
        var other = await service.CreateAsync(outsider with { OrganizationId = separateOrganization.Id }, Input("0980000003"));
        check(other.CaseId != filled.CaseId, "same phone in a different organization does not reuse another contact");
        await Denied(() => service.DetailAsync(staff, other.CaseId), "CASE_NOT_FOUND", check);
        await Denied(() => service.InviteAsync(staff, created.CaseId, created.PrimaryContact!.GuardianId),
            "CONTACT_EMAIL_REQUIRED", check);
        check(!await db.ParentBindingInvitations.AnyAsync(i => i.CaseId == created.CaseId),
            "missing contact email cannot issue a usable parent invitation");

        // Inject a failure in the last dependent insert in this disposable SQLite database.
        var beforeFailure = (Cases: await db.Cases.CountAsync(), Contacts: await db.Guardians.CountAsync(),
            Links: await db.CaseGuardians.CountAsync());
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_test_link BEFORE INSERT ON case_guardians " +
            "WHEN NEW.relationship = 'OTHER' BEGIN SELECT RAISE(ABORT, 'synthetic link failure'); END;");
        try
        {
            try
            {
                await service.CreateAsync(staff, Input("0980000005", relationship: "OTHER"));
                throw new InvalidOperationException("Injected relation insert unexpectedly succeeded.");
            }
            catch (DbUpdateException)
            {
                await using var fresh = new ApplicationDbContext(options);
                check(await fresh.Cases.CountAsync() == beforeFailure.Cases &&
                    await fresh.Guardians.CountAsync() == beforeFailure.Contacts &&
                    await fresh.CaseGuardians.CountAsync() == beforeFailure.Links,
                    "dependent insert failure rolls back the entire case/contact/link write");
            }
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_test_link;");
        }
        check(!db.ChangeTracker.Entries().Any(e => e.State == EntityState.Added),
            "failed creation leaves no tracked insert that a later save could persist");
        var retry = await service.CreateAsync(staff, Input("0980000005", relationship: "OTHER"));
        check(retry.PrimaryContact?.Relationship == "OTHER", "explicit retry after rollback can create a consistent case");

        await db.CaseGuardians.Where(l => l.CaseId == created.CaseId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.LinkStatus, "REVOKED"));
        check((await service.DetailAsync(staff, created.CaseId)).PrimaryContact is null,
            "detail excludes revoked primary contacts");
        var legacy = await service.CreateAsync(staff, new CaseInput
        {
            ChildName = "舊呼叫測試", NationalId = "A123456789", BirthDate = new(2021, 1, 1), Address = ""
        });
        check((await service.DetailAsync(staff, legacy.CaseId)).PrimaryContact is null,
            "legacy case creation and cases without a primary contact remain readable");
        check(db.Model.FindEntityType(typeof(EarlyInterventionCare.Api.Data.Entities.CaseRecord))!
                .FindProperty("Address")!.IsNullable &&
            db.Model.FindEntityType(typeof(EarlyInterventionCare.Api.Data.Entities.GuardianContact))!
                .FindProperty("Email")!.IsNullable, "runtime model represents omitted address and email as nullable");
    }

    public static async Task HttpAsync(HttpClient client, CaseActor staff, CaseActor parent, CaseActor outsider,
        Action<bool, string> check)
    {
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", staff.UserId.ToString());
        var request = Input("0980000010", "", "");
        using var response = await client.PostAsJsonAsync("/api/cases", request);
        var result = await response.Content.ReadFromJsonAsync<CaseDto>();
        check(response.StatusCode == HttpStatusCode.Created && result?.PrimaryContact is not null &&
            response.Headers.Location?.ToString().Contains(result.CaseId.ToString()) == true,
            "HTTP POST saves nine-field request and returns 201 with Location and primaryContact");
        using var read = await client.GetAsync(response.Headers.Location);
        var detail = await read.Content.ReadFromJsonAsync<CaseDto>();
        check(read.StatusCode == HttpStatusCode.OK && detail?.PrimaryContact?.GuardianId == result!.PrimaryContact!.GuardianId &&
            detail!.Address is null && detail.PrimaryContact!.Email is null,
            "HTTP detail reload returns the same contact with null optional fields");
        using var duplicate = await client.PostAsJsonAsync("/api/cases", request);
        check(duplicate.StatusCode == HttpStatusCode.Conflict &&
            (await duplicate.Content.ReadAsStringAsync()).Contains("CONTACT_ALREADY_EXISTS"),
            "HTTP duplicate phone returns actionable 409 rather than creating another contact");
        using var invalid = await client.PostAsJsonAsync("/api/cases", Input("bad-phone"));
        check(invalid.StatusCode == HttpStatusCode.BadRequest, "HTTP invalid nested contact is rejected");
        using var emptyContact = await client.PostAsJsonAsync("/api/cases", new
        {
            childName = "缺聯絡資料", nationalId = "A123456789", birthDate = "2022-01-01", sex = "UNKNOWN",
            primaryContact = new { displayName = "", phone = "0980000011", relationship = "MOTHER" }
        });
        check(emptyContact.StatusCode == HttpStatusCode.BadRequest, "nested required fields are validated by the HTTP pipeline");
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", outsider.UserId.ToString());
        check((await client.GetAsync(response.Headers.Location)).StatusCode == HttpStatusCode.NotFound,
            "HTTP cross-organization caller cannot read created primary contact");
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", parent.UserId.ToString());
        check((await client.PostAsJsonAsync("/api/cases", Input("0980000011"))).StatusCode == HttpStatusCode.Forbidden,
            "HTTP parent cannot create a case with a primary contact");
        client.DefaultRequestHeaders.Remove("X-Test-User");
        check((await client.PostAsJsonAsync("/api/cases", Input("0980000011"))).StatusCode == HttpStatusCode.Unauthorized,
            "HTTP anonymous creation requires authentication");
        client.DefaultRequestHeaders.Add("X-Test-User", staff.UserId.ToString());
        await ExistingPrimaryContactChecks.HttpAsync(client, staff, parent, outsider, check);
    }

    private static async Task Denied(Func<Task> action, string code, Action<bool, string> check)
    {
        try { await action(); }
        catch (CaseAccessException error) { check(error.Code == code, "nine-field " + code); return; }
        throw new InvalidOperationException("Expected " + code);
    }
}
