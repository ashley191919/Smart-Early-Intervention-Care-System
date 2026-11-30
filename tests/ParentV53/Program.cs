using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

if (args.Length == 2 && args[0] == "--schema-review") { ParentSchemaReview.Write(args[1]); return; }
var checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; }
ParentModelIntegrationSuite.Run(Check);
ParentCoreBoundarySuite.Run(Check);
async Task Error(Func<Task> work, string code) { try { await work(); } catch (CaseAccessException e) { Check(e.Code == code, code); return; } throw new Exception("Expected " + code); }
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "."));
// No User Secrets/configuration, SMTP or MySQL. Only this in-memory SQLite connection.
using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
var initialOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options;
await using var conventions = new ApplicationDbContext(initialOptions);
var model = new ModelBuilder(Microsoft.EntityFrameworkCore.Metadata.Conventions.ConventionSet.CreateConventionSet(conventions));
model.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly); AuthorizationSeed.Seed(model);
foreach (var entity in model.Model.GetEntityTypes())
{
    entity.SetCollation(null);
    foreach (var property in entity.GetProperties())
    {
        property.SetCollation(null); var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        property.SetColumnType(type == typeof(byte[]) ? "BLOB" : type == typeof(bool) || type == typeof(int) || type == typeof(uint) ? "INTEGER" : "TEXT");
    }
}
var readerSql = new ReaderSqlRecorder();
var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).UseModel(model.FinalizeModel()).AddInterceptors(readerSql).Options;
await using var db = new ApplicationDbContext(options); await db.Database.EnsureCreatedAsync();
await ParentReaderEvidenceSuite.RunAsync(db, Check);
var clock = new FixtureClock(); var now = clock.GetUtcNow().UtcDateTime;
var org = new Organization { Id = Guid.NewGuid(), Code = "V53_TEST", Name = "Isolated fixture", Status = "ACTIVE" };
var foreignOrg = new Organization { Id = Guid.NewGuid(), Code = "OTHER", Name = "Other fixture", Status = "ACTIVE" };
db.Organizations.AddRange(org, foreignOrg); await db.SaveChangesAsync();
var parentRole = await db.Roles.SingleAsync(r => r.Name == "PARENT");
var users = Enumerable.Range(1, 4).Select(i => new User { Id = Guid.NewGuid(), Username = "fixture-parent-" + i,
    OrganizationId = org.Id, RoleId = parentRole.Id, Status = "ACTIVE", Email = $"parent{i}@example.invalid",
    NormalizedEmail = $"parent{i}@example.invalid", EmailVerifiedAtUtc = now }).ToArray();
db.Users.AddRange(users);
var child = new CaseRecord { CaseId = Guid.NewGuid(), OrganizationId = org.Id, CaseCode = "V53-FAKE-CHILD",
    ChildName = "虛構孩子", BirthDate = new DateOnly(2022, 1, 1), Sex = "UNKNOWN", NationalId = "A123456789", Address = "隔離測試地址", CaseStatus = "WAITING_FORM" };
var foreignChild = new CaseRecord { CaseId = Guid.NewGuid(), OrganizationId = foreignOrg.Id, CaseCode = "OTHER-FAKE-CHILD",
    ChildName = "其他虛構孩子", BirthDate = new DateOnly(2022, 1, 1), Sex = "UNKNOWN", NationalId = "A123456789", Address = "隔離測試地址", CaseStatus = "WAITING_FORM" };
db.Cases.AddRange(child, foreignChild);
for (var i = 0; i < users.Length; i++)
{
    var g = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = org.Id, ParentUserId = users[i].Id,
        DisplayName = "虛構照顧者", Phone = "090000000" + i, Email = users[i].Email! };
    db.Guardians.Add(g); db.CaseGuardians.Add(new CaseGuardian { CaseId = child.CaseId, GuardianId = g.GuardianId,
        Relationship = "FATHER", IsPrimaryContact = i == 0, BoundAtUtc = now });
}
var questionnaire = new Questionnaire { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = "V53_FIXTURE", Title = "隔離契約問卷" };
var version = new QuestionnaireVersion { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = questionnaire.QuestionnaireId,
    RespondentRole = "PARENT", VersionNumber = "fixture-1", VersionStatus = "PUBLISHED", DefinitionSnapshot = JsonSerializer.Serialize(new {
        title = "隔離契約問卷", instructions = "僅限測試", questions = new[] { new { questionId = "Q1", order = 1, text = "隔離測試題目", type = "singleChoice", required = true,
            options = new[] { new { value = "0", label = "選項零" }, new { value = "1", label = "選項一" } } } } }) };
db.Questionnaires.Add(questionnaire); db.QuestionnaireVersions.Add(version);
var tasks = Enumerable.Range(1, 4).Select(i => new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = child.CaseId,
    QuestionnaireId = questionnaire.QuestionnaireId, QuestionnaireVersionId = version.QuestionnaireVersionId,
    RespondentRole = "PARENT", AssignmentRound = (uint)i, IsRequired = true, TaskStatus = "PENDING" }).ToArray();
db.QuestionnaireTasks.AddRange(tasks);
var doc = new ConsentDocumentVersion { DocumentVersionId = Guid.NewGuid(), DocumentCode = "FIXTURE_ONLY", Version = "test-1",
    Title = "隔離測試文件（非院方核准本文）", Content = "僅為離線契約測試使用的合成文件。", ScopeCode = "ACCOUNT", ApprovalStatus = "DRAFT" };
