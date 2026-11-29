using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

internal static class ParentReadAccessChecks
{
    public static async Task RunAsync(ApplicationDbContext db, CaseAccessService access, IParentActorProvider actors,
        ParentConsentService consents, ClaimsPrincipal principal, Guid caseId, Guid documentId, Action<bool,string> check)
    {
        var actor = await actors.ResolveAsync(principal);
        var consent = await db.Set<ParentConsentRecord>().AsNoTracking().SingleAsync(r => r.ActorUserId == actor.UserId && r.DocumentVersionId == documentId);
        var task = await db.QuestionnaireTasks.AsNoTracking().FirstAsync(t => t.CaseId == caseId && t.RespondentRole == "PARENT" && t.TaskStatus != "CANCELLED");
        var originalLink = await db.CaseGuardians.AsNoTracking().FirstAsync(l => l.CaseId == caseId && l.LinkStatus == "ACTIVE" &&
            db.Guardians.Any(g => g.GuardianId == l.GuardianId && g.ParentUserId == actor.UserId));
        async Task<ObjectResult> Read(bool definition, Func<Task> duringRead)
        {
            var http = new DefaultHttpContext { User = principal };
            http.Request.Method = "GET";
            http.Request.Path = definition ? $"/api/parent/tasks/{task.TaskId}/questionnaire" : $"/api/parent/cases/{caseId}/tasks";
            var route = new RouteData(); route.Values[definition ? "taskId" : "caseId"] = definition ? task.TaskId : caseId;
            var context = new ActionContext(http, route, new ActionDescriptor());
            var filters = new List<IFilterMetadata>();
            var executing = new ActionExecutingContext(context, filters, new Dictionary<string,object?>(), new object());
            ActionExecutedContext? executed = null;
            await new ParentConsentFilter(db, access, actors, consents).OnActionExecutionAsync(executing, async () => {
                await duringRead();
                object body = definition ? new QuestionnaireDefinitionResponse(task.TaskId, task.QuestionnaireId, task.QuestionnaireVersionId,
                    "protected questions", "test", null, []) : new[] { "protected tasks" };
                executed = new ActionExecutedContext(context, filters, new object()) { Result = new OkObjectResult(body) };
                return executed;
            });
            check(http.Response.Headers.CacheControl == "no-store", "protected read is never cached");
            return (ObjectResult)(executing.Result ?? executed!.Result!);
        }
        foreach (var definition in new[] { false, true })
        {
            check((await Read(definition, () => Task.CompletedTask)).StatusCode == 200, "authorized protected read succeeds");
            var denied = await Read(definition, async () => {
                await db.Set<ParentConsentRecord>().Where(r => r.ConsentId == consent.ConsentId)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAtUtc, (DateTime?)DateTime.UtcNow));
            });
            check(denied.StatusCode == 403 && System.Text.Json.JsonSerializer.Serialize(denied.Value).Contains("CONSENT_REQUIRED"),
                "consent revoked during protected read replaces body with denial");
            await db.Set<ParentConsentRecord>().Where(r => r.ConsentId == consent.ConsentId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAtUtc, (DateTime?)null));
            denied = await Read(definition, async () => {
                await db.CaseGuardians.Where(l => l.CaseId == caseId && l.GuardianId == originalLink.GuardianId)
                    .ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAtUtc, (DateTime?)DateTime.UtcNow));
            });
            check(denied.StatusCode == 404, "link revoked during protected read hides resource");
            await db.CaseGuardians.Where(l => l.CaseId == caseId && l.GuardianId == originalLink.GuardianId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAtUtc, (DateTime?)null));
        }
        var changed = await Read(true, async () => {
            await db.QuestionnaireTasks.Where(t => t.TaskId == task.TaskId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.TaskStatus, "CANCELLED"));
        });
        check(changed.StatusCode == 404, "cancelled task during question read is hidden");
        await db.QuestionnaireTasks.Where(t => t.TaskId == task.TaskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.TaskStatus, task.TaskStatus));
    }
}
