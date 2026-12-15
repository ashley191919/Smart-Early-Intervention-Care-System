using Microsoft.Extensions.Configuration;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Security;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using MySqlConnector;

if (args is ["--teacher-private-ingress-only"])
{
    TeacherPrivateIngressChecks.Run();
    return;
}

if (args.Length == 1 && args[0] == "--verify-controller-di-offline")
{
    VerifyControllerDependenciesOffline();
    return;
}

if (args.Length == 1 && args[0] == "--verify-staff-security-offline")
{
    await StaffAcceptanceChecks.VerifyOfflineAsync();
    return;
}

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var v2 = V2DatabaseGuard.Requested(args);
var v2Target = v2 ? await V2DatabaseGuard.ConfirmAsync(args) : default;
var schemaOnly = args.Contains("--schema-only");
var teacherInvitationOnly = args.Contains("--teacher-invitation-only");
var threeParty = args.Contains("--three-party-flow") || args.Contains("--dynamic-three-party-flow");
var medicalEntry = threeParty || args.Contains("--medical-entry");
var sameCaseTeacherTask = Guid.Empty;
var installForms = args.Contains("--forms");
var dualRoleFlow = args.Contains("--dual-role-flow-only");
var mysqlPort = v2 ? V2DatabaseGuard.Port : uint.Parse(Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_MYSQL_PORT") ?? "33376");
var httpsPort = v2 ? 5395 : int.Parse(Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_HTTPS_PORT") ?? "5395");
if (!v2 && mysqlPort is not (33376 or 33377 or 33378) || httpsPort is not (5395 or 5396 or 5397)) throw new InvalidOperationException("Only owned test ports are allowed.");

var smtpEmail = Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_SMTP_EMAIL");
var realMail = !string.IsNullOrWhiteSpace(smtpEmail);
if (realMail && !args.Contains("--serve")) throw new InvalidOperationException("Real mail is manual-only.");
var loginEmail = realMail ? EmailAddressIdentity.LookupKey(smtpEmail) : "parent@example.invalid";
if (realMail && loginEmail.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("A real approved recipient is required.");

var connection = v2 ? v2Target.Connection! : new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_CONNECTION") ?? "");
if (!v2 && (connection.Server != "127.0.0.1" || connection.Port != mysqlPort ||
    !connection.Database.StartsWith("earlycare_parent_acceptance_", StringComparison.Ordinal) ||
    connection.UserID != "parent_acceptance_app"))
    throw new InvalidOperationException("Only the dedicated synthetic acceptance database on loopback port 33376 is allowed.");
var modelOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
    .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0, 46))).Options;
var manifestPath = v2 ? v2Target.Manifest! : Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_MANIFEST")
    ?? throw new InvalidOperationException("A test-only manifest path is required.");
var evidence = new List<object>(); var passed = 0; var failed = 0;
void Check(bool ok, string label) { evidence.Add(new { label, result = ok ? "PASS" : "FAIL" }); if (ok) passed++; else { failed++; Console.WriteLine("FAIL: " + label); } }
if (args.Contains("--hybrid-email-only"))
{
    if (v2 || mysqlPort != 33376 || File.Exists(manifestPath))
        throw new InvalidOperationException("Hybrid email checks require an unused isolated target.");
    await HybridEmailChecks.RunAsync(modelOptions, Check);
    Finish();
    return;
}

if (args.Contains("--synthetic-staff-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Synthetic staff checks require an unused isolated test target.");
    await SyntheticStaffProvisioningChecks.RunAsync(modelOptions, connection.ConnectionString, Check);
    Finish();
    return;
}

if (args.Contains("--assessment-round-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Assessment round checks require an unused isolated test target.");
    await AssessmentRoundChecks.RunAsync(modelOptions, Check);
    Finish();
    return;
}

if (args.Contains("--follow-up-workflow-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Follow-up and workflow checks require an unused isolated test target.");
    await FollowUpWorkflowChecks.RunAsync(modelOptions, Check);
    Finish();
    return;
}

if (args.Contains("--tracking-api-only") || args.Contains("--case-edit-api-only") || args.Contains("--results-api-only") || args.Contains("--assignment-api-only") || args.Contains("--case-read-scope-only") || args.Contains("--case-search-only") || args.Contains("--dashboard-only") || args.Contains("--final-wiring-api-only") || args.Contains("--release-gates-only") || args.Contains("--national-id-mask-only") || args.Contains("--address-mask-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Tracking API checks require an unused isolated test target.");
    await TrackingApiChecks.RunAsync(modelOptions, Check, caseEditOnly: args.Contains("--case-edit-api-only"), resultsOnly: args.Contains("--results-api-only"), assignmentOnly: args.Contains("--assignment-api-only"), scopeOnly: args.Contains("--case-read-scope-only"), dashboardOnly: args.Contains("--dashboard-only"), wiringOnly: args.Contains("--final-wiring-api-only"), searchOnly: args.Contains("--case-search-only"), releaseGatesOnly: args.Contains("--release-gates-only"), nationalIdMaskOnly: args.Contains("--national-id-mask-only"), addressMaskOnly: args.Contains("--address-mask-only"));
    Finish();
    return;
}

if (args.Contains("--case-operation-auth-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Case operation checks require an unused isolated test target.");
    await CaseOperationAuthorizationChecks.RunAsync(modelOptions, Check);
    Finish();
    return;
}