doc.ContentHash = ParentConsentService.Hash(doc.Content); db.Add(doc); await db.SaveChangesAsync();
var settings = new ParentModuleOptions { ConsentEnabled = true, DocumentVersionId = doc.DocumentVersionId, ScopeCode = "ACCOUNT" };
var access = new CaseAccessService(db); var actors = new ParentActorProvider(access);
var consents = new ParentConsentService(db, actors, access, Options.Create(settings), clock);
ClaimsPrincipal Principal(User u, string role = "PARENT") => new(new ClaimsIdentity([new Claim("userId", u.Id.ToString()), new Claim("role", role)], "isolated-test"));
var principal = Principal(users[0]);
await Error(async () => { await new ParentConsentService(db, actors, access, Options.Create(new ParentModuleOptions()), clock).ContextAsync(principal); }, "CONSENT_NOT_CONFIGURED");
await Error(async () => { await consents.ContextAsync(principal); }, "CONSENT_NOT_CONFIGURED");
doc.ApprovalStatus = "APPROVED"; doc.ApprovalReference = "ISOLATED TEST ONLY, NOT HOSPITAL APPROVAL"; doc.ApprovedAtUtc = now.AddDays(-1); doc.EffectiveFromUtc = now.AddDays(-1); await db.SaveChangesAsync();
var bootstrap = await consents.ContextAsync(principal);
Check(bootstrap.Targets.Single().TeacherParticipation == "UNDECIDED", "teacher initially undecided");
Check(!JsonSerializer.Serialize(bootstrap).Contains(child.ChildName) && !JsonSerializer.Serialize(bootstrap).Contains(child.NationalId), "bootstrap contains no clinical details");
await Error(async () => { await actors.ResolveAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", users[0].Id.ToString())]))); }, "UNAUTHENTICATED");
var actor = await actors.ResolveAsync(principal); await Error(async () => { await consents.RequireAsync(actor, child.CaseId); }, "CONSENT_REQUIRED");
var record = new RecordParentConsentRequest(doc.DocumentVersionId, doc.ContentHash, null, "AGREED", "DECLINED", Guid.NewGuid());
var receipt = await consents.RecordAsync(principal, record);
Check(receipt.TeacherParticipation == "DECLINED" && (await consents.RequireAsync(actor, child.CaseId)).ConsentId == receipt.ConsentId, "teacher refusal does not block parent");
Check((await consents.RecordAsync(principal, record)).Replayed, "consent identical retry");
await Error(async () => { await consents.RecordAsync(principal, record with { TeacherParticipation = "AGREED" }); }, "CONSENT_CONFLICT");
await Error(async () => { await consents.RecordAsync(principal, record with { ContentHash = "changed" }); }, "CONSENT_VERSION_CHANGED");
await Error(async () => { await consents.RecordAsync(principal, record with { CaseId = child.CaseId }); }, "CONSENT_SCOPE_REQUIRED");
await consents.RecordAsync(Principal(users[1]), record with { RequestId = Guid.NewGuid(), TeacherParticipation = "UNDECIDED" });
await consents.RecordAsync(Principal(users[2]), record with { RequestId = Guid.NewGuid(), DataUseDecision = "DECLINED", TeacherParticipation = "UNDECIDED" });
await Error(async () => { await consents.RequireAsync(await actors.ResolveAsync(Principal(users[2])), child.CaseId); }, "CONSENT_REQUIRED");
var fakeState = new FakeParentGatewayState();
var policy = new ParentQuestionnaireAccess(db, actors, access, consents, new FakeAuthorVisibility(fakeState));
var context = await policy.RequireAsync(principal, tasks[0].TaskId, true, db);
Check(context.GuardianId != Guid.Empty && ReferenceEquals(context.Principal, principal), "server guardian precheck retains original principal");
Check(context.Evidence is null, "current precheck does not fabricate missing persistent evidence");
await ParentTransactionAdapterChecks.RunAsync(db, options, policy, context, tasks[0].TaskId, Check);
await Error(async () => { await new UnavailableParentQuestionnaireGateway().GetDraftAsync(context, tasks[0].TaskId); }, "PARENT_GATEWAY_UNAVAILABLE");
var duplicateGuardian = new GuardianContact { GuardianId = Guid.NewGuid(), OrganizationId = org.Id,
    ParentUserId = users[0].Id, DisplayName = "ambiguous synthetic contact", Phone = "0900000999", Email = users[0].Email! };
db.Guardians.Add(duplicateGuardian);
var duplicateLink = new CaseGuardian { CaseId = child.CaseId, GuardianId = duplicateGuardian.GuardianId,
    Relationship = "OTHER", BoundAtUtc = now };
db.CaseGuardians.Add(duplicateLink); await db.SaveChangesAsync();
await Error(async () => { await policy.RequireAsync(principal, tasks[0].TaskId, false, db); }, "TASK_NOT_FOUND");
duplicateLink.LinkStatus = "REVOKED"; duplicateLink.RevokedAtUtc = now; await db.SaveChangesAsync();
Check((await policy.RequireAsync(principal, tasks[0].TaskId, false, db)).GuardianId == context.GuardianId, "inactive duplicate does not replace current Guardian");
var other = await policy.RequireAsync(Principal(users[1]), tasks[0].TaskId, true, db);
await Error(async () => { await policy.RequireInTransactionAsync(principal, tasks[0].TaskId, true, db); }, "PARENT_TRANSACTION_REQUIRED");
await using (var transaction = await db.Database.BeginTransactionAsync())
{
    Check((await policy.RequireInTransactionAsync(principal, tasks[0].TaskId, true, db)).ActorUserId == users[0].Id, "real SQLite transaction policy callback");
    await transaction.CommitAsync();
}
await using (var differentContext = new ApplicationDbContext(options))
{
    try { await policy.RequireAsync(principal, tasks[0].TaskId, true, differentContext); throw new Exception("different context allowed"); }
    catch (InvalidOperationException) { Check(true, "same DbContext contract enforced"); }
}
var fake = new FakeParentGateway(db, policy, fakeState, clock, new QuestionnaireAnswerValidator());
await ParentGatewayContractSuite.RunAsync(fake, context, other, tasks[0].TaskId, version.QuestionnaireVersionId, "2026-10-22", Check);
// Unknown hash versions deny replay but do not block an authorized historical receipt.
// Fake metadata only: this does not implement 16's canonical hash or production schema.
var originalKey = fakeState.Keys.Single();
var replayInput = new ParentSubmitRequest(version.QuestionnaireVersionId, "99", "虛構填表人", "2026-10-22", "FATHER", [new("Q1", "0")], null);
foreach (var unknownVersion in new string?[] { null, "", "unsupported/v99" })
{
    fakeState.Keys[originalKey.Key] = (originalKey.Value.Hash, originalKey.Value.Receipt, unknownVersion);
    await Error(async () => { await fake.SubmitAsync(context, tasks[0].TaskId, originalKey.Key.Item2, replayInput); }, "IDEMPOTENCY_VERSION_UNSUPPORTED");
    Check((await fake.GetReceiptAsync(context, tasks[0].TaskId)).ResponseId == originalKey.Value.Receipt.ResponseId, "receipt independent of replay hash version");
    Check(fakeState.Keys.Count == 1 && fakeState.Keys[originalKey.Key].Hash == originalKey.Value.Hash && fakeState.Keys[originalKey.Key].HashVersion == unknownVersion,
        "unknown hash is neither recomputed nor silently upgraded");
}
fakeState.Keys[originalKey.Key] = originalKey.Value;
// Actual SQLite current-scope checks; restoring rows below is fixture cleanup only,
// not a production rebind/re-consent policy or ABA-generation certification.
await db.CaseGuardians.Where(l => l.CaseId == child.CaseId && l.GuardianId == context.GuardianId)
    .ExecuteUpdateAsync(s => s.SetProperty(l => l.LinkStatus, "REVOKED").SetProperty(l => l.RevokedAtUtc, (DateTime?)now));
await Error(async () => { await fake.GetReceiptAsync(context, tasks[0].TaskId); }, "TASK_NOT_FOUND");
await Error(async () => { await fake.SubmitAsync(context, tasks[0].TaskId, originalKey.Key.Item2, replayInput); }, "TASK_NOT_FOUND");
await db.CaseGuardians.Where(l => l.CaseId == child.CaseId && l.GuardianId == context.GuardianId)
    .ExecuteUpdateAsync(s => s.SetProperty(l => l.LinkStatus, "ACTIVE").SetProperty(l => l.RevokedAtUtc, (DateTime?)null).SetProperty(l => l.BoundAtUtc, (DateTime?)null));
await Error(async () => { await policy.RequireAsync(principal, tasks[0].TaskId, false, db); }, "TASK_NOT_FOUND");
await db.CaseGuardians.Where(l => l.CaseId == child.CaseId && l.GuardianId == context.GuardianId)
    .ExecuteUpdateAsync(s => s.SetProperty(l => l.BoundAtUtc, (DateTime?)now.AddMinutes(1)));
Check((await policy.RequireAsync(principal, tasks[0].TaskId, false, db)).GuardianId == context.GuardianId, "completed synthetic rebind restores current scope only; old-generation rejection still pending");
await db.Set<ParentConsentRecord>().Where(c => c.ConsentId == context.ConsentId)
    .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAtUtc, (DateTime?)now));
