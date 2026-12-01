using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.DTOs.Assignments;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Assignments;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.IdentityModel.Tokens;

// Loopback-only HTTP host. No DbContext, production config/secrets, MySQL or real account data.
var fixture = new AssignmentFixture();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", Args = [] });
builder.Configuration.Sources.Clear();
builder.Configuration.AddInMemoryCollection();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var mvc = builder.Services.AddControllers().AddApplicationPart(typeof(CaseAssessmentAssignmentsController).Assembly);
var discovered = new ControllerFeature();
mvc.PartManager.PopulateFeature(discovered);
if (discovered.Controllers.Contains(typeof(CaseAssessmentAssignmentsController).GetTypeInfo()))
    throw new Exception("Shared Host must not discover the gated controller.");
// Only this test host activates the candidate controller; exclude every unrelated API.
mvc.PartManager.FeatureProviders.Clear();
mvc.PartManager.FeatureProviders.Add(new AssignmentOnlyControllers());
builder.Services.AddSingleton<IAssignmentService>(fixture.Service);
builder.Services.AddSingleton<IPermissionService>(fixture.Permissions);
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthorization(o => o
    .AddPermissionPolicy("Permission:" + AssignmentPermissions.Read, AssignmentPermissions.Read)
    .AddPermissionPolicy("Permission:" + AssignmentPermissions.Manage, AssignmentPermissions.Manage));
var session = new StaffSessionOptions(["https://assignment.test"]);
builder.Services.AddSingleton(session);
builder.Services.AddAntiforgery(o => o.HeaderName = "X-EarlyCare-CSRF");
var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("synthetic-assignment-http-only-signing-key-2026"));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.IncludeErrorDetails = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = "assignment-test", ValidateAudience = true, ValidAudience = "assignment-test",
        ValidateIssuerSigningKey = true, IssuerSigningKey = key, ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
        RoleClaimType = "role", NameClaimType = "userId"
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = c =>
        {
            if (!c.Request.Headers.ContainsKey("Authorization"))
            {
                c.Token = StaffCookieTokenReader.Read(c.Request, session.IsEnabled);
                if (!string.IsNullOrWhiteSpace(c.Token)) StaffAuthenticationSource.Set(c.HttpContext, StaffAuthenticationSource.StaffCookie);
            }
            return Task.CompletedTask;
        },
        OnTokenValidated = c =>
        {
            if (c.Request.Headers.ContainsKey("Authorization")) StaffAuthenticationSource.Set(c.HttpContext, StaffAuthenticationSource.BearerHeader);
            return Task.CompletedTask;
        }
    };
});
if (builder.Services.Any(d => d.ServiceType == typeof(EarlyInterventionCare.Api.Data.ApplicationDbContext)))
    throw new Exception("Isolated host must not register a database context.");
