using EarlyInterventionCare.Api.Services.Workflow;
using EarlyInterventionCare.Api.Services.Dashboard;
using EarlyInterventionCare.Api.Services.Questionnaires;
using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.Extensions.DependencyInjection.Extensions;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Data;
using Microsoft.EntityFrameworkCore;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services;
using System.Threading.RateLimiting;
using MySqlConnector;

using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Swagger;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Authorization;
// EF tooling uses the offline factory; do not initialize the runtime host or its secrets.
if (EF.IsDesignTime)
{
    return;
}
if (args.Contains(SyntheticStaffProvisioning.Command))
{
    Environment.ExitCode = await SyntheticStaffProvisioning.RunAsync(args);
    return;
}

if (args.Contains(SyntheticParentEmailSwitch.Command))
{
    Environment.ExitCode = await SyntheticParentEmailSwitch.RunAsync(args);
    return;
}

if (args.Contains(EarlyInterventionCare.Api.Services.Questionnaires.SyntheticQuestionnaireImport.Command))
{
    Environment.ExitCode = await EarlyInterventionCare.Api.Services.Questionnaires.SyntheticQuestionnaireImport.RunAsync(args);
    return;
}
if (args.Contains("--verify-db-read") && args.Contains("--create-dev-user"))
{
    Console.WriteLine("Only one database utility mode may be selected.");
    Environment.ExitCode = 1;
    return;
}
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--verify-db-read" && arg != "--create-dev-user").ToArray());
var teacherPrivateIngress = TeacherPrivateIngress.Load(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(teacherPrivateIngress);
var casePhase1Local = builder.Environment.IsEnvironment("CasePhase1Local");
var sharedStaging = builder.Environment.IsEnvironment(SharedStagingOptions.EnvironmentName);
string? sharedStagingConnectionString = null;
if (sharedStaging)
{
    if (args.Contains("--verify-db-read") || args.Contains("--create-dev-user"))
        throw new InvalidOperationException("Database utility modes are unavailable in SharedStaging.");

    sharedStagingConnectionString = SharedStagingOptions.ValidateConnectionString(
        builder.Configuration.GetConnectionString("DefaultConnection"));
    SharedStagingOptions.ValidateListenerConfiguration(builder.Configuration);
    builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.Loopback, SharedStagingOptions.HttpPort));
}
if (casePhase1Local)
{
    if (args.Contains("--verify-db-read") || args.Contains("--create-dev-user"))
        throw new InvalidOperationException("Database utility modes are unavailable in CasePhase1Local.");
    if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
        throw new InvalidOperationException("CasePhase1Local uses a fixed loopback API endpoint.");

    builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 5186));
}
if (args.Contains("--create-dev-user"))
{
    Environment.ExitCode = await DevelopmentUserCreator.RunAsync(builder);
    return;
}
if (args.Contains("--verify-db-read"))
{
    Environment.ExitCode = await DatabaseReadVerifier.RunAsync(builder);
    return;
}
// ASP.NET request-start messages include query strings; do not log bearer links.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<IAuditLogService, MySqlAuditLogService>();
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITeacherGrantService, InMemoryTeacherGrantService>();
    builder.Services.AddScoped<TeacherWorkspaceService>();
    builder.Services.AddSingleton<EarlyInterventionCare.Api.Services.Questionnaires.QuestionnaireAnswerValidator>();
    builder.Services.AddScoped<EarlyInterventionCare.Api.Services.Questionnaires.ITeacherQuestionnaireStore,
        EarlyInterventionCare.Api.Services.Questionnaires.EfTeacherQuestionnaireStore>();
    builder.Services.AddScoped<EarlyInterventionCare.Api.Services.Questionnaires.TeacherQuestionnaireWorkflowService>();
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    foreach (var (name, permits) in new[] { ("parent-otp-request", 5), ("parent-otp-verify", 10), ("parent-binding", 5) })
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("teacher-workspace-code", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy(StaffLoginRateLimitPolicy.Name, new StaffLoginRateLimitPolicy(
        builder.Configuration.GetValue<int?>("StaffLoginRateLimit:PermitLimit") ?? StaffLoginRateLimitPolicy.DefaultPermitLimit,
        builder.Configuration.GetValue<int?>("StaffLoginRateLimit:WindowSeconds") ?? StaffLoginRateLimitPolicy.DefaultWindowSeconds));
});
var connectionString = sharedStagingConnectionString ?? builder.Configuration.GetConnectionString("DefaultConnection");
if (casePhase1Local && string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("CasePhase1Local requires an isolated database connection.");
if (!sharedStaging && !string.IsNullOrWhiteSpace(connectionString))
{
    var settings = new MySqlConnectionStringBuilder(connectionString) { DateTimeKind = MySqlDateTimeKind.Utc };
    if (casePhase1Local &&
        (settings.Server != "127.0.0.1" || settings.Port != 33326 ||
         settings.Database != "earlycare_case_phase1_test" ||
         settings.ConnectionProtocol != MySqlConnectionProtocol.Sockets ||
         settings.ServerRedirectionMode != MySqlServerRedirectionMode.Disabled ||
         string.IsNullOrWhiteSpace(settings.UserID) ||
         string.Equals(settings.UserID, "root", StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("CasePhase1Local requires 127.0.0.1:33326, the isolated Case database, and a non-root account.");
    if (builder.Environment.IsDevelopment() &&
        (settings.Server is not ("localhost" or "127.0.0.1" or "::1") || settings.Database != "earlycare_dev"))
        throw new InvalidOperationException("Development teacher workflow requires a local earlycare_dev database.");
    connectionString = settings.ConnectionString;
}

if (!JwtOptions.TryLoad(builder.Configuration, out var jwtOptions, out var decodedSigningKey, out var jwtError))
{
    Console.WriteLine(jwtError);
    Console.WriteLine($"Startup environment: {builder.Environment.EnvironmentName}");
    Console.WriteLine($"Content root: {builder.Environment.ContentRootPath}");
    Console.WriteLine(builder.Environment.IsDevelopment()
        ? "Check this Windows user's User Secrets settings for Jwt:SigningKey, Jwt:Issuer, Jwt:Audience and Jwt:ExpirationMinutes."
        : "User Secrets are loaded only in Development. Select the http launch profile for local development.");
    Environment.ExitCode = 1;
    return;
}
var signingKey = new SymmetricSecurityKey(decodedSigningKey);
var staffSessionOptions = StaffSessionOptions.Load(builder.Configuration);
builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton(signingKey);
builder.Services.AddSingleton(staffSessionOptions);
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<StaffSessionCookieService>();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-EarlyCare-CSRF";
    options.Cookie.Name = "__Host-earlycare-csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
});
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "username",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // Leave the framework's normal Authorization: Bearer parsing untouched.
                if (!context.Request.Headers.ContainsKey("Authorization"))
                {
                    context.Token = StaffCookieTokenReader.Read(context.Request, staffSessionOptions.IsEnabled);
                    if (!string.IsNullOrWhiteSpace(context.Token))
                        StaffAuthenticationSource.Set(context.HttpContext, StaffAuthenticationSource.StaffCookie);
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                if (context.HttpContext.Request.Headers.ContainsKey("Authorization"))
                    StaffAuthenticationSource.Set(context.HttpContext, StaffAuthenticationSource.BearerHeader);
                if (context.Principal?.IsInRole("PARENT") == true &&
                    context.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ParentMvpOptions>>().Value.DeliveryMode ==
                        ParentOtpDeliveryPolicy.Hybrid)
                {
                    try
                    {
                        await context.HttpContext.RequestServices.GetRequiredService<ParentActorProvider>()
                            .ResolveAsync(context.Principal, context.HttpContext.RequestAborted);
                    }
                    catch (CaseAccessException)
                    {
                        context.Fail("Parent email session is no longer valid.");
                    }
                }
            }
        };
    });
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthorization(options => options.AddFirstBatchPermissionPolicies().AddTrackingPermissionPolicies());

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseMySql(
        connectionString,
        // Explicit local development version keeps build/migration scaffolding offline.
        new MySqlServerVersion(new Version(8, 0, 46))
    )
);
// Add services to the container.

