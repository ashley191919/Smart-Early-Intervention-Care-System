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
        await db.Database.MigrateAsync();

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
        db.Users.Add(staff);
        db.Cases.AddRange(managed, unrelated, outside);
        await db.SaveChangesAsync();

        var authentication = new FixtureAuthentication();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(authentication).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        var scope = new FixtureRelationships(staff.Id, managed.CaseId, outside.CaseId);
        var authorizer = new CaseOperationAuthorizer(new HttpContextAccessor { HttpContext = context },
            new CaseAccessService(db), new PermissionService(db), scope);
        ClaimsIdentity Identity() => new(new[] { new Claim("userId", staff.Id.ToString()),
            new Claim("orgId", foreign.Id.ToString()), new Claim("permission", "case.update") }, "fixture");
        context.User = new ClaimsPrincipal(Identity());

        async Task<int> Status(Guid caseId, string code = Permission,
            CaseRelationship relationship = CaseRelationship.CaseManagement)
        {
            try
            {
                var actor = await authorizer.AuthorizeAsync(caseId, code, relationship);
                return actor.UserId == staff.Id && actor.OrganizationId == org.Id ? 200 : -1;
            }
            catch (CaseAccessException error) { return error.Status; }
        }

        check(await Status(managed.CaseId) == 401, "unauthenticated even with a principal outside the configured scheme");
        authentication.Principal = new ClaimsPrincipal(new[] { Identity(), Identity() });
        check(await Status(managed.CaseId) == 401, "ambiguous authenticated identities denied");
        authentication.Principal = new ClaimsPrincipal(Identity());
        check(await Status(managed.CaseId) == 200, "persisted permission and management scope allow access");
        check(await Status(managed.CaseId, "case.update") == 403, "claimed permission does not grant operation");
        var before = scope.Lookups;
        check(await Status(outside.CaseId) == 404 && scope.Lookups == before, "cross-organization denied before relationship lookup");
        check(await Status(unrelated.CaseId) == 404 && await Status(Guid.NewGuid()) == 404,
            "same-organization unrelated and absent cases are concealed");
        check(await Status(managed.CaseId, relationship: CaseRelationship.ActiveAssessmentAssignment) == 404,
            "assessment scope is independent of management scope");
        staff.Status = "DISABLED";
        await db.SaveChangesAsync();
        check(await Status(managed.CaseId) == 401, "disabled staff denied with current authenticated identity");
        staff.Status = "ACTIVE";
        org.Status = "DISABLED";
        await db.SaveChangesAsync();
        check(await Status(managed.CaseId) == 401, "disabled organization denied");
    }

    // Fixture-only relationships, including a foreign positive to check tenant isolation.
    private sealed class FixtureRelationships(Guid userId, Guid managed, Guid outside) : ICaseRelationshipSource
    {
        public int Lookups { get; private set; }

        public Task<bool> HasRelationshipAsync(CaseActor actor, Guid caseId, CaseRelationship relationship, CancellationToken ct)
        {
            Lookups++;
            return Task.FromResult(actor.UserId == userId && (caseId == managed || caseId == outside)
                && relationship == CaseRelationship.CaseManagement);
        }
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
