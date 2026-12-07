namespace EarlyInterventionCare.Api.Services.Assignments;

// Persistence-independent immutable snapshots. These are NOT EF entities or trusted request DTOs.
public sealed record AssignmentRecord(Guid AssignmentId, Guid CaseId, Guid OrganizationId,
    Guid EvaluatorUserId, Guid AssignedByUserId, DateTime AssignedAtUtc, uint AssignedRevision,
    Guid? RevokedByUserId = null, DateTime? RevokedAtUtc = null, uint? RevokedRevision = null)
{
    public bool IsActive => RevokedAtUtc is null;
}

public sealed record AssignmentSnapshot(Guid CaseId, Guid OrganizationId, uint Revision,
    IReadOnlyList<AssignmentRecord> History);

public sealed record AssignmentActor(Guid UserId, Guid OrganizationId, string Role,
    bool UserActive, bool OrganizationActive, bool ManagerQualified);

public sealed record AssignmentAccessContext(AssignmentActor Actor, Guid CaseId, Guid? CaseOrganizationId);
public sealed record AssignmentScope(Guid CaseId, Guid OrganizationId, Guid ActorUserId);

// Qualification comes from the trusted directory, never from a display name or a client role field.
public sealed record AssignmentPersonnel(Guid UserId, Guid OrganizationId, string Role, bool UserActive,
    bool OrganizationActive, bool QualifiedEvaluator, string DisplayName, string ProfessionalType, string Specialty);

// Flexible candidate cardinality; defaults permit an empty set and multiple evaluators, without a business cap.
public sealed record AssignmentRules(int MinimumActive = 0, int? MaximumActive = null);

public static class AssignmentPermissions
{
    public const string Read = "case.assignment.read";
    public const string Manage = "case.assignment.manage";
}

public sealed class AssignmentOperationException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
