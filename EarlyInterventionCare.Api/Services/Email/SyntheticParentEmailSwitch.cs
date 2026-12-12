using System.Data;
using EarlyInterventionCare.Api.Data;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.Email;

internal static class SyntheticParentEmailSwitch
{
    internal const string Command = "--switch-synthetic-11-parent-email";
    private static readonly Guid ParentId = new("16000000-0000-4000-8000-000000000112");
    private static readonly Guid CaseId = new("16000000-0000-4000-8000-000000000111");
    private static readonly Guid GuardianId = new("16000000-0000-4000-8000-000000000113");
    private const string Source = ParentOtpDeliveryPolicy.Synthetic11;
    private const string Destination = ParentOtpDeliveryPolicy.Smtp11;

    internal static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length is < 1 or > 2 || args[0] != Command ||
                (args.Length == 2 && args[1] != "--apply") ||
                !Guid.TryParse(Environment.GetEnvironmentVariable("EARLYCARE_11_SWITCH_MYSQL_UUID"), out var uuid) ||
                uuid == Guid.Empty)
                throw Reject("OPTIONS");

            var connection = new MySqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("EARLYCARE_11_SWITCH_CONNECTION") ?? "");
            if (!SyntheticOtpMailbox.IsAcceptanceDatabase(connection))
                throw Reject("TARGET");
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0, 46))).Options;
            await using var db = new ApplicationDbContext(options);
            await db.Database.OpenConnectionAsync();
            await using var identity = db.Database.GetDbConnection().CreateCommand();
            identity.CommandText = "SELECT @@server_uuid";
            if (!Guid.TryParse(Convert.ToString(await identity.ExecuteScalarAsync()), out var actual) || actual != uuid)
                throw Reject("UUID");
            if (!db.Database.GetMigrations().SequenceEqual(await db.Database.GetAppliedMigrationsAsync()))
                throw Reject("MIGRATIONS");

            var changed = await SwitchAsync(db, args.Length == 2);
            Console.WriteLine(changed ? "11 isolated parent mailbox switched." :
                "11 parent mailbox checked. No changes made.");
            return 0;
        }
        catch (Exception error)
        {
            var code = error is InvalidOperationException && error.Message.StartsWith("PARENT_EMAIL_SWITCH_", StringComparison.Ordinal)
                ? error.Message : error.GetType().Name;
            Console.Error.WriteLine($"11 parent mailbox switch stopped ({code}).");
            return 1;
        }
    }

    internal static async Task<bool> SwitchAsync(ApplicationDbContext db, bool apply)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var parent = await (from user in db.Users
                            join role in db.Roles on user.RoleId equals role.Id
                            join org in db.Organizations on user.OrganizationId equals org.Id
                            where user.Id == ParentId && user.Username == "synth-11-parent" &&
                                user.Status == "ACTIVE" && role.Name == "PARENT" &&
                                org.Code == "SYNTH-RBAC-11" && org.Status == "ACTIVE"
                            select user).SingleOrDefaultAsync() ?? throw Reject("PARENT");
        var guardian = await (from entry in db.Guardians
                              join link in db.CaseGuardians on entry.GuardianId equals link.GuardianId
                              join record in db.Cases on link.CaseId equals record.CaseId
                              where entry.GuardianId == GuardianId && entry.ParentUserId == parent.Id &&
                                  entry.OrganizationId == parent.OrganizationId && record.CaseId == CaseId &&
                                  record.OrganizationId == parent.OrganizationId &&
                                  (record.CaseCode == "SYNTH-ACCEPTANCE-11" || record.CaseCode == "CASE-2026-011") &&
                                  link.IsPrimaryContact && link.LinkStatus == "ACTIVE" && link.BoundAtUtc != null &&
                                  link.RevokedAtUtc == null
                              select entry).SingleOrDefaultAsync() ?? throw Reject("PRIMARY_GUARDIAN");
        if (await db.Users.AnyAsync(u => u.Id != parent.Id && (u.NormalizedEmail == Source || u.NormalizedEmail == Destination ||
            u.Email == Source || u.Email == Destination)))
            throw Reject("DUPLICATE");
        if (await db.Guardians.AnyAsync(g => g.ParentUserId == parent.Id && g.GuardianId != GuardianId &&
            (g.Email == Source || g.Email == Destination)))
            throw Reject("OTHER_GUARDIAN");
        if (parent.Email == Destination && parent.NormalizedEmail == Destination && guardian.Email == Destination)
            return false;
        if (parent.Email != Source || parent.NormalizedEmail != Source || guardian.Email != Source)
            throw Reject("CURRENT_EMAIL");
        if (!apply) return false;

        var now = DateTime.UtcNow;
        parent.Email = parent.NormalizedEmail = Destination;
        parent.EmailVerifiedAtUtc = null;
        parent.UpdatedAtUtc = now;
        guardian.Email = Destination;
        guardian.UpdatedAtUtc = now;
        guardian.Revision = checked(guardian.Revision + 1);
        await db.ParentEmailOtpChallenges.Where(x => (x.NormalizedEmail == Source || x.NormalizedEmail == Destination) &&
            x.ConsumedAtUtc == null && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.ConsumedAtUtc, now));
        await db.ParentBindingInvitations.Where(x => x.GuardianId == GuardianId && x.TargetEmailNormalized == Source &&
            x.ConsumedAtUtc == null && x.RevokedAtUtc == null && (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now))
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAtUtc, now));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    private static InvalidOperationException Reject(string reason) => new("PARENT_EMAIL_SWITCH_" + reason);
}