if (args.Contains("--tracking-upgrade-only"))
{
    if (v2 || File.Exists(manifestPath))
        throw new InvalidOperationException("Tracking upgrade requires an unused isolated test target.");
    await TrackingSchemaChecks.RunAsync(modelOptions, Check);
    Finish();
    return;
}
if (v2 && (args.Contains("--verify-persistence") || args.Contains("--verify-forms-persistence")))
{
    await V2PersistenceChecks.VerifyAsync(modelOptions, manifestPath, args.Contains("--verify-forms-persistence"), jsonOptions, Check);
    Finish();
    return;
}

await using (var db = new ApplicationDbContext(modelOptions))
{
    if (schemaOnly && db.Database.GetMigrations().Count() != 12)
        throw new InvalidOperationException("V2_SCHEMA_ONLY_EXPECTED_TWELVE_MIGRATIONS");
    await db.Database.MigrateAsync();
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    if (v2 && (applied.Length != 12 || !applied.SequenceEqual(db.Database.GetMigrations())))
        throw new InvalidOperationException("V2_MIGRATION_HISTORY_MISMATCH");
    Check(applied.Length == 12, "twelve supplied migrations apply to a new dedicated MySQL database");
    if (schemaOnly)
        await V2SchemaChecks.VerifyAsync(db);
}
if (schemaOnly)
    return;

