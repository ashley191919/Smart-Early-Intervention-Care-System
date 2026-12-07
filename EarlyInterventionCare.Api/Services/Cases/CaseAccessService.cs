using EarlyInterventionCare.Api.Services.Authentication;
using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
namespace EarlyInterventionCare.Api.Services.Cases;
public sealed class CaseAccessException(string code, int status, string message) : Exception(message)
{ public string Code { get; } = code; public int Status { get; } = status; }
public sealed record CaseActor(Guid UserId, Guid OrganizationId, string Role);

public sealed class CaseAccessService(ApplicationDbContext db)
{
    public async Task<CaseActor> MedicalActorAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var ids = principal.FindAll("userId").ToArray();
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var id) || id == Guid.Empty) throw new CaseAccessException("UNAUTHENTICATED", 401, "請重新登入。");
        return await ResolveMedicalActorAsync(id, ct);
    }

    internal async Task<CaseActor> ResolveMedicalActorAsync(Guid id, CancellationToken ct)
    {
        var row = await (from u in db.Users.AsNoTracking() join r in db.Roles on u.RoleId equals r.Id join o in db.Organizations on u.OrganizationId equals o.Id where u.Id == id && u.Status == "ACTIVE" && o.Status == "ACTIVE" select new { u.OrganizationId, r.Name, UserStatus = u.Status, OrganizationStatus = o.Status }).SingleOrDefaultAsync(ct);
        if (row == null || row.UserStatus != "ACTIVE" || row.OrganizationStatus != "ACTIVE") throw new CaseAccessException("UNAUTHENTICATED", 401, "請重新登入。");
        if (!StaffSessionAuthorization.CanCreateStaffSession(row.Name))
            throw new CaseAccessException("FORBIDDEN", 403, "無法執行此操作。");

        return new(id, row.OrganizationId, row.Name);
    }

    public IQueryable<CaseRecord> ReadableCases(CaseActor actor) =>
        db.Cases.AsNoTracking().Where(c => c.OrganizationId == actor.OrganizationId);
}
