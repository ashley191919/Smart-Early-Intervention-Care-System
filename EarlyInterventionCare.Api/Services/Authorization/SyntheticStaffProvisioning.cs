using System.Data;
using System.Text;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.Authorization;

internal static class SyntheticStaffProvisioning
{
    internal const string Command = "--provision-synthetic-staff";
    private static readonly string[] ReadPermissions =
    [
        "case.read", "case.contact_record.read", "case.appointment.read", "case.follow_up_task.read",
        "case.status_history.read", "questionnaire.task.read", "questionnaire.result.read", "form.export", "case.dashboard.read"
    ];
    private static readonly string[] ManagePermissions =
    [
        "case.update", "case.contact_record.create", "case.appointment.write", "case.follow_up_task.write",
        "case.status.update", "case.assignment.read", "case.assignment.manage", "form.assign",
        Cases.CaseGuardianService.SensitiveReadPermission
    ];
    private static readonly string[] Teams = ["07", "11"];
    private static readonly string[] Titles = ["case-manager", "doctor", "therapist"];

    internal static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length != 1 || !Console.IsInputRedirected ||
                !Guid.TryParse(Environment.GetEnvironmentVariable("EARLYCARE_TEST_STAFF_MYSQL_UUID"), out var uuid) ||
                uuid == Guid.Empty)
                throw Reject("TEST_STAFF_EXPLICIT_TARGET_REQUIRED");

            var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("EARLYCARE_TEST_STAFF_CONNECTION") ?? "");
            if (!SyntheticQuestionnaireImport.IsApprovedTarget(connection))
                throw Reject("TEST_STAFF_TARGET_REJECTED");

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0, 46))).Options;
            await using var db = new ApplicationDbContext(options);
            await db.Database.OpenConnectionAsync();
            await using var identity = db.Database.GetDbConnection().CreateCommand();
            identity.CommandText = "SELECT @@server_uuid;";
            if (!Guid.TryParse(Convert.ToString(await identity.ExecuteScalarAsync()), out var actual) || actual != uuid)
                throw Reject("TEST_STAFF_SERVER_UUID_MISMATCH");
            if (!db.Database.GetMigrations().SequenceEqual(await db.Database.GetAppliedMigrationsAsync()))
                throw Reject("TEST_STAFF_SCHEMA_NOT_READY");

            var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await Console.In.ReadToEndAsync())
                ?? throw Reject("TEST_STAFF_INVALID_INPUT");
            var count = await ProvisionAsync(db, credentials);
            Console.WriteLine($"Synthetic test staff: {count} created, {6 - count} already configured.");
            return 0;
        }
        catch (Exception error)
        {
            var code = error is InvalidOperationException && error.Message.StartsWith("TEST_STAFF_", StringComparison.Ordinal)
                ? error.Message : error.GetType().Name;
            Console.Error.WriteLine($"Synthetic test staff configuration failed ({code}).");
            return 1;
        }
    }

    private static async Task<int> ProvisionAsync(ApplicationDbContext db, IReadOnlyDictionary<string, string> passwords)
    {
        var people = (from team in Teams
                      from index in Enumerable.Range(0, Titles.Length)
                      select new { Team = team, Index = index, Username = $"synth-{team}-{Titles[index]}",
                          Id = FixedId(team, index + 1) }).ToArray();
        if (passwords.Count != people.Length ||
            people.Any(p => !passwords.TryGetValue(p.Username, out var password) || string.IsNullOrWhiteSpace(password) ||
                Encoding.UTF8.GetByteCount(password) is < 16 or > 72 || password.Any(char.IsControl)) ||
            passwords.Values.Distinct(StringComparer.Ordinal).Count() != people.Length)
            throw Reject("TEST_STAFF_INVALID_INPUT");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var roles = await db.Roles.Where(r => r.Name == "CASE_MANAGER" || r.Name == "MEDICAL_STAFF")
            .ToDictionaryAsync(r => r.Name, r => r.Id);
        var manager = roles["CASE_MANAGER"];
        var medical = roles["MEDICAL_STAFF"];
        var ids = people.Select(p => p.Id).ToArray();
        // These are global role grants in this schema. Refuse to expand any unmanaged staff account.
        if (await db.Users.AnyAsync(u => (u.RoleId == manager || u.RoleId == medical) && !ids.Contains(u.Id)))
            throw Reject("TEST_STAFF_UNMANAGED_ROLE_MEMBERS");

        var managerCodes = ReadPermissions.Concat(ManagePermissions).ToArray();
        var present = await db.RolePermissions.Where(r => r.RoleId == manager || r.RoleId == medical)
            .Select(r => new { r.RoleId, Code = r.Permission.Name }).ToArrayAsync();
        if (present.Any(r => !(r.RoleId == manager ? managerCodes : ReadPermissions).Contains(r.Code, StringComparer.Ordinal)))
            throw Reject("TEST_STAFF_ROLE_GRANT_CONFLICT");
        foreach (var code in managerCodes)
        {
            var permission = await db.Permissions.SingleOrDefaultAsync(p => p.Name == code);
            if (permission is not null && permission.Name != code)
                throw Reject("TEST_STAFF_PERMISSION_CONFLICT");
            if (permission is null)
            {
                permission = new Permission { Id = Guid.NewGuid(), Name = code };
                db.Permissions.Add(permission);
            }
            if (!present.Any(p => p.RoleId == manager && p.Code == code))
                db.RolePermissions.Add(new RolePermission { RoleId = manager, PermissionId = permission.Id });
            if (ReadPermissions.Contains(code) && !present.Any(p => p.RoleId == medical && p.Code == code))
                db.RolePermissions.Add(new RolePermission { RoleId = medical, PermissionId = permission.Id });
        }

        var now = DateTime.UtcNow;
        foreach (var team in Teams)
        {
            var id = FixedId(team, 0);
            var code = $"SYNTH-RBAC-{team}";
            var name = $"Synthetic test only {team}";
            var org = await db.Organizations.SingleOrDefaultAsync(o => o.Id == id || o.Code == code);
            if (org is null)
                db.Organizations.Add(new Organization { Id = id, Code = code, Name = name, CreatedAtUtc = now, UpdatedAtUtc = now });
            else if (org.Id != id || org.Code != code || org.Name != name || org.Status != "ACTIVE")
                throw Reject("TEST_STAFF_ORGANIZATION_CONFLICT");
        }
        var created = 0;
        foreach (var person in people)
        {
            var orgId = FixedId(person.Team, 0);
            var roleId = person.Index == 0 ? manager : medical;
            var account = await db.Users.SingleOrDefaultAsync(u => u.Id == person.Id || u.Username == person.Username);
            if (account is null)
            {
                db.Users.Add(new User { Id = person.Id, OrganizationId = orgId, RoleId = roleId, Username = person.Username,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(passwords[person.Username]), CreatedAtUtc = now, UpdatedAtUtc = now });
                created++;
            }
            else if (account.Id != person.Id || account.OrganizationId != orgId || account.RoleId != roleId ||
                account.Username != person.Username || account.Status != "ACTIVE" ||
                !BCrypt.Net.BCrypt.Verify(passwords[person.Username], account.PasswordHash))
                throw Reject("TEST_STAFF_ACCOUNT_CONFLICT");

            if (person.Index == 0) continue;
            var type = person.Index == 1 ? "DOCTOR" : "THERAPIST";
            var display = person.Team == "07"
                ? (type == "DOCTOR" ? "林雅雯" : "陳柏安")
                : (type == "DOCTOR" ? "王怡君" : "張承恩");
            var legacyDisplay = $"Synthetic test only {person.Team} {type}";
            const string specialty = "Synthetic acceptance only";
            var profile = await db.Set<MedicalPersonnelQualification>().FindAsync(person.Id);
            if (profile is null)
                db.Add(new MedicalPersonnelQualification { UserId = person.Id, OrganizationId = orgId,
                    DisplayName = display, Specialty = specialty, ProfessionalType = type, QualifiedEvaluator = true });
            else if (profile.OrganizationId != orgId || (profile.DisplayName != display && profile.DisplayName != legacyDisplay) || profile.Specialty != specialty ||
                profile.ProfessionalType != type || !profile.QualifiedEvaluator)
                throw Reject("TEST_STAFF_QUALIFICATION_CONFLICT");
            else profile.DisplayName = display;
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return created;
    }

    private static Guid FixedId(string team, int index) => Guid.Parse($"15000000-0000-4000-8000-000000000{team}{index}");
    private static InvalidOperationException Reject(string code) => new(code);
}
