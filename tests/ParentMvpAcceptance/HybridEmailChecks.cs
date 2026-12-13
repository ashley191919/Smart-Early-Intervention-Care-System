using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

internal static class HybridEmailChecks
{
    private const string Alias07 = ParentOtpDeliveryPolicy.Synthetic07;
    private const string Old11 = ParentOtpDeliveryPolicy.Synthetic11;
    private const string Mail11 = ParentOtpDeliveryPolicy.Smtp11;

    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> dbOptions, Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(dbOptions);
        if ((await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException("Hybrid checks require a fresh isolated database.");
        await db.GetService<IMigrator>().MigrateAsync("20261207143509_AddUniqueFollowUpSource");
        var previous = (await db.Database.GetAppliedMigrationsAsync()).Count();
        var now = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
        var org = Guid.NewGuid();
        var caseId = Guid.Parse("16000000-0000-4000-8000-000000000111");
        var parentId = Guid.Parse("16000000-0000-4000-8000-000000000112");
        var guardianId = Guid.Parse("16000000-0000-4000-8000-000000000113");
        var parentRole = await db.Roles.SingleAsync(r => r.Name == "PARENT");
        db.Organizations.Add(new() { Id = org, Code = "SYNTH-RBAC-11", Name = "Isolated", Status = "ACTIVE" });
        db.Users.Add(new() { Id = parentId, OrganizationId = org, RoleId = parentRole.Id, Username = "synth-11-parent",
            PasswordHash = "isolated", Status = "ACTIVE", Email = Old11, NormalizedEmail = Old11, EmailVerifiedAtUtc = now,
            CreatedAtUtc = now, UpdatedAtUtc = now });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO cases (case_id,case_code,organization_id,child_name,birth_date,sex,case_status,created_at_utc,updated_at_utc)
            VALUES ({caseId.ToString()},'SYNTH-ACCEPTANCE-11',{org.ToString()},'Synthetic','2022-01-01','UNKNOWN','WAITING_FORM',{now},{now})
            """);
        var scriptPath = Environment.GetEnvironmentVariable("EARLYCARE_MIGRATION_12_SQL") ??
            throw new InvalidOperationException("Offline migration script path required.");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(scriptPath));
        check(previous == 11 && (await db.Database.GetAppliedMigrationsAsync()).Count() == 12 &&
            await db.Cases.Where(c => c.CaseId == caseId).AnyAsync(c => c.CurrentAssignmentRound == 1 &&
                c.AssignmentsConfirmedAtUtc == null), "offline SQL upgrades migration 11 to 12 and preserves backfill");

        db.Guardians.Add(new() { GuardianId = guardianId, OrganizationId = org, ParentUserId = parentId,
            DisplayName = "Synthetic", Phone = "0000000011", Email = Old11, CreatedAtUtc = now, UpdatedAtUtc = now });
        db.CaseGuardians.Add(new() { CaseId = caseId, GuardianId = guardianId, IsPrimaryContact = true,
            Relationship = "MOTHER", CreatedAtUtc = now, BoundAtUtc = now });
        db.ParentBindingInvitations.Add(new() { InvitationId = Guid.NewGuid(), CaseId = caseId, GuardianId = guardianId,
            TargetEmailNormalized = Old11, TargetPhone = "0000000011", CodeHash = new string('A', 64),
            IssuedByUserId = parentId, CreatedAtUtc = now });
        db.ParentEmailOtpChallenges.Add(new() { ChallengeId = new string('a', 64), Email = Old11, NormalizedEmail = Old11,
            CodeHash = new byte[32], CreatedAtUtc = now, SentAtUtc = now, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10) });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var options = Options.Create(new ParentMvpOptions { Enabled = true, DeliveryMode = ParentOtpDeliveryPolicy.Hybrid,
            SyntheticEmails = [Alias07], ApprovedEmail = Mail11, OtpHmacKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) });
        var actors = new ParentActorProvider(db, options);
        ClaimsPrincipal Actor(DateTime stamp) => new(new ClaimsIdentity(
            [new("userId", parentId.ToString()), new(ClaimTypes.Role, "PARENT"), new("parent_auth", "email_otp"),
             new(JwtTokenService.ParentVerificationClaim, stamp.Ticks.ToString(CultureInfo.InvariantCulture))], "test"));
        check(!await SyntheticParentEmailSwitch.SwitchAsync(db, apply: false) &&
            await db.Users.AnyAsync(u => u.Id == parentId && u.Email == Old11), "switch dry-run preserves account");
        db.ChangeTracker.Clear();
        await db.Cases.Where(c => c.CaseId == caseId)
            .ExecuteUpdateAsync(update => update.SetProperty(c => c.CaseCode, "CASE-2026-011"));
        check(await SyntheticParentEmailSwitch.SwitchAsync(db, apply: true),
            "managed account and guardian switched with the updated acceptance case code");
        db.ChangeTracker.Clear();
        check(await db.Users.AnyAsync(u => u.Id == parentId && u.Email == Mail11 && u.EmailVerifiedAtUtc == null) &&
            await db.Guardians.AnyAsync(g => g.GuardianId == guardianId && g.ParentUserId == parentId && g.Email == Mail11) &&
            await db.CaseGuardians.AnyAsync(x => x.CaseId == caseId && x.GuardianId == guardianId && x.BoundAtUtc != null),
            "same identity and active primary guardian binding preserved");
        check(await db.ParentEmailOtpChallenges.AnyAsync(x => x.NormalizedEmail == Old11 && x.ConsumedAtUtc != null) &&
            await db.ParentBindingInvitations.AnyAsync(x => x.GuardianId == guardianId && x.RevokedAtUtc != null) &&
            !await SyntheticParentEmailSwitch.SwitchAsync(db, apply: true), "old challenges and invitations revoked; retry safe");
        check(await Rejected(() => actors.ResolveAsync(Actor(now)), 403), "legacy session refused before new verification");

        var clock = new AdjustableTime(DateTimeOffset.UtcNow);
        var mail = new CapturedSender();
        var synthetic = new SyntheticParentOtpDelivery();
        var smtp = new SmtpParentOtpDelivery(options, mail);
        IParentEmailVerification service = new EfParentEmailVerification(db, options, new HybridParentOtpDelivery(synthetic, smtp), clock);
        check(await Rejected(() => service.RequestAsync(Old11), 503) &&
            await Rejected(() => service.RequestAsync("outside@example.invalid"), 503), "only approved addresses accepted");
        var first = await service.RequestAsync(Alias07);
        var oldCode = synthetic.TakeForTest()!;
        check(mail.Count == 0 && oldCode.Length == 6, "07 uses only synthetic delivery");
        check(await Rejected(() => service.RequestAsync(Alias07), 429), "resend cooldown retained");
        clock.UtcNow = clock.UtcNow.AddSeconds(61);
        var replacement = await service.RequestAsync(Alias07);
        var replacementCode = synthetic.TakeForTest()!;
        check(await service.VerifyAsync(first.ChallengeId, oldCode) is null &&
            await service.VerifyAsync(replacement.ChallengeId, replacementCode) is not null &&
            await service.VerifyAsync(replacement.ChallengeId, replacementCode) is null, "replacement invalidates earlier code; new OTP single use");
        var challenge = await service.RequestAsync(Mail11);
        check(mail.Count == 1 && synthetic.TakeForTest() is null && challenge.ExpiresAtUtc == clock.UtcNow.AddMinutes(5),
            "11 routes exclusively to SMTP sender with five-minute expiry");
        var tokens = new JwtTokenService(new JwtOptions { Issuer = "isolated", Audience = "isolated" },
            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)));
        var auth = new ParentEmailAuthenticationService(db, service, tokens, clock);
        var verified = await auth.VerifyAsync(challenge.ChallengeId, mail.Code!);
        var stamp = new JwtSecurityTokenHandler().ReadJwtToken(verified.AccessToken).Claims
            .Single(c => c.Type == JwtTokenService.ParentVerificationClaim).Value;
        var newActor = await actors.ResolveAsync(Actor(new DateTime(long.Parse(stamp, CultureInfo.InvariantCulture), DateTimeKind.Utc)));
        check(newActor.UserId == parentId && await actors.ReadableCases(newActor).AnyAsync(c => c.CaseId == caseId) &&
            await Rejected(() => actors.ResolveAsync(Actor(now)), 403), "11 login retains case access and old session stays revoked");
        await CheckTraceAsync(check);
    }

    private static async Task<bool> Rejected(Func<Task> operation, int status)
    {
        try { await operation(); return false; }
        catch (CaseAccessException error) { return error.Status == status; }
    }

    private static async Task CheckTraceAsync(Action<bool, string> check)
    {
        var sink = new TraceSink();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(sink);
        await using var app = builder.Build();
        app.UseMiddleware<ParentOtpHttpTrace>();
        app.MapPost("/api/parent/auth/email/request", () => Results.StatusCode(429));
        await app.StartAsync();
        using var client = app.GetTestClient();
        using var response = await client.PostAsync("/api/parent/auth/email/request?secret=discard-me",
            new StringContent("discard-body"));
        var line = await sink.Message.Task.WaitAsync(TimeSpan.FromSeconds(5));
        check(response.StatusCode == HttpStatusCode.TooManyRequests && line.Contains("/api/parent/auth/email/request 429 rate-limited") &&
            !line.Contains("discard-me") && !line.Contains("discard-body"), "HTTP trace records status and category without query or body");
    }

    private sealed class AdjustableTime(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class CapturedSender : IParentEmailSender
    {
        internal int Count { get; private set; }
        internal string? Code { get; private set; }
        public Task SendCodeAsync(string email, string code, int validMinutes, CancellationToken ct = default)
        {
            if (email != Mail11 || validMinutes != 5) throw new InvalidOperationException("Unexpected send target.");
            Count++;
            Code = code;
            return Task.CompletedTask;
        }
    }

    private sealed class TraceSink : ILoggerProvider, ILogger
    {
        internal TaskCompletionSource<string> Message { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            if (line.StartsWith("Parent OTP at ", StringComparison.Ordinal)) Message.TrySetResult(line);
        }
        public void Dispose() { }
    }
}