await Error(async () => { await fake.SubmitAsync(context, tasks[0].TaskId, originalKey.Key.Item2, replayInput); }, "CONSENT_REQUIRED");
await db.Set<ParentConsentRecord>().Where(c => c.ConsentId == context.ConsentId)
    .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAtUtc, (DateTime?)null));
doc.RetiredAtUtc = now; await db.SaveChangesAsync();
await Error(async () => { await fake.GetReceiptAsync(context, tasks[0].TaskId); }, "CONSENT_NOT_CONFIGURED");
doc.RetiredAtUtc = null; await db.SaveChangesAsync();
Check(await db.QuestionnaireResponses.CountAsync() == 0, "Fake never stores production Responses");
await Error(async () => { await new UnavailableParentQuestionnaireGateway().SaveDraftAsync(context, tasks[1].TaskId,
    new(version.QuestionnaireVersionId, "0", null, null, "FATHER", [], null)); }, "PARENT_GATEWAY_UNAVAILABLE");
var defaultServices = new ServiceCollection(); defaultServices.AddParentV53(); defaultServices.AddParentV53();
Check(defaultServices.Count(x => x.ServiceType == typeof(IParentQuestionnaireGateway)) == 1, "idempotent DI registration");
await using (var provider = defaultServices.BuildServiceProvider())
    Check(provider.GetRequiredService<IParentQuestionnaireGateway>() is UnavailableParentQuestionnaireGateway, "production DI never registers Fake Gateway");