builder.Services.AddHttpContextAccessor();
builder.Services.AddControllers();
builder.Services.Configure<ParentMvpOptions>(builder.Configuration.GetSection("ParentMvp"));
builder.Services.Configure<ParentModuleOptions>(builder.Configuration.GetSection("ParentModule"));
builder.Services.AddParentOtpDelivery(builder.Configuration, builder.Environment);
builder.Services.AddScoped<IParentEmailVerification, EfParentEmailVerification>();
builder.Services.AddScoped<ParentEmailAuthenticationService>();
builder.Services.AddScoped<ParentActorProvider>();
builder.Services.AddScoped<ParentConsentService>();
builder.Services.AddScoped<ParentBindingService>();
builder.Services.AddScoped<ParentTaskWorkflow>();
builder.Services.AddScoped<ParentTeacherService>();
builder.Services.TryAddSingleton<EarlyInterventionCare.Api.Services.Questionnaires.QuestionnaireAnswerValidator>();
builder.Services.TryAddScoped<EarlyInterventionCare.Api.Services.Questionnaires.ITeacherQuestionnaireStore, EarlyInterventionCare.Api.Services.Questionnaires.EfTeacherQuestionnaireStore>();
builder.Services.TryAddScoped<EarlyInterventionCare.Api.Services.Questionnaires.TeacherQuestionnaireWorkflowService>();
builder.Services.AddScoped<AuthenticationService>();
builder.Services.AddScoped<CaseAccessService>();
builder.Services.AddStaffCaseOperations();
builder.Services.AddScoped<MedicalDashboardService>();
builder.Services.AddStaffQuestionnaireResults();
builder.Services.AddScoped<EfCaseStatusWorkflowStore>();
builder.Services.AddScoped<ICaseStatusWorkflowStore>(sp => sp.GetRequiredService<EfCaseStatusWorkflowStore>());
builder.Services.AddScoped<ICaseStatusWorkflowService, CaseStatusWorkflowService>();
builder.Services.AddScoped<AssessmentRoundService>();
builder.Services.AddStaffAssignments();
builder.Services.AddScoped<CaseGuardianService>();
builder.Services.AddScoped<IAuthenticationService>(serviceProvider =>
    serviceProvider.GetRequiredService<AuthenticationService>());
