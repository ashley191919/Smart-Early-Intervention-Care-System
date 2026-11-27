using EarlyInterventionCare.Api.Data.Entities;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public sealed record AppointmentAggregate(Appointment Appointment, IReadOnlyList<AppointmentChange> Changes);

public interface IAppointmentStore
{
    Task<IReadOnlyList<AppointmentAggregate>?> ListAsync(CaseTrackingAccess access, int skip, int take, CancellationToken ct);
    // Null for an absent/invisible Case. Lock Case ownership and serialize all appointment writers.
    Task<IAppointmentTransaction?> OpenAsync(CaseTrackingAccess access, CancellationToken ct);
}

public interface IAppointmentTransaction : IAsyncDisposable
{
    Task<Appointment?> FindActiveAsync(CancellationToken ct);
    Task<Appointment?> FindAsync(Guid appointmentId, CancellationToken ct);
    Task<IReadOnlyList<AppointmentChange>> HistoryAsync(Guid appointmentId, CancellationToken ct);
    void Add(Appointment appointment);
    void AddChange(AppointmentChange change);
    Task CommitAsync(CancellationToken ct);
}
