using EarlyInterventionCare.Api.Services.Exports;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

public static class QuestionnaireResultRegistration
{
    public static IServiceCollection AddStaffQuestionnaireResults(this IServiceCollection services)
    {
        services.AddScoped<SubmittedQuestionnaireSource>();
        services.AddScoped<EfQuestionnaireExportSource>();
        services.AddScoped<IQuestionnaireExportSource>(sp => sp.GetRequiredService<EfQuestionnaireExportSource>());
        services.AddScoped<IQuestionnaireExportAccessAuthorizer, StaffQuestionnaireExportAuthorizer>();
        services.AddSingleton<QuestionnaireExportMapper>();
        services.AddSingleton<IExcelExportService, ExcelExportService>();
        return services;
    }
}
