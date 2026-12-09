using EarlyInterventionCare.Api.Data.Entities;

namespace EarlyInterventionCare.Api.Services.Cases;

internal static class CaseListFilter
{
    internal static bool IsValid(string filter) =>
        filter is "all" or "pending-contact" or "in-progress" or "completed";

    internal static IQueryable<CaseRecord> Apply(IQueryable<CaseRecord> cases, string filter) => filter switch
    {
        "pending-contact" => cases.Where(c => c.CaseStatus == CaseStatusPolicy.New || c.CaseStatus == CaseStatusPolicy.ToContact),
        "in-progress" => cases.Where(c => c.CaseStatus == CaseStatusPolicy.Appointed ||
            c.CaseStatus == CaseStatusPolicy.WaitingForm || c.CaseStatus == CaseStatusPolicy.FormCompleted),
        "completed" => cases.Where(c => c.CaseStatus == CaseStatusPolicy.Completed),
        _ => cases
    };
}
