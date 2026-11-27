using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public interface IContactRecordStore
{
    // Null means the scoped Case is absent/invisible; an empty list means no contact records.
    Task<IReadOnlyList<ContactRecordDto>?> ListAsync(CaseTrackingAccess access, int skip, int take, CancellationToken ct);
    Task<ContactRecordDto?> CreateAsync(CaseTrackingAccess access, ContactRecord record, CancellationToken ct);
}
