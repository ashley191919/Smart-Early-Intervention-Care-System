using EarlyInterventionCare.Api.Services.Authorization;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.Authorization;

namespace EarlyInterventionCare.Api.Services.Assignments;

public static class AssignmentRegistration
{
    public static IServiceCollection AddStaffAssignments(this IServiceCollection services)
    {
        services.AddAuthorization(options => options
            .AddPermissionPolicy("Permission:" + AssignmentPermissions.Read, AssignmentPermissions.Read)
            .AddPermissionPolicy("Permission:" + AssignmentPermissions.Manage, AssignmentPermissions.Manage));
        services.AddScoped<IAssignmentStore, EfAssignmentStore>();
        services.AddScoped<IAssignmentService, AssignmentService>();
        services.AddScoped<IAssignmentAccessAuthorizer, StaffAssignmentAccessAuthorizer>();
        services.AddScoped<IAssignmentPersonnelDirectory, EfAssignmentPersonnelDirectory>();
        services.AddScoped<ICaseRelationshipSource, EfAssessmentCaseRelationshipSource>();
        return services;
    }
}