var ids = File.Exists(manifestPath) ? JsonSerializer.Deserialize<FixtureIds>(await File.ReadAllTextAsync(manifestPath), jsonOptions)!
    : new FixtureIds(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
var staffPassword = medicalEntry ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) : null;
if (!File.Exists(manifestPath))
{
    await using var db = new ApplicationDbContext(modelOptions);
    var parentRole = await db.Roles.Where(r => r.Name == "PARENT").Select(r => r.Id).SingleAsync();
    var cmRole = await db.Roles.Where(r => r.Name == "CASE_MANAGER").Select(r => r.Id).SingleAsync();
    var resultPermission = new EarlyInterventionCare.Api.Models.Authorization.Permission
        { Id = Guid.NewGuid(), Name = "questionnaire.result.read" };
    db.Permissions.Add(resultPermission);
    db.RolePermissions.Add(new() { RoleId = cmRole, PermissionId = resultPermission.Id });
    foreach (var permissionName in new[] { "case.read", "questionnaire.task.read", "form.assign" })
    {
        var permission = new EarlyInterventionCare.Api.Models.Authorization.Permission { Id = Guid.NewGuid(), Name = permissionName };
        db.Permissions.Add(permission);
        db.RolePermissions.Add(new() { RoleId = cmRole, PermissionId = permission.Id });
    }
    var now = DateTime.UtcNow;
    db.Organizations.AddRange(new Organization { Id = ids.Organization, Code = "PARENT_ACCEPTANCE", Name = "合成驗收院所", Status = "ACTIVE" },
        new Organization { Id = ids.ForeignOrganization, Code = "PARENT_FOREIGN", Name = "外院合成院所", Status = "ACTIVE" });
    User User(Guid id, Guid org, Guid role, string name, string? email = null) => new()
    { Id = id, OrganizationId = org, RoleId = role, Username = name, PasswordHash = "test-only-not-a-login-password", Status = "ACTIVE", Email = email, NormalizedEmail = email, CreatedAtUtc = now, UpdatedAtUtc = now };
    db.Users.AddRange(User(ids.Parent, ids.Organization, parentRole, "acceptance-parent", loginEmail),
        User(ids.OtherParent, ids.Organization, parentRole, "other-parent", "other@example.invalid"),
        User(ids.Medical, ids.Organization, cmRole, "acceptance-medical"),
        User(ids.ForeignMedical, ids.ForeignOrganization, cmRole, "foreign-medical"));
    if (medicalEntry)
    {
        var staffRole = await db.Roles.Where(r => r.Name == "MEDICAL_STAFF").Select(r => r.Id).SingleAsync();
        db.Users.Add(User(ids.MedicalStaff, ids.Organization, staffRole, "acceptance-medical-staff"));
        foreach (var user in db.ChangeTracker.Entries<User>().Select(entry => entry.Entity)
                     .Where(user => user.Id == ids.Medical || user.Id == ids.ForeignMedical || user.Id == ids.MedicalStaff))
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(staffPassword!);
    }
    if (!medicalEntry)
    {
        db.Cases.Add(new CaseRecord { CaseId = ids.Case, OrganizationId = ids.Organization, CaseCode = "SYNTHETIC-PARENT-ONLY",
            ChildName = "合成測試孩子", BirthDate = new(2022, 1, 1), Sex = "UNKNOWN", CaseStatus = "WAITING_FORM", CreatedAtUtc = now, UpdatedAtUtc = now });
        db.Guardians.Add(new GuardianContact { GuardianId = ids.Guardian, OrganizationId = ids.Organization,
            DisplayName = "合成測試家長", Phone = "0980000081", Email = loginEmail, CreatedAtUtc = now, UpdatedAtUtc = now });
        db.CaseGuardians.Add(new CaseGuardian { CaseId = ids.Case, GuardianId = ids.Guardian, Relationship = "MOTHER", IsPrimaryContact = true, LinkStatus = "ACTIVE", CreatedAtUtc = now });
    }
    var content = "僅供獨立合成驗收，不是院方同意本文。";
    db.Add(new ConsentDocumentVersion { DocumentVersionId = ids.Document, DocumentCode = "SYNTHETIC_ONLY", Version = "test-1", Title = "合成驗收資料使用說明",
        Content = content, ContentHash = ParentConsentService.Hash(content), ScopeCode = "CASE", ApprovalStatus = "APPROVED",
        ApprovalReference = "SYNTHETIC TEST ONLY NOT CLINICAL", ApprovedAtUtc = now.AddDays(-1), EffectiveFromUtc = now.AddDays(-1) });
    db.Questionnaires.Add(new Questionnaire { QuestionnaireId = ids.Questionnaire, QuestionnaireCode = "SYNTHETIC_PARENT", Title = "合成單題問卷", CreatedAtUtc = now });
    db.QuestionnaireVersions.Add(new QuestionnaireVersion { QuestionnaireVersionId = ids.Version, QuestionnaireId = ids.Questionnaire,
        RespondentRole = "PARENT", VersionNumber = "test-1", VersionStatus = "PUBLISHED", CreatedAtUtc = now, PublishedAtUtc = now,
        DefinitionSnapshot = JsonSerializer.Serialize(new { title = "合成單題問卷", instructions = "僅供合成測試。", questions = new[] { new { questionId = "q1", text = "合成觀察題", type = "singleChoice", required = true, options = new[] { new { value = "yes", label = "符合" }, new { value = "no", label = "不符合" } } } } }, jsonOptions) });
    if (!medicalEntry)
        db.QuestionnaireTasks.Add(new QuestionnaireTask { TaskId = ids.Task, CaseId = ids.Case, QuestionnaireId = ids.Questionnaire,
        QuestionnaireVersionId = ids.Version, RespondentRole = "PARENT", AssignmentRound = 1, TaskStatus = "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now });
    if (v2 || threeParty || teacherInvitationOnly)
    {
        db.Cases.Add(new CaseRecord { CaseId = ids.ForeignCase, OrganizationId = ids.ForeignOrganization,
            CaseCode = "SYNTHETIC-UNAUTHORIZED", ChildName = "Synthetic negative control", BirthDate = new(2022, 1, 1),
            Sex = "UNKNOWN", CaseStatus = "WAITING_FORM", CreatedAtUtc = now, UpdatedAtUtc = now });
        db.QuestionnaireTasks.Add(new QuestionnaireTask { TaskId = ids.ForeignParentTask, CaseId = ids.ForeignCase,
            QuestionnaireId = ids.Questionnaire, QuestionnaireVersionId = ids.Version, RespondentRole = "PARENT",
            AssignmentRound = 1, TaskStatus = "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now });
    }
    await db.SaveChangesAsync();
    if (!medicalEntry) await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(ids, jsonOptions));
}
if (args.Contains("--questionnaire-import-only"))
{
    await SyntheticQuestionnaireImportChecks.RunAsync(modelOptions, ids, Check);
    Finish();
    return;
}
if (args.Contains("--submitted-source-only"))
{
    await SubmittedQuestionnaireSourceChecks.RunAsync(modelOptions, ids, Check);
    Finish();
    return;
}
if (args.Contains("--verify-forms-persistence"))
{
    var known = JsonSerializer.Deserialize<Dictionary<string, Guid>>(await File.ReadAllTextAsync(Path.ChangeExtension(manifestPath, ".forms.json")), jsonOptions)!;
    await using var persistedDb = new ApplicationDbContext(modelOptions);
    foreach (var formCode in new[] { "FJUH_INTAKE", "FJUH_SATISFACTION", "FJUH_SCHOOL" })
    {
        var taskId = known[formCode];
        Check(await persistedDb.QuestionnaireResponses.AnyAsync(r => r.TaskId == taskId), formCode + " response survives process restart");
        Check(await persistedDb.QuestionnaireTasks.AnyAsync(t => t.TaskId == taskId && t.TaskStatus == "SUBMITTED"), formCode + " submitted task survives process restart");
    }
    Finish(); return;
}
var formTasks = new Dictionary<string, Guid>();
if (installForms)
{
    await using var formsDb = new ApplicationDbContext(modelOptions);
    formTasks = await StructuredFormsFixture.Install(formsDb, ids.Case, ids.Organization);
    if (v2)
    {
        var sourceTask = await formsDb.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == formTasks["FJUH_SCHOOL_PARENT"]);
        formsDb.QuestionnaireTasks.Add(new QuestionnaireTask { TaskId = ids.ForeignTeacherTask, CaseId = ids.ForeignCase,
            QuestionnaireId = sourceTask.QuestionnaireId, QuestionnaireVersionId = sourceTask.QuestionnaireVersionId,
            RespondentRole = "TEACHER", AssignmentRound = 1, TaskStatus = "PENDING",
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
        await formsDb.SaveChangesAsync();
    }
    await File.WriteAllTextAsync(Path.ChangeExtension(manifestPath, ".forms.json"), JsonSerializer.Serialize(formTasks, jsonOptions));
}
if (args.Contains("--verify-persistence"))
{
    await using var db = new ApplicationDbContext(modelOptions);
    var response = await db.QuestionnaireResponses.AsNoTracking().SingleAsync(r => r.TaskId == ids.Task);
    Check(response.ParentAuthorUserId == ids.Parent && response.RespondentRelationship == "GRANDPARENT" && response.AnswersJson.Contains("yes"), "new process reads trusted author, relationship and answers from MySQL");
    Check((await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == ids.Task)).TaskStatus == "SUBMITTED", "new process reads submitted task state");
    Finish(); return;
}

var serve = args.Contains("--serve");
var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
var jwtOptions = new JwtOptions { Issuer = "parent-acceptance", Audience = "parent-acceptance", ExpirationMinutes = 30 };
var tokens = new JwtTokenService(jwtOptions, key);
var delivery = new SyntheticParentOtpDelivery();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = v2 ? V2DatabaseGuard.EnvironmentName : installForms ? "Development" : "ParentAcceptance", WebRootPath = Path.GetFullPath("EarlyInterventionCare.Api/wwwroot") });
builder.Logging.ClearProviders();
X509Certificate2? certificate = null;
if (serve && Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_USE_LOCAL_CERT") == "1")
{
    // Manual loopback use: reuse the user's existing ASP.NET localhost development certificate.
    // No certificate is created, exported, installed or trusted by this option.
    builder.WebHost.ConfigureKestrel(o => o.Listen(System.Net.IPAddress.Loopback, httpsPort, l => l.UseHttps()));
}
else if (serve)
{
    using var rsa = RSA.Create(2048); var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder(); names.AddDnsName("localhost"); names.AddIpAddress(System.Net.IPAddress.Loopback); request.CertificateExtensions.Add(names.Build());
    using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    certificate = new X509Certificate2(generated.Export(X509ContentType.Pfx));
    builder.WebHost.ConfigureKestrel(o => o.Listen(System.Net.IPAddress.Loopback, httpsPort, l => l.UseHttps(certificate)));
}
else builder.WebHost.UseTestServer();
builder.Services.AddScoped(_ => new ApplicationDbContext(modelOptions));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);builder.Services.AddSingleton(tokens);
if (realMail)
{
    // Read existing local User Secrets without copying credentials into files or logs.
    builder.Configuration.AddUserSecrets(typeof(ParentMvpOptions).Assembly, optional: true);
    builder.Services.AddParentOtpDelivery(builder.Configuration, builder.Environment);
}
else builder.Services.AddSingleton<IParentOtpDelivery>(delivery);
AddAcceptanceControllerDependencies(builder.Services);
builder.Services.Configure<ParentMvpOptions>(o => { o.Enabled = true; o.UseDynamicQuestionnaireTasks = medicalEntry || teacherInvitationOnly || dualRoleFlow; o.TeacherTaskIds = formTasks.TryGetValue("FJUH_SCHOOL_PARENT",out var teacherTask) ? [teacherTask] : []; o.SyntheticEmail = "parent@example.invalid"; o.DeliveryMode = realMail ? "Smtp" : "Synthetic"; o.ApprovedEmail = realMail ? loginEmail : ""; o.OtpHmacKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)); o.TaskId = formTasks.TryGetValue("SNAP_IV", out var primaryFormTask) ? primaryFormTask : ids.Task; o.AdditionalTaskIds = formTasks.Where(x => x.Key != "FJUH_SCHOOL").Select(x => x.Value).ToArray(); });
builder.Services.Configure<ParentModuleOptions>(o => { o.ConsentEnabled = true; o.DocumentVersionId = ids.Document; o.ScopeCode = "CASE"; });
if (installForms && !v2)
    builder.Services.AddScoped<TeacherWorkspaceService>();
