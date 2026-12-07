using EarlyInterventionCare.Api.Services.CaseTracking;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace EarlyInterventionCare.Api.Services.Cases;

public static class CaseOperationsRegistration
{
    public static AuthorizationOptions AddTrackingPermissionPolicies(this AuthorizationOptions options) => options
        .AddPermissionPolicy("Permission:case.contact_record.read", "case.contact_record.read")
        .AddPermissionPolicy("Permission:case.contact_record.create", "case.contact_record.create")
        .AddPermissionPolicy("Permission:case.appointment.read", "case.appointment.read")
        .AddPermissionPolicy("Permission:case.appointment.write", "case.appointment.write")
        .AddPermissionPolicy("Permission:case.follow_up_task.read", "case.follow_up_task.read")
        .AddPermissionPolicy("Permission:case.follow_up_task.write", "case.follow_up_task.write");

    public static IServiceCollection AddStaffCaseOperations(this IServiceCollection services)
    {
        services.AddScoped<CaseOperationAuthorizer>();
        services.AddScoped<StaffCaseOperationsAdapter>();
        services.AddScoped<ICaseTrackingAccessAuthorizer>(sp => sp.GetRequiredService<StaffCaseOperationsAdapter>());
        services.AddScoped<ICaseStatusAccessAuthorizer>(sp => sp.GetRequiredService<StaffCaseOperationsAdapter>());
        services.AddScoped<ICaseStatusHistoryAccessAuthorizer>(sp => sp.GetRequiredService<StaffCaseOperationsAdapter>());
        services.AddScoped<IContactRecordStore, EfContactRecordStore>();
        services.AddScoped<IAppointmentStore, EfAppointmentStore>();
        services.AddScoped<IFollowUpTaskStore, EfFollowUpTaskStore>();
        services.AddScoped<ContactRecordService>();
        services.AddScoped<AppointmentService>();
        services.AddScoped<FollowUpTaskService>();
        services.AddScoped<ICaseStatusActorContext, HttpContextCaseStatusActorContext>();
        services.AddScoped<ICaseStatusStore, EfCaseStatusStore>();
        services.AddScoped<CaseStatusService>();
        services.AddScoped<ICaseStatusHistoryStore, EfCaseStatusHistoryStore>();
        services.AddScoped<CaseStatusHistoryQueryService>();
        return services;
    }
}
