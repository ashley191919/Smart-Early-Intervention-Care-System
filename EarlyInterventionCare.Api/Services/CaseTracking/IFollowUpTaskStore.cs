using EarlyInterventionCare.Api.Data.Entities;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public interface IFollowUpTaskStore
{
    Task<IReadOnlyList<FollowUpTask>?> ListAsync(CaseTrackingAccess access, DateOnly today, string? status, int skip, int take, CancellationToken ct);
    Task<IFollowUpTaskTransaction?> OpenAsync(CaseTrackingAccess access, CancellationToken ct);
}

public interface IFollowUpTaskTransaction : IAsyncDisposable
{
    Task<FollowUpTask?> FindAsync(Guid id, CancellationToken ct);
    Task<ContactRecord?> SourceAsync(Guid id, CancellationToken ct);
    Task<FollowUpTask?> FindBySourceAsync(Guid id, CancellationToken ct);
    void Add(FollowUpTask task);
    Task CommitAsync(CancellationToken ct);
}