builder.Services.AddControllers().AddApplicationPart(typeof(ParentMvpController).Assembly);
StaffAcceptanceChecks.AddServices(builder.Services, jwtOptions, key, serve ? $"https://127.0.0.1:{httpsPort}" : StaffAcceptanceChecks.Origin);
builder.Services.AddRateLimiter(o => { foreach (var name in new[] { "parent-binding", "parent-otp-request", "parent-otp-verify", "teacher-workspace-code" }) o.AddConcurrencyLimiter(name, l => { l.PermitLimit = 100; l.QueueLimit = 0; }); });
await using var app = builder.Build();
VerifyControllerDependencies(app.Services, includeDevelopmentTeacher: installForms && !v2);
if (v2) app.UseDevelopmentTeacherAccess();
app.UseDefaultFiles();app.UseStaticFiles();app.UseAuthentication();app.UseMiddleware<StaffCookieCsrfMiddleware>();app.UseAuthorization();app.UseRateLimiter();app.MapControllers();
if (serve)
{
    if (!realMail) app.MapGet("/_acceptance/mailbox", () => Microsoft.AspNetCore.Http.Results.Text(delivery.TakeForTest() ?? ""));
    app.MapGet("/_acceptance/ids", () => Microsoft.AspNetCore.Http.Results.Json(ids));
    app.MapGet("/_acceptance/invitation", async () =>
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ParentBindingService>().IssueAsync(new(ids.Medical, ids.Organization, "CASE_MANAGER"), ids.Case, ids.Guardian, default);
    });
    if (installForms) app.MapGet("/_acceptance/school-invitation", async () =>
    {
        using var scope = app.Services.CreateScope();
        return await StructuredFormsFixture.SchoolInvitation(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), formTasks["FJUH_SCHOOL"]);
    });
    await app.StartAsync();Console.WriteLine(realMail ? "HTTPS fixture with explicit SMTP recipient; no OTP mailbox route." : "SYNTHETIC HTTPS fixture on https://127.0.0.1:5395; no external credentials or mail.");await app.WaitForShutdownAsync();return;
}
await app.StartAsync();var client = app.GetTestClient();client.BaseAddress = new Uri("https://localhost");client.DefaultRequestHeaders.Add("Origin", "https://localhost");
void As(string? token) => client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
async Task<JsonElement> Body(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
async Task Expect(HttpResponseMessage response, int status, string label, string? code = null)
{
 var text = await response.Content.ReadAsStringAsync(); var ok = (int)response.StatusCode == status && (code == null || text.Contains('"' + code + '"'));
 Check(ok, label + " HTTP " + status);
 if (!ok) { using var doc = JsonDocument.Parse(text); Console.WriteLine("ACTUAL " + (int)response.StatusCode + " code=" + (doc.RootElement.TryGetProperty("code", out var value) ? value.GetString() : "none")); }
}
if (args.Contains("--structured-checks"))
{
    var formChallenge = await Body(await client.PostAsJsonAsync("/api/parent/auth/email/request", new { email = "parent@example.invalid" }));
    var formCode = delivery.TakeForTest();
    var formLogin = await client.PostAsJsonAsync("/api/parent/auth/email/verify", new { challengeId = formChallenge.GetProperty("challengeId").GetString(), code = formCode });
    await Expect(formLogin, 200, "structured forms synthetic Email OTP login");
    As((await Body(formLogin)).GetProperty("accessToken").GetString());
    await StructuredFormsChecks.Run(app.Services, client, modelOptions, ids, formTasks, Check, includeDevelopmentSchool: !v2);
    Finish(); return;
}
if (dualRoleFlow)
{
    await DualRoleFlowChecks.RunAsync(app.Services, client, modelOptions, ids, delivery, Check);
    Finish(); return;
}
MedicalEntryResult? medical = null;
if (medicalEntry)
{
    medical = await MedicalEntryChecks.RunAsync(app.GetTestServer(), modelOptions, ids, staffPassword!, loginEmail, Check);
    ids = ids with { Case = medical.CaseId, Guardian = medical.GuardianId };
    ids = ids with { Task = await MedicalEntryChecks.AssignAsync(medical, ids.Version, "PARENT", Check) };
    if (threeParty)
    {
        await using var taskFixture = new ApplicationDbContext(modelOptions);
        var teacherVersion = await StructuredFormsFixture.AddTeacherVersionAsync(taskFixture, ids);
        await taskFixture.SaveChangesAsync();
        sameCaseTeacherTask = await MedicalEntryChecks.AssignAsync(medical, teacherVersion, "TEACHER", Check);
    }
    await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(ids, jsonOptions));
}
using var medicalSession = medical?.Session;
var taskRoute = "/api/parent/tasks/" + ids.Task;
await Expect(await client.GetAsync("/api/parent/cases"), 401, "anonymous parent denied");
As(tokens.CreateToken(ids.Parent, "parent", "PARENT").AccessToken);
await Expect(await client.GetAsync("/api/parent/cases"), 401, "generic password JWT cannot impersonate Email OTP");
As(null);
var invalidOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/parent/auth/email/request") { Content = JsonContent.Create(new { email = "parent@example.invalid" }) };
invalidOrigin.Headers.Add("Origin", "https://untrusted.invalid");
await Expect(await client.SendAsync(invalidOrigin), 403, "foreign Origin is rejected");
await Expect(await client.PostAsJsonAsync("/api/parent/auth/email/verify", new { challengeId = "", code = "" }), 400, "OTP request model rejects missing values without HTTP 503");
var challengeResponse = await client.PostAsJsonAsync("/api/parent/auth/email/request", new { email = "parent@example.invalid" });
await Expect(challengeResponse, 200, "persisted OTP challenge");var challenge = (await Body(challengeResponse)).GetProperty("challengeId").GetString();var code = delivery.TakeForTest()!;
await Expect(await client.PostAsJsonAsync("/api/parent/auth/email/verify", new { challengeId = challenge, code = code == "000000" ? "111111" : "000000" }), 401, "wrong OTP denied");
var loginResponse = await client.PostAsJsonAsync("/api/parent/auth/email/verify", new { challengeId = challenge, code });
await Expect(loginResponse, 200, "Email OTP login uses persisted User");var parentToken = (await Body(loginResponse)).GetProperty("accessToken").GetString()!;
await Expect(await client.PostAsJsonAsync("/api/parent/auth/email/verify", new { challengeId = challenge, code }), 401, "OTP replay denied");
As(parentToken);Check((await Body(await client.GetAsync("/api/parent/cases"))).GetArrayLength() == 0, "unbound parent sees empty children list");
var invitation = medical?.InvitationCode;
if (medical is null)
{
    As(tokens.CreateToken(ids.Medical, "medical", "CASE_MANAGER").AccessToken);
    var invitationResponse = await client.PostAsJsonAsync($"/api/cases/{ids.Case}/guardians/{ids.Guardian}/invitations", new { });
    await Expect(invitationResponse, 200, "medical creates a per-child synthetic invitation");invitation = (await Body(invitationResponse)).GetProperty("invitationCode").GetString();
}
As(parentToken);await Expect(await client.PostAsJsonAsync("/api/parent/bindings", new { invitationCode = "bad-invitation" }), 404, "wrong invitation denied");
await Expect(await client.PostAsJsonAsync("/api/parent/bindings", new { invitationCode = invitation }), 200, "per-child binding persists");
await Expect(await client.PostAsJsonAsync("/api/parent/bindings", new { invitationCode = invitation }), 404, "invitation replay denied");
await Expect(await client.GetAsync("/api/parent/cases"), 403, "child data requires consent", "CONSENT_REQUIRED");
var ctxResponse = await client.GetAsync("/api/parent/consent/context");await Expect(ctxResponse, 200, "consent bootstrap");var ctx = await Body(ctxResponse);
Check(!ctx.GetRawText().Contains("合成測試孩子"), "consent bootstrap reveals no child name");
await Expect(await client.PostAsJsonAsync("/api/parent/consent", new { documentVersionId = ids.Document, contentHash = ctx.GetProperty("document").GetProperty("contentHash").GetString(), caseId = ids.Case,
    dataUseDecision = "AGREED", teacherParticipation = "DECLINED", requestId = Guid.NewGuid() }), 200, "consent with teacher refusal persists");
