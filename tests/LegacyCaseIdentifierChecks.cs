using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

internal static class LegacyCaseIdentifierChecks
{
    public static async Task RunAsync(ApplicationDbContext db, DbContextOptions<ApplicationDbContext> options,
        CaseGuardianService service, HttpClient client, CaseActor staff, CaseActor parent, CaseActor outsider,
        Action<bool, string> check)
    {
        // Synthetic imported record, created only in the disposable test database.
        var legacy = new CaseRecord
        {
            CaseId = Guid.NewGuid(), OrganizationId = staff.OrganizationId, CaseCode = "LEGACY-NULL-" + Guid.NewGuid().ToString("N"),
            ChildName = "缺身分證的合成舊個案", BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", NationalId = null,
            CaseStatus = "NEW", Revision = 7, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.Cases.Add(legacy);
        await db.SaveChangesAsync();
        await using (var fresh = new ApplicationDbContext(options))
        {
            var row = await fresh.Cases.AsNoTracking().SingleAsync(c => c.CaseId == legacy.CaseId);
            check(row.NationalId is null && row.Revision == 7,
                "new context materializes a legacy NULL identifier without inventing data or resetting its revision");
        }
        check((await service.DetailAsync(staff, legacy.CaseId)).NationalId is null,
            "medical detail preserves legacy NULL nationalId");
        check((await service.ListAsync(staff, 1, 100)).Single(c => c.CaseId == legacy.CaseId).NationalId is null,
            "medical list includes legacy NULL identifier");
        await Denied(() => service.DetailAsync(outsider, legacy.CaseId), 404, "CASE_NOT_FOUND", check);
        await Denied(() => service.DetailAsync(parent, legacy.CaseId), 404, "CASE_NOT_FOUND", check);

        var count = await db.Cases.CountAsync();
        foreach (var value in new string?[] { null, "", "   ", "A123456788" })
            await Denied(() => service.CreateAsync(staff, new CaseCreateInput
            {
                ChildName = "不合法新案", BirthDate = new(2022, 1, 1), NationalId = value!
            }), 400, "INVALID_INPUT", check);
        check(await db.Cases.CountAsync() == count, "nullable persistence never relaxes new-case service validation");

        void As(CaseActor? actor)
        {
            client.DefaultRequestHeaders.Remove("X-Test-User");
            if (actor is not null) client.DefaultRequestHeaders.Add("X-Test-User", actor.UserId.ToString());
        }
        As(staff);
        using (var detail = await client.GetAsync("/api/cases/" + legacy.CaseId))
        {
            using var json = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
            check(detail.StatusCode == HttpStatusCode.OK && json.RootElement.GetProperty("nationalId").ValueKind == JsonValueKind.Null &&
                json.RootElement.GetProperty("revision").GetUInt32() == 7,
                "HTTP legacy detail returns explicit JSON null and preserves a nonzero revision");
        }
        using (var list = await client.GetAsync("/api/cases?page=1&pageSize=100"))
        {
            var rows = await list.Content.ReadFromJsonAsync<CaseDto[]>();
            check(list.StatusCode == HttpStatusCode.OK && rows!.Single(c => c.CaseId == legacy.CaseId).NationalId is null,
                "HTTP list remains a readable array containing legacy null identifiers");
        }
        foreach (var value in new string?[] { null, "", "   ", "A123456788" })
        {
            using var rejected = await client.PostAsJsonAsync("/api/cases", new
            {
                childName = "缺證號合成新案", birthDate = "2022-01-01", sex = "UNKNOWN", nationalId = value
            });
            check(rejected.StatusCode == HttpStatusCode.BadRequest, "HTTP create rejects missing/invalid nationalId");
        }
        using (var omitted = await client.PostAsJsonAsync("/api/cases", new { childName = "省略證號", birthDate = "2022-01-01" }))
            check(omitted.StatusCode == HttpStatusCode.BadRequest, "HTTP create rejects omitted nationalId");
        check(await db.Cases.CountAsync() == count, "rejected HTTP requests leave no new case");
        As(outsider);
        check((await client.GetAsync("/api/cases/" + legacy.CaseId)).StatusCode == HttpStatusCode.NotFound,
            "nullable legacy identifier does not weaken HTTP cross-organization scope");
        As(null);
        check((await client.GetAsync("/api/cases/" + legacy.CaseId)).StatusCode == HttpStatusCode.Unauthorized,
            "nullable legacy identifier does not weaken HTTP authentication");

        var contact = await service.AddGuardianAsync(staff, legacy.CaseId, new GuardianInput
        {
            DisplayName = "合成舊案家長", Phone = "0980000031", Email = parent.Email,
            Relationship = "MOTHER", IsPrimaryContact = true
        });
        var invite = await service.InviteAsync(staff, legacy.CaseId, contact.GuardianId);
        var bound = await service.BindAsync(parent, invite.Code);
        check(bound.CaseId == legacy.CaseId && bound.NationalId is null,
            "legal per-child binding can return a legacy case without an identifier");
        check((await service.ParentCasesAsync(parent)).Single(c => c.CaseId == legacy.CaseId).NationalId is null,
            "scoped parent Case DTO preserves null without fabricating a national identifier");
        As(parent);
        using (var children = await client.GetAsync("/api/parent/cases?page=1&pageSize=100"))
        {
            var rows = await children.Content.ReadFromJsonAsync<ParentCaseDto[]>();
            check(children.StatusCode == HttpStatusCode.OK && rows!.Single(c => c.CaseId == legacy.CaseId).NationalId is null,
                "HTTP bound-child list serializes the legacy nationalId as null");
        }
        await service.RevokeLinkAsync(staff, legacy.CaseId, contact.GuardianId);
        check((await client.GetAsync("/api/cases/" + legacy.CaseId)).StatusCode == HttpStatusCode.NotFound,
            "revoked parent cannot read the legacy case");
        As(staff);

        await Denied(() => service.UpdateAsync(staff, legacy.CaseId, new CaseUpdateInput
        {
            ChildName = legacy.ChildName, BirthDate = legacy.BirthDate, NationalId = null!, Revision = 7
        }), 400, "INVALID_INPUT", check);
        var unchanged = await service.DetailAsync(staff, legacy.CaseId);
        check(unchanged.Revision == 7 && unchanged.NationalId is null, "reads and invalid writes never backfill legacy data");
        var updated = await service.UpdateAsync(staff, legacy.CaseId, new CaseUpdateInput
        {
            ChildName = legacy.ChildName, BirthDate = legacy.BirthDate, NationalId = "A123456789", Revision = 7
        });
        check(updated.Revision == 8 && updated.NationalId == "A123456789",
            "explicit valid update increments the existing revision instead of restarting at zero");
        await Denied(() => service.UpdateAsync(staff, legacy.CaseId, new CaseUpdateInput
        {
            ChildName = legacy.ChildName, BirthDate = legacy.BirthDate, NationalId = "A123456789", Revision = 7
        }), 409, "REVISION_CONFLICT", check);
        var created = await service.CreateAsync(staff, new CaseCreateInput
        {
            ChildName = "有效新案版本零", BirthDate = new(2022, 1, 1), NationalId = "A123456789"
        });
        check(created.Revision == 0 && created.NationalId == "A123456789", "new case still starts with revision zero and a valid identifier");

        // Build provider metadata only; no connection opened and no Migration executed.
        await using var mysql = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseMySql("Server=localhost;Database=offline;User=x;Password=x", new MySqlServerVersion(new Version(8, 4, 11))).Options);
        var entity = mysql.Model.FindEntityType(typeof(CaseRecord))!;
        check(entity.FindProperty(nameof(CaseRecord.NationalId))!.IsNullable,
            "MySQL runtime mapping permits legacy NULL national_id");
        var revision = entity.FindProperty(nameof(CaseRecord.Revision))!;
        check(revision.ClrType == typeof(uint) && !revision.IsNullable && revision.GetColumnType() == "int unsigned" &&
            Equals(revision.GetDefaultValue(), 0u) && revision.IsConcurrencyToken,
            "MySQL revision mapping is unsigned, nonnullable, default zero and concurrency controlled");
    }

    static async Task Denied(Func<Task> action, int status, string code, Action<bool, string> check)
    {
        try { await action(); }
        catch (CaseAccessException ex) { check(ex.Status == status && ex.Code == code, "legacy-case " + code); return; }
        throw new InvalidOperationException("Expected " + code);
    }
}
