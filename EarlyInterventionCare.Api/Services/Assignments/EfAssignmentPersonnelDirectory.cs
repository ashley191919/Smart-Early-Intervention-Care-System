using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Assignments;

internal sealed class EfAssignmentPersonnelDirectory(ApplicationDbContext db) : IAssignmentPersonnelDirectory
{
    // Require current tenant membership even for an account previously qualified in another tenant.
    private IQueryable<MedicalPersonnelQualification> Profiles => db.Set<MedicalPersonnelQualification>().AsNoTracking();

    private IQueryable<PersonnelRow> Personnel(IQueryable<MedicalPersonnelQualification> profiles) =>
        from profile in profiles
        join user in db.Users.AsNoTracking()
            on new { Id = profile.UserId, profile.OrganizationId } equals new { user.Id, user.OrganizationId }
        join organization in db.Organizations.AsNoTracking() on user.OrganizationId equals organization.Id
        join role in db.Roles.AsNoTracking() on user.RoleId equals role.Id
        select new PersonnelRow(profile, role.Name, user.Status, organization.Status);

    private sealed record PersonnelRow(MedicalPersonnelQualification Profile, string Role,
        string UserStatus, string OrganizationStatus)
    {
        public AssignmentPersonnel ToPersonnel() => new(Profile.UserId, Profile.OrganizationId, Role,
            UserStatus == "ACTIVE", OrganizationStatus == "ACTIVE",
            Profile.QualifiedEvaluator && Profile.ProfessionalType is "DOCTOR" or "THERAPIST",
            Profile.DisplayName, Profile.ProfessionalType, Profile.Specialty);
    }

    public async Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct)
    {
        var rows = await Personnel(Profiles.Where(p => p.OrganizationId == organizationId)).ToArrayAsync(ct);
        return rows.Select(p => p.ToPersonnel()).Where(p => AssignmentService.Eligible(p, organizationId)).ToArray();
    }

    public async Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            // Enlist qualification reads in the existing assignment write transaction.
            foreach (var id in userIds.Distinct().Order())
                await db.Database.SqlQuery<Guid>(
                    $"SELECT user_id AS Value FROM medical_personnel_qualifications WHERE user_id = {id.ToString()} FOR SHARE")
                    .ToListAsync(ct);
        }
        if (userIds.Count == 0) return [];
        var rows = await Personnel(Profiles.Where(p => userIds.Contains(p.UserId))).ToArrayAsync(ct);
        return rows.Select(p => p.ToPersonnel()).ToArray();
    }
}