if (teacherInvitationOnly)
{
    await TeacherInvitationScopeChecks.RunAsync(client, modelOptions, ids, Check);
    Finish();
    return;
}
await Expect(await client.GetAsync("/api/parent/cases"), 200, "consented child list");await Expect(await client.GetAsync($"/api/parent/cases/{ids.Case}/tasks"), 200, "assigned task list");
await Expect(await client.GetAsync(taskRoute + "/questionnaire"), 200, "fixed version definition");
if (v2)
{
    await Expect(await client.GetAsync($"/api/parent/cases/{ids.ForeignCase}/tasks"), 404, "parent denied existing foreign Case");
    await Expect(await client.GetAsync($"/api/parent/tasks/{ids.ForeignParentTask}/questionnaire"), 404, "parent denied existing foreign Task");
    await Expect(await client.GetAsync($"/api/parent/tasks/{ids.ForeignParentTask}/receipt"), 404, "parent denied foreign receipt");
}
await Expect(await client.GetAsync("/api/parent/tasks/" + Guid.NewGuid() + "/questionnaire"), 404, "unknown task masked");
var input = new ParentTaskWriteInput(ids.Version, "0", "合成祖父母", DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"), [new("q1", "yes")], null, "GRANDPARENT");
var revisionMethod = typeof(ParentTaskWorkflow).GetMethod("RequireRevision", BindingFlags.NonPublic | BindingFlags.Static)!;
foreach (var invalid in new[] { "00", "01", "+0", " 0" })
{
    try { revisionMethod.Invoke(null, [input with { ExpectedRevision = invalid }, new QuestionnaireTask { QuestionnaireVersionId = ids.Version }, null]); Check(false, "noncanonical revision rejected: " + invalid); }
    catch (TargetInvocationException ex) when (ex.InnerException is CaseAccessException e) { Check(e.Status == 400, "noncanonical revision rejected: " + invalid); }
}
await Expect(await client.PutAsJsonAsync(taskRoute + "/draft", input), 200, "draft saved to real MySQL");
await Expect(await client.PutAsJsonAsync(taskRoute + "/draft", input), 409, "stale draft revision denied");
await using (var db = new ApplicationDbContext(modelOptions))
{
    var row = await db.QuestionnaireDrafts.AsNoTracking().SingleAsync(d => d.TaskId == ids.Task);
    Check(row.Revision == 1 && row.ParentAuthorUserId == ids.Parent && row.RespondentRelationship == "GRANDPARENT", "fresh DbContext reads author relationship and revision");
    await db.Users.Where(u => u.Id == ids.Parent).ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, "changed@example.invalid"));
}
await Expect(await client.GetAsync(taskRoute + "/draft"), 403, "changed Email invalidates old verification");
await using (var db = new ApplicationDbContext(modelOptions)) await db.Users.Where(u => u.Id == ids.Parent).ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, "parent@example.invalid"));
await using (var db = new ApplicationDbContext(modelOptions)) await db.QuestionnaireDrafts.Where(d => d.TaskId == ids.Task).ExecuteUpdateAsync(s => s.SetProperty(d => d.ParentAuthorUserId, (Guid?)null));
await Expect(await client.GetAsync(taskRoute + "/draft"), 404, "unknown draft author is masked");
await using (var db = new ApplicationDbContext(modelOptions)) await db.QuestionnaireDrafts.Where(d => d.TaskId == ids.Task).ExecuteUpdateAsync(s => s.SetProperty(d => d.ParentAuthorUserId, ids.Parent));
var keyId = Guid.NewGuid();
async Task<HttpResponseMessage> Submit(ParentTaskWriteInput body, Guid keyValue)
{ var request = new HttpRequestMessage(HttpMethod.Post, taskRoute + "/submit") { Content = JsonContent.Create(body) };request.Headers.Add("Idempotency-Key", keyValue.ToString());return await client.SendAsync(request); }
var submitted = await Submit(input with { ExpectedRevision = "1" }, keyId);await Expect(submitted, 200, "submit commits Response and Task");var receipt = await Body(submitted);
var replay = await Submit(input with { ExpectedRevision = "0" }, keyId);await Expect(replay, 200, "successful replay ignores stale revision");Check((await Body(replay)).GetProperty("responseId").GetGuid() == receipt.GetProperty("responseId").GetGuid(), "replay returns original receipt");
await Expect(await Submit(input with { ExpectedRevision = "1", RespondentRelationship = "MOTHER" }, keyId), 409, "same key changed relationship denied");
await Expect(await client.GetAsync(taskRoute + "/receipt"), 200, "authorized history receipt");
await using (var db = new ApplicationDbContext(modelOptions)) Check((await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == ids.Task)).TaskStatus == "SUBMITTED", "fresh DbContext reads committed Task state alongside Response");
await using (var db = new ApplicationDbContext(modelOptions))
{
    await db.QuestionnaireResponses.Where(r => r.TaskId == ids.Task).ExecuteUpdateAsync(s => s.SetProperty(r => r.ParentAuthorUserId, ids.OtherParent));
}
await Expect(await client.GetAsync(taskRoute + "/draft"), 404, "cross-author masking precedes submitted state");
await using (var db = new ApplicationDbContext(modelOptions)) await db.QuestionnaireResponses.Where(r => r.TaskId == ids.Task).ExecuteUpdateAsync(s => s.SetProperty(r => r.ParentAuthorUserId, ids.Parent));
if (medical is not null)
{
    var resultRoute = $"/api/cases/{ids.Case}/tasks/{ids.Task}/parent-result";
    await Expect(await client.GetAsync(resultRoute), 403, "Parent OTP cannot read medical result");
    await Expect(await medical.Session.GetAsync(resultRoute), 200, "Staff Cookie reads persisted parent answers");
    await using (var db = new ApplicationDbContext(modelOptions))
        await db.QuestionnaireVersions.Where(version => version.QuestionnaireVersionId == ids.Version)
            .ExecuteUpdateAsync(setters => setters.SetProperty(version => version.VersionStatus, "RETIRED"));
    var definitionResponse = await medical.Session.GetAsync(resultRoute + "/definition");
    await Expect(definitionResponse, 200, "Staff can read the submitted historical definition");
    var definition = await Body(definitionResponse);
    Check(definition.GetProperty("questionnaireVersionId").GetGuid() == ids.Version &&
        definition.GetProperty("definitionSnapshot").GetProperty("questions")[0].GetProperty("questionId").GetString() == "q1" &&
        !definition.TryGetProperty("answers", out _), "definition matches the submitted version and omits answers");
    await Expect(await medical.Session.GetAsync($"/api/cases/{Guid.NewGuid()}/tasks/{ids.Task}/parent-result/definition"),
        404, "definition requires the actual case and task pair");
    await using (var db = new ApplicationDbContext(modelOptions))
        await db.QuestionnaireVersions.Where(version => version.QuestionnaireVersionId == ids.Version)
            .ExecuteUpdateAsync(setters => setters.SetProperty(version => version.VersionStatus, "PUBLISHED"));
}
else
{
    As(tokens.CreateToken(ids.Medical, "medical", "CASE_MANAGER").AccessToken);
    await Expect(await client.GetAsync($"/api/cases/{ids.Case}/tasks/{ids.Task}/parent-result"), 200, "medical reads persisted parent answers");
}
if (medical is null)
{
    As(tokens.CreateToken(ids.ForeignMedical, "foreign", "CASE_MANAGER").AccessToken);await Expect(await client.GetAsync($"/api/cases/{ids.Case}/tasks/{ids.Task}/parent-result"), 404, "foreign medical cannot read answers");
    if (v2) await Expect(await client.GetAsync($"/api/cases/{ids.Case}"), 404, "foreign medical cannot read existing Case detail");
}
if (threeParty)
{
    As(parentToken);
    await ParentTeacherChecks.Run(client, modelOptions, ids,
        new Dictionary<string, Guid> { ["FJUH_SCHOOL_PARENT"] = sameCaseTeacherTask, ["FJUH_INTAKE"] = ids.Task },
        Check, includeForeignFixture: true, verifyReplacedSession: true);
    await using (var db = new ApplicationDbContext(modelOptions))
    {
        Check(await db.CaseGuardians.AsNoTracking().AnyAsync(link =>
            link.CaseId == ids.Case && link.GuardianId == ids.Guardian && link.IsPrimaryContact &&
            link.LinkStatus == "ACTIVE" && link.BoundAtUtc != null && link.RevokedAtUtc == null &&
            db.Guardians.Any(g => g.GuardianId == link.GuardianId && g.ParentUserId == ids.Parent && g.OrganizationId == ids.Organization) &&
            db.ParentBindingInvitations.Any(i => i.CaseId == link.CaseId && i.GuardianId == link.GuardianId &&
                i.IssuedByUserId == ids.Medical && i.ConsumedAtUtc != null)), "same Case retains API-created Guardian and consumed invitation binding");
    }
    await V2PersistenceChecks.VerifyCaseResponsesAsync(modelOptions, ids, ids.Task, false, Check);
    await V2PersistenceChecks.VerifyCaseResponsesAsync(modelOptions, ids, sameCaseTeacherTask, true, Check);
    var completed = await medicalSession!.GetFromJsonAsync<JsonElement>($"/api/cases/{ids.Case}/tasks/completion");
    Check(completed.GetProperty("requiredSubmittedCount").GetInt32() == 2 &&
        completed.GetProperty("allRequiredSubmitted").GetBoolean(), "ordinary case completion reflects both formal submissions");
}

