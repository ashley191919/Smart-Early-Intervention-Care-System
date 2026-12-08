using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Services.CaseTracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;

internal static class TrackingSchemaChecks
{
    private const string Baseline = "20261130160053_AddParentMvpPersistence";

    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Tracking upgrade check requires a fresh isolated schema.");
        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        var baseline = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        check(baseline.Length == 7 && baseline[^1] == Baseline, "applied the existing seven migrations first");

        var now = DateTime.UtcNow;
        var org = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var otherCase = Guid.NewGuid();
        var role = await db.Roles.Where(r => r.Name == "CASE_MANAGER").Select(r => r.Id).SingleAsync();
        db.Organizations.Add(new() { Id = org, Code = "TRACKING_SYNTH", Name = "Synthetic tracking", Status = "ACTIVE" });
        db.Users.Add(new User { Id = actor, OrganizationId = org, RoleId = role, Username = "tracking-fixture",
            PasswordHash = "synthetic-not-a-password", Status = "ACTIVE", CreatedAtUtc = now, UpdatedAtUtc = now });
        CaseRecord Case(Guid id, string code) => new() { CaseId = id, CaseCode = code, OrganizationId = org,
            ChildName = "Synthetic case", BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", CaseStatus = "NEW",
            CreatedAtUtc = now, UpdatedAtUtc = now };

        await db.SaveChangesAsync();
        // Insert the baseline rows using only columns present in migration seven.
        foreach (var item in new[] { Case(caseId, "TRACK-1"), Case(otherCase, "TRACK-2") })
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO cases (case_id, case_code, organization_id, child_name, birth_date, sex, case_status, created_at_utc, updated_at_utc)
                VALUES ({item.CaseId.ToString()}, {item.CaseCode}, {org.ToString()}, {item.ChildName}, {item.BirthDate}, {item.Sex},
                    {item.CaseStatus}, {item.CreatedAtUtc}, {item.UpdatedAtUtc})
                """);
        db.ChangeTracker.Clear();

        await db.GetService<IMigrator>().MigrateAsync("20261207071626_AddSharedCaseTracking");
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        check(applied.Length == 8 && applied.Take(7).SequenceEqual(baseline) &&
            applied[^1].EndsWith("_AddSharedCaseTracking", StringComparison.Ordinal),
            "upgrade adds only the eighth tracking migration");
        check(await db.Cases.AsNoTracking().AnyAsync(c => c.CaseId == caseId && c.CaseCode == "TRACK-1"),
            "pre-upgrade case survives");
        check((await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM information_schema.tables WHERE table_schema = DATABASE()").ToListAsync()).Single() == 27, "existing 22 tables plus four tracking tables");

        await db.Database.MigrateAsync();

        CaseTrackingAccess Access(CaseTrackingOperation operation) => new(caseId, actor, org, operation);
        var date = DateOnly.FromDateTime(now.AddDays(2)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var contacts = new ContactRecordService(new EfContactRecordStore(db), TimeProvider.System);
        var contact = await contacts.CreateAsync(Access(CaseTrackingOperation.CreateContactRecord),
            new(date, "09:15", "PHONE", "PRIMARY_CONTACT", "NEEDS_FOLLOW_UP", "Synthetic contact"));
        check((await contacts.ListAsync(Access(CaseTrackingOperation.ReadContactRecords))).Single().ContactRecordId == contact.ContactRecordId,
            "contact store writes and reads actor-scoped record");

        var appointments = new AppointmentService(new EfAppointmentStore(db), TimeProvider.System);
        var write = Access(CaseTrackingOperation.WriteAppointments);
        var appointment = await appointments.CreateAsync(write, new(date, "10:00", "INITIAL", null));
        db.ChangeTracker.Clear();
        var updated = await appointments.UpdateAsync(write, appointment.AppointmentId, new(date, "10:30", "INITIAL", "Updated", 1));
        check(updated.Revision == 2, "appointment store persists an update");
        db.ChangeTracker.Clear();
        var cancelled = await appointments.CancelAsync(write, appointment.AppointmentId, new(2));
        var savedAppointment = (await appointments.ListAsync(Access(CaseTrackingOperation.ReadAppointments))).Single();
        check(cancelled.Status == "CANCELLED" && savedAppointment.Revision == 3 &&
            savedAppointment.History.Select(h => h.ChangeType).SequenceEqual(["CREATED", "UPDATED", "CANCELLED"]) &&
            savedAppointment.History[1].Before?.AssessmentTime == "10:00" && savedAppointment.History[1].After.AssessmentTime == "10:30",
            "appointment and JSON history persist across create, update and cancel");

        var followUps = new FollowUpTaskService(new EfFollowUpTaskStore(db), TimeProvider.System);
        var followWrite = Access(CaseTrackingOperation.WriteFollowUpTasks);
        var follow = await followUps.CreateAsync(followWrite, new("Synthetic follow-up", "CONTACT", date, "NORMAL", null, contact.ContactRecordId));
        db.ChangeTracker.Clear();
        await followUps.CompleteAsync(followWrite, follow.FollowUpTaskId, new(1));
        var savedFollow = (await followUps.ListAsync(Access(CaseTrackingOperation.ReadFollowUpTasks))).Single();
        check(savedFollow.Revision == 2 && savedFollow.Status == "COMPLETED" && savedFollow.SourceContactRecordId == contact.ContactRecordId,
            "follow-up store preserves same-case source and terminal revision");

        async Task Reject<T>(T row, int number, string label) where T : class
        {
            await using var writeDb = new ApplicationDbContext(options);
            writeDb.Add(row);
            var rejected = false;
            try { await writeDb.SaveChangesAsync(); }
            catch (DbUpdateException error) when (error.InnerException is MySqlException sql && sql.Number == number)
            { rejected = true; }
            check(rejected, label);
        }
        FollowUpTask Follow(Guid target, Guid user, uint revision) => new() { FollowUpTaskId = Guid.NewGuid(),
            CaseId = target, SourceContactRecordId = contact.ContactRecordId, TaskName = "Constraint test", TaskType = "CONTACT",
            Status = "PENDING", Priority = "NORMAL", DueDate = DateOnly.FromDateTime(now), Revision = revision,
            CreatedAtUtc = now, UpdatedAtUtc = now, CreatedByUserId = user, UpdatedByUserId = user };
        await Reject(Follow(otherCase, actor, 1), 1452, "cross-case contact source is rejected by MySQL");
        await Reject(Follow(caseId, Guid.NewGuid(), 1), 1452, "unknown actor is rejected by MySQL");
        await Reject(Follow(Guid.NewGuid(), actor, 1), 1452, "unknown case is rejected by MySQL");
        await Reject(Follow(caseId, actor, 0), 3819, "revision zero is rejected by MySQL");
        await Reject(new AppointmentChange { ChangeId = Guid.NewGuid(), AppointmentId = appointment.AppointmentId,
            ChangedByUserId = actor, ChangeType = "CREATED", AfterSnapshotJson = "{}", Revision = 1, ChangedAtUtc = now },
            1062, "duplicate appointment history revision is rejected by MySQL");
    }
}