var originalContent = doc.Content; doc.Content = "tampered"; await db.SaveChangesAsync();
await Error(async () => { await consents.ContextAsync(principal); }, "CONSENT_NOT_CONFIGURED");
doc.Content = originalContent; await db.SaveChangesAsync();
await db.Users.Where(u => u.Id == users[0].Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "DISABLED"));
await Error(async () => { await consents.ContextAsync(principal); }, "UNAUTHENTICATED");
await db.Users.Where(u => u.Id == users[0].Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "ACTIVE"));

// CASE scope is explicitly tested, not selected as a production policy.
var caseDoc = new ConsentDocumentVersion { DocumentVersionId = Guid.NewGuid(), DocumentCode = "FIXTURE_CASE", Version = "test-1", Title = doc.Title,
    Content = doc.Content, ContentHash = doc.ContentHash, ScopeCode = "CASE", ApprovalStatus = "APPROVED", ApprovalReference = doc.ApprovalReference,
    ApprovedAtUtc = doc.ApprovedAtUtc, EffectiveFromUtc = doc.EffectiveFromUtc };
db.Add(caseDoc); await db.SaveChangesAsync();
var caseSettings = Options.Create(new ParentModuleOptions { ConsentEnabled = true, DocumentVersionId = caseDoc.DocumentVersionId, ScopeCode = "CASE" });
var caseConsents = new ParentConsentService(db, actors, access, caseSettings, clock);
Check((await caseConsents.ContextAsync(principal)).Targets.Single().CaseId == child.CaseId, "CASE bootstrap opaque scope only");
await Error(async () => { await caseConsents.RecordAsync(principal, record with { DocumentVersionId = caseDoc.DocumentVersionId, RequestId = Guid.NewGuid(), CaseId = foreignChild.CaseId }); }, "CASE_NOT_FOUND");
await caseConsents.RecordAsync(principal, record with { DocumentVersionId = caseDoc.DocumentVersionId, RequestId = Guid.NewGuid(), CaseId = child.CaseId });
Check((await caseConsents.RequireAsync(actor, child.CaseId)).CaseId == child.CaseId, "CASE consent persisted");
await ConsentPreparationChecks.RunAsync(db, options, clock, users, child, Check);

// HTTP host uses real signed JWT validation, EF Consent and the Guardian adapter.
// TestServer can exercise the default Gateway or the fixture-only Gateway without loading secrets.
var serve = args.Contains("--serve");
var gatewayClosedCheck = args.Contains("--gateway-closed-check");
if (serve && gatewayClosedCheck)
    throw new ArgumentException("--gateway-closed-check only runs with TestServer.");
// Explicit isolated browser scenario. Never read by the production application.
if (serve && args.Contains("--unsupported-replay"))
    fakeState.SubmitFault = new QuestionnaireWorkflowException("IDEMPOTENCY_VERSION_UNSUPPORTED", "synthetic browser fault", 409);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = Path.GetFullPath("."), Args = [] });
builder.Configuration.Sources.Clear(); builder.Configuration.AddInMemoryCollection(); builder.Logging.ClearProviders();
if (serve) builder.WebHost.UseUrls("http://127.0.0.1:5185"); else builder.WebHost.UseTestServer();
builder.Services.AddScoped(_ => new ApplicationDbContext(options));
builder.Services.AddSingleton<TimeProvider>(clock); builder.Services.AddScoped<CaseAccessService>(); builder.Services.AddScoped<CaseGuardianService>();
builder.Services.AddScoped<IQuestionnaireStore, EfQuestionnaireStore>(); builder.Services.AddScoped<QuestionnaireService>();
builder.Services.AddParentQuestionnaireDefinitions(); builder.Services.PostConfigure<ParentModuleOptions>(o => { o.ConsentEnabled = true; o.DocumentVersionId = doc.DocumentVersionId; o.ScopeCode = "ACCOUNT"; });
if (!gatewayClosedCheck)
{
    builder.Services.AddSingleton(fakeState);
    builder.Services.AddScoped<IParentQuestionnaireGateway, FakeParentGateway>();
    builder.Services.AddScoped<IParentAuthorVisibility, FakeAuthorVisibility>();
}
builder.Services.AddControllers().AddApplicationPart(typeof(ParentConsentController).Assembly);
builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("parent-binding", x => { x.PermitLimit = 100; x.Window = TimeSpan.FromMinutes(1); }));
var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
var jwtOptions = new JwtOptions { Issuer = "v53-isolated", Audience = "v53-isolated", ExpirationMinutes = 30 };
var tokens = new JwtTokenService(jwtOptions, key);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => { o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuerSigningKey = true, IssuerSigningKey = key,
        ValidIssuer = jwtOptions.Issuer, ValidAudience = jwtOptions.Audience, ValidateIssuer = true, ValidateAudience = true,
        ValidateLifetime = true, RoleClaimType = "role", ValidAlgorithms = [SecurityAlgorithms.HmacSha256] }; });
