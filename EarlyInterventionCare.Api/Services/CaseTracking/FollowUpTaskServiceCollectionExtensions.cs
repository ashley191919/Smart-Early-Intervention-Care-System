using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public static class FollowUpTaskServiceCollectionExtensions
{
    public static AuthorizationOptions AddFollowUpTaskPolicies(this AuthorizationOptions options) => options
        .AddPermissionPolicy("Permission:case.follow_up_task.read", "case.follow_up_task.read")
        .AddPermissionPolicy("Permission:case.follow_up_task.write", "case.follow_up_task.write");
    public static IServiceCollection AddFollowUpTaskModule(this IServiceCollection services)
    {
        services.AddAuthorization(o => o.AddFollowUpTaskPolicies());
        services.TryAddScoped<IFollowUpTaskStore, EfFollowUpTaskStore>();
        services.TryAddScoped<FollowUpTaskService>();
        services.TryAddSingleton<ICaseTrackingAccessAuthorizer, DenyAllCaseTrackingAccessAuthorizer>();
        return services;
    }
}
