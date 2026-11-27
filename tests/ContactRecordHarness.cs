using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Authorization;
using EarlyInterventionCare.Api.Services.CaseTracking;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Options;

// Synthetic data only. No secrets/runtime Program/MySQL; HTTP uses a separate loopback fake host.
var checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; }
async Task Error(Func<Task> action, string code, int status)
{
    try { await action(); throw new Exception("Expected error " + code); }
    catch (ContactRecordOperationException e) { Check(e.Code == code && e.Status == status, code); }
}
var store = new FakeContactStore();
var service = new ContactRecordService(store, new FixedContactClock());
var read = new CaseTrackingAccess(TestIds.Case, TestIds.User, TestIds.Organization, CaseTrackingOperation.ReadContactRecords);
var write = read with { Operation = CaseTrackingOperation.CreateContactRecord };
CreateContactRecordRequest Valid() => new("2026-11-27", "00:00", "PHONE", "PRIMARY_CONTACT", "CONTACTED", "聯絡內容");
Check((await service.ListAsync(read)).Count == 0, "empty list");
foreach (var method in new[] { "PHONE", "SMS", "OTHER" })
foreach (var target in new[] { "PRIMARY_CONTACT", "OTHER_FAMILY" })
foreach (var result in new[] { "CONTACTED", "NO_ANSWER", "NEEDS_FOLLOW_UP" })
{
    var dto = await service.CreateAsync(write, Valid() with { ContactMethod = method, ContactTarget = target, ContactResult = result });
    Check(dto.ContactMethod == method && dto.ContactTarget == target && dto.ContactResult == result, "all 18 combinations");
    Check(dto.CreatedByUserId == TestIds.User && dto.UpdatedByUserId == TestIds.User, "server actor");
    Check(dto.CreatedAtUtc == FixedContactClock.Utc && dto.UpdatedAtUtc == dto.CreatedAtUtc && dto.CreatedAtUtc.Kind == DateTimeKind.Utc, "server UTC");
    Check(dto.ContactTime == "00:00" && dto.ContactDate == new DateOnly(2026, 11, 27) && dto.ContactRecordId != Guid.Empty, "Taipei business time not converted");
}
Check(store.Rows.Select(r => r.ContactRecordId).Distinct().Count() == 18, "server UUIDs distinct");
foreach (var v in new[] { null, "", " " })
foreach (var field in Enumerable.Range(0, 6))
{
    var q = field switch { 0 => Valid() with { ContactDate = v }, 1 => Valid() with { ContactTime = v },
        2 => Valid() with { ContactMethod = v }, 3 => Valid() with { ContactTarget = v },
        4 => Valid() with { ContactResult = v }, _ => Valid() with { Note = v } };
    await Error(() => service.CreateAsync(write, q), "INVALID_INPUT", 400);
}
await Error(() => service.CreateAsync(write, null), "INVALID_INPUT", 400);
foreach (var date in new[] { "2026-02-29", "2026-11-31", "2026-1-01", "2026/11/27", "0001-01-01", "0999-12-31", "10000-01-01", "2026-11-27T00:00", " 2026-11-27" })
    await Error(() => service.CreateAsync(write, Valid() with { ContactDate = date }), "INVALID_INPUT", 400);
foreach (var time in new[] { "24:00", "12:60", "1:00", "01:0", "00:00:00", "-01:00", "00:00Z", " 00:00" })
    await Error(() => service.CreateAsync(write, Valid() with { ContactTime = time }), "INVALID_INPUT", 400);
foreach (var q in new[] { Valid() with { ContactMethod = "phone" }, Valid() with { ContactMethod = "EMAIL" },
    Valid() with { ContactTarget = "primary-contact" }, Valid() with { ContactTarget = "UNKNOWN" },
    Valid() with { ContactResult = "pending" }, Valid() with { ContactResult = "CONTACTED " } })
    await Error(() => service.CreateAsync(write, q), "INVALID_INPUT", 400);
foreach (var date in new[] { "1000-01-01", "2024-02-29", "9999-12-31" })
    Check((await service.CreateAsync(write, Valid() with { ContactDate = date, ContactTime = "23:59" })).ContactDate.ToString("yyyy-MM-dd") == date, "valid including future date");
