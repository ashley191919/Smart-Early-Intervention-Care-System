using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.Tokens;

internal static class TeacherIntegrationChecks
{
    internal static async Task RunAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services.AddLogging();
        builder.Services.AddRouting();
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(TeacherWorkspaceController).Assembly)
            .AddControllersAsServices();

        // Deliberately omit the EF provider: this DbContext can be injected but cannot connect.
        builder.Services.AddDbContext<ApplicationDbContext>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IAuditLogService, MySqlAuditLogService>();
        builder.Services.Configure<ParentMvpOptions>(options => options.DeliveryMode = "Synthetic");
        builder.Services.Configure<ParentModuleOptions>(_ => { });
        builder.Services.AddParentOtpDelivery(builder.Configuration);
        builder.Services.AddSingleton(new JwtOptions { Issuer = "test", Audience = "test", ExpirationMinutes = 5 });
        builder.Services.AddSingleton(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)));
        builder.Services.AddSingleton<JwtTokenService>();
        builder.Services.AddScoped<IParentEmailVerification, EfParentEmailVerification>();
        builder.Services.AddScoped<ParentEmailAuthenticationService>();
        builder.Services.AddScoped<ParentActorProvider>();
        builder.Services.AddScoped<ParentBindingService>();
        builder.Services.AddScoped<ParentConsentService>();
        builder.Services.AddScoped<ParentTaskWorkflow>();
        builder.Services.AddScoped<ParentTeacherService>();
        builder.Services.AddScoped<CaseAccessService>();
        builder.Services.AddScoped<IQuestionnaireStore, EfQuestionnaireStore>();
        builder.Services.AddScoped<QuestionnaireService>();
        builder.Services.AddSingleton<QuestionnaireAnswerValidator>();
        builder.Services.AddScoped<ITeacherQuestionnaireStore, EfTeacherQuestionnaireStore>();
        builder.Services.AddScoped<TeacherQuestionnaireWorkflowService>();

        await using var app = builder.Build();
        app.UseDevelopmentTeacherAccess();
        app.MapControllers();
        await app.StartAsync();

        using (var scope = app.Services.CreateScope())
        {
            foreach (var controller in new[] { typeof(ParentEmailAuthenticationController), typeof(ParentMvpController), typeof(TeacherWorkspaceController), typeof(QuestionnairesController) })
            {
                scope.ServiceProvider.GetRequiredService(controller);
                Console.WriteLine($"PASS DI {controller.Name}");
            }

            Require(scope.ServiceProvider.GetRequiredService<IParentOtpDelivery>() is SyntheticParentOtpDelivery, "synthetic OTP delivery");
        }

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Where(route => route.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .SelectMany(route => route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(method =>
                (Method: method, Path: "/" + route.RoutePattern.RawText!.TrimStart('/'),
                    Controller: route.Metadata.GetMetadata<ControllerActionDescriptor>()!.ControllerTypeInfo.AsType())))
            .ToArray();
        Require(routes.Length == 56 && routes.GroupBy(route => route.Method + " " + route.Path, StringComparer.OrdinalIgnoreCase)
            .All(group => group.Count() == 1), "56 distinct MVC method and route pairs");
        Require(routes.Contains(("GET", "/api/cases/{caseId:guid}/questionnaire-versions", typeof(QuestionnairesController))),
            "formal assignment catalog route");
        Require(routes.Contains(("POST", "/api/cases/{caseId:guid}/tasks", typeof(QuestionnairesController))) &&
            routes.Contains(("GET", "/api/cases/{caseId:guid}/tasks", typeof(QuestionnairesController))), "case-scoped Task routes");

        var formal = new[] { "POST verify", "GET task", "POST logout", "GET tasks/{taskId:guid}/draft",
            "PUT tasks/{taskId:guid}/draft", "POST tasks/{taskId:guid}/submit", "GET tasks/{taskId:guid}/receipt" };
        foreach (var signature in formal)
        {
            var parts = signature.Split(' ', 2);
            Require(routes.Contains((parts[0], "/api/teacher-workspace/" + parts[1], typeof(TeacherWorkspaceController))), "formal teacher " + signature);
            Require(routes.Contains((parts[0], "/api/dev/teacher-workspace/" + parts[1], typeof(DevelopmentTeacherWorkspaceController))), "development teacher " + signature);
        }

        using var client = app.GetTestClient();
        foreach (var (scheme, origin, status, code) in new[]
        {
            ("http", "http://localhost", HttpStatusCode.BadRequest, "HTTPS_REQUIRED"),
            ("https", "https://other.invalid", HttpStatusCode.Forbidden, "INVALID_ORIGIN"),
            ("https", "", HttpStatusCode.Forbidden, "INVALID_ORIGIN")
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{scheme}://localhost/api/teacher-workspace/verify")
            {
                Content = JsonContent.Create(new { code = "SYNTHETIC-CODE" })
            };
            if (origin.Length != 0) request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Require(response.StatusCode == status && body.TryGetProperty("code", out var value) && value.GetString() == code,
                $"formal teacher rejection {(int)status} {code} ({(origin.Length == 0 ? "missing Origin" : scheme)})");
        }
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL " + label);
        Console.WriteLine("PASS " + label);
    }
}