builder.Services.AddAuthorization();
await using var app = builder.Build();
if (serve)
{
    await db.QuestionnaireTasks.Where(t => t.TaskId != tasks[1].TaskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.TaskStatus, "CANCELLED"));
    var fixtureFiles = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetFullPath("EarlyInterventionCare.Api/wwwroot"));
    // Match the product Host's root login route so logout can be tested in this fixture.
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fixtureFiles });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fixtureFiles });
    app.MapGet("/fixture-login", () => Microsoft.AspNetCore.Http.Results.Content("<meta charset='utf-8'><script src='/js/parent-session.js'></script><script>EarlyCareParentSession.signIn({role:'PARENT',accessToken:'" + tokens.CreateToken(users[3].Id, users[3].Username, "PARENT").AccessToken + "'});</script>", "text/html"));
}
// Explicit synthetic document-change scenario for browser verification only.
if (serve && args.Contains("--consent-version-change"))
{
    var changed = false;
    app.Use(async (requestContext, next) =>
    {
        if (!changed && requestContext.Request.Method == "POST" && requestContext.Request.Path == "/api/parent/consent")
        {
            changed = true;
            const string updatedText = "第二版隔離測試文件，僅供操作驗證，非院方核准本文。";
            await using var fixtureDb = new ApplicationDbContext(options);
            await fixtureDb.Set<ConsentDocumentVersion>().Where(d => d.DocumentVersionId == doc.DocumentVersionId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Version, "test-2")
                    .SetProperty(d => d.Content, updatedText).SetProperty(d => d.ContentHash, ParentConsentService.Hash(updatedText)));
        }
        await next();
    });
}
app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapControllers(); await app.StartAsync();
if (serve) { Console.WriteLine("ISOLATED SQLite Consent + Fake answer Gateway: http://127.0.0.1:5185/fixture-login. No MySQL/SMTP. Consent text NOT hospital-approved."); await app.WaitForShutdownAsync(); return; }
var http = app.GetTestClient();
Check((await http.GetAsync("/api/parent/consent/context")).StatusCode == HttpStatusCode.Unauthorized, "anonymous blocked");
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.CreateToken(users[3].Id, users[3].Username, "ADMIN").AccessToken);
foreach (var path in new[] { "/api/parent/cases", "/api/parent/profile", "/api/cases", "/api/cases/" + child.CaseId,
    "/api/parent/tasks/" + tasks[1].TaskId + "/questionnaire", "/api/parent/tasks/" + tasks[1].TaskId + "/draft" })
    Check((await http.GetAsync(path)).StatusCode == HttpStatusCode.Forbidden, "unconsented protected read blocked: " + path);
var bootstrapHttp = await http.GetAsync("/api/parent/consent/context");
Check(bootstrapHttp.IsSuccessStatusCode && !(await bootstrapHttp.Content.ReadAsStringAsync()).Contains(child.NationalId), "HTTP bootstrap no clinical data");
var spoofed = new { documentVersionId = doc.DocumentVersionId, contentHash = doc.ContentHash, caseId = (Guid?)null,
    dataUseDecision = "AGREED", teacherParticipation = "DECLINED", requestId = Guid.NewGuid(), actorUserId = users[0].Id, organizationId = foreignOrg.Id };
Check((await http.PostAsJsonAsync("/api/parent/consent", spoofed)).IsSuccessStatusCode, "consent accepts trusted JWT actor only");
Check(await db.Set<ParentConsentRecord>().AnyAsync(r => r.ActorUserId == users[3].Id && r.OrganizationId == org.Id && r.RequestId == spoofed.requestId), "body actor/org cannot override JWT/DB actor");
Check((await http.GetAsync("/api/parent/cases")).IsSuccessStatusCode, "consented clinical read");
Check((await http.PostAsJsonAsync("/api/cases", new { childName = "不應建立", nationalId = "A123456789", address = "測試", birthDate = "2022-01-01", sex = "UNKNOWN" })).StatusCode == HttpStatusCode.Forbidden, "forged ADMIN claim cannot grant medical CRUD");
var route = "/api/parent/tasks/" + tasks[1].TaskId;
if (gatewayClosedCheck)
{
    var taskId = tasks[1].TaskId;
    Check((await http.GetAsync(route + "/questionnaire")).IsSuccessStatusCode,
        "an eligible consented parent can read the assigned questionnaire with the default Gateway");
    http.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
    var answer = new EarlyInterventionCare.Api.DTOs.Questionnaires.QuestionnaireAnswer("Q1", "0");
    var draft = new ParentDraftRequest(version.QuestionnaireVersionId, "0", "虛構填表人",
        "2026-10-22", "MOTHER", [answer], null);
    var submit = new ParentSubmitRequest(version.QuestionnaireVersionId, "0", "虛構填表人",
        "2026-10-22", "MOTHER", [answer], null);
    foreach (var (operation, send) in new (string, Func<Task<HttpResponseMessage>>)[]
    {
        ("draft read", () => http.GetAsync(route + "/draft")),
        ("draft save", () => http.PutAsJsonAsync(route + "/draft", draft)),
        ("submit", () => http.PostAsJsonAsync(route + "/submit", submit)),
        ("receipt read", () => http.GetAsync(route + "/receipt"))
    })
    {
        using var result = await send();
        using var body = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
        Check(result.StatusCode == HttpStatusCode.ServiceUnavailable &&
              body.RootElement.GetProperty("code").GetString() == "PARENT_GATEWAY_UNAVAILABLE" &&
              !body.RootElement.TryGetProperty("responseId", out _),
            $"default Gateway rejects eligible {operation} over HTTP");
    }
    await using var readbackDb = new ApplicationDbContext(options);
    var task = await readbackDb.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == taskId);
    Check(task.TaskStatus == "PENDING" && task.SubmittedAtUtc is null &&
          !await readbackDb.QuestionnaireDrafts.AnyAsync(d => d.TaskId == taskId) &&
          !await readbackDb.QuestionnaireResponses.AnyAsync(r => r.TaskId == taskId),
        "unavailable Gateway leaves the task, draft and response storage unchanged");
    await app.StopAsync();
    Console.WriteLine($"PASS: {checks} V5.3 checks including 6 default-Gateway HTTP checks; SQLite and TestServer only.");
    return;
}
await ParentSecurityAcceptanceChecks.RunAsync(http, db, fakeState, users[3].Id, tasks[1].TaskId,
    foreignChild.CaseId, doc.DocumentVersionId, Check);