var multiline = "第一行\r\n第二行\n第三行\r第四行 '00123 <script>";
Check((await service.CreateAsync(write, Valid() with { Note = "  " + multiline + "  " })).Note == multiline, "internal content preserved, outer trim only");
Check((await service.CreateAsync(write, Valid() with { Note = new string('中', 500) })).Note.Length == 500, "500 UTF16 units accepted");
await Error(() => service.CreateAsync(write, Valid() with { Note = new string('中', 501) }), "INVALID_INPUT", 400);
Check((await service.CreateAsync(write, Valid() with { Note = string.Concat(Enumerable.Repeat("😀", 250)) })).Note.Length == 500, "UTF16 boundary matches JS");
await Error(() => service.CreateAsync(write, Valid() with { Note = new string(' ', 501) + "字" }), "INVALID_INPUT", 400);
foreach (var (page, size) in new[] { (0, 20), (-1, 20), (100001, 20), (1, 0), (1, 101), (int.MaxValue, 100) })
    await Error(() => service.ListAsync(read, page, size), "INVALID_INPUT", 400);
Check((await service.ListAsync(read, 100000, 100)).Count == 0 && store.Skip == 9999900, "bounded pagination avoids overflow");
await Error(() => service.CreateAsync(read, Valid()), "FORBIDDEN", 403);
await Error(() => service.ListAsync(write), "FORBIDDEN", 403);
await Error(() => service.ListAsync(read with { OrganizationId = Guid.Empty }), "FORBIDDEN", 403);
await Error(() => service.CreateAsync(write with { ActorUserId = Guid.Empty }, Valid()), "FORBIDDEN", 403);
await Error(() => service.ListAsync(read with { CaseId = TestIds.OtherCase }), "CASE_NOT_FOUND", 404);
await Error(() => service.CreateAsync(write with { OrganizationId = Guid.NewGuid() }, Valid()), "CASE_NOT_FOUND", 404);
var denied = new DenyAllCaseTrackingAccessAuthorizer();
await Error(() => denied.AuthorizeReadAsync(new ClaimsPrincipal(), TestIds.Case, default), "CASE_ACCESS_NOT_INTEGRATED", 403);
await Error(() => denied.AuthorizeCreateAsync(new ClaimsPrincipal(), TestIds.Case, default), "CASE_ACCESS_NOT_INTEGRATED", 403);
var directController = new CaseContactRecordsController(service, new ContactScope())
    { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
await Error(() => directController.List(TestIds.Case), "UNAUTHENTICATED", 401);
directController.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
    [new Claim("userId", TestIds.User.ToString()), new Claim("role", "PARENT")], "test", "userId", "role"));
await Error(() => directController.Create(TestIds.Case, Valid()), "FORBIDDEN", 403);
directController.HttpContext.User.AddIdentity(new ClaimsIdentity([new Claim(ClaimTypes.Role, "CASE_MANAGER")]));
await Error(() => directController.List(TestIds.Case), "FORBIDDEN", 403);
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    var oldCount = store.Rows.Count;
    try { await service.CreateAsync(write, Valid(), cancelled.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(store.Rows.Count == oldCount, "cancelled operation never appends"); }
}

// Explicit ties ensure all ordering keys and page boundaries are exercised.
store.Rows.Clear();
foreach (var (id, date, time) in new[] {
    ("00000000-0000-4000-8000-000000000001", "2026-11-26", "23:59"),
    ("00000000-0000-4000-8000-000000000002", "2026-11-27", "08:00"),
    ("00000000-0000-4000-8000-000000000003", "2026-11-27", "08:00"),
    ("00000000-0000-4000-8000-000000000004", "2026-11-27", "07:00") })
{
    await service.CreateAsync(write, Valid() with { ContactDate = date, ContactTime = time });
    store.Rows[^1].ContactRecordId = Guid.Parse(id);
}
var first = await service.ListAsync(read, 1, 2); var second = await service.ListAsync(read, 2, 2);
Check(first.Select(x => x.ContactRecordId.ToString()[^1]).SequenceEqual(new[] { '3', '2' }), "date/time/stable id DESC");
Check(second.Select(x => x.ContactRecordId.ToString()[^1]).SequenceEqual(new[] { '4', '1' }), "page two");

