using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Cases;

public interface ICaseStatusHistoryStore
{
    /// <summary>Returns null only when the requested Case does not exist.</summary>
    Task<CaseStatusHistoryPageData?> GetPageAsync(Guid caseId, int page, int pageSize,
        CancellationToken ct);

    Task<CaseStatusHistoryPageData?> GetScopedPageAsync(Guid caseId, Guid organizationId,
        int page, int pageSize, CancellationToken ct) => Task.FromResult<CaseStatusHistoryPageData?>(null);
}

/// <summary>Internal read model. It deliberately omits ChangedByUserId and navigation data.</summary>
public sealed record CaseStatusHistoryPageData(Guid CaseId, int TotalCount,
    IReadOnlyList<CaseStatusHistoryData> Items);

public sealed record CaseStatusHistoryData(Guid HistoryId, Guid CaseId, string OldStatus, string NewStatus,
    DateTime ChangedAtUtc, string TriggerSource, string? Reason);

public sealed class EfCaseStatusHistoryStore(ApplicationDbContext db) : ICaseStatusHistoryStore
{
    public Task<CaseStatusHistoryPageData?> GetPageAsync(Guid caseId, int page, int pageSize,
        CancellationToken ct) => ReadPageAsync(caseId, null, page, pageSize, ct);

    public Task<CaseStatusHistoryPageData?> GetScopedPageAsync(Guid caseId, Guid organizationId,
        int page, int pageSize, CancellationToken ct) => ReadPageAsync(caseId, organizationId, page, pageSize, ct);

    private async Task<CaseStatusHistoryPageData?> ReadPageAsync(Guid caseId, Guid? organizationId, int page,
        int pageSize, CancellationToken ct)
    {
        var cases = db.Cases.AsNoTracking().Where(c => c.CaseId == caseId);
        if (organizationId.HasValue)
            cases = cases.Where(c => c.OrganizationId == organizationId);
        if (!await cases.AnyAsync(ct)) return null;

        var histories = db.CaseStatusHistories.AsNoTracking()
            .Where(history => history.CaseId == caseId && cases.Any(c => c.CaseId == history.CaseId));

        var totalCount = await histories.CountAsync(ct);
        var skip = ((long)page - 1) * pageSize;
        if (skip > int.MaxValue)
            return new CaseStatusHistoryPageData(caseId, totalCount, Array.Empty<CaseStatusHistoryData>());

        var items = await histories
            .OrderByDescending(history => history.ChangedAtUtc)
            .ThenByDescending(history => history.HistoryId)
            .Skip((int)skip)
            .Take(pageSize)
            .Select(history => new CaseStatusHistoryData(history.HistoryId, history.CaseId,
                history.OldStatus, history.NewStatus, history.ChangedAtUtc, history.TriggerSource, history.Reason))
            .ToArrayAsync(ct);

        return new CaseStatusHistoryPageData(caseId, totalCount, items);
    }
}
