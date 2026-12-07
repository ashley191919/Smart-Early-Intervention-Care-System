using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public static class ContactRecordServiceCollectionExtensions
{
    public static AuthorizationOptions AddContactRecordPolicies(this AuthorizationOptions options) => options
        .AddPermissionPolicy("Permission:case.contact_record.read", "case.contact_record.read")
        .AddPermissionPolicy("Permission:case.contact_record.create", "case.contact_record.create");

    public static IServiceCollection AddContactRecordModule(this IServiceCollection services)
    {
        services.AddAuthorization(o => o.AddContactRecordPolicies());
        services.TryAddScoped<IContactRecordStore, EfContactRecordStore>();
        services.TryAddScoped<ContactRecordService>();
        services.TryAddSingleton<ICaseTrackingAccessAuthorizer, DenyAllCaseTrackingAccessAuthorizer>();
        return services;
    }
}