// Metadata + SQL translation only. Factory throws before any real DB opens.
using (var db = new ApplicationDbContextFactory().CreateDbContext([]))
{
    var model = db.GetService<IDesignTimeModel>().Model;
    // Retain UC-06's baseline projection; UC-08's source Alternate Key is separately verified.
    Check(model.GetRelationalModel().Tables.Count(t => t.Name is not ("appointments" or "appointment_changes" or "follow_up_tasks")) == 20, "UC-06 baseline 20 tables excluding UC-07/08");
    var e = model.FindEntityType(typeof(ContactRecord))!;
    Check(e.GetTableName() == "contact_records" && e.GetProperties().Count() == 12, "exact 12 contact columns");
    Check(e.FindPrimaryKey()!.Properties.Single().Name == nameof(ContactRecord.ContactRecordId), "contact PK");
    Check(e.GetForeignKeys().Count() == 3 && e.GetForeignKeys().All(f => f.DeleteBehavior == DeleteBehavior.Restrict), "all 3 FKs restrict");
    Check(e.GetIndexes().Count() == 3 && e.GetIndexes().Any(i => i.GetDatabaseName() == "ix_contact_records_case_time" && i.Properties.Count == 4), "timeline and 2 actor indexes");
    Check(e.GetCheckConstraints().Count() == 4, "code and time constraints");
    foreach (var p in e.GetProperties()) Check(!p.IsNullable && !p.IsConcurrencyToken, "required append-only property " + p.Name);
    foreach (var name in new[] { "ContactRecordId", "CaseId", "CreatedByUserId", "UpdatedByUserId" })
        Check(e.FindProperty(name)!.GetColumnType() == "char(36)" && e.FindProperty(name)!.GetCollation() == "ascii_bin", "UUID mapping " + name);
    Check(e.FindProperty("ContactDate")!.GetColumnType() == "date" && e.FindProperty("ContactTime")!.GetColumnType() == "time(0)", "date/time mapping");
    Check(e.FindProperty("Note")!.GetMaxLength() == 500 && e.FindProperty("CreatedAtUtc")!.GetColumnType() == "datetime(6)", "note and UTC mapping");
    foreach (var name in new[] { "ContactMethod", "ContactTarget", "ContactResult" }) Check(e.FindProperty(name)!.GetCollation() == "ascii_bin", "exact code collation");
    var assembly = db.GetService<IMigrationsAssembly>();
    var snapshot = db.GetService<IModelRuntimeInitializer>().Initialize(assembly.ModelSnapshot!.Model, true);
    Check(snapshot.GetRelationalModel().Tables.Count() == 15 && assembly.Migrations.Count == 4, "unchanged snapshot/migrations");
    var ops = db.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot.GetRelationalModel(), model.GetRelationalModel())
        .Where(o => !(o is CreateTableOperation at && at.Name is "appointments" or "appointment_changes" or "follow_up_tasks") &&
            !(o is CreateIndexOperation ai && ai.Table is "appointments" or "appointment_changes" or "follow_up_tasks")).ToArray();
    var contactOps = ops.Where(o => o is CreateTableOperation t && t.Name == "contact_records" || o is CreateIndexOperation i && i.Table == "contact_records").ToArray();
    Check(contactOps.Length == 4 && ops.Length == 30, "26 existing + contact create table / 3 indexes = 30");
    Check(ops.Except(contactOps).GroupBy(o => o.GetType().Name).ToDictionary(g => g.Key, g => g.Count()) is var counts &&
        counts.Count == 4 && counts["AddColumnOperation"] == 8 && counts["CreateTableOperation"] == 4 &&
        counts["CreateIndexOperation"] == 13 && counts["AddForeignKeyOperation"] == 1, "existing difference kinds/counts preserved");
    var ef = new EfContactRecordStore(db);
    var query = (IQueryable<ContactRecord>)typeof(EfContactRecordStore).GetMethod("Records", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(ef, [read])!;
    var sql = query.Skip(20).Take(20).ToQueryString();
    Check(sql.Contains("organization_id") && sql.Contains("case_id") && sql.Contains("EXISTS") && sql.Contains("ORDER BY") && sql.Contains("LIMIT"), "real Store scoped SQL translation");
    Check(sql.Contains("contact_date` DESC") && sql.Contains("contact_time` DESC") && sql.Contains("contact_record_id` DESC"), "real SQL sort");
    db.Cases.Add(new CaseRecord { CaseId = TestIds.OtherCase });
    try { await ef.CreateAsync(write, store.Rows[0], default); throw new Exception("Expected clean unit of work guard"); }
    catch (InvalidOperationException ex) { Check(ex.Message.Contains("clean unit of work"), "EF never flushes another module's pending mutation"); }
    Check(db.ChangeTracker.Entries<CaseRecord>().Single().State == EntityState.Added, "guard did not clear another module's tracking");
}