await using var app = builder.Build();
app.UseMiddleware<PermissionLookupExceptionMiddleware>();
app.UseAuthentication();
app.UseMiddleware<StaffCookieCsrfMiddleware>();
app.UseAuthorization();
app.MapControllers();
// Test-only token endpoint, never part of the API assembly or production routes.
app.MapGet("/test/csrf", (HttpContext c, IAntiforgery csrf) => Results.Ok(new { token = csrf.GetAndStoreTokens(c).RequestToken })).RequireAuthorization();
await app.StartAsync();
try
{
    using var client = new HttpClient(new HttpClientHandler { UseCookies = false })
    { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
    int checks = 1;
    void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
    string Token(Guid? user = null, bool expired = false, string role = "CASE_MANAGER") => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: "assignment-test", audience: "assignment-test", claims: [new("userId", (user ?? AssignmentIds.Manager).ToString()), new("role", role)],
        notBefore: DateTime.UtcNow.AddHours(-2), expires: expired ? DateTime.UtcNow.AddHours(-1) : DateTime.UtcNow.AddHours(1),
        signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)));
    string Path(Guid? id = null, string suffix = "") => $"/api/cases/{id ?? AssignmentIds.Case}/assessment-assignments{suffix}";
    async Task<JsonElement> Send(HttpMethod method, string path, int status, object? body = null, string? code = null,
        string? token = "default", bool cookie = false, string? origin = null, string? csrf = null, string? extraCookie = null, string? raw = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (raw is not null) request.Content = new StringContent(raw, Encoding.UTF8, "application/json");
        else if (body is not null) request.Content = JsonContent.Create(body);
        if (token == "default") token = Token();
        if (cookie) request.Headers.TryAddWithoutValidation("Cookie", StaffSessionCookieDefaults.Name + "=" + token + (extraCookie is null ? "" : "; " + extraCookie));
        else if (token is not null) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        if (origin is not null) request.Headers.TryAddWithoutValidation("Origin", origin);
        if (csrf is not null) request.Headers.TryAddWithoutValidation("X-EarlyCare-CSRF", csrf);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if ((int)response.StatusCode != status)
            throw new Exception($"{method} {path}: expected {status}, actual {(int)response.StatusCode} {text}");
        Check(true, $"{method} {path} => {status}");
        if (string.IsNullOrEmpty(text)) return default;
        var json = JsonDocument.Parse(text).RootElement.Clone();
        if (code is not null)
        {
            Check(json.GetProperty("code").GetString() == code, code);
            if (code != "AUTHORIZATION_UNAVAILABLE" || json.TryGetProperty("traceId", out _))
                Check(!string.IsNullOrWhiteSpace(json.GetProperty("traceId").GetString()), "traceId present");
            Check(!text.Contains("synthetic", StringComparison.OrdinalIgnoreCase), "exception details redacted");
        }
        if (status == 200 && path.Contains("assessment-assignments"))
            Check(response.Headers.CacheControl?.NoStore == true, "sensitive response no-store");
        return json;
    }
    var post = HttpMethod.Post; var put = HttpMethod.Put; var get = HttpMethod.Get;
    var add = new { evaluatorUserId = AssignmentIds.Doctor, expectedRevision = 0 };
    var revoke = Path(suffix: $"/{Guid.NewGuid()}/revoke");
    foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
    { (get, Path(), null), (get, Path(suffix: "/candidates"), null), (get, Path(suffix: "/history"), null),
      (post, Path(), add), (put, Path(), new { evaluatorUserIds = Array.Empty<Guid>(), expectedRevision = 0 }),
      (post, revoke, new { expectedRevision = 0 }) })
    {
        await Send(method, path, 401, body, token: null);
        await Send(method, path, 401, body, token: Token(expired: true));
        await Send(method, path, 403, body, "FORBIDDEN", token: Token(AssignmentIds.Doctor, role: "CASE_MANAGER"));
        await Send(method, path.Replace(AssignmentIds.Case.ToString(), AssignmentIds.ForeignCase.ToString()), 404, body, "CASE_NOT_FOUND");
        await Send(method, path.Replace(AssignmentIds.Case.ToString(), Guid.NewGuid().ToString()), 404, body, "CASE_NOT_FOUND");
    }
    await Send(post, Path(), 401, add, token: "tampered.jwt.token");
    fixture.Permissions.Read = false;
    await Send(get, Path(), 403);
    fixture.Permissions.Read = true; fixture.Permissions.Manage = false;
    await Send(post, Path(), 403, add);
    await Send(post, revoke, 403, new { expectedRevision = 0 });
    fixture.Permissions.Manage = true;
    fixture.Access.Actors[AssignmentIds.Manager] = fixture.Access.Actors[AssignmentIds.Manager] with { ManagerQualified = false };
    await Send(post, Path(), 403, add, "FORBIDDEN");
    fixture.Access.Actors[AssignmentIds.Manager] = fixture.Access.Actors[AssignmentIds.Manager] with { ManagerQualified = true };
    Check(fixture.Store.Commits == 0, "all denied requests left state unchanged");
    // The trusted adapter conceals a same-organization case when case-specific access is absent.
    fixture.Access.Cases.Remove(AssignmentIds.Case2);
    await Send(get, Path(AssignmentIds.Case2), 404, code: "CASE_NOT_FOUND");
    await Send(post, Path(AssignmentIds.Case2), 404, add, "CASE_NOT_FOUND");
    fixture.Access.Cases[AssignmentIds.Case2] = AssignmentIds.Org;
    var empty = await Send(get, Path(), 200);
    Check(empty.GetProperty("revision").GetUInt32() == 0 && empty.GetProperty("current").GetArrayLength() == 0, "initial state");
    var candidates = await Send(get, Path(suffix: "/candidates"), 200);
    Check(candidates.GetArrayLength() == 2 && candidates.EnumerateArray().All(p => p.GetProperty("userId").GetGuid() != AssignmentIds.Foreign), "candidate scope and qualifications");
    var filtered = await Send(get, Path(suffix: "/candidates?search=" + Uri.EscapeDataString("語言") + "&page=1&pageSize=1"), 200);
    Check(filtered[0].GetProperty("userId").GetGuid() == AssignmentIds.Therapist, "candidate search and paging");
    foreach (var suffix in new[] { "/candidates?page=0", "/candidates?page=oops", "/candidates?pageSize=101" })
        await Send(get, Path(suffix: suffix), 400, code: "INVALID_INPUT");
    foreach (var raw in new[] { "{}", "null", "{", "{\"expectedRevision\":0}", "{\"evaluatorUserId\":\"bad\",\"expectedRevision\":0}",
        "{\"evaluatorUserId\":\"" + AssignmentIds.Doctor + "\",\"expectedRevision\":-1}",
        "{\"evaluatorUserId\":\"" + AssignmentIds.Doctor + "\",\"expectedRevision\":0,\"organizationId\":\"forged\"}" })
        await Send(post, Path(), 400, code: "INVALID_INPUT", raw: raw);
    await Send(put, Path(), 400, code: "INVALID_INPUT", raw: "{\"evaluatorUserIds\":[]}");
    await Send(post, revoke, 400, code: "INVALID_INPUT", raw: "{}");
    await Send(put, Path(), 400, code: "INVALID_INPUT", raw: "{\"evaluatorUserIds\":[],\"expectedRevision\":0,\"actorUserId\":\"forged\"}");
    await Send(post, revoke, 400, code: "INVALID_INPUT", raw: "{\"expectedRevision\":0,\"revokedAtUtc\":\"2026-12-02T00:00:00Z\"}");
    await Send(post, Path(), 400, new { evaluatorUserId = Guid.Empty, expectedRevision = 0 }, "INVALID_INPUT");
    foreach (var person in new[] { AssignmentIds.Inactive, AssignmentIds.Unqualified, AssignmentIds.Foreign, Guid.NewGuid() })
        await Send(post, Path(), 400, new { evaluatorUserId = person, expectedRevision = 0 }, "INVALID_EVALUATOR");
    await Send(put, Path(), 400, new { evaluatorUserIds = new[] { AssignmentIds.Doctor, AssignmentIds.Doctor }, expectedRevision = 0 }, "DUPLICATE_EVALUATOR");
    var first = await Send(post, Path(), 200, add);
    var assignmentId = first.GetProperty("current")[0].GetProperty("assignmentId").GetGuid();
    Check(first.GetProperty("revision").GetUInt32() == 1, "add revision");
    await Send(post, Path(AssignmentIds.Case2, $"/{assignmentId}/revoke"), 404, new { expectedRevision = 0 }, "ASSIGNMENT_NOT_FOUND");
    Check(fixture.Store.Peek(AssignmentIds.Case2).Revision == 0, "assignment ID cannot target another same-organization case");
    await Send(post, Path(), 409, new { evaluatorUserId = AssignmentIds.Doctor, expectedRevision = 1 }, "ALREADY_ASSIGNED");
    await Send(put, Path(), 409, new { evaluatorUserIds = Array.Empty<Guid>(), expectedRevision = 0 }, "REVISION_CONFLICT");
    var two = await Send(put, Path(), 200, new { evaluatorUserIds = new[] { AssignmentIds.Doctor, AssignmentIds.Therapist }, expectedRevision = 1 });
    Check(two.GetProperty("current").GetArrayLength() == 2 && two.GetProperty("revision").GetUInt32() == 2, "replace retains and adds");
    await Send(post, Path(suffix: $"/{Guid.NewGuid()}/revoke"), 404, new { expectedRevision = 2 }, "ASSIGNMENT_NOT_FOUND");
    var removed = await Send(post, Path(suffix: $"/{assignmentId}/revoke"), 200, new { expectedRevision = 2 });
    Check(removed.GetProperty("current").GetArrayLength() == 1 && removed.GetProperty("history")[0].GetProperty("revokedByUserId").GetGuid() == AssignmentIds.Manager, "revoke audit");
    await Send(post, Path(suffix: $"/{assignmentId}/revoke"), 409, new { expectedRevision = 3 }, "ASSIGNMENT_NOT_ACTIVE");
    var history = await Send(get, Path(suffix: "/history"), 200);
    Check(history.GetProperty("revision").GetUInt32() == 3 && history.GetProperty("history").GetArrayLength() == 2, "history preserves intervals and revision");
    var commits = fixture.Store.Commits;
    await Send(put, Path(), 200, new { evaluatorUserIds = new[] { AssignmentIds.Therapist }, expectedRevision = 3 });
    Check(fixture.Store.Commits == commits, "verified no-op does not commit");
    fixture.Store.Failure = "Commit";
    await Send(put, Path(), 503, new { evaluatorUserIds = Array.Empty<Guid>(), expectedRevision = 3 }, "SAVE_UNAVAILABLE");
    Check(fixture.Store.Peek(AssignmentIds.Case).Revision == 3 && fixture.Store.Commits == commits, "failed commit rolls back");
    fixture.Store.Failure = "Read";
    await Send(get, Path(), 503, code: "STORE_UNAVAILABLE");
    fixture.Store.Failure = null; fixture.Directory.Fail = true;
    await Send(get, Path(suffix: "/candidates"), 503, code: "DIRECTORY_UNAVAILABLE");
    fixture.Directory.Fail = false; fixture.Access.Fail = true;
    await Send(get, Path(), 503, code: "AUTHORIZATION_UNAVAILABLE");
    fixture.Access.Fail = false; fixture.Permissions.Fail = true;
    await Send(get, Path(), 503, code: "AUTHORIZATION_UNAVAILABLE");
    fixture.Permissions.Fail = false;
    var clear = new { evaluatorUserIds = Array.Empty<Guid>(), expectedRevision = 3 };
    await Send(put, Path(), 403, clear, "ORIGIN_REQUIRED", cookie: true);
    await Send(put, Path(), 403, clear, "INVALID_ORIGIN", cookie: true, origin: "https://evil.test");
    await Send(put, Path(), 403, clear, "CSRF_VALIDATION_FAILED", cookie: true, origin: "https://assignment.test");
    await Send(put, Path(), 403, clear, "CSRF_VALIDATION_FAILED", cookie: true, origin: "https://assignment.test", csrf: "invalid");
    Check(fixture.Store.Commits == commits, "CSRF rejections do not write");
    var cookieToken = Token();
    using var csrfRequest = new HttpRequestMessage(get, "/test/csrf");
    csrfRequest.Headers.TryAddWithoutValidation("Cookie", StaffSessionCookieDefaults.Name + "=" + cookieToken);
    using var csrfResponse = await client.SendAsync(csrfRequest);
    csrfResponse.EnsureSuccessStatusCode();
    var csrfToken = (await csrfResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
    var antiforgeryCookie = csrfResponse.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    await Send(put, Path(), 200, clear, token: cookieToken, cookie: true, origin: "https://assignment.test", csrf: csrfToken, extraCookie: antiforgeryCookie);
    Check(fixture.Store.Peek(AssignmentIds.Case).History.All(r => !r.IsActive), "valid cookie and CSRF can revoke all");
    Console.WriteLine($"PASS: {checks} assignment HTTP checks; gated production controller, signed synthetic JWT/Cookie, no database.");
}
finally { await app.StopAsync(); }

sealed class AssignmentOnlyControllers : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        => feature.Controllers.Add(typeof(CaseAssessmentAssignmentsController).GetTypeInfo());
}