// Cross-author responses must not reveal task state even before Gateway execution.
var hiddenTask = tasks[2]; var hiddenRoute = "/api/parent/tasks/" + hiddenTask.TaskId;
foreach (var status in new[] { "PENDING", "IN_PROGRESS", "SUBMITTED", "ARCHIVED" })
{
    await db.QuestionnaireTasks.Where(t => t.TaskId == hiddenTask.TaskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.TaskStatus, status));
    fakeState.Drafts[hiddenTask.TaskId] = (users[0].Id, new(hiddenTask.TaskId, version.QuestionnaireVersionId, "1", null, null, null, [], null, null, status));
    fakeState.Responses[hiddenTask.TaskId] = (users[0].Id, new(Guid.NewGuid(), hiddenTask.TaskId, version.QuestionnaireVersionId, now, "SUBMITTED", false));
    foreach (var suffix in new[] { "/draft", "/receipt" })
    {
        var denied = await http.GetAsync(hiddenRoute + suffix);
        var deniedBody = await denied.Content.ReadAsStringAsync();
        Check(denied.StatusCode == HttpStatusCode.NotFound && deniedBody.Contains("TASK_NOT_FOUND") && !deniedBody.Contains(status), "foreign author masks read state " + status + suffix);
    }
    var deniedSave = await http.PutAsJsonAsync(hiddenRoute + "/draft", new ParentDraftRequest(version.QuestionnaireVersionId, "0", null, null, null, [], null));
    Check(deniedSave.StatusCode == HttpStatusCode.NotFound, "foreign author masks save state " + status);
    using var submitMessage = new HttpRequestMessage(HttpMethod.Post, hiddenRoute + "/submit");
    submitMessage.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
    submitMessage.Content = JsonContent.Create(new ParentSubmitRequest(version.QuestionnaireVersionId, "0", "synthetic", "2026-10-22", "FATHER", [new("Q1", "0")], null));
    Check((await http.SendAsync(submitMessage)).StatusCode == HttpStatusCode.NotFound, "foreign author masks submit state " + status);
}
fakeState.Drafts.Remove(hiddenTask.TaskId); fakeState.Responses.Remove(hiddenTask.TaskId);
await Error(async () => { await policy.RequireAsync(principal, hiddenTask.TaskId, false, db); }, "TASK_NOT_EDITABLE");
await db.QuestionnaireTasks.Where(t => t.TaskId == hiddenTask.TaskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.TaskStatus, "PENDING"));
// Legacy persistent rows have unknown parent authors: deny even for a current Guardian.
var legacyDraft = new QuestionnaireDraft { TaskId = hiddenTask.TaskId, QuestionnaireVersionId = version.QuestionnaireVersionId, AnswersJson = "[]", UpdatedAtUtc = now };
db.QuestionnaireDrafts.Add(legacyDraft); await db.SaveChangesAsync();
await Error(async () => { await new ParentQuestionnaireAccess(db, actors, access, consents).RequireAsync(principal, hiddenTask.TaskId, false, db); }, "TASK_NOT_FOUND");
legacyDraft.ParentAuthorUserId = users[0].Id; legacyDraft.RespondentRelationship = "GRANDPARENT"; await db.SaveChangesAsync();
readerSql.Commands.Clear();
var realMetadata = await new EfParentAuthorMetadataReader().ReadAsync(db, hiddenTask.TaskId, default);
Check(realMetadata.Draft.Exists && realMetadata.Draft.ParentAuthorUserId == users[0].Id && !realMetadata.Response.Exists, "real EF reader projects trusted persisted author");
Check(readerSql.Commands.Count == 2 && readerSql.Commands.All(sql => !sql.Contains("answers_json") && !sql.Contains("respondent_name") && !sql.Contains("payload_hash") && !sql.Contains("hash_version")), "real SQL projects metadata only");
await using (var readerTransaction = await db.Database.BeginTransactionAsync())
{
    await new EfParentAuthorMetadataReader().ReadAsync(db, hiddenTask.TaskId, default);
    Check(ReferenceEquals(db.Database.CurrentTransaction, readerTransaction), "EF reader preserves caller transaction ownership");
    await readerTransaction.RollbackAsync();
}
using (var unavailableConnection = new SqliteConnection("Data Source=:memory:"))
{
    await unavailableConnection.OpenAsync(); // Intentionally no tables in an isolated database.
    await using var unavailableDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlite(unavailableConnection).UseModel(db.Model).Options);
    try { await new MetadataParentAuthorVisibility(new EfParentAuthorMetadataReader()).CanRevealAsync(unavailableDb, users[0].Id, hiddenTask.TaskId, default); throw new Exception("missing schema allowed"); }
    catch (SqliteException) { Check(true, "real EF query failure is not interpreted as missing rows"); }
}
Check((await new ParentQuestionnaireAccess(db, actors, access, consents).RequireAsync(principal, hiddenTask.TaskId, false, db)).GuardianId == context.GuardianId, "real reader permits own known author precheck only");
await Error(async () => { await policy.RequireAsync(Principal(users[1]), hiddenTask.TaskId, false, db); }, "TASK_NOT_FOUND");
legacyDraft.ParentAuthorUserId = null; await db.SaveChangesAsync();
db.QuestionnaireDrafts.Remove(legacyDraft); await db.SaveChangesAsync();
var legacyResponse = new QuestionnaireResponse { ResponseId = Guid.NewGuid(), TaskId = hiddenTask.TaskId,
    QuestionnaireVersionId = version.QuestionnaireVersionId, RespondentName = "unknown synthetic author",
    FilledOn = new DateOnly(2026, 10, 22), AnswersJson = "[]", PayloadHash = new byte[32],
    IdempotencyKey = Guid.NewGuid(), SubmittedAtUtc = now };
