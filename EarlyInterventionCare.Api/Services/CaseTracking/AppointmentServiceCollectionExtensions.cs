using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public static class AppointmentServiceCollectionExtensions
{
    public static AuthorizationOptions AddAppointmentPolicies(this AuthorizationOptions options) => options
        .AddPermissionPolicy("Permission:case.appointment.read", "case.appointment.read")
        .AddPermissionPolicy("Permission:case.appointment.write", "case.appointment.write");
    public static IServiceCollection AddAppointmentModule(this IServiceCollection services)
    {
        services.AddAuthorization(o => o.AddAppointmentPolicies());
        services.TryAddScoped<IAppointmentStore, EfAppointmentStore>();
        services.TryAddScoped<AppointmentService>();
        services.TryAddSingleton<ICaseTrackingAccessAuthorizer, DenyAllCaseTrackingAccessAuthorizer>();
        return services;
    }
}
