using System.Net;
using System.Net.Http.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.ParentModule;
using Microsoft.EntityFrameworkCore;

internal static class ParentSecurityAcceptanceChecks
{
    public static async Task RunAsync(HttpClient http, ApplicationDbContext db, FakeParentGatewayState state,
        Guid userId, Guid taskId, Guid foreignCaseId, Guid documentId, Action<bool,string> check)
    {
        var source = await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t => t.TaskId == taskId);
        var child = await db.Cases.AsNoTracking().SingleAsync(c => c.CaseId == source.CaseId);
        var protectedNationalId = !string.IsNullOrWhiteSpace(child.NationalId) ? child.NationalId :
            throw new InvalidOperationException("Privacy fixture must contain a synthetic national identifier.");
        var consent = await db.Set<ParentConsentRecord>().AsNoTracking().SingleAsync(c => c.ActorUserId == userId && c.DocumentVersionId == documentId);
        var originalLink = await db.CaseGuardians.AsNoTracking().SingleAsync(l => l.CaseId == source.CaseId &&
            db.Guardians.Any(g => g.GuardianId == l.GuardianId && g.ParentUserId == userId));
        var counts = (state.Drafts.Count,state.Responses.Count,state.Keys.Count,await db.QuestionnaireDrafts.CountAsync(),await db.QuestionnaireResponses.CountAsync());
        var unbound = new CaseRecord { CaseId=Guid.NewGuid(), OrganizationId=child.OrganizationId, CaseCode="S9-UNBOUND", ChildName="合成無權孩子", BirthDate=new(2022,1,1),Sex="UNKNOWN",NationalId="A123456789",Address=null,CaseStatus="WAITING_FORM" };
        QuestionnaireTask TaskFor(Guid caseId) => new() { TaskId=Guid.NewGuid(),CaseId=caseId,QuestionnaireId=source.QuestionnaireId,QuestionnaireVersionId=source.QuestionnaireVersionId,RespondentRole="PARENT",TaskStatus="PENDING",AssignmentRound=1 };
        var unboundTask=TaskFor(unbound.CaseId);var foreignTask=TaskFor(foreignCaseId);
        db.Cases.Add(unbound);db.QuestionnaireTasks.AddRange(unboundTask,foreignTask);await db.SaveChangesAsync();
        async Task Reject(Guid targetTask,Guid targetCase,HttpStatusCode status,string label,bool list=true)
        {
            var route=$"/api/parent/tasks/{targetTask}";
            var draft=new ParentDraftRequest(source.QuestionnaireVersionId,"0","合成填表人","2026-10-22","MOTHER",[new QuestionnaireAnswer("Q1","0")],null);
            var submit=new ParentSubmitRequest(source.QuestionnaireVersionId,"0","合成填表人","2026-10-22","MOTHER",draft.Answers,null);
            var requests=new List<Func<Task<HttpResponseMessage>>> {
                ()=>http.GetAsync(route+"/questionnaire"),()=>http.GetAsync(route+"/draft"),()=>http.GetAsync(route+"/receipt"),
                ()=>http.PutAsJsonAsync(route+"/draft",draft),async()=>{using var message=new HttpRequestMessage(HttpMethod.Post,route+"/submit") {Content=JsonContent.Create(submit)};message.Headers.Add("Idempotency-Key",Guid.NewGuid().ToString());return await http.SendAsync(message);} };
            if(list)requests.Add(()=>http.GetAsync($"/api/parent/cases/{targetCase}/tasks"));
            foreach(var request in requests){using var response=await request();var body=await response.Content.ReadAsStringAsync();
                check(response.StatusCode==status,"security HTTP "+label+" "+response.RequestMessage?.Method+" "+response.RequestMessage?.RequestUri?.AbsolutePath);
                check(!body.Contains("optionValue")&&!body.Contains("respondentName")&&!body.Contains(protectedNationalId),"security denial contains no answer or identity data "+label);
            }
        }
        try
        {
            await Reject(unboundTask.TaskId,unbound.CaseId,HttpStatusCode.NotFound,"unbound child in same organization");
            await Reject(foreignTask.TaskId,foreignCaseId,HttpStatusCode.NotFound,"other organization");
            await db.CaseGuardians.Where(l=>l.CaseId==source.CaseId&&l.GuardianId==originalLink.GuardianId).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.RevokedAtUtc,(DateTime?)DateTime.UtcNow));
            try{await Reject(taskId,source.CaseId,HttpStatusCode.NotFound,"revoked binding");}
            finally{await db.CaseGuardians.Where(l=>l.CaseId==source.CaseId&&l.GuardianId==originalLink.GuardianId).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.RevokedAtUtc,originalLink.RevokedAtUtc));}
            await db.Set<ParentConsentRecord>().Where(c=>c.ConsentId==consent.ConsentId).ExecuteUpdateAsync(s=>s.SetProperty(c=>c.RevokedAtUtc,(DateTime?)DateTime.UtcNow));
            try{await Reject(taskId,source.CaseId,HttpStatusCode.Forbidden,"revoked consent");}
            finally{await db.Set<ParentConsentRecord>().Where(c=>c.ConsentId==consent.ConsentId).ExecuteUpdateAsync(s=>s.SetProperty(c=>c.RevokedAtUtc,consent.RevokedAtUtc));}
            await db.Users.Where(u=>u.Id==userId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"DISABLED"));
            try{await Reject(taskId,source.CaseId,HttpStatusCode.Unauthorized,"disabled account");}
            finally{await db.Users.Where(u=>u.Id==userId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"ACTIVE"));}
            await db.QuestionnaireTasks.Where(t=>t.TaskId==taskId).ExecuteUpdateAsync(s=>s.SetProperty(t=>t.TaskStatus,"CANCELLED"));
            try{await Reject(taskId,source.CaseId,HttpStatusCode.NotFound,"cancelled task",false);
                var list=await http.GetFromJsonAsync<CaseTaskResponse[]>($"/api/parent/cases/{source.CaseId}/tasks");check(list is not null&&list.All(t=>t.TaskId!=taskId),"cancelled task omitted from an otherwise authorized list");}
            finally{await db.QuestionnaireTasks.Where(t=>t.TaskId==taskId).ExecuteUpdateAsync(s=>s.SetProperty(t=>t.TaskStatus,source.TaskStatus));}
            check(counts==(state.Drafts.Count,state.Responses.Count,state.Keys.Count,await db.QuestionnaireDrafts.CountAsync(),await db.QuestionnaireResponses.CountAsync()),"rejected security matrix never saves answers, consumes keys or creates responses");
            var after=await db.QuestionnaireTasks.AsNoTracking().SingleAsync(t=>t.TaskId==taskId);
            check(after.TaskStatus==source.TaskStatus&&after.SubmittedAtUtc==source.SubmittedAtUtc,"denied writes leave task completion unchanged");
        }
        finally{db.QuestionnaireTasks.RemoveRange(unboundTask,foreignTask);db.Cases.Remove(unbound);await db.SaveChangesAsync();}
    }
}