db.QuestionnaireResponses.Add(legacyResponse); await db.SaveChangesAsync();
await Error(async () => { await new ParentQuestionnaireAccess(db, actors, access, consents).RequireAsync(principal, hiddenTask.TaskId, false, db); }, "TASK_NOT_FOUND");
legacyResponse.ParentAuthorUserId = users[0].Id; await db.SaveChangesAsync();
Check((await new ParentQuestionnaireAccess(db, actors, access, consents).RequireAsync(principal, hiddenTask.TaskId, false, db)).ActorUserId == users[0].Id, "real response author is readable without inferring hash version");
await Error(async () => { await policy.RequireAsync(Principal(users[1]), hiddenTask.TaskId, false, db); }, "TASK_NOT_FOUND");
db.QuestionnaireResponses.Remove(legacyResponse); await db.SaveChangesAsync();
var draftHttp = await http.GetFromJsonAsync<ParentDraftResponse>(route + "/draft"); Check(draftHttp?.Revision == "0" && draftHttp.RespondentRelationship is null, "HTTP new draft has revision zero and null relationship");
// Fault injection is test-only. Proves the real Controller/filter HTTP boundary,
// not 16's Gateway persistence or MySQL lock protocol.
foreach (var error in new[] { ("INVALID_ANSWERS",400,"INVALID_ANSWERS"), ("AUTHENTICATION_REQUIRED",401,"AUTHENTICATION_REQUIRED"),
    ("TASK_NOT_FOUND",404,"TASK_NOT_FOUND"), ("DRAFT_CONFLICT",409,"DRAFT_CONFLICT"),
    ("STORAGE_INCONSISTENT",503,"STORAGE_INCONSISTENT"), ("SQL_INTERNAL_SYNTHETIC",500,"PARENT_CORE_UNAVAILABLE"),
    ("DRAFT_CONFLICT",200,"PARENT_CORE_UNAVAILABLE"), ("ACCESS_PRECHECK_CHANGED",403,"PARENT_CORE_UNAVAILABLE"),
    ("ACCESS_PRECHECK_CHANGED",404,"PARENT_CORE_UNAVAILABLE"), ("ACCESS_PRECHECK_CHANGED",409,"ACCESS_PRECHECK_CHANGED"),
    ("IDEMPOTENCY_VERSION_UNSUPPORTED",409,"IDEMPOTENCY_VERSION_UNSUPPORTED") })
{
    fakeState.CoreFault = new QuestionnaireWorkflowException(error.Item1, "synthetic SQL/connection detail MUST NOT LEAK", error.Item2);
    var failed = await http.GetAsync(route + "/draft"); var body = await failed.Content.ReadAsStringAsync();
    Check((int)failed.StatusCode == (error.Item3 == "PARENT_CORE_UNAVAILABLE" ? 503 : error.Item2), "core HTTP status " + error.Item1);
    using var parsed = JsonDocument.Parse(body);
    Check(parsed.RootElement.GetProperty("code").GetString() == error.Item3 && parsed.RootElement.GetProperty("traceId").GetString()?.Length > 0, "stable error code and traceId");
    Check(!body.Contains("MUST NOT LEAK") && !body.Contains("SQL_INTERNAL_SYNTHETIC") && !body.Contains("connection detail"), "core exception text never exposed");
}
fakeState.CoreFault = null;
var unfilledRequest = new ParentDraftRequest(version.QuestionnaireVersionId, "0", null, null, null, [], null);
foreach (var leadingZero in new[] { "00", "01" })
    Check((await http.PutAsJsonAsync(route + "/draft", unfilledRequest with { ExpectedRevision = leadingZero })).StatusCode == HttpStatusCode.BadRequest, "HTTP rejects noncanonical revision");
Check((await http.PutAsJsonAsync(route + "/draft", unfilledRequest)).IsSuccessStatusCode, "HTTP can save incomplete relationship-null draft");
Check((await http.GetFromJsonAsync<ParentDraftResponse>(route + "/draft"))?.RespondentRelationship is null, "HTTP resumes null without inferring Guardian relationship");
var saveRequest = new ParentDraftRequest(version.QuestionnaireVersionId, "1", "虛構填表人", "2026-10-22", "MOTHER", [new("Q1", "0")], null);
Check((await http.PutAsJsonAsync(route + "/draft", saveRequest)).IsSuccessStatusCode, "HTTP save through Gateway");
using var resumedHttp = app.GetTestClient();
resumedHttp.DefaultRequestHeaders.Authorization = http.DefaultRequestHeaders.Authorization;
var resumedDraft = await resumedHttp.GetFromJsonAsync<ParentDraftResponse>(route + "/draft");
Check(resumedDraft is { Revision: "2", RespondentRelationship: "MOTHER", TaskStatus: "IN_PROGRESS" } &&
      resumedDraft.Answers.SequenceEqual(saveRequest.Answers),
    "a new request resumes the chosen relationship and original draft answers");
