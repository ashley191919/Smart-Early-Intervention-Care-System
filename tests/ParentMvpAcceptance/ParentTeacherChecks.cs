using System.Net.Http.Json;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using Microsoft.EntityFrameworkCore;

internal static class ParentTeacherChecks
{
    public static async Task Run(HttpClient client, DbContextOptions<ApplicationDbContext> options, FixtureIds ids,
        Dictionary<string, Guid> tasks, Action<bool,string> check, bool includeForeignFixture = false,
        bool verifyReplacedSession = false, bool dynamicTasks = false)
    {
        async Task<JsonElement> Read(HttpResponseMessage response, string label)
        {
            var text=await response.Content.ReadAsStringAsync();
            check(response.IsSuccessStatusCode,label);
            if(!response.IsSuccessStatusCode)throw new Exception(label+" HTTP "+(int)response.StatusCode);
            return JsonDocument.Parse(text).RootElement.Clone();
        }
        var parent=client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization=null;
        check((int)(await client.GetAsync($"/api/parent/cases/{ids.Case}/teacher-invitation")).StatusCode==401,"anonymous cannot issue or view teacher invitation");
        using(var badOrigin=new HttpRequestMessage(HttpMethod.Post,"/api/teacher-workspace/verify") {Content=JsonContent.Create(new {code="T-"+new string('A',32)})}){
            badOrigin.Headers.Add("Origin","https://untrusted.invalid");
            check((int)(await client.SendAsync(badOrigin)).StatusCode==403,"teacher verification rejects cross-site writes");
        }
        client.DefaultRequestHeaders.Authorization=parent;
        var path=$"/api/parent/cases/{ids.Case}";
        var taskId=tasks["FJUH_SCHOOL_PARENT"];
        var context=await Read(await client.GetAsync(path+"/teacher-invitation"),"parent teacher context");
        check(!context.GetRawText().Contains("answers")&&!context.GetRawText().Contains("observation"),"parent sees completion only");
        var consentId=context.GetProperty("consentId").GetGuid();
        var input=new {taskIds=new[]{taskId}};
        check((int)(await client.PostAsJsonAsync(path+"/teacher-invitation",input)).StatusCode==403,"teacher invitation requires teacher consent");
        await Read(await client.PostAsJsonAsync(path+"/teacher-participation",new {consentId,expectedParticipation="DECLINED",teacherParticipation="AGREED"}),"persist teacher participation change");
        using var wrongRole = await client.PostAsJsonAsync(path + "/teacher-invitation", new { taskIds = new[] { tasks["FJUH_INTAKE"] } });
        check((int)wrongRole.StatusCode == (dynamicTasks ? 404 : 400), "parent form cannot be teacher grant");
        check((int)(await client.GetAsync($"/api/parent/cases/{(includeForeignFixture ? ids.ForeignCase : Guid.NewGuid())}/teacher-invitation")).StatusCode==404,"foreign Case teacher context rejected");
        var invitation=await Read(await client.PostAsJsonAsync(path+"/teacher-invitation",input),"parent issues persistent teacher invitation");
        var code=invitation.GetProperty("authorizationCode").GetString();
        check(invitation.GetProperty("qrCodeDataUrl").GetString()!.StartsWith("data:image/png;base64,"),"teacher invitation has PNG QR");
        client.DefaultRequestHeaders.Authorization=null;
        var verified=await client.PostAsJsonAsync("/api/teacher-workspace/verify",new {code});
        await Read(verified,"teacher verifies parent-issued code");
        var cookie=verified.Headers.GetValues("Set-Cookie").Last(x=>x.StartsWith("EarlyCare.Teacher=")).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie",cookie);
        var workspace=await Read(await client.GetAsync("/api/teacher-workspace/task"),"teacher reads authorized Case and task");
        check(workspace.GetProperty("patient").GetProperty("caseId").GetGuid()==ids.Case,"teacher task belongs to parent's child");
        check((int)(await client.GetAsync($"/api/teacher-workspace/tasks/{ids.Task}/draft")).StatusCode==404,"teacher cannot read parent task");
        if (includeForeignFixture)
        {
            check((int)(await client.GetAsync($"/api/teacher-workspace/tasks/{ids.ForeignTeacherTask}/draft")).StatusCode==404,"teacher denied existing foreign Case Task");
            check((int)(await client.GetAsync($"/api/teacher-workspace/tasks/{ids.ForeignTeacherTask}/receipt")).StatusCode==404,"teacher denied foreign Task receipt");
        }
        var teacherTaskPath=$"/api/teacher-workspace/tasks/{taskId}";
        await Read(await client.GetAsync(teacherTaskPath+"/draft"),"parent-authorized teacher reads empty draft");
        client.DefaultRequestHeaders.Authorization=parent;
        await Read(await client.PostAsJsonAsync(path+"/teacher-participation",new {consentId,expectedParticipation="AGREED",teacherParticipation="DECLINED"}),"parent withdraws teacher participation");
        client.DefaultRequestHeaders.Authorization=null;
        check((int)(await client.GetAsync(teacherTaskPath+"/draft")).StatusCode==401,"withdrawal invalidates existing teacher session");
        check((int)(await client.PostAsJsonAsync("/api/teacher-workspace/verify",new {code})).StatusCode==401,"withdrawal invalidates old invitation code");
        client.DefaultRequestHeaders.Authorization=parent;
        await Read(await client.PostAsJsonAsync(path+"/teacher-participation",new {consentId,expectedParticipation="DECLINED",teacherParticipation="AGREED"}),"parent may consent again");
        check((int)(await client.PostAsJsonAsync("/api/teacher-workspace/verify",new {code})).StatusCode==401,"old code remains invalid after re-consent");
        var second=await Read(await client.PostAsJsonAsync(path+"/teacher-invitation",input),"new teacher invitation after re-consent");
        if (verifyReplacedSession)
        {
            client.DefaultRequestHeaders.Remove("Cookie");
            using var secondLogin = await client.PostAsJsonAsync("/api/teacher-workspace/verify", new { code = second.GetProperty("authorizationCode").GetString() });
            await Read(secondLogin, "second grant creates an active session before replacement");
            client.DefaultRequestHeaders.Add("Cookie", secondLogin.Headers.GetValues("Set-Cookie").Last(x => x.StartsWith("EarlyCare.Teacher=")).Split(';')[0]);
        }
        var third=await Read(await client.PostAsJsonAsync(path+"/teacher-invitation",input),"replacement teacher invitation");
        check((int)(await client.PostAsJsonAsync("/api/teacher-workspace/verify",new {code=second.GetProperty("authorizationCode").GetString()})).StatusCode==401,"replacement invalidates prior code");
        if (verifyReplacedSession)
            check((int)(await client.GetAsync(teacherTaskPath + "/draft")).StatusCode == 401, "replacement invalidates previously active session");
        var login=await client.PostAsJsonAsync("/api/teacher-workspace/verify",new {code=third.GetProperty("authorizationCode").GetString()});
        await Read(login,"replacement code verifies");
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie",login.Headers.GetValues("Set-Cookie").Last(x=>x.StartsWith("EarlyCare.Teacher=")).Split(';')[0]);
        client.DefaultRequestHeaders.Authorization=null;
        using var snapshot=JsonDocument.Parse(await File.ReadAllTextAsync("EarlyInterventionCare.Api/wwwroot/forms/fjuh_school.json"));
        var version=workspace.GetProperty("questionnaires")[0].GetProperty("versionId").GetGuid();
        var answers=StructuredFormsChecks.Answers(snapshot.RootElement);
        var payload=new {questionnaireVersionId=version,expectedRevision=0,respondentName="合成主責教師",filledOn=DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"),answers,observation=(string?)null};
        await Read(await client.PutAsJsonAsync(teacherTaskPath+"/draft",payload),"parent-authorized teacher saves draft to MySQL");
        client.DefaultRequestHeaders.Add("Idempotency-Key",Guid.NewGuid().ToString());
        var receipt=await Read(await client.PostAsJsonAsync(teacherTaskPath+"/submit",payload),"parent-authorized teacher submits and receives receipt");
        check(receipt.GetProperty("grantStatus").GetString()=="USED","all specified tasks complete consumes grant");
        await using var responseCounts = new ApplicationDbContext(options);
        var beforeReplay = await responseCounts.QuestionnaireResponses.CountAsync(r => r.TaskId == taskId);
        check((await Read(await client.PostAsJsonAsync(teacherTaskPath+"/submit",payload),"teacher submit retry returns original receipt")).GetProperty("responseId").GetGuid()==receipt.GetProperty("responseId").GetGuid(),"teacher receipt is idempotent");
        check(beforeReplay == 1 && await responseCounts.QuestionnaireResponses.CountAsync(r => r.TaskId == taskId) == beforeReplay, "teacher replay preserves exactly one Response");
        await Read(await client.GetAsync(teacherTaskPath+"/receipt"),"teacher receipt remains available after completion");
        check((int)(await client.GetAsync(teacherTaskPath+"/draft")).StatusCode==401,"completed teacher task cannot reopen draft");
        check((int)(await client.PostAsync("/api/teacher-workspace/logout",null)).StatusCode==204,"teacher logs out");
        check((int)(await client.GetAsync(teacherTaskPath+"/receipt")).StatusCode==401,"logout invalidates teacher receipt session");
        client.DefaultRequestHeaders.Remove("Idempotency-Key");client.DefaultRequestHeaders.Remove("Cookie");client.DefaultRequestHeaders.Authorization=parent;
        var completion=await Read(await client.GetAsync(path+"/teacher-invitation"),"parent reads teacher completion");
        check(completion.GetProperty("tasks")[0].GetProperty("completed").GetBoolean(),"parent sees teacher completed only");
        using var persisted=new ApplicationDbContext(options);
        check(await persisted.QuestionnaireResponses.AnyAsync(r=>r.TaskId==taskId),"fresh DbContext reads teacher response");
        check(await persisted.AuditLogs.AnyAsync(a=>a.ResourceId==consentId.ToString()&&a.Action=="TeacherParticipation.AGREED.DECLINED"),"teacher participation changes have transaction audit history");
    }
}