await using (var db = new ApplicationDbContext(modelOptions)) await db.CaseGuardians.Where(l => l.CaseId == ids.Case).ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAtUtc, DateTime.UtcNow));
As(parentToken);await Expect(await client.GetAsync(taskRoute + "/receipt"), 404, "revoked binding denies receipt");
await using (var db = new ApplicationDbContext(modelOptions)) Check(await db.QuestionnaireResponses.CountAsync(r => r.TaskId == ids.Task) == 1, "replay and rejected requests preserve exactly one stored Response");
await app.StopAsync();
if (threeParty && failed == 0) Console.WriteLine("SAME CASE THREE-PARTY FLOW PASS");
Finish();
void Finish()
{
    var path = (v2 ? null : Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_RESULT")) ?? Path.ChangeExtension(manifestPath, ".results.json");
    const string teacherReadGap = "???????????????????????????????";
    var report = new { passed, failed, evidence, source = v2 ? V2DatabaseGuard.EnvironmentName : "ParentAcceptance",
        teacherResult = threeParty && failed == 0 ? teacherReadGap : null };
    File.WriteAllText(path, JsonSerializer.Serialize(report, jsonOptions));
    if (report.teacherResult is not null) Console.WriteLine(report.teacherResult);
    Console.WriteLine($"RESULT: {passed} PASS, {failed} FAIL; dedicated MySQL only; no real Email or shared Staging.");Environment.ExitCode = failed == 0 ? 0 : 1;
}
static void AddAcceptanceControllerDependencies(IServiceCollection services)
{
    services.AddScoped<IParentEmailVerification, EfParentEmailVerification>();
    services.AddScoped<ParentEmailAuthenticationService>();
    services.AddScoped<ParentActorProvider>();
    services.AddScoped<ParentConsentService>();
    services.AddScoped<ParentBindingService>();
    services.AddScoped<ParentTaskWorkflow>();
    services.AddScoped<ParentTeacherService>();
    services.AddScoped<CaseAccessService>();
    services.AddHttpContextAccessor();
    services.AddStaffCaseOperations();
    services.AddStaffQuestionnaireResults();
    services.AddScoped<EarlyInterventionCare.Api.Services.Workflow.EfCaseStatusWorkflowStore>();
    services.AddScoped<EarlyInterventionCare.Api.Services.Workflow.ICaseStatusWorkflowStore>(sp =>
        sp.GetRequiredService<EarlyInterventionCare.Api.Services.Workflow.EfCaseStatusWorkflowStore>());
    services.AddScoped<EarlyInterventionCare.Api.Services.Workflow.ICaseStatusWorkflowService,
        EarlyInterventionCare.Api.Services.Workflow.CaseStatusWorkflowService>();
    services.AddScoped<AssessmentRoundService>();
    services.AddScoped<EarlyInterventionCare.Api.Services.Cases.ICaseRelationshipSource,
        EarlyInterventionCare.Api.Services.Assignments.EfAssessmentCaseRelationshipSource>();
    services.AddSingleton<EarlyInterventionCare.Api.Services.Assignments.IAssignmentPersonnelDirectory,
        TrackingApiChecks.EmptyFixtureDirectory>();
    services.AddScoped<CaseGuardianService>();
    services.AddSingleton<QuestionnaireAnswerValidator>();
    services.AddSingleton<EarlyInterventionCare.Api.Services.IAuditLogService, EarlyInterventionCare.Api.Services.InMemoryAuditLogService>();
    services.AddScoped<IQuestionnaireStore, EfQuestionnaireStore>();
    services.AddScoped<QuestionnaireService>();
    services.AddScoped<ITeacherQuestionnaireStore, EfTeacherQuestionnaireStore>();
    services.AddScoped<TeacherQuestionnaireWorkflowService>();
}

static void VerifyControllerDependencies(IServiceProvider services, bool includeDevelopmentTeacher)
{
    var controllers = new List<Type>
    {
        typeof(CasesController), typeof(QuestionnairesController), typeof(ParentEmailAuthenticationController),
        typeof(ParentMvpController), typeof(TeacherWorkspaceController),
        typeof(StaffSessionController), typeof(AuthController)
    };
    if (includeDevelopmentTeacher)
        controllers.Add(typeof(DevelopmentTeacherWorkspaceController));

    using var scope = services.CreateScope();
    foreach (var controller in controllers)
    {
        ActivatorUtilities.CreateInstance(scope.ServiceProvider, controller);
        Console.WriteLine($"PASS controller DI: {controller.Name}");
    }
}

static void VerifyControllerDependenciesOffline()
{
    var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    var services = builder.Services;
    // Without an EF provider, construction is possible but no database can be reached.
    services.AddDbContext<ApplicationDbContext>();
    services.AddSingleton(TimeProvider.System);
    services.AddSingleton(new JwtTokenService(new JwtOptions(),
        new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32))));
    services.AddSingleton<IParentOtpDelivery, SyntheticParentOtpDelivery>();
    services.AddOptions();
    AddAcceptanceControllerDependencies(services);
    StaffAcceptanceChecks.AddServices(services, new JwtOptions(),
        new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), StaffAcceptanceChecks.Origin);
    services.AddScoped<TeacherWorkspaceService>();
    using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    VerifyControllerDependencies(provider, includeDevelopmentTeacher: true);
}

record FixtureIds(Guid Organization, Guid ForeignOrganization, Guid Parent, Guid OtherParent, Guid Medical, Guid ForeignMedical,
    Guid Case, Guid Guardian, Guid Questionnaire, Guid Version, Guid Task)
{
    public Guid Document { get; init; } = Guid.NewGuid();
    public Guid MedicalStaff { get; init; } = Guid.NewGuid();
    public Guid ForeignCase { get; init; } = Guid.NewGuid();
    public Guid ForeignParentTask { get; init; } = Guid.NewGuid();
    public Guid ForeignTeacherTask { get; init; } = Guid.NewGuid();
}
