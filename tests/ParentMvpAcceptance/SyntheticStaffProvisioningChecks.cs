using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

internal static class SyntheticStaffProvisioningChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, string connection, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Synthetic staff checks require a fresh isolated schema.");
        await db.Database.MigrateAsync();
        await db.Database.OpenConnectionAsync();
        await using var identity = db.Database.GetDbConnection().CreateCommand();
        identity.CommandText = "SELECT @@server_uuid;";
        var uuid = Convert.ToString(await identity.ExecuteScalarAsync())!;
        await db.Database.CloseConnectionAsync();

        var names = (from team in new[] { "07", "11" }
                     from title in new[] { "case-manager", "doctor", "therapist" }
                     select $"synth-{team}-{title}").ToArray();
        var credentials = names.ToDictionary(n => n, _ => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        async Task Run(string expected, string targetUuid, bool success)
        {
            var dir = AppContext.BaseDirectory;
            var command = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "exec", "--runtimeconfig", Path.Combine(dir, "ParentMvpAcceptance.runtimeconfig.json"),
                "--depsfile", Path.Combine(dir, "ParentMvpAcceptance.deps.json"),
                Path.Combine(dir, "EarlyInterventionCare.Api.dll"), "--provision-synthetic-staff" })
                command.ArgumentList.Add(arg);
            command.Environment["EARLYCARE_TEST_STAFF_CONNECTION"] = connection;
            command.Environment["EARLYCARE_TEST_STAFF_MYSQL_UUID"] = targetUuid;
            using var process = Process.Start(command) ?? throw new InvalidOperationException("Cannot start test CLI.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(credentials));
            process.StandardInput.Close();
            await process.WaitForExitAsync();
            var result = await output + await errors;
            var passed = (process.ExitCode == 0) == success && result.Contains(expected, StringComparison.Ordinal);
            check(passed, "CLI outcome " + expected);
            if (!passed)
                throw new InvalidOperationException("Unexpected CLI outcome. " +
                    (credentials.Values.Any(result.Contains) ? "Output redacted." : result));
            check(credentials.Values.All(value => !result.Contains(value, StringComparison.Ordinal)), "CLI protects passwords");
        }

        await Run("TEST_STAFF_SERVER_UUID_MISMATCH", Guid.NewGuid().ToString(), false);
        var managerRole = await db.Roles.Where(r => r.Name == "CASE_MANAGER").Select(r => r.Id).SingleAsync();
        var otherOrg = new Organization { Id = Guid.NewGuid(), Code = "OTHER_ISOLATED", Name = "Synthetic unmanaged" };
        var unmanaged = new User { Id = Guid.NewGuid(), OrganizationId = otherOrg.Id, RoleId = managerRole,
            Username = "synthetic-unmanaged", PasswordHash = "fixture-only" };
        db.AddRange(otherOrg, unmanaged);
        await db.SaveChangesAsync();
        await Run("TEST_STAFF_UNMANAGED_ROLE_MEMBERS", uuid, false);
        check(!await db.RolePermissions.AnyAsync() && !await db.Set<MedicalPersonnelQualification>().AnyAsync(),
            "unmanaged role holder blocks any changes");
        db.Remove(unmanaged);
        await db.SaveChangesAsync();

        await Run("6 created, 0 already configured", uuid, true);
        var first = await db.Users.AsNoTracking().OrderBy(u => u.Username).ToArrayAsync();
        await Run("0 created, 6 already configured", uuid, true);
        var second = await db.Users.AsNoTracking().OrderBy(u => u.Username).ToArrayAsync();
        check(first.Length == 6 && first.Select(u => (u.Id, u.PasswordHash)).SequenceEqual(second.Select(u => (u.Id, u.PasswordHash))) &&
            second.Select(u => u.PasswordHash).Distinct().Count() == 6 && second.All(u => u.Email is null && u.Phone is null),
            "rerun keeps identities and individual password hashes without contact data");
        var organizations = await db.Organizations.Where(o => o.Code.StartsWith("SYNTH-RBAC-")).AsNoTracking().ToArrayAsync();
        check(organizations.Length == 2 && organizations.All(o => o.CreatedAtUtc.Year >= 2026 &&
            o.CreatedAtUtc == o.UpdatedAtUtc), "synthetic organizations have creation audit timestamps");
        var profiles = await db.Set<MedicalPersonnelQualification>().AsNoTracking().ToArrayAsync();
        check(profiles.Length == 4 && profiles.Count(p => p.ProfessionalType == "DOCTOR") == 2 &&
            profiles.Count(p => p.ProfessionalType == "THERAPIST") == 2 &&
            profiles.All(p => p.QualifiedEvaluator && p.DisplayName.StartsWith("Synthetic test only", StringComparison.Ordinal) &&
                second.Single(u => u.Id == p.UserId).OrganizationId == p.OrganizationId), "only four managed evaluators qualified");

        var permissionService = new PermissionService(db);
        foreach (var user in second)
        {
            var permissions = await permissionService.GetPermissionsAsync(user.Id);
            var manages = user.Username.EndsWith("case-manager", StringComparison.Ordinal);
            check(permissions.Count == (manages ? 18 : 9) &&
                permissions.Contains("case.sensitive.read") == manages &&
                permissions.Contains("case.dashboard.read") && permissions.Contains("form.export") &&
                permissions.Contains("questionnaire.result.read") && permissions.Contains("case.assignment.manage") == manages &&
                permissions.Contains("form.assign") == manages && permissions.Contains("case.status.update") == manages &&
                permissions.Contains("case.follow_up_task.write") == manages, "explicit permission matrix for provisioned role");
        }
        check(!await db.RolePermissions.AnyAsync(r => r.Role.Name == "ADMIN" || r.Role.Name == "PARENT" || r.Role.Name == "TEACHER"),
            "ADMIN, PARENT and TEACHER grants remain isolated");

        var login = new AuthenticationService(db, new JwtTokenService(
            new JwtOptions { Issuer = "synthetic-provision", Audience = "synthetic-provision", ExpirationMinutes = 5 },
            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32))));
        check(await login.LoginAsync(new() { Username = names[0], OrganizationCode = "SYNTH-RBAC-07", Password = credentials[names[0]] }) is not null &&
            await login.LoginAsync(new() { Username = names[0], OrganizationCode = "SYNTH-RBAC-11", Password = credentials[names[0]] }) is null,
            "provisioned credentials work only in the matching test organization");

        var previous = credentials[names[0]];
        credentials[names[0]] = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        await Run("TEST_STAFF_ACCOUNT_CONFLICT", uuid, false);
        check(await db.Users.AsNoTracking().CountAsync() == 6 &&
            BCrypt.Net.BCrypt.Verify(previous, (await db.Users.AsNoTracking().SingleAsync(u => u.Username == names[0])).PasswordHash),
            "conflict preserves existing credentials");
    }
}