builder.Services.AddScoped<EarlyInterventionCare.Api.Services.Questionnaires.IQuestionnaireStore,
    EarlyInterventionCare.Api.Services.Questionnaires.EfQuestionnaireStore>();
builder.Services.AddScoped<EarlyInterventionCare.Api.Services.Questionnaires.QuestionnaireService>();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "貼上 JWT 本身；Swagger 會自動加入 Bearer 前綴。"
    });
    options.OperationFilter<BearerSecurityOperationFilter>();
});

var app = builder.Build();


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Reject Development-only routes before HTTPS redirects as well.
app.UseDevelopmentTeacherAccess();
if (sharedStaging)
    SharedStagingOptions.UseQuestionnaireIsolation(app);

if (!casePhase1Local && !sharedStaging)
    app.UseHttpsRedirection();

// Serve the login prototype and its local assets from wwwroot.
app.Use((context, next) =>
{
    if (teacherPrivateIngress.Allows(context.Request))
        return next(context);
    context.Response.StatusCode = StatusCodes.Status404NotFound;
    return Task.CompletedTask;
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        if (context.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            context.Context.Response.Headers.CacheControl = "no-store";
    }
});

app.UseMiddleware<ParentOtpHttpTrace>();
app.UseMiddleware<PermissionLookupExceptionMiddleware>();
app.UseAuthentication();
app.UseMiddleware<StaffCookieCsrfMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();
