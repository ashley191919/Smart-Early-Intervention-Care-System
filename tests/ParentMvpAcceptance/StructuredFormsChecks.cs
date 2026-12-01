using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static class StructuredFormsChecks
{
    public static async Task Run(IServiceProvider services, HttpClient client, DbContextOptions<ApplicationDbContext> options,
        FixtureIds ids, Dictionary<string, Guid> tasks, Action<bool,string> check, bool includeDevelopmentSchool = true)
    {
        async Task<JsonElement> Ok(HttpResponseMessage r, string label)
        {
            var raw=await r.Content.ReadAsStringAsync();
            if(!r.IsSuccessStatusCode)throw new Exception(label+" HTTP "+(int)r.StatusCode+" "+(JsonDocument.Parse(raw).RootElement.TryGetProperty("code",out var c)?c.GetString():""));
            check(true,label);return JsonDocument.Parse(raw).RootElement.Clone();
        }
        using(var scope=services.CreateScope())
        {
            var invitation=await scope.ServiceProvider.GetRequiredService<ParentBindingService>().IssueAsync(new(ids.Medical,ids.Organization,"CASE_MANAGER"),ids.Case,ids.Guardian,default);
            var code=JsonSerializer.SerializeToElement(invitation,new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("invitationCode").GetString();
            await Ok(await client.PostAsJsonAsync("/api/parent/bindings",new {invitationCode=code}),"parent binding for structured forms");
        }
        var ctx=await Ok(await client.GetAsync("/api/parent/consent/context"),"consent context");
        await Ok(await client.PostAsJsonAsync("/api/parent/consent",new {documentVersionId=ids.Document,contentHash=ctx.GetProperty("document").GetProperty("contentHash").GetString(),caseId=ids.Case,dataUseDecision="AGREED",teacherParticipation="DECLINED",requestId=Guid.NewGuid()}),"parent Consent gates structured forms");
        await ParentTeacherChecks.Run(client, options, ids, tasks, check, includeForeignFixture: !includeDevelopmentSchool);
        var list=await Ok(await client.GetAsync($"/api/parent/cases/{ids.Case}/tasks"),"parent list includes structured tasks");
        check(list.GetArrayLength()==4,"four parent forms, no synthetic single-question or teacher form");
        foreach(var code in new[]{"FJUH_INTAKE","FJUH_SATISFACTION"})
        {
            var id=tasks[code];var route=$"/api/parent/tasks/{id}";
            var definition=await Ok(await client.GetAsync(route+"/questionnaire"),code+" definition");
            check(definition.GetProperty("schemaVersion").GetString()=="forms-v2",code+" typed definition");
            var version=definition.GetProperty("questionnaireVersionId").GetGuid();
            await Ok(await client.GetAsync(route+"/draft"),code+" empty draft");
            using var snapshot=JsonDocument.Parse(await File.ReadAllTextAsync("EarlyInterventionCare.Api/wwwroot/forms/"+code.ToLowerInvariant()+".json"));
            var answers=Answers(snapshot.RootElement);
            var input=new ParentTaskWriteInput(version,"0","合成填表人",DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"),answers,null,"MOTHER");
            await Ok(await client.PutAsJsonAsync(route+"/draft",input),code+" typed draft write");
            await Ok(await client.GetAsync(route+"/draft"),code+" draft readback");
            check((int)(await client.PutAsJsonAsync(route+"/draft",input)).StatusCode==409,code+" stale revision rejected");
            var key=Guid.NewGuid();
            async Task<JsonElement> Submit(){var message=new HttpRequestMessage(HttpMethod.Post,route+"/submit"){Content=JsonContent.Create(input with{ExpectedRevision="1"})};message.Headers.Add("Idempotency-Key",key.ToString());return await Ok(await client.SendAsync(message),code+" submit/replay");}
            var receipt=await Submit();var replay=await Submit();check(receipt.GetProperty("responseId").GetGuid()==replay.GetProperty("responseId").GetGuid(),code+" same-key receipt replay");
            await Ok(await client.GetAsync(route+"/receipt"),code+" authorized receipt");
            await using var db=new ApplicationDbContext(options);
            var row=await db.QuestionnaireResponses.AsNoTracking().SingleAsync(x=>x.TaskId==id);
            check(row.ParentAuthorUserId==ids.Parent&&row.RespondentRelationship=="MOTHER"&&JsonDocument.Parse(row.AnswersJson).RootElement.EnumerateArray().Any(a => a.GetProperty("optionValue").GetString()!.Contains("合成")),code+" fresh context persisted author/relationship/text");
        }
        check((int)(await client.GetAsync($"/api/parent/tasks/{tasks["FJUH_SCHOOL"]}/questionnaire")).StatusCode==404,"parent cannot read school teacher task");
        if (!includeDevelopmentSchool) return;
        client.DefaultRequestHeaders.Authorization=null;
        var schoolTask=tasks["FJUH_SCHOOL"];string token;
        using(var scope=services.CreateScope())
        {
            var invitation=await StructuredFormsFixture.SchoolInvitation(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),schoolTask);
            var code=JsonSerializer.SerializeToElement(invitation,new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("authorizationCode").GetString();
            token=await scope.ServiceProvider.GetRequiredService<TeacherWorkspaceService>().VerifyAsync(code,"synthetic-forms")??throw new Exception("school fixture grant unavailable");
        }
        client.DefaultRequestHeaders.Add("Cookie","EarlyCare.DevTeacher="+token);
        var workspace=await Ok(await client.GetAsync("/api/dev/teacher-workspace/task"),"teacher scoped school task");
        var assigned=workspace.GetProperty("questionnaires")[0];check(assigned.GetProperty("definition").GetProperty("questions").GetArrayLength()==63,"teacher receives all school fields");
        using var school=JsonDocument.Parse(await File.ReadAllTextAsync("EarlyInterventionCare.Api/wwwroot/forms/fjuh_school.json"));
        var schoolAnswers=Answers(school.RootElement);var schoolVersion=Guid.Parse(assigned.GetProperty("versionId").GetString()!);var baseRoute=$"/api/dev/teacher-workspace/tasks/{schoolTask}";
        var draftRequest=new HttpRequestMessage(HttpMethod.Put,baseRoute+"/draft"){Content=JsonContent.Create(new SaveQuestionnaireDraftRequest(schoolVersion,0,"合成教師",DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"),schoolAnswers,null))};draftRequest.Headers.Add("X-Teacher-Draft","1");
        await Ok(await client.SendAsync(draftRequest),"school draft write");
        var read=await Ok(await client.GetAsync(baseRoute+"/draft"),"school draft read");check(read.GetProperty("answers").GetArrayLength()==63,"all 60 ratings and three comments persist");
        var submission=new QuestionnaireSubmission(schoolVersion,"合成教師",DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"),schoolAnswers,null);
        var submit=new HttpRequestMessage(HttpMethod.Post,baseRoute+"/submit"){Content=JsonContent.Create(submission)};submit.Headers.Add("X-Teacher-Submission","1");submit.Headers.Add("Idempotency-Key",Guid.NewGuid().ToString());
        await Ok(await client.SendAsync(submit),"school real MySQL submit");
        await using(var db=new ApplicationDbContext(options)){var row=await db.QuestionnaireResponses.AsNoTracking().SingleAsync(x=>x.TaskId==schoolTask);check(row.ParentAuthorUserId==null&&row.SubmittedByGrantId!=null,"school response has grant author, no parent author");}
    }
    internal static QuestionnaireAnswer[] Answers(JsonElement root)
    {
        var result=new List<QuestionnaireAnswer>();
        foreach(var q in root.GetProperty("questions").EnumerateArray())
        {
            if(q.TryGetProperty("enableWhen",out _))continue;
            var type=q.GetProperty("type").GetString();
            var value=type switch{"singleChoice"=>q.GetProperty("options")[0].GetProperty("value").GetString()!,"multiChoice"=>JsonSerializer.Serialize(new[]{q.GetProperty("options")[0].GetProperty("value").GetString()!}),"number"=>"2","date"=>"2020-01-01",_=>"合成填答內容"};
            if(q.GetProperty("text").GetString()=="是否於本院接受療育")value="2";
            result.Add(new(q.GetProperty("questionId").GetString(),value));
        }
        return result.ToArray();
    }
}
