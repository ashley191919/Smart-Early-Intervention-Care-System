using System.Data;
using System.Security.Cryptography;
using System.Text;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.ParentModule;

public sealed record ParentInvitationEligibility(bool CanIssue, string? Reason, DateTime? ActiveInvitationExpiresAtUtc);

public sealed class ParentBindingService(ApplicationDbContext db, ParentActorProvider actors,
    IOptions<ParentMvpOptions> options, TimeProvider clock)
{
    public async Task<object> IssueAsync(CaseActor actor, Guid caseId, Guid guardianId, CancellationToken ct)
    {
        if (actor.Role != "CASE_MANAGER") throw Error("FORBIDDEN", 403);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var record = await EfCaseStatusWorkflowStore.LockAsync(db, caseId, ct);
        if (record is null || record.OrganizationId != actor.OrganizationId) throw Error("INVITATION_UNAVAILABLE", 404);
        var now = clock.GetUtcNow().UtcDateTime;
        var (eligibility, guardian, email) = await InspectAsync(actor, caseId, guardianId, now, ct);
        if (!eligibility.CanIssue)
            throw Error(eligibility.Reason == "INVITATION_ALREADY_ACTIVE" ? eligibility.Reason : "INVITATION_UNAVAILABLE",
                eligibility.Reason == "INVITATION_ALREADY_ACTIVE" ? 409 : 404);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var invitation = new ParentBindingInvitation
        {
            InvitationId = Guid.NewGuid(), CaseId = caseId, GuardianId = guardianId, TargetPhone = guardian!.Phone,
            TargetEmailNormalized = email, CodeHash = Hash(code), IssuedByUserId = actor.UserId, CreatedAtUtc = now,
            ExpiresAtUtc = now.AddHours(1)
        };
        db.Add(invitation);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new { invitation.InvitationId, InvitationCode = code, invitation.ExpiresAtUtc };
    }

    public async Task<ParentInvitationEligibility> EligibilityAsync(CaseActor actor, Guid caseId, Guid guardianId, CancellationToken ct)
    {
        if (actor.Role != "CASE_MANAGER") throw Error("FORBIDDEN", 403);
        return (await InspectAsync(actor, caseId, guardianId, clock.GetUtcNow().UtcDateTime, ct)).Eligibility;
    }

    private async Task<(ParentInvitationEligibility Eligibility, GuardianContact? Guardian, string? Email)> InspectAsync(
        CaseActor actor, Guid caseId, Guid guardianId, DateTime now, CancellationToken ct)
    {
        var row = await (from link in db.CaseGuardians
                              join g in db.Guardians on link.GuardianId equals g.GuardianId
                              join c in db.Cases on link.CaseId equals c.CaseId
                              where link.CaseId == caseId && link.GuardianId == guardianId &&
                                  link.IsPrimaryContact && link.LinkStatus == "ACTIVE" && link.RevokedAtUtc == null &&
                                  c.OrganizationId == actor.OrganizationId && g.OrganizationId == actor.OrganizationId
                              select new { Guardian = g, link.BoundAtUtc }).SingleOrDefaultAsync(ct);
        if (row is null) return (new(false, "NO_ACTIVE_PRIMARY_CONTACT", null), null, null);
        if (row.BoundAtUtc.HasValue) return (new(false, "ALREADY_BOUND", null), null, null);
        string email;
        try { email = EmailAddressIdentity.LookupKey(row.Guardian.Email); }
        catch (CaseAccessException) { return (new(false, "EMAIL_INVALID_OR_MISSING", null), null, null); }
        if (!ParentOtpDeliveryPolicy.IsAllowed(options.Value, email))
            return (new(false, "EMAIL_NOT_APPROVED", null), null, null);
        var accountExists = await (from user in db.Users
                                   join role in db.Roles on user.RoleId equals role.Id
                                   where user.OrganizationId == actor.OrganizationId && user.NormalizedEmail == email &&
                                       user.Status == "ACTIVE" && role.Name == "PARENT" &&
                                       (row.Guardian.ParentUserId == null || user.Id == row.Guardian.ParentUserId)
                                   select user.Id).AnyAsync(ct);
        if (!accountExists) return (new(false, "PARENT_ACCOUNT_UNAVAILABLE", null), null, null);
        var active = await db.ParentBindingInvitations.AsNoTracking().Where(x => x.CaseId == caseId && x.GuardianId == guardianId &&
            x.ConsumedAtUtc == null && x.RevokedAtUtc == null && (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now))
            .OrderByDescending(x => x.CreatedAtUtc).Select(x => new { x.ExpiresAtUtc }).FirstOrDefaultAsync(ct);
        return active is null ? (new(true, null, null), row.Guardian, email) :
            (new(false, "INVITATION_ALREADY_ACTIVE", active.ExpiresAtUtc is { } expires
                ? DateTime.SpecifyKind(expires, DateTimeKind.Utc) : null), null, null);
    }

    public async Task<Guid> BindAsync(System.Security.Claims.ClaimsPrincipal principal, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 80) throw Error("INVALID_INPUT", 400);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var actor = await actors.ResolveAsync(principal, ct);
        var email = await db.Users.Where(x => x.Id == actor.UserId).Select(x => x.NormalizedEmail).SingleAsync(ct);
        if (email is null || !ParentOtpDeliveryPolicy.IsAllowed(options.Value, email))
            throw Error("INVITATION_UNAVAILABLE", 404);
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = Hash(code);
        var invitation = await db.ParentBindingInvitations.SingleOrDefaultAsync(x => x.CodeHash == hash &&
            x.TargetEmailNormalized == email && x.ConsumedAtUtc == null && x.RevokedAtUtc == null &&
            (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now), ct);
        if (invitation is null) throw Error("INVITATION_UNAVAILABLE", 404);
        var link = await db.CaseGuardians.SingleOrDefaultAsync(x => x.CaseId == invitation.CaseId &&
            x.GuardianId == invitation.GuardianId && x.IsPrimaryContact && x.LinkStatus == "ACTIVE" &&
            x.RevokedAtUtc == null && x.BoundAtUtc == null, ct);
        var guardian = await db.Guardians.SingleOrDefaultAsync(x => x.GuardianId == invitation.GuardianId &&
            x.OrganizationId == actor.OrganizationId && (x.ParentUserId == null || x.ParentUserId == actor.UserId), ct);
        var inOrg = await db.Cases.AnyAsync(x => x.CaseId == invitation.CaseId && x.OrganizationId == actor.OrganizationId, ct);
        if (link is null || guardian?.Email is null || !inOrg || guardian.Phone != invitation.TargetPhone ||
            EmailAddressIdentity.LookupKey(guardian.Email) != email) throw Error("INVITATION_UNAVAILABLE", 404);
        guardian.ParentUserId = actor.UserId;
        guardian.Revision = checked(guardian.Revision + 1);
        guardian.UpdatedAtUtc = now;
        link.BoundAtUtc = invitation.ConsumedAtUtc = now;
        invitation.ConsumedByUserId = actor.UserId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return invitation.CaseId;
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));
    private static CaseAccessException Error(string code, int status) => new(code, status, "無法完成個案綁定操作。");
}
