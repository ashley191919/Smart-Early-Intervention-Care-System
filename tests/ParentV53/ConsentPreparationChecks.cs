using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

internal static class ConsentPreparationChecks
{
    public static async Task RunAsync(ApplicationDbContext db, DbContextOptions<ApplicationDbContext> options,
        TimeProvider clock, IReadOnlyList<User> users, CaseRecord child, Action<bool, string> check)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var doc = new ConsentDocumentVersion
        {
            DocumentVersionId = Guid.NewGuid(), DocumentCode = "STEP4_TEST_ONLY", Version = "synthetic-v1",
            Title = "隔離測試文件（非院方核准本文）", Content = "僅供同意流程測試，不構成院方正式同意書。",
            ScopeCode = "ACCOUNT", ApprovalStatus = "APPROVED", ApprovalReference = "TEST FIXTURE ONLY",
            ApprovedAtUtc = now.AddDays(-1), EffectiveFromUtc = now.AddDays(-1)
        };
        doc.ContentHash = ParentConsentService.Hash(doc.Content);
        db.Add(doc);
        await db.SaveChangesAsync();
        var settings = Options.Create(new ParentModuleOptions
        {
            ConsentEnabled = true, DocumentVersionId = doc.DocumentVersionId, ScopeCode = doc.ScopeCode
        });
        var access = new CaseAccessService(db);
        var actors = new ParentActorProvider(access);
        var service = new ParentConsentService(db, actors, access, settings, clock);
        ClaimsPrincipal Principal(User user) => new(new ClaimsIdentity([new Claim("userId", user.Id.ToString())], "synthetic"));
        var choices = new[] { "UNDECIDED", "AGREED", "DECLINED" };
        for (var index = 0; index < choices.Length; index++)
        {
            var principal = Principal(users[index]);
            var request = new RecordParentConsentRequest(doc.DocumentVersionId, doc.ContentHash, null,
                "AGREED", choices[index], Guid.NewGuid());
            var saved = await service.RecordAsync(principal, request);
            await using var fresh = new ApplicationDbContext(options);
            var freshAccess = new CaseAccessService(fresh);
            var freshActors = new ParentActorProvider(freshAccess);
            var freshService = new ParentConsentService(fresh, freshActors, freshAccess, settings, clock);
            var context = await freshService.ContextAsync(principal);
            check(context.Document.DocumentVersionId == doc.DocumentVersionId &&
                context.Document.ContentHash == doc.ContentHash && context.Targets.Single().ConsentId == saved.ConsentId &&
                context.Targets.Single().TeacherParticipation == choices[index],
                "new context reads saved consent document/hash/teacher choice " + choices[index]);
            var allowed = await freshService.RequireAsync(await freshActors.ResolveAsync(principal), child.CaseId);
            check(allowed.ConsentId == saved.ConsentId, "teacher choice preserves parent access " + choices[index]);
            var replay = await freshService.RecordAsync(principal, request);
            check(replay.Replayed && replay.ConsentId == saved.ConsentId &&
                replay.RecordedAtUtc.Kind == DateTimeKind.Utc &&
                await fresh.Set<ParentConsentRecord>().CountAsync(r => r.ActorUserId == users[index].Id &&
                    r.DocumentVersionId == doc.DocumentVersionId) == 1,
                "consent replay from fresh context keeps one record and a UTC receipt");
        }
        await ParentReadAccessChecks.RunAsync(db, access, actors, service, Principal(users[1]), child.CaseId,
            doc.DocumentVersionId, check);
        var declinedPrincipal = Principal(users[3]);
        var declinedRequest = new RecordParentConsentRequest(doc.DocumentVersionId, doc.ContentHash, null,
            "DECLINED", "UNDECIDED", Guid.NewGuid());
        await service.RecordAsync(declinedPrincipal, declinedRequest);
        var declinedActor = await actors.ResolveAsync(declinedPrincipal);
        await Denied(() => service.RequireAsync(declinedActor, child.CaseId), "CONSENT_REQUIRED", check);
        await Denied(() => service.RecordAsync(declinedPrincipal, declinedRequest with { DataUseDecision = "AGREED" }),
            "CONSENT_CONFLICT", check);
        var firstPrincipal = Principal(users[0]);
        var actor = await actors.ResolveAsync(firstPrincipal);
        var firstRecord = await db.Set<ParentConsentRecord>().AsNoTracking().SingleAsync(r =>
            r.ActorUserId == actor.UserId && r.DocumentVersionId == doc.DocumentVersionId);
        await db.Set<ParentConsentRecord>().Where(r => r.ConsentId == firstRecord.ConsentId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAtUtc, (DateTime?)now));
        await Denied(() => service.RequireAsync(actor, child.CaseId), "CONSENT_REQUIRED", check);
        await Denied(() => service.RecordAsync(firstPrincipal, new(doc.DocumentVersionId, doc.ContentHash, null,
            "AGREED", "UNDECIDED", Guid.NewGuid())), "CONSENT_CONFLICT", check);

        doc.EffectiveFromUtc = now.AddDays(1);
        await db.SaveChangesAsync();
        await Denied(() => service.ContextAsync(firstPrincipal), "CONSENT_NOT_CONFIGURED", check);
        doc.EffectiveFromUtc = now.AddDays(-1);
        doc.ApprovalReference = "";
        await db.SaveChangesAsync();
        await Denied(() => service.ContextAsync(firstPrincipal), "CONSENT_NOT_CONFIGURED", check);
        doc.ApprovalReference = "TEST FIXTURE ONLY";
        doc.ApprovalStatus = "DRAFT";
        await db.SaveChangesAsync();
        await Denied(() => service.ContextAsync(firstPrincipal), "CONSENT_NOT_CONFIGURED", check);
        doc.ApprovalStatus = "APPROVED";
        doc.RetiredAtUtc = now;
        await db.SaveChangesAsync();
        await Denied(() => service.ContextAsync(firstPrincipal), "CONSENT_NOT_CONFIGURED", check);
    }

    private static async Task Denied(Func<Task> action, string code, Action<bool, string> check)
    {
        try { await action(); }
        catch (CaseAccessException error) { check(error.Code == code, "consent preparation " + code); return; }
        throw new InvalidOperationException("Expected " + code);
    }
}