var productionServices = new ServiceCollection();
productionServices.AddContactRecordModule();
Check(productionServices.Single(d => d.ServiceType == typeof(ICaseTrackingAccessAuthorizer)).ImplementationType == typeof(DenyAllCaseTrackingAccessAuthorizer), "production default is DenyAll");
Check(productionServices.Single(d => d.ServiceType == typeof(IContactRecordStore)).ImplementationType == typeof(EfContactRecordStore), "production store is EF, never Fake");

// Standalone loopback MVC host with fake authentication/permissions/scope/store ONLY here.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Testing" });
builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers().AddApplicationPart(typeof(CaseContactRecordsController).Assembly);
builder.Services.AddAuthentication("contact-test").AddScheme<AuthenticationSchemeOptions, ContactAuthentication>("contact-test", _ => { });
builder.Services.AddSingleton<IPermissionService, ContactPermissions>();
builder.Services.AddPermissionAuthorization();
builder.Services.AddSingleton(store);
builder.Services.AddSingleton<IContactRecordStore>(store);
var scope = new ContactScope(); builder.Services.AddSingleton<ICaseTrackingAccessAuthorizer>(scope);
builder.Services.AddSingleton<TimeProvider, FixedContactClock>();
builder.Services.AddContactRecordModule();
builder.Services.AddSingleton(new StaffSessionOptions(["https://trusted.example"]));
builder.Services.AddAntiforgery(o => o.HeaderName = "X-EarlyCare-CSRF");
var app = builder.Build();
app.UseMiddleware<PermissionLookupExceptionMiddleware>(); app.UseAuthentication();
app.UseMiddleware<StaffCookieCsrfMiddleware>(); app.UseAuthorization(); app.MapControllers();
await app.StartAsync();
try
{
    using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
    async Task<string> Http(HttpMethod method, int expected, string? identity = "all", string? json = null,
        Guid? caseId = null, string query = "", string? code = null, string? cookie = null, string? origin = null, string? csrf = null)
    {
        using var req = new HttpRequestMessage(method, $"/api/cases/{caseId ?? TestIds.Case}/contact-records" + query);
        if (identity != null) req.Headers.Add("X-Contact-Test", identity);
        if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (cookie != null) req.Headers.Add("Cookie", cookie);
        if (origin != null) req.Headers.Add("Origin", origin);
        if (csrf != null) req.Headers.Add("X-EarlyCare-CSRF", csrf);
        using var res = await client.SendAsync(req); var text = await res.Content.ReadAsStringAsync();
        Check((int)res.StatusCode == expected, $"HTTP {method} {identity} expected {expected}, got {res.StatusCode}: {text}");
        if (code != null) Check(text.Contains(code), "safe code " + code);
        Check(!text.Contains("SECRET-FAILURE"), "no internal error leak"); return text;
    }
    var payload = JsonSerializer.Serialize(Valid(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
    store.Rows.Clear();
    Check(await Http(HttpMethod.Get, 200) == "[]", "HTTP empty array");
    var body = await Http(HttpMethod.Post, 201, json: payload);
    var saved = JsonSerializer.Deserialize<ContactRecordDto>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    Check(saved.CreatedByUserId == TestIds.User && saved.CreatedAtUtc == FixedContactClock.Utc, "HTTP server-owned audit");
    Check((await Http(HttpMethod.Get, 200)).Contains(saved.ContactRecordId.ToString()), "HTTP roundtrip");
    foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
    {
        await Http(method, 401, identity: null, json: method == HttpMethod.Post ? payload : null);
        var calls = store.Calls; var authorizations = scope.Calls;
        await Http(method, 403, identity: "none", json: method == HttpMethod.Post ? payload : null);
        Check(calls == store.Calls && authorizations == scope.Calls, "missing Permission never reaches scope/store");
        foreach (var role in new[] { "parent", "teacher", "admin" })
            await Http(method, 403, identity: role, json: method == HttpMethod.Post ? payload : null);
        foreach (var id in new[] { TestIds.OtherCase, TestIds.ForeignCase, Guid.NewGuid() })
            await Http(method, 404, caseId: id, json: method == HttpMethod.Post ? payload : null, code: "CASE_NOT_FOUND");
        await Http(method, 503, identity: "fault", json: method == HttpMethod.Post ? payload : null, code: "AUTHORIZATION_UNAVAILABLE");
        scope.Mode = "deny";
        await Http(method, 403, json: method == HttpMethod.Post ? payload : null, code: "CASE_ACCESS_NOT_INTEGRATED");
        scope.Mode = "wrong-case";
        await Http(method, 403, json: method == HttpMethod.Post ? payload : null, code: "FORBIDDEN");
        scope.Mode = "wrong-user";
        await Http(method, 403, json: method == HttpMethod.Post ? payload : null, code: "FORBIDDEN");
        scope.Mode = "normal";
    }
    await Http(HttpMethod.Get, 200, identity: "read");
    await Http(HttpMethod.Post, 403, identity: "read", json: payload);
    await Http(HttpMethod.Get, 403, identity: "create");
    await Http(HttpMethod.Post, 201, identity: "create", json: payload);
    await Http(HttpMethod.Post, 201, identity: "medical", json: payload);
    foreach (var q in new[] { "?page=0", "?pageSize=101", "?page=x", "?page=100001" })
        await Http(HttpMethod.Get, 400, query: q, code: "INVALID_INPUT");
    foreach (var bad in new[] { "{}", "null", "{", "[]", "{\"contactDate\":123}", payload[..^1] + ",\"createdByUserId\":\"" + Guid.NewGuid() + "\"}", payload[..^1] + ",\"createdAtUtc\":\"2000-01-01T00:00:00Z\"}" })
        await Http(HttpMethod.Post, 400, json: bad, code: "INVALID_INPUT");
    foreach (var method in new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete }) await Http(method, 405, json: payload);
    await Http(HttpMethod.Post, 403, json: payload, cookie: "__Host-earlycare-staff=test", code: "ORIGIN_REQUIRED");
    await Http(HttpMethod.Post, 403, json: payload, cookie: "__Host-earlycare-staff=test", origin: "https://evil.example", code: "INVALID_ORIGIN");
    await Http(HttpMethod.Post, 403, json: payload, cookie: "__Host-earlycare-staff=test", origin: "https://trusted.example", code: "CSRF_VALIDATION_FAILED");
    await Http(HttpMethod.Post, 403, json: payload, cookie: "__Host-earlycare-staff=test", origin: "https://trusted.example", csrf: "invalid", code: "CSRF_VALIDATION_FAILED");
    var before = store.Rows.Count;
    foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
    {
        store.Failure = new TimeoutException("SECRET-FAILURE");
        await Http(method, 503, json: method == HttpMethod.Post ? payload : null, code: "SERVICE_UNAVAILABLE");
        store.Failure = new IOException("SECRET-FAILURE");
        await Http(method, 500, json: method == HttpMethod.Post ? payload : null, code: "INTERNAL_ERROR");
        store.Failure = null;
    }
    Check(store.Rows.Count == before, "failed stores never return fake success/save");
}
finally { await app.StopAsync(); await app.DisposeAsync(); }
Console.WriteLine($"PASS: {checks} UC-06 checks; service, MVC/Permission/CSRF using test doubles, mapping/SQL translation. No MySQL; EF transaction engine not tested.");

static class TestIds
{
    public static readonly Guid Case = Guid.Parse("11000000-0000-4000-8000-000000000001");
    public static readonly Guid OtherCase = Guid.Parse("11000000-0000-4000-8000-000000000002");
    public static readonly Guid ForeignCase = Guid.Parse("11000000-0000-4000-8000-000000000003");
    public static readonly Guid Organization = Guid.Parse("22000000-0000-4000-8000-000000000001");
    public static readonly Guid User = ContactPermissions.Id("all");
}
sealed class FixedContactClock : TimeProvider
{
    public static DateTime Utc => new(2026, 11, 26, 17, 2, 3, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(Utc);
}
sealed class FakeContactStore : IContactRecordStore
{
    public List<ContactRecord> Rows { get; } = [];
    public Exception? Failure { get; set; }
    public int Calls { get; private set; }
    public int Skip { get; private set; }
    private static bool Visible(CaseTrackingAccess a) => a.CaseId == TestIds.Case && a.OrganizationId == TestIds.Organization;
    public Task<IReadOnlyList<ContactRecordDto>?> ListAsync(CaseTrackingAccess a, int skip, int take, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Calls++; Skip = skip; if (Failure != null) throw Failure;
        return Task.FromResult<IReadOnlyList<ContactRecordDto>?>(!Visible(a) ? null : Rows.Where(r => r.CaseId == a.CaseId)
            .OrderByDescending(r => r.ContactDate).ThenByDescending(r => r.ContactTime)
            .ThenByDescending(r => r.ContactRecordId.ToString(), StringComparer.Ordinal).Skip(skip).Take(take).Select(ContactRecordService.ToDto).ToArray());
    }
    public Task<ContactRecordDto?> CreateAsync(CaseTrackingAccess a, ContactRecord r, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Calls++; if (Failure != null) throw Failure;
        if (!Visible(a)) return Task.FromResult<ContactRecordDto?>(null);
        Rows.Add(r); return Task.FromResult<ContactRecordDto?>(ContactRecordService.ToDto(r));
    }
}
sealed class ContactScope : ICaseTrackingAccessAuthorizer
{
    public string Mode { get; set; } = "normal";
    public int Calls { get; private set; }
    private Task<CaseTrackingAccess> Allow(ClaimsPrincipal user, Guid id, CaseTrackingOperation operation)
    {
        Calls++;
        if (Mode == "deny") throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
        // Synthetic same-org/unassigned, cross-org and nonexistent records are indistinguishable.
        if (id != TestIds.Case) throw new ContactRecordOperationException("CASE_NOT_FOUND", "找不到可存取的個案。", 404);
        var actor = Guid.Parse(user.FindFirst("userId")!.Value);
        return Task.FromResult(new CaseTrackingAccess(Mode == "wrong-case" ? TestIds.OtherCase : id,
            Mode == "wrong-user" ? Guid.NewGuid() : actor, TestIds.Organization, operation));
    }
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) => Allow(user, id, CaseTrackingOperation.ReadContactRecords);
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) => Allow(user, id, CaseTrackingOperation.CreateContactRecord);
}
sealed class ContactPermissions : IPermissionService
{
    public static Guid Id(string identity)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return new Guid(bytes.AsSpan(0, 16));
    }
    public Task<IReadOnlyList<string>> GetPermissionsAsync(Guid id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<bool> HasPermissionAsync(Guid id, string code, CancellationToken ct = default)
    {
        if (id == Id("fault")) throw new PermissionLookupException();
        var both = new[] { "all", "medical", "parent", "teacher", "admin" }.Any(x => id == Id(x));
        return Task.FromResult(both || id == Id("read") && code == "case.contact_record.read" || id == Id("create") && code == "case.contact_record.create");
    }
}
sealed class ContactAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var value = Request.Headers["X-Contact-Test"].ToString();
        if (string.IsNullOrEmpty(value)) return Task.FromResult(AuthenticateResult.NoResult());
        var role = value switch { "parent" => "PARENT", "teacher" => "TEACHER", "admin" => "ADMIN", "medical" => "MEDICAL_STAFF", _ => "CASE_MANAGER" };
        var identity = new ClaimsIdentity([new Claim("userId", ContactPermissions.Id(value).ToString()), new Claim("role", role)], Scheme.Name, "userId", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