Check((await http.PutAsJsonAsync(route + "/draft", saveRequest)).StatusCode == HttpStatusCode.Conflict, "HTTP stale revision");
Check((await http.PutAsJsonAsync(route + "/draft", saveRequest with { ExpectedRevision = "2", RespondentRelationship = "ADMIN" })).StatusCode == HttpStatusCode.BadRequest, "relationship cannot grant authority");
var submitRequest = new ParentSubmitRequest(version.QuestionnaireVersionId, "2", "虛構填表人", "2026-10-22", "MOTHER", saveRequest.Answers, null);
Check((await http.PostAsJsonAsync(route + "/submit", submitRequest)).StatusCode == HttpStatusCode.BadRequest, "idempotency header required");
http.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
Check((await http.PostAsJsonAsync(route + "/submit", submitRequest with { RespondentRelationship = null! })).StatusCode == HttpStatusCode.BadRequest, "submit requires relationship");
using var submitted = await http.PostAsJsonAsync(route + "/submit", submitRequest);
Check(submitted.IsSuccessStatusCode, "HTTP submit");
var submissionReceipt = (await submitted.Content.ReadFromJsonAsync<ParentSubmissionReceipt>())!;
using var submittedAgain = await http.PostAsJsonAsync(route + "/submit", submitRequest);
var replayReceipt = (await submittedAgain.Content.ReadFromJsonAsync<ParentSubmissionReceipt>())!;
Check(submittedAgain.IsSuccessStatusCode && replayReceipt.Replayed &&
      replayReceipt.ResponseId == submissionReceipt.ResponseId, "HTTP repeated submit returns the same receipt");
Check((await http.PostAsJsonAsync(route + "/submit", submitRequest with { ExpectedRevision = "99" })).IsSuccessStatusCode, "HTTP same-content replay excludes Revision from hash");
var reloadedReceipt = await resumedHttp.GetFromJsonAsync<ParentSubmissionReceipt>(route + "/receipt");
Check(reloadedReceipt is { TaskStatus: "SUBMITTED" } && reloadedReceipt.ResponseId == submissionReceipt.ResponseId &&
      reloadedReceipt.TaskId == tasks[1].TaskId, "a new request reads the original submitted receipt");
Check((await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == tasks[1].TaskId)).TaskStatus == "SUBMITTED", "fixture server task state refreshed");

// Save another task while eligible, then revoke before a new submission.
// This exercises the HTTP and transaction callback gates, without asserting MySQL race semantics.
var blockedTask = tasks[3];
var blockedRoute = $"/api/parent/tasks/{blockedTask.TaskId}";
using var beforeRevokeDraft = await http.PutAsJsonAsync(blockedRoute + "/draft", saveRequest with { ExpectedRevision = "0" });
Check(beforeRevokeDraft.IsSuccessStatusCode, "a second draft can be saved before Guardian revocation");
var beforeRevoke = await policy.RequireAsync(Principal(users[3]), blockedTask.TaskId, true, db);
await db.CaseGuardians.Where(l => l.CaseId == child.CaseId && db.Guardians.Any(g => g.GuardianId == l.GuardianId && g.ParentUserId == users[3].Id))
    .ExecuteUpdateAsync(s => s.SetProperty(l => l.LinkStatus, "REVOKED").SetProperty(l => l.RevokedAtUtc, (DateTime?)now));
await using (var transaction = await db.Database.BeginTransactionAsync())
{
    await Error(async () => { await policy.RequireInTransactionAsync(beforeRevoke.Principal, blockedTask.TaskId, true, db); }, "TASK_NOT_FOUND");
}
http.DefaultRequestHeaders.Remove("Idempotency-Key");
http.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
using var deniedSubmit = await http.PostAsJsonAsync(blockedRoute + "/submit", submitRequest with { ExpectedRevision = "1" });
Check(deniedSubmit.StatusCode == HttpStatusCode.NotFound &&
      (await deniedSubmit.Content.ReadAsStringAsync()).Contains("TASK_NOT_FOUND"),
    "HTTP rejects a pending submission after Guardian revocation");
var unsubmitted = await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == blockedTask.TaskId);
Check(unsubmitted.TaskStatus == "IN_PROGRESS" && unsubmitted.SubmittedAtUtc is null &&
      fakeState.Drafts[blockedTask.TaskId].Draft.RespondentRelationship == "MOTHER" &&
      !fakeState.Responses.ContainsKey(blockedTask.TaskId),
    "revocation preserves the draft without creating a receipt or marking the task submitted");
Check((await http.GetAsync(route + "/receipt")).StatusCode == HttpStatusCode.NotFound, "Guardian revoke blocks receipt");
await db.Set<ParentConsentRecord>().Where(r => r.ActorUserId == users[0].Id && r.DocumentVersionId == doc.DocumentVersionId).ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAtUtc, (DateTime?)now));
await Error(async () => { await fake.GetReceiptAsync(context, tasks[0].TaskId); }, "CONSENT_REQUIRED");
Check(await db.QuestionnaireResponses.CountAsync() == 0 && fakeState.Responses.Count == 2, "no real Response rows; Fake results explicitly separate");
await app.StopAsync();
Console.WriteLine($"PASS: {checks} V5.3 checks; real SQLite Consent/Guardian + signed JWT HTTP, reusable Fake Gateway contract. No MySQL/SMTP/migration; no production answer persistence certified.");

public sealed class FixtureClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 10, 22, 0, 0, 0, TimeSpan.Zero);
}
