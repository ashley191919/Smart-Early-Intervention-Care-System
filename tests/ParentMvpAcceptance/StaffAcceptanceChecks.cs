using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

internal static class StaffAcceptanceChecks
{
    internal const string Origin = "https://localhost";
    private const string CsrfHeader = "X-EarlyCare-CSRF";

    internal static void AddServices(IServiceCollection services, JwtOptions jwt, SymmetricSecurityKey key, string origin)
    {
        var session = new StaffSessionOptions([origin]);
        services.AddSingleton(session);
        services.AddSingleton<StaffSessionCookieService>();
        services.AddScoped<AuthenticationService>();
        services.AddScoped<IAuthenticationService>(sp => sp.GetRequiredService<AuthenticationService>());
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = "__Host-earlycare-csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict;
            options.Cookie.Path = "/";
        });
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.SaveToken = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuerSigningKey = true, IssuerSigningKey = key, ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuer = true, ValidIssuer = jwt.Issuer, ValidateAudience = true, ValidAudience = jwt.Audience,
                ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
                ClockSkew = TimeSpan.FromSeconds(30), NameClaimType = "username", RoleClaimType = "role"
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (!context.Request.Headers.ContainsKey(HeaderNames.Authorization))
                    {
                        context.Token = StaffCookieTokenReader.Read(context.Request, session.IsEnabled);
                        if (!string.IsNullOrWhiteSpace(context.Token))
                            StaffAuthenticationSource.Set(context.HttpContext, StaffAuthenticationSource.StaffCookie);
                    }
                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    if (context.HttpContext.Request.Headers.ContainsKey(HeaderNames.Authorization))
                        StaffAuthenticationSource.Set(context.HttpContext, StaffAuthenticationSource.BearerHeader);
                    return Task.CompletedTask;
                }
            };
        });
        services.AddPermissionAuthorization();
        services.AddAuthorization(options => options.AddFirstBatchPermissionPolicies());
        services.AddRateLimiter(options => options.AddPolicy(StaffLoginRateLimitPolicy.Name, new StaffLoginRateLimitPolicy()));
    }

    internal static async Task VerifyOfflineAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddLogging();
        builder.Services.AddRouting();
        // No database provider is installed. A mistaken business operation cannot connect.
        builder.Services.AddDbContext<ApplicationDbContext>();
        var jwt = new JwtOptions { Issuer = "staff-offline", Audience = "staff-offline", ExpirationMinutes = 5 };
        var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        builder.Services.AddSingleton<JwtTokenService>(_ => new JwtTokenService(jwt, key));
        AddServices(builder.Services, jwt, key, Origin);
        builder.Services.AddControllers().AddApplicationPart(typeof(StaffSessionController).Assembly);
        await using var app = builder.Build();
        using (var scope = app.Services.CreateScope())
            _ = ActivatorUtilities.CreateInstance<StaffSessionController>(scope.ServiceProvider);
        Console.WriteLine("PASS StaffSessionController DI");

        app.UseRouting();
        app.UseAuthentication();
        app.UseMiddleware<StaffCookieCsrfMiddleware>();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();

        // Exercise the product's cookie writer and token reader with a synthetic signed identity.
        // This test-only route does not authenticate a password and is not registered by the live harness.
        var authenticatedWrites = 0;
        app.MapGet("/_staff-offline/session", (HttpContext context, JwtTokenService tokens, StaffSessionCookieService cookies) =>
        {
            var (token, expiresAt) = tokens.CreateToken(Guid.NewGuid(), "synthetic-staff", "CASE_MANAGER");
            cookies.Delete(context.Response);
            cookies.Set(context.Response, token, expiresAt);
            return Results.NoContent();
        });
        app.MapPost("/_staff-offline/write", (HttpContext context) =>
        {
            if (!context.User.IsInRole("CASE_MANAGER")) return Results.Forbid();
            authenticatedWrites++;
            return Results.NoContent();
        }).RequireAuthorization();

        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri(Origin);
        var jar = new CookieContainer();

        async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? origin = null, string? csrf = null,
            object? payload = null)
        {
            using var request = new HttpRequestMessage(method, path);
            var cookies = jar.GetCookieHeader(request.RequestUri!.IsAbsoluteUri ? request.RequestUri : new Uri(client.BaseAddress, request.RequestUri));
            if (cookies.Length != 0) request.Headers.TryAddWithoutValidation(HeaderNames.Cookie, cookies);
            if (origin is not null) request.Headers.Add(HeaderNames.Origin, origin);
            if (csrf is not null) request.Headers.Add(CsrfHeader, csrf);
            if (payload is not null) request.Content = JsonContent.Create(payload);
            return await client.SendAsync(request);
        }

        async Task Expect(HttpMethod method, string path, HttpStatusCode expected, string label,
            string? origin = null, string? csrf = null, string? code = null, object? payload = null)
        {
            using var response = await Send(method, path, origin, csrf, payload);
            Require(response.StatusCode == expected, label + $" HTTP {(int)expected}");
            if (code is not null)
            {
                var body = await response.Content.ReadFromJsonAsync<JsonElement>();
                Require(body.TryGetProperty("code", out var actual) && actual.GetString() == code, label + " error code");
            }
        }

        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.Unauthorized, "anonymous write");
        await Expect(HttpMethod.Get, "/api/auth/csrf", HttpStatusCode.Unauthorized, "anonymous CSRF");
        var login = new { organizationCode = "TEST", username = "synthetic-staff", password = Guid.NewGuid().ToString("N") };
        await Expect(HttpMethod.Post, "http://localhost/api/auth/staff-session", HttpStatusCode.BadRequest, "HTTP login",
            Origin, code: "HTTPS_REQUIRED", payload: login);
        await Expect(HttpMethod.Post, "/api/auth/staff-session", HttpStatusCode.Forbidden, "login without Origin",
            code: "ORIGIN_REQUIRED", payload: login);
        await Expect(HttpMethod.Post, "/api/auth/staff-session", HttpStatusCode.Forbidden, "login with untrusted Origin",
            "https://other.invalid", payload: login);

        using (var response = await Send(HttpMethod.Get, "/_staff-offline/session"))
        {
            Require(response.StatusCode == HttpStatusCode.NoContent, "synthetic session setup");
            StoreCookie(response, jar, StaffSessionCookieDefaults.Name);
        }
        string? token;
        using (var response = await Send(HttpMethod.Get, "/api/auth/csrf"))
        {
            Require(response.StatusCode == HttpStatusCode.OK, "cookie-authenticated CSRF");
            StoreCookie(response, jar, "__Host-earlycare-csrf");
            token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString();
            Require(!string.IsNullOrWhiteSpace(token), "CSRF request token issued");
        }
        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.Forbidden, "write without Origin",
            csrf: token, code: "ORIGIN_REQUIRED");
        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.Forbidden, "write with untrusted Origin",
            "https://other.invalid", token, "INVALID_ORIGIN");
        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.Forbidden, "write without CSRF",
            Origin, code: "CSRF_VALIDATION_FAILED");
        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.Forbidden, "write with invalid CSRF",
            Origin, "invalid", "CSRF_VALIDATION_FAILED");
        Require(authenticatedWrites == 0, "denied requests never enter write endpoint");
        await Expect(HttpMethod.Post, "/_staff-offline/write", HttpStatusCode.NoContent, "write with valid Origin and CSRF", Origin, token);
        Require(authenticatedWrites == 1, "valid request enters write endpoint once");
        VerifySetCookieHandling();
    }

    internal static void StoreCookie(HttpResponseMessage response, CookieContainer jar, string name, bool allowExisting = false)
    {
        var origin = new Uri(Origin);
        var headers = response.Headers.TryGetValues(HeaderNames.SetCookie, out var values)
            ? values : Array.Empty<string>();
        var cookies = new List<SetCookieHeaderValue>();
        foreach (var header in headers)
        {
            if (!SetCookieHeaderValue.TryParse(header, out var parsed))
                throw new InvalidOperationException("STAFF_SET_COOKIE_MALFORMED");
            if (string.Equals(parsed.Name.Value, name, StringComparison.Ordinal))
                cookies.Add(parsed);
        }

        if (cookies.Count == 0 && allowExisting &&
            jar.GetCookies(origin).Cast<Cookie>().Any(cookie =>
                string.Equals(cookie.Name, name, StringComparison.Ordinal) && cookie.Secure && cookie.HttpOnly && cookie.Path == "/"))
            return;

        var now = DateTimeOffset.UtcNow;
        bool IsDeletion(SetCookieHeaderValue cookie) => cookie.Value.Length == 0 &&
            (cookie.MaxAge is { } age ? age <= TimeSpan.Zero : cookie.Expires <= now);
        bool IsLive(SetCookieHeaderValue cookie) => cookie.Value.Length > 0 &&
            (cookie.MaxAge is { } age ? age > TimeSpan.Zero : cookie.Expires is null || cookie.Expires > now);

        foreach (var cookie in cookies)
            if (!cookie.Secure || !cookie.HttpOnly || cookie.SameSite != Microsoft.Net.Http.Headers.SameSiteMode.Strict ||
                cookie.Path.Value != "/" || cookie.Domain.HasValue)
                throw new InvalidOperationException("STAFF_COOKIE_ATTRIBUTES_INVALID");

        // Product login sends an expired empty cookie first, then the replacement.
        if (cookies.Count == 0) throw new InvalidOperationException("STAFF_COOKIE_MISSING");
        if (!(cookies.Count == 1 && IsLive(cookies[0])) &&
            !(cookies.Count == 2 && IsDeletion(cookies[0]) && IsLive(cookies[1])))
            throw new InvalidOperationException("STAFF_COOKIE_CONFLICT");

        jar.SetCookies(origin, cookies[^1].ToString());
        Console.WriteLine("PASS " + name + " Secure HttpOnly Strict host-only Path=/");
    }

    private static void VerifySetCookieHandling()
    {
        const string staff = StaffSessionCookieDefaults.Name;
        const string csrf = "__Host-earlycare-csrf";
        const string attributes = "; Path=/; Secure; HttpOnly; SameSite=Strict";
        var origin = new Uri(Origin);
        var jar = new CookieContainer();
        using var combined = Response(staff + "=synthetic-staff" + attributes, csrf + "=synthetic-csrf" + attributes,
            staff + "-suffix=ignored");
        StoreCookie(combined, jar, staff);
        Require(jar.GetCookies(origin).Count == 1 && jar.GetCookies(origin)[staff] is not null,
            "multiple names and prefix collision keep only the requested Staff cookie");
        StoreCookie(combined, jar, csrf);
        Require(jar.GetCookies(origin).Count == 2 && jar.GetCookies(origin)[csrf] is not null,
            "Staff and antiforgery cookies are stored separately");
        using var noHeaders = new HttpResponseMessage(HttpStatusCode.OK);
        StoreCookie(noHeaders, jar, csrf, allowExisting: true);
        Require(jar.GetCookies(origin)[csrf] is not null, "existing antiforgery cookie is retained when not reissued");

        Reject("STAFF_COOKIE_CONFLICT", staff + "=one" + attributes, staff + "=two" + attributes);
        Reject("STAFF_COOKIE_CONFLICT", staff + "=one" + attributes, staff + "=; Max-Age=0" + attributes);
        Reject("STAFF_COOKIE_ATTRIBUTES_INVALID", staff + "=one" + attributes + "; Domain=localhost");
        Reject("STAFF_COOKIE_ATTRIBUTES_INVALID", staff + "=one; Path=/; HttpOnly; SameSite=Strict");
        Reject("STAFF_COOKIE_ATTRIBUTES_INVALID", staff + "=one; Path=/; Secure; SameSite=Strict");
        Reject("STAFF_COOKIE_ATTRIBUTES_INVALID", staff + "=one; Path=/; Secure; HttpOnly; SameSite=Lax");
        Reject("STAFF_COOKIE_ATTRIBUTES_INVALID", staff + "=one; Path=/api; Secure; HttpOnly; SameSite=Strict");
        Reject("STAFF_COOKIE_MISSING", staff + "-suffix=ignored" + attributes);
        Require(jar.GetCookies(origin)[staff]?.Value == "synthetic-staff", "rejected headers preserve the original cookie");

        void Reject(string expected, params string[] headers)
        {
            using var response = Response(headers);
            try { StoreCookie(response, jar, staff); }
            catch (InvalidOperationException exception) when (exception.Message == expected)
            {
                Console.WriteLine("PASS Set-Cookie rejection " + expected);
                return;
            }
            throw new InvalidOperationException("FAIL Set-Cookie rejection " + expected);
        }

        static HttpResponseMessage Response(params string[] headers)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.TryAddWithoutValidation(HeaderNames.SetCookie, headers);
            return response;
        }
    }

    // The isolated-MySQL track supplies an authenticated cookie client and product CSRF token.
    internal static async Task<(Guid CaseId, Guid GuardianId, string InvitationCode, uint Revision)> CreateCaseAndInviteAsync(
        HttpClient cookieClient, CaseCreateInput input, string csrf)
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/cases") { Content = JsonContent.Create(input) };
        create.Headers.Add(HeaderNames.Origin, Origin);
        create.Headers.Add(CsrfHeader, csrf);
        using var created = await cookieClient.SendAsync(create);
        if (created.StatusCode != HttpStatusCode.Created) throw new InvalidOperationException($"CASE_CREATE_HTTP_{(int)created.StatusCode}");
        var result = await created.Content.ReadFromJsonAsync<CaseDto>();
        if (result?.PrimaryContact is null || result.CaseId == Guid.Empty || result.PrimaryContact.GuardianId == Guid.Empty ||
            created.Headers.Location is not { } location ||
            new Uri(new Uri(Origin), location) != new Uri(Origin + $"/api/cases/{result.CaseId:D}"))
            throw new InvalidOperationException("CASE_CREATE_CONTRACT_MISMATCH");

        using var invite = new HttpRequestMessage(HttpMethod.Post, $"/api/cases/{result.CaseId:D}/guardians/{result.PrimaryContact.GuardianId:D}/invitations");
        invite.Headers.Add(HeaderNames.Origin, Origin);
        invite.Headers.Add(CsrfHeader, csrf);
        using var invited = await cookieClient.SendAsync(invite);
        if (invited.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException($"PARENT_INVITATION_HTTP_{(int)invited.StatusCode}");
        var invitation = (await invited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invitationCode").GetString();
        if (string.IsNullOrWhiteSpace(invitation)) throw new InvalidOperationException("PARENT_INVITATION_CONTRACT_MISMATCH");
        return (result.CaseId, result.PrimaryContact.GuardianId, invitation, result.PrimaryContact.Revision);
    }

    private static void Require(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("FAIL " + label);
        Console.WriteLine("PASS " + label);
    }
}
