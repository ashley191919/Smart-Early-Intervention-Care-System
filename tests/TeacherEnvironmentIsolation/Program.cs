using System.Net;
using System.Text;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Development;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;

const string grantId = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
var routes = new (string Path, Type Controller)[]
{
    ("/api/dev/teacher-workspace/grants", typeof(DevelopmentTeacherWorkspaceController)),
    ($"/api/dev/teacher-workspace/grants/{grantId}/revoke", typeof(DevelopmentTeacherWorkspaceController)),
    ("/api/dev/teacher-grants", typeof(DevelopmentTeacherGrantsController)),
    ($"/api/dev/teacher-grants/{grantId}/revoke", typeof(DevelopmentTeacherGrantsController))
};

foreach (var environment in new[] { "Production", "Staging", "SharedStaging", "Development" })
{
    var development = environment == "Development";
    var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
    {
        EnvironmentName = environment
    });
    builder.WebHost.UseTestServer();
    builder.Services.AddLogging();
    builder.Services.AddRouting();
    builder.Services.AddControllers().AddApplicationPart(typeof(DevelopmentTeacherGrantsController).Assembly);

    await using var app = builder.Build();
    var guardPasses = 0;
    Type? matchedController = null;
    app.UseRouting();
    app.UseDevelopmentTeacherAccess();
    // Observe MVC routing, then stop before binding, controller activation or Grant writes.
    app.Use((HttpContext context, RequestDelegate _) =>
    {
        guardPasses++;
        matchedController = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()
            ?.ControllerTypeInfo.AsType();
        context.Response.StatusCode = StatusCodes.Status204NoContent;
        return Task.CompletedTask;
    });
    app.MapControllers();
    await app.StartAsync();

    using var client = app.GetTestClient();
    client.BaseAddress = new Uri("https://localhost");
    foreach (var (path, controller) in routes)
    {
        foreach (var (label, body) in new[] { ("valid JSON", "{}"), ("malformed JSON", "{") })
        {
            var before = guardPasses;
            matchedController = null;
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(path, content);
            var expected = development ? HttpStatusCode.NoContent : HttpStatusCode.NotFound;
            if (response.StatusCode != expected || response.Headers.CacheControl?.NoStore != true ||
                guardPasses != before + (development ? 1 : 0) ||
                matchedController != (development ? controller : null))
            {
                throw new InvalidOperationException(
                    $"FAIL {environment} POST {path} ({label}): expected {(int)expected}, got {(int)response.StatusCode}.");
            }
            Console.WriteLine($"PASS {environment} POST {path} ({label}): {(int)response.StatusCode}, no-store");
        }
    }
}

await TeacherIntegrationChecks.RunAsync();
