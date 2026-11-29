using System.Net;
using System.Net.Http.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

internal static class ExistingPrimaryContactChecks
{
    static CaseCreateInput Selected(Guid id, uint? revision, string relationship = "MOTHER",
        PrimaryContactInput? contact = null) => new()
    {
        ChildName = "共用聯絡人合成孩子", BirthDate = new(2022, 1, 1), NationalId = "A123456789",
        PrimaryContact = contact,
        ExistingPrimaryContact = new() { GuardianId = id, Revision = revision, Relationship = relationship }
    };

    static CaseCreateInput New(string phone) => new()
    {
        ChildName = "第一名合成孩子", BirthDate = new(2021, 1, 1), NationalId = "A123456789",
        PrimaryContact = new() { DisplayName = "既有合成聯絡人", Phone = phone,
            Email = "guardian@example.invalid", Relationship = "FATHER" }
    };

    public static async Task ServiceAsync(ApplicationDbContext db, DbContextOptions<ApplicationDbContext> options,
        CaseGuardianService service, CaseActor staff, CaseActor parent, CaseActor outsider,
        Action<bool, string> check)
    {
        var first = await service.CreateAsync(staff, New("0980000020"));
        var original = first.PrimaryContact!;
        await db.Guardians.Where(g => g.GuardianId == original.GuardianId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ParentUserId, parent.UserId));
        var before = await db.Guardians.CountAsync();
        var second = await service.CreateAsync(staff, Selected(original.GuardianId, original.Revision));
        var third = await service.CreateAsync(staff, Selected(original.GuardianId, original.Revision, "GRANDPARENT"));
        check(first.CaseId != second.CaseId && second.CaseId != third.CaseId &&
            second.PrimaryContact?.GuardianId == original.GuardianId &&
            third.PrimaryContact?.GuardianId == original.GuardianId && await db.Guardians.CountAsync() == before,
            "existing-contact create reuses one Guardian across multiple distinct children");
        await using (var fresh = new ApplicationDbContext(options))
        {
            var guardian = await fresh.Guardians.AsNoTracking().SingleAsync(g => g.GuardianId == original.GuardianId);
            var links = await fresh.CaseGuardians.AsNoTracking().Where(l => l.GuardianId == guardian.GuardianId).ToListAsync();
            check(guardian.DisplayName == original.DisplayName && guardian.Phone == original.Phone &&
                guardian.Email == original.Email && guardian.Revision == original.Revision &&
                guardian.ParentUserId == parent.UserId, "reuse preserves existing contact identity and revision");
            check(links.Count == 3 && links.All(l => l.IsPrimaryContact && l.LinkStatus == "ACTIVE" &&
                l.BoundAtUtc == null && l.RevokedAtUtc == null), "each new child has one unbound primary relationship");
            check(links.Single(l => l.CaseId == first.CaseId).Relationship == "FATHER" &&
                links.Single(l => l.CaseId == second.CaseId).Relationship == "MOTHER" &&
                links.Single(l => l.CaseId == third.CaseId).Relationship == "GRANDPARENT",
                "relationship is per child rather than overwritten on the shared Guardian");
            check(!await fresh.ParentBindingInvitations.AnyAsync(i => i.CaseId == second.CaseId),
                "create with existing contact neither consumes nor issues a binding invitation");
        }
        var detail = await service.DetailAsync(staff, second.CaseId);
        check(detail.PrimaryContact == second.PrimaryContact, "fresh detail returns selected existing primary contact");
        await Denied(() => service.DetailAsync(parent, second.CaseId), 404, "CASE_NOT_FOUND", check);
        await Denied(() => service.DetailAsync(outsider, second.CaseId), 404, "CASE_NOT_FOUND", check);
        check(db.Database.CurrentTransaction is null, "standalone existing-contact transaction is disposed after success");

