using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Models.Authorization;
using EarlyInterventionCare.Api.Services.Authorization;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static class CaseOperationAuthorizationChecks
{
    private const string Permission = "case.read";

    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(options);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Authorization checks require a fresh isolated schema.");
        await db.GetService<IMigrator>().MigrateAsync("20261207071626_AddSharedCaseTracking");

        var now = DateTime.UtcNow;
        var org = new Organization { Id = Guid.NewGuid(), Code = "AUTH_SYNTH", Name = "Synthetic", Status = "ACTIVE" };
        var foreign = new Organization { Id = Guid.NewGuid(), Code = "AUTH_FOREIGN", Name = "Synthetic", Status = "ACTIVE" };
        var role = await db.Roles.SingleAsync(r => r.Name == "CASE_MANAGER");
        var staff = new User { Id = Guid.NewGuid(), OrganizationId = org.Id, RoleId = role.Id,
            Username = "auth-synth", PasswordHash = "not-a-login-password", Status = "ACTIVE",
            CreatedAtUtc = now, UpdatedAtUtc = now };
        var permission = await db.Permissions.SingleOrDefaultAsync(p => p.Name == Permission);
        if (permission is null)
        {
            permission = new Permission { Id = Guid.NewGuid(), Name = Permission };
            db.Permissions.Add(permission);
        }
        if (!await db.RolePermissions.AnyAsync(p => p.RoleId == role.Id && p.PermissionId == permission.Id))
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });

        CaseRecord Case(string code, Guid organization) => new() { CaseId = Guid.NewGuid(), CaseCode = code,
            OrganizationId = organization, ChildName = "Synthetic", BirthDate = new(2022, 1, 1),
            Sex = "UNKNOWN", CaseStatus = "NEW", CreatedAtUtc = now, UpdatedAtUtc = now };
        var managed = Case("CASE-AUTH-1", org.Id);
        var unrelated = Case("CASE-AUTH-2", org.Id);
        var outside = Case("CASE-AUTH-3", foreign.Id);
        db.Organizations.AddRange(org, foreign);
        var medicalRole = await db.Roles.SingleAsync(r => r.Name == "MEDICAL_STAFF");
        User Evaluator(string username, Guid tenant) => new() { Id = Guid.NewGuid(), OrganizationId = tenant,
            RoleId = medicalRole.Id, Username = username, PasswordHash = "fixture-only", Status = "ACTIVE",
            CreatedAtUtc = now, UpdatedAtUtc = now };
        var evaluator = Evaluator("assessment-evaluator", org.Id);
        var outsider = Evaluator("assessment-outsider", foreign.Id);
        db.Users.AddRange(staff, evaluator, outsider);
        if (!await db.RolePermissions.AnyAsync(p => p.RoleId == medicalRole.Id && p.PermissionId == permission.Id))
            db.RolePermissions.Add(new RolePermission { RoleId = medicalRole.Id, PermissionId = permission.Id });
        db.Cases.AddRange(managed, unrelated, outside);


        var baseline = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("20261207081054_AddAssessmentAssignments");
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        check(baseline.Length == 8 && applied.Length == 9 && applied.Take(8).SequenceEqual(baseline) &&
            applied[^1].EndsWith("_AddAssessmentAssignments", StringComparison.Ordinal), "isolated eighth-to-ninth migration");
        await db.Database.MigrateAsync();
        await db.SaveChangesAsync();
        var authentication = new FixtureAuthentication();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(authentication).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        var directory = new FixturePersonnel(new(evaluator.Id, org.Id, "MEDICAL_STAFF", true, true, true,
            "Synthetic evaluator", "Synthetic profession", "Synthetic specialty"));
        var scope = new EfAssessmentCaseRelationshipSource(db, directory);
        var authorizer = new CaseOperationAuthorizer(new HttpContextAccessor { HttpContext = context },
            new CaseAccessService(db), new PermissionService(db), scope);
        ClaimsIdentity Identity(Guid? id = null) => new(new[] { new Claim("userId", (id ?? staff.Id).ToString()),
            new Claim("orgId", foreign.Id.ToString()), new Claim("permission", "case.update") }, "fixture");
        context.User = new ClaimsPrincipal(Identity());

        async Task<int> Status(Guid caseId, string code = Permission,
            CaseRelationship relationship = CaseRelationship.CaseManagement)
        {
            try
            {
                var actor = await authorizer.AuthorizeAsync(caseId, code, relationship);
                return actor.OrganizationId == org.Id ? 200 : -1;
            }
            catch (CaseAccessException error) { return error.Status; }
        }

        check(await Status(managed.CaseId) == 401, "unauthenticated even with a principal outside the configured scheme");
        authentication.Principal = new ClaimsPrincipal(new[] { Identity(), Identity() });
        check(await Status(managed.CaseId) == 401, "ambiguous authenticated identities denied");
        authentication.Principal = new ClaimsPrincipal(Identity());
        check(await Status(managed.CaseId) == 200, "persisted permission and management scope allow access");
        check(await Status(managed.CaseId, "case.update") == 403, "claimed permission does not grant operation");
        check(await Status(outside.CaseId) == 404, "cross-organization case denied");
        check(await Status(unrelated.CaseId) == 200 && await Status(Guid.NewGuid()) == 404,
            "case manager can access all existing same-organization cases");

        var store = new EfAssignmentStore(db);
        var writeScope = new AssignmentScope(managed.CaseId, org.Id, staff.Id);
        check((await store.ReadAsync(writeScope, default)) is { Revision: 0, History.Count: 0 }, "empty set has revision zero");
        check(await store.OpenAsync(new(outside.CaseId, org.Id, staff.Id), default) is null, "foreign case write denied");
        var assignment = new AssignmentRecord(Guid.NewGuid(), managed.CaseId, org.Id, evaluator.Id, staff.Id,
            now.AddTicks(-(now.Ticks % 10)), 1);
        var assigned = new AssignmentSnapshot(managed.CaseId, org.Id, 1, [assignment]);

        await using (var writer = (await store.OpenAsync(writeScope, default))!)
        {
            try
            {
                await writer.StageAsync(assigned with { History = [assignment with { EvaluatorUserId = outsider.Id }] }, default);
                check(false, "foreign evaluator denied");
            }
            catch (AssignmentOperationException error) { check(error.Status == 403, "foreign evaluator denied"); }
        }
        await using (var writer = (await store.OpenAsync(writeScope, default))!)
        {
            try
            {
                await writer.StageAsync(assigned with { History = [assignment, assignment with { AssignmentId = Guid.NewGuid() }] }, default);
                check(false, "duplicate active evaluator denied");
            }
            catch (InvalidOperationException) { check(true, "duplicate active evaluator denied"); }
            await writer.StageAsync(assigned, default);
        }
        check((await store.ReadAsync(writeScope, default))?.Revision == 0, "disposal discards staged data");

        await using var otherDb = new ApplicationDbContext(options);
        var concurrent = new EfAssignmentStore(otherDb);
        await using (var writer = (await store.OpenAsync(writeScope, default))!)
        {
            await writer.StageAsync(assigned, default);
            var pending = concurrent.OpenAsync(writeScope, default);
            await writer.CommitAsync(default);
            await using var next = (await pending)!;
            check((await next.ReadAsync(default)).Revision == 1, "concurrent first write sees latest revision");
            try
            {
                await next.StageAsync(assigned, default);
                check(false, "stale revision denied");
            }
            catch (InvalidOperationException) { check(true, "stale revision denied"); }
        }
        check((await concurrent.ReadAsync(writeScope, default))?.History.Single() == assignment, "assignment persisted");
        authentication.Principal = new ClaimsPrincipal(Identity(evaluator.Id));
        Task<int> Assessment(Guid id) => Status(id, relationship: CaseRelationship.ActiveAssessmentAssignment);
        check(await Status(managed.CaseId) == 404, "evaluator cannot use management scope");
        check(await Assessment(managed.CaseId) == 200 && await Assessment(unrelated.CaseId) == 404,
            "qualified evaluator scoped to assigned case");
        directory.Qualified = false;
        check(await Assessment(managed.CaseId) == 404, "missing qualification denies active assignment");
        directory.Qualified = true;
        var revoked = assignment with { RevokedByUserId = staff.Id, RevokedAtUtc = assignment.AssignedAtUtc.AddSeconds(1), RevokedRevision = 2 };
        await using (var writer = (await store.OpenAsync(writeScope, default))!)
        {
            await writer.StageAsync(assigned with { Revision = 2, History = [revoked] }, default);
            await writer.CommitAsync(default);
        }
        check((await concurrent.ReadAsync(writeScope, default)) is { Revision: 2 } actual &&
            actual.History.Single() == revoked, "revocation and original assignment persisted");
        check(await Assessment(managed.CaseId) == 404, "revocation removes evaluator scope");
        authentication.Principal = new ClaimsPrincipal(Identity());

        staff.Status = "DISABLED";
        await db.SaveChangesAsync();
        check(await Status(managed.CaseId) == 401, "disabled staff denied with current authenticated identity");
        staff.Status = "ACTIVE";
        org.Status = "DISABLED";
        await db.SaveChangesAsync();
        check(await Status(managed.CaseId) == 401, "disabled organization denied");
    }

    private sealed class FixturePersonnel(AssignmentPersonnel row) : IAssignmentPersonnelDirectory
    {
        public bool Qualified { get; set; } = true;

        public Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AssignmentPersonnel>>([]);

        public Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AssignmentPersonnel>>(userIds.Contains(row.UserId)
                ? [row with { QualifiedEvaluator = Qualified }] : []);
    }

    private sealed class FixtureAuthentication : IAuthenticationService
    {
        public ClaimsPrincipal? Principal { get; set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(Principal is not null && scheme == JwtBearerDefaults.AuthenticationScheme
                ? AuthenticateResult.Success(new AuthenticationTicket(Principal, scheme))
                : AuthenticateResult.NoResult());

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
