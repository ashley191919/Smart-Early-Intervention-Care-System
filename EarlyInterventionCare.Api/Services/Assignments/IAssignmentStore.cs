namespace EarlyInterventionCare.Api.Services.Assignments;

// Same Store owns reads and transaction coordination; callers cannot accidentally mix two persistence providers.
public interface IAssignmentStore : IAssignmentTransactionCoordinator
{
    // Existing authorized Case with no assignments returns revision 0/empty history; null means no visible Case.
    Task<AssignmentSnapshot?> ReadAsync(AssignmentScope scope, CancellationToken ct);
}

public interface IAssignmentTransactionCoordinator
{
    // Serialize all writers for this Case, including first assignment. Bind to the validated Case/organization.
    // Future EF adapter must enlist auth/qualification checks, avoid unrelated tracked changes, and lock consistently.
    Task<IAssignmentTransaction?> OpenAsync(AssignmentScope scope, CancellationToken ct);
}

public interface IAssignmentTransaction : IAsyncDisposable
{
    Task<AssignmentSnapshot> ReadAsync(CancellationToken ct);
    // Stage a whole new snapshot/history/revision, without making it visible or changing other modules.
    Task StageAsync(AssignmentSnapshot snapshot, CancellationToken ct);
    // Atomic publish. Failure must not report success. Dispose without successful commit discards staged data.
    Task CommitAsync(CancellationToken ct);
}