        var counts = (Cases: await db.Cases.CountAsync(), Links: await db.CaseGuardians.CountAsync());
        await Denied(() => service.CreateAsync(staff, Selected(original.GuardianId, 0, contact: New("0980000021").PrimaryContact)),
            400, "INVALID_PRIMARY_CONTACT", check);
        await Denied(() => service.CreateAsync(staff, Selected(Guid.Empty, 0)), 400, "INVALID_PRIMARY_CONTACT", check);
        await Denied(() => service.CreateAsync(staff, Selected(original.GuardianId, null)), 400, "INVALID_PRIMARY_CONTACT", check);
        await Denied(() => service.CreateAsync(staff, Selected(original.GuardianId, 0, "INVALID")),
            400, "INVALID_RELATIONSHIP", check);
        await Denied(() => service.CreateAsync(staff, Selected(Guid.NewGuid(), 0)), 404, "GUARDIAN_NOT_FOUND", check);
        await Denied(() => service.CreateAsync(outsider, Selected(original.GuardianId, 0)), 404, "GUARDIAN_NOT_FOUND", check);
        foreach (var role in new[] { "PARENT", "MEDICAL_STAFF", "ADMIN", "TEACHER" })
            await Denied(() => service.CreateAsync(staff with { Role = role }, Selected(original.GuardianId, 0)),
                403, "FORBIDDEN", check);
        await db.Guardians.Where(g => g.GuardianId == original.GuardianId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Revision, g => g.Revision + 1));
        await Denied(() => service.CreateAsync(staff, Selected(original.GuardianId, 0)), 409, "REVISION_CONFLICT", check);
        check(await db.Cases.CountAsync() == counts.Cases && await db.CaseGuardians.CountAsync() == counts.Links,
            "invalid, cross-organization and stale selections never leave a new case or relationship");
        check(db.Database.CurrentTransaction is null, "rejected existing selections dispose the transaction");

        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_reused_link BEFORE INSERT ON case_guardians " +
            "WHEN NEW.relationship = 'OTHER' BEGIN SELECT RAISE(ABORT, 'synthetic reused-link failure'); END;");
        try
        {
            try
            {
                await service.CreateAsync(staff, Selected(original.GuardianId, 1, "OTHER"));
                throw new InvalidOperationException("Injected insert unexpectedly succeeded.");
            }
            catch (DbUpdateException)
            {
                await using var fresh = new ApplicationDbContext(options);
                check(await fresh.Cases.CountAsync() == counts.Cases &&
                    await fresh.CaseGuardians.CountAsync() == counts.Links &&
                    await fresh.Guardians.CountAsync() == before,
                    "failed reused relationship rolls back the new Case and preserves all existing rows");
                var preserved = await fresh.Guardians.AsNoTracking().SingleAsync(g => g.GuardianId == original.GuardianId);
                check(preserved.Revision == 1 && preserved.ParentUserId == parent.UserId &&
                    preserved.Email == original.Email, "rollback never changes or removes the reused Guardian");
            }
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_reused_link;"); }
        check(!db.ChangeTracker.Entries().Any(e => e.State == EntityState.Added) && db.Database.CurrentTransaction is null,
            "failed existing-contact create leaves no pending insert or transaction");
        var retry = await service.CreateAsync(staff, Selected(original.GuardianId, 1, "OTHER"));
        check(retry.PrimaryContact?.Revision == 1 && retry.PrimaryContact.Relationship == "OTHER",
            "explicit retry after known rollback accepts a refreshed contact revision");
        var firstInvitation = await service.InviteAsync(staff, first.CaseId, original.GuardianId);
        await service.BindAsync(parent, firstInvitation.Code);
        check((await service.DetailAsync(parent, first.CaseId)).CaseId == first.CaseId,
            "parent can bind the first child using its own invitation");
        await Denied(() => service.DetailAsync(parent, second.CaseId), 404, "CASE_NOT_FOUND", check);
        var secondInvitation = await service.InviteAsync(staff, second.CaseId, original.GuardianId);
        await service.BindAsync(parent, secondInvitation.Code);
        var visible = await service.ParentCasesAsync(parent);
        check(visible.Any(c => c.CaseId == first.CaseId) && visible.Any(c => c.CaseId == second.CaseId) &&
            visible.All(c => c.CaseId != third.CaseId),
            "only separately bound children appear in the same parent's child switcher");
        await service.RevokeLinkAsync(staff, first.CaseId, original.GuardianId);
        await service.RevokeLinkAsync(staff, second.CaseId, original.GuardianId);
        check(!(await service.ParentCasesAsync(parent)).Any(c => c.CaseId == first.CaseId || c.CaseId == second.CaseId),
            "revoking the test bindings removes access without removing shared contact records");
    }

    public static async Task HttpAsync(HttpClient client, CaseActor staff, CaseActor parent, CaseActor outsider,
        Action<bool, string> check)
    {
        void As(CaseActor? actor)
        {
            client.DefaultRequestHeaders.Remove("X-Test-User");
            if (actor is not null) client.DefaultRequestHeaders.Add("X-Test-User", actor.UserId.ToString());
        }
        async Task Reject(object request, HttpStatusCode status, string? code)
        {
            using var response = await client.PostAsJsonAsync("/api/cases", request);
            check(response.StatusCode == status && (code is null ||
                (await response.Content.ReadAsStringAsync()).Contains('"' + code + '"')),
                "existing-contact HTTP " + (int)status + " " + (code ?? "validation/challenge"));
        }
        As(staff);
        using var firstResponse = await client.PostAsJsonAsync("/api/cases", New("0980000022"));
        var original = (await firstResponse.Content.ReadFromJsonAsync<CaseDto>())!.PrimaryContact!;
        using var contactsResponse = await client.GetAsync("/api/guardians?page=1&pageSize=100");
        var contacts = await contactsResponse.Content.ReadFromJsonAsync<ParentProfileDto[]>();
        check(contactsResponse.StatusCode == HttpStatusCode.OK && contacts!.Any(g =>
            g.GuardianId == original.GuardianId && g.Revision == original.Revision),
            "medical contact selection endpoint supplies server GuardianId and revision");
        using var response = await client.PostAsJsonAsync("/api/cases", Selected(original.GuardianId, original.Revision));
        var created = await response.Content.ReadFromJsonAsync<CaseDto>();
        check(response.StatusCode == HttpStatusCode.Created && created?.PrimaryContact?.GuardianId == original.GuardianId &&
            created.PrimaryContact.Relationship == "MOTHER" && created.PrimaryContact.DisplayName == original.DisplayName &&
            response.Headers.Location?.ToString().Contains(created.CaseId.ToString()) == true,
            "existing-contact HTTP create returns 201, Location and persisted selected contact");
        using var read = await client.GetAsync(response.Headers.Location);
        check(read.StatusCode == HttpStatusCode.OK &&
            (await read.Content.ReadFromJsonAsync<CaseDto>())?.PrimaryContact == created!.PrimaryContact,
            "HTTP requery returns new child with shared Guardian");
        await Reject(Selected(original.GuardianId, original.Revision + 1), HttpStatusCode.Conflict, "REVISION_CONFLICT");
        await Reject(Selected(Guid.NewGuid(), 0), HttpStatusCode.NotFound, "GUARDIAN_NOT_FOUND");
        await Reject(Selected(Guid.Empty, 0), HttpStatusCode.BadRequest, "INVALID_PRIMARY_CONTACT");
        await Reject(Selected(original.GuardianId, 0, contact: New("0980000023").PrimaryContact),
            HttpStatusCode.BadRequest, "INVALID_PRIMARY_CONTACT");
        await Reject(new { childName = "缺版本合成孩子", birthDate = "2022-01-01", nationalId = "A123456789",
            existingPrimaryContact = new { guardianId = original.GuardianId, relationship = "MOTHER" } },
            HttpStatusCode.BadRequest, null);
        await Reject(Selected(original.GuardianId, 0, "INVALID"), HttpStatusCode.BadRequest, null);
        As(outsider);
        await Reject(Selected(original.GuardianId, 0), HttpStatusCode.NotFound, "GUARDIAN_NOT_FOUND");
        As(parent);
        await Reject(Selected(original.GuardianId, 0), HttpStatusCode.Forbidden, "FORBIDDEN");
        check((await client.GetAsync(response.Headers.Location)).StatusCode == HttpStatusCode.NotFound,
            "HTTP selecting an already identified Guardian never grants parent access to a new child");
        As(null);
        await Reject(Selected(original.GuardianId, 0), HttpStatusCode.Unauthorized, null);
        As(staff);
    }

    static async Task Denied(Func<Task> action, int status, string code, Action<bool, string> check)
    {
        try { await action(); }
        catch (CaseAccessException ex) { check(ex.Status == status && ex.Code == code, "existing-contact " + status + " " + code); return; }
        throw new InvalidOperationException("Expected " + code);
    }
}
