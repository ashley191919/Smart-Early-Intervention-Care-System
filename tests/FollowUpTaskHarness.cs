using System.Globalization;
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

// Synthetic transaction + standalone loopback MVC; no runtime secrets or real MySQL.
int checks=0;
void Check(bool value,string label){if(!value)throw new Exception(label);checks++;}
async Task Error(Func<Task> action,string code,int status)
{
    try{await action();throw new Exception("Expected "+code);}
    catch(FollowUpTaskOperationException e){Check(e.Code==code&&e.Status==status,code);}
    catch(ContactRecordOperationException e){Check(e.Code==code&&e.Status==status,code);}
}
var read=new CaseTrackingAccess(FIds.Case,FIds.User,FIds.Organization,CaseTrackingOperation.ReadFollowUpTasks);
var write=read with{Operation=CaseTrackingOperation.WriteFollowUpTasks};
CreateFollowUpTaskRequest Valid()=>new("再次聯絡家長","CONTACT","2026-11-27",null,null,null);
UpdateFollowUpTaskRequest Edit(uint rev=1)=>new("修改事項","CONTACT","2026-11-28","HIGH","第一行\r\n第二行",rev);
(MemoryFollowUpStore Store,FollowUpTaskService Service) Fixture(){var s=new MemoryFollowUpStore();return(s,new(s,new FollowClock()));}
var f=Fixture();
Check((await f.Service.ListAsync(read)).Count==0,"empty array");
var created=await f.Service.CreateAsync(write,Valid());
Check(created.Status=="PENDING"&&created.Priority=="NORMAL"&&created.Revision==1&&created.SourceContactRecordId==null,"default pending/normal/manual");
Check(created.CreatedByUserId==FIds.User&&created.UpdatedByUserId==FIds.User&&created.CreatedAtUtc==FollowClock.Utc&&created.CreatedAtUtc==created.UpdatedAtUtc,"server actor/UTC audit");
Check(!created.IsOverdue&&created.DueDate==new DateOnly(2026,11,27),"Taipei today differs from UTC date");
var updated=await f.Service.UpdateAsync(write,created.FollowUpTaskId,Edit());
Check(updated.Revision==2&&updated.Priority=="HIGH"&&updated.Note=="第一行\r\n第二行"&&updated.CreatedAtUtc==created.CreatedAtUtc,"update data/revision/preserve creation");
await Error(()=>f.Service.UpdateAsync(write,created.FollowUpTaskId,Edit()),"REVISION_CONFLICT",409);
await Error(()=>f.Service.CompleteAsync(write,created.FollowUpTaskId,new(1)),"REVISION_CONFLICT",409);
var completed=await f.Service.CompleteAsync(write,created.FollowUpTaskId,new(2));
Check(completed.Status=="COMPLETED"&&completed.Revision==3&&completed.Note==updated.Note&&!completed.IsOverdue,"complete keeps business data");
foreach(var terminal in new[]{"complete","cancel"})
{
    var t=Fixture();var row=await t.Service.CreateAsync(write,Valid());
    var end=terminal=="complete"?await t.Service.CompleteAsync(write,row.FollowUpTaskId,new(1)):await t.Service.CancelAsync(write,row.FollowUpTaskId,new(1));
    Check(end.Status==(terminal=="complete"?"COMPLETED":"CANCELLED")&&end.Revision==2,"terminal state and revision");
    await Error(()=>t.Service.UpdateAsync(write,row.FollowUpTaskId,Edit(2)),"FOLLOW_UP_TASK_NOT_PENDING",409);
    await Error(()=>t.Service.CompleteAsync(write,row.FollowUpTaskId,new(2)),"FOLLOW_UP_TASK_NOT_PENDING",409);
    await Error(()=>t.Service.CancelAsync(write,row.FollowUpTaskId,new(2)),"FOLLOW_UP_TASK_NOT_PENDING",409);
    Check((await t.Service.ListAsync(read)).Count==1,"terminal record retained");
}
foreach(var type in new[]{"CONTACT","APPOINTMENT","FORM"})foreach(var priority in new[]{"NORMAL","HIGH"})
{
    var row=await f.Service.CreateAsync(write,Valid() with{TaskType=type,Priority=priority});
    Check(row.TaskType==type&&row.Priority==priority,"all type/priority combinations");
}
foreach(var request in new[]{Valid() with{TaskName=null},Valid() with{TaskName=""},Valid() with{TaskName=" \r\n"},Valid() with{TaskName=new string('中',101)},
    Valid() with{TaskType=null},Valid() with{TaskType="contact"},Valid() with{TaskType="UNKNOWN"},Valid() with{Priority=""},Valid() with{Priority="normal"},Valid() with{Priority="URGENT"},
    Valid() with{DueDate=null},Valid() with{DueDate="2026-11-26"},Valid() with{DueDate="2026-02-29"},Valid() with{DueDate="2026-11-31"},Valid() with{DueDate="2026-1-01"},
    Valid() with{DueDate="2026/11/27"},Valid() with{DueDate="0001-01-01"},Valid() with{DueDate="10000-01-01"},Valid() with{Note=new string('中',501)},Valid() with{SourceContactRecordId=Guid.Empty}})
{
    var t=Fixture();await Error(()=>t.Service.CreateAsync(write,request),"INVALID_INPUT",400);Check(t.Store.Opened==0,"invalid create before transaction");
}
await Error(()=>f.Service.CreateAsync(write,null),"INVALID_INPUT",400);
foreach(var name in new[]{new string('中',100),string.Concat(Enumerable.Repeat("😀",50)),"  名稱\r\n保留內容  "})
{
    var row=await f.Service.CreateAsync(write,Valid() with{TaskName=name});Check(row.TaskName==name.Trim(),"100 UTF16 / Unicode name");
}
foreach(var note in new string?[]{null," \t\r\n",new string('中',500),string.Concat(Enumerable.Repeat("😀",250)),"  第一行\r\n第二行\n第三行\r第四行  "})
{
    var row=await f.Service.CreateAsync(write,Valid() with{Note=note});Check(row.Note==(string.IsNullOrWhiteSpace(note)?null:note.Trim()),"500 UTF16 / multiline note");
}
Check((await f.Service.CreateAsync(write,Valid() with{DueDate="2028-02-29"})).DueDate.Year==2028,"future leap date");
var overdue=Fixture();var original=await overdue.Service.CreateAsync(write,Valid());
var later=new FollowUpTaskService(overdue.Store,new FollowClock(new DateTime(2026,11,29,16,0,0,DateTimeKind.Utc)));
Check((await later.ListAsync(read)).Single().IsOverdue,"overdue evaluated on Taiwan Nov30");
Check((await later.UpdateAsync(write,original.FollowUpTaskId,Edit() with{DueDate="2026-11-27"})).IsOverdue,"can retain original overdue date");
await Error(()=>later.UpdateAsync(write,original.FollowUpTaskId,Edit(2) with{DueDate="2026-11-28"}),"INVALID_INPUT",400);
var extended=await later.UpdateAsync(write,original.FollowUpTaskId,Edit(2) with{DueDate="2026-11-30"});
Check(!extended.IsOverdue&&extended.Revision==3,"changed due date must be today/future");
Check(!(await later.CompleteAsync(write,original.FollowUpTaskId,new(3))).IsOverdue,"terminal never overdue");
foreach(var revision in new uint?[]{null,0})
{
    await Error(()=>f.Service.UpdateAsync(write,created.FollowUpTaskId,Edit() with{ExpectedRevision=revision}),"INVALID_INPUT",400);
    await Error(()=>f.Service.CancelAsync(write,created.FollowUpTaskId,new(revision)),"INVALID_INPUT",400);
}
await Error(()=>f.Service.CreateAsync(read,Valid()),"FORBIDDEN",403);
await Error(()=>f.Service.UpdateAsync(read,created.FollowUpTaskId,Edit()),"FORBIDDEN",403);
await Error(()=>f.Service.CompleteAsync(read,created.FollowUpTaskId,new(1)),"FORBIDDEN",403);
await Error(()=>f.Service.CancelAsync(read,created.FollowUpTaskId,new(1)),"FORBIDDEN",403);
await Error(()=>f.Service.ListAsync(write),"FORBIDDEN",403);
await Error(()=>f.Service.CreateAsync(write with{Operation=CaseTrackingOperation.WriteAppointments},Valid()),"FORBIDDEN",403);
await Error(()=>f.Service.ListAsync(read with{CaseId=FIds.OtherCase}),"CASE_NOT_FOUND",404);
await Error(()=>f.Service.CreateAsync(write with{OrganizationId=Guid.NewGuid()},Valid()),"CASE_NOT_FOUND",404);
await Error(()=>f.Service.CompleteAsync(write,Guid.NewGuid(),new(1)),"FOLLOW_UP_TASK_NOT_FOUND",404);
foreach(var s in new[]{"pending","OVERDUE",""," PENDING"})await Error(()=>f.Service.ListAsync(read,status:s),"INVALID_INPUT",400);
foreach(var (p,n) in new[]{(0,20),(100001,20),(1,0),(1,101)})await Error(()=>f.Service.ListAsync(read,p,n),"INVALID_INPUT",400);
Check((await f.Service.ListAsync(read,100000,100)).Count==0,"bounded max page");

// Candidate source rules, composite relationship, immutable source and lifetime uniqueness.
foreach(var result in new[]{"NO_ANSWER","NEEDS_FOLLOW_UP"})
{
    var t=Fixture();var source=t.Store.SeedContact(result);
    var row=await t.Service.CreateAsync(write,Valid() with{SourceContactRecordId=source});
    Check(row.SourceContactRecordId==source&&row.TaskType=="CONTACT","valid source result "+result);
    await Error(()=>t.Service.UpdateAsync(write,row.FollowUpTaskId,Edit() with{TaskType="FORM"}),"SOURCE_CONTACT_REQUIRES_CONTACT",400);
    await Error(()=>t.Service.CreateAsync(write,Valid() with{SourceContactRecordId=source}),"SOURCE_CONTACT_ALREADY_LINKED",409);
    await t.Service.CancelAsync(write,row.FollowUpTaskId,new(1));
    await Error(()=>t.Service.CreateAsync(write,Valid() with{SourceContactRecordId=source}),"SOURCE_CONTACT_ALREADY_LINKED",409);
}
var completeSource=Fixture();var used=completeSource.Store.SeedContact("NO_ANSWER");var usedTask=await completeSource.Service.CreateAsync(write,Valid() with{SourceContactRecordId=used});
await completeSource.Service.CompleteAsync(write,usedTask.FollowUpTaskId,new(1));
await Error(()=>completeSource.Service.CreateAsync(write,Valid() with{SourceContactRecordId=used}),"SOURCE_CONTACT_ALREADY_LINKED",409);
var sources=Fixture();var answered=sources.Store.SeedContact("CONTACTED");var foreignSource=sources.Store.SeedContact("NO_ANSWER",FIds.OtherCase);
var crossOrgSource=sources.Store.SeedContact("NO_ANSWER",FIds.ForeignCase);
await Error(()=>sources.Service.CreateAsync(write,Valid() with{SourceContactRecordId=answered}),"SOURCE_CONTACT_RESULT_NOT_ALLOWED",400);
foreach(var id in new[]{foreignSource,crossOrgSource,Guid.NewGuid()})await Error(()=>sources.Service.CreateAsync(write,Valid() with{SourceContactRecordId=id}),"SOURCE_CONTACT_NOT_FOUND",404);
await Error(()=>sources.Service.CreateAsync(write,Valid() with{TaskType="FORM",SourceContactRecordId=answered}),"SOURCE_CONTACT_REQUIRES_CONTACT",400);
var parallel=Fixture();var parallelSource=parallel.Store.SeedContact("NO_ANSWER");
var outcomes=await Task.WhenAll(Enumerable.Range(0,20).Select(async _=>{try{await parallel.Service.CreateAsync(write,Valid() with{SourceContactRecordId=parallelSource});return "ok";}catch(FollowUpTaskOperationException e){return e.Code;}}));
Check(outcomes.Count(x=>x=="ok")==1&&outcomes.Count(x=>x=="SOURCE_CONTACT_ALREADY_LINKED")==19,"20 concurrent source creates yield exactly one task");
Check(parallel.Store.Rows.Count==1&&parallel.Store.MaxConcurrentTransactions==1,"serialized Case transaction");
var race=Fixture();var raceTask=await race.Service.CreateAsync(write,Valid());
var races=await Task.WhenAll(new Func<Task<FollowUpTaskDto>>[]{()=>race.Service.CompleteAsync(write,raceTask.FollowUpTaskId,new(1)),()=>race.Service.CancelAsync(write,raceTask.FollowUpTaskId,new(1))}
    .Select(async work=>{try{await work();return "ok";}catch(FollowUpTaskOperationException e){return e.Code;}}));
Check(races.Count(x=>x=="ok")==1&&races.Count(x=>x=="REVISION_CONFLICT")==1&&race.Store.Rows[raceTask.FollowUpTaskId].Revision==2,"complete/cancel race has one winner");
foreach(var action in new[]{"create","edit","complete","cancel"})
{
    var t=Fixture();FollowUpTaskDto? row=null;if(action!="create")row=await t.Service.CreateAsync(write,Valid());
    var before=t.Store.Digest();t.Store.Failure="commit";
    try{if(action=="create")await t.Service.CreateAsync(write,Valid());else if(action=="edit")await t.Service.UpdateAsync(write,row!.FollowUpTaskId,Edit());else if(action=="complete")await t.Service.CompleteAsync(write,row!.FollowUpTaskId,new(1));else await t.Service.CancelAsync(write,row!.FollowUpTaskId,new(1));throw new Exception("Expected commit failure");}
    catch(IOException){Check(t.Store.Digest()==before&&t.Store.Rollbacks==1,"rollback: "+action);}
}
var cancelled=Fixture();using(var cts=new CancellationTokenSource())
{
    cts.Cancel();try{await cancelled.Service.CreateAsync(write,Valid(),cts.Token);throw new Exception("Expected cancellation");}
    catch(OperationCanceledException){Check(cancelled.Store.Rows.Count==0,"cancelled request never publishes");}
}
var dtoFailure=new MemoryFollowUpStore();
try{await new FollowUpTaskService(dtoFailure,new FailingDtoClock()).CreateAsync(write,Valid());throw new Exception("Expected DTO clock failure");}
catch(IOException){Check(dtoFailure.Rows.Count==0&&dtoFailure.Rollbacks==1,"all response preparation finishes before commit");}
var sorted=Fixture();
foreach(var (n,date,priority,status) in new[]{(1,"2026-11-25","HIGH","PENDING"),(2,"2026-11-28","HIGH","PENDING"),(3,"2026-11-24","NORMAL","PENDING"),
    (4,"2026-11-27","NORMAL","PENDING"),(5,"2026-11-20","HIGH","COMPLETED"),(6,"2026-11-22","NORMAL","CANCELLED"),(7,"2026-11-27","NORMAL","PENDING")})
{
    var row=await sorted.Service.CreateAsync(write,Valid());var entity=sorted.Store.Rows[row.FollowUpTaskId];sorted.Store.Rows.Remove(row.FollowUpTaskId);
    entity.FollowUpTaskId=Guid.Parse($"83000000-0000-4000-8000-{n:000000000000}");entity.DueDate=DateOnly.ParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture);entity.Priority=priority;entity.Status=status;sorted.Store.Rows.Add(entity.FollowUpTaskId,entity);
}
Check((await sorted.Service.ListAsync(read)).Select(x=>x.FollowUpTaskId.ToString()[^1]).SequenceEqual(new[]{'1','2','3','4','7','5','6'}),"pending, pending-high, pending-overdue, due, stable ID order");
Check((await sorted.Service.ListAsync(read,2,2)).Select(x=>x.FollowUpTaskId.ToString()[^1]).SequenceEqual(new[]{'3','4'}),"global sort before page");
Check((await sorted.Service.ListAsync(read,1,1,"COMPLETED")).Single().FollowUpTaskId.ToString()[^1]=='5',"filter before page");
Check((await sorted.Service.ListAsync(read,status:"PENDING")).Count==5&&(await sorted.Service.ListAsync(read,status:"CANCELLED")).Count==1,"all exact filters");
Check((await sorted.Service.ListAsync(read)).Where(x=>x.Status!="PENDING").All(x=>!x.IsOverdue),"terminal dates don't become OVERDUE states");
var deny=new DenyAllCaseTrackingAccessAuthorizer();
await Error(()=>deny.AuthorizeFollowUpTaskReadAsync(new(),FIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);
await Error(()=>deny.AuthorizeFollowUpTaskWriteAsync(new(),FIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);
ICaseTrackingAccessAuthorizer legacy=new LegacyFollowScope();
await Error(()=>legacy.AuthorizeFollowUpTaskWriteAsync(new(),FIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);

using(var db=new ApplicationDbContextFactory().CreateDbContext([]))
{
    var model=db.GetService<IDesignTimeModel>().Model;var e=model.FindEntityType(typeof(FollowUpTask))!;var contact=model.FindEntityType(typeof(ContactRecord))!;
    Check(model.GetRelationalModel().Tables.Count()==23&&e.GetProperties().Count()==14,"23 tables / exact 14 task fields");
    Check(e.FindProperty("Revision")!.IsConcurrencyToken,"Revision concurrency token");
    Check(e.GetForeignKeys().Count()==4&&e.GetForeignKeys().All(fk=>fk.DeleteBehavior==DeleteBehavior.Restrict),"4 Restrict FKs");
    var sourceFk=e.GetForeignKeys().Single(fk=>fk.GetConstraintName()=="fk_follow_up_tasks_source_case");
    Check(sourceFk.Properties.Select(p=>p.Name).SequenceEqual(new[]{"SourceContactRecordId","CaseId"})&&sourceFk.PrincipalKey.Properties.Select(p=>p.Name).SequenceEqual(new[]{"ContactRecordId","CaseId"}),"same-Case composite FK");
    Check(contact.GetKeys().Single(k=>!k.IsPrimaryKey()).GetName()=="uq_contact_records_case","explicit ContactRecord alternate key");
    Check(e.GetIndexes().Count()==4&&e.GetIndexes().Single(i=>i.GetDatabaseName()=="uq_follow_up_tasks_source").IsUnique,"source lifetime uniqueness + actor/case indexes");
    Check(e.GetCheckConstraints().Count()==5&&e.FindProperty("TaskName")!.GetMaxLength()==100&&e.FindProperty("Note")!.GetMaxLength()==500,"checks and lengths");
    Check(e.FindProperty("SourceContactRecordId")!.IsNullable&&e.FindProperty("Note")!.IsNullable&&e.GetProperties().Count(p=>p.IsNullable)==2,"only source/note nullable");
    foreach(var p in e.GetProperties().Where(p=>p.ClrType==typeof(Guid)||p.ClrType==typeof(Guid?)))Check(p.GetColumnType()=="char(36)"&&p.GetCollation()=="ascii_bin","UUID mapping "+p.Name);
    var assembly=db.GetService<IMigrationsAssembly>();var snapshot=db.GetService<IModelRuntimeInitializer>().Initialize(assembly.ModelSnapshot!.Model,true);
    var ops=db.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot.GetRelationalModel(),model.GetRelationalModel());
    Check(snapshot.GetRelationalModel().Tables.Count()==15&&assembly.Migrations.Count==4&&ops.Count==43,"38 base + 1 table/4 indexes = 43; contact AK embedded");
    var contactCreate=ops.OfType<CreateTableOperation>().Single(t=>t.Name=="contact_records");
    Check(contactCreate.UniqueConstraints.Single().Name=="uq_contact_records_case","expected UC-08 change inside pending ContactRecord CreateTable");
    var ef=new EfFollowUpTaskStore(db);var query=(IQueryable<FollowUpTask>)typeof(EfFollowUpTaskStore).GetMethod("Records",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(ef,[read,new DateOnly(2026,11,27),"PENDING"])!;
    var sql=query.Skip(2).Take(2).ToQueryString();
    Check(sql.Contains("organization_id")&&sql.Contains("case_id")&&sql.Contains("EXISTS")&&sql.Contains("ORDER BY")&&sql.Contains("LIMIT"),"real scoped SQL, order before limit");
    Check(sql.Contains("priority")&&sql.Contains("due_date")&&sql.Contains("follow_up_task_id")&&sql.Contains("PENDING"),"real priority/date/stable ID/filter SQL");
    db.Cases.Add(new CaseRecord{CaseId=FIds.OtherCase});
    try{await ef.OpenAsync(write,default);throw new Exception("Expected clean UoW guard");}
    catch(InvalidOperationException ex){Check(ex.Message.Contains("clean unit of work"),"never flush another module's changes before DB open");}
}
var registrations=new ServiceCollection();registrations.AddContactRecordModule();registrations.AddAppointmentModule();registrations.AddFollowUpTaskModule();
Check(registrations.Single(d=>d.ServiceType==typeof(ICaseTrackingAccessAuthorizer)).ImplementationType==typeof(DenyAllCaseTrackingAccessAuthorizer),"shared production DenyAll");
Check(registrations.Single(d=>d.ServiceType==typeof(IFollowUpTaskStore)).ImplementationType==typeof(EfFollowUpTaskStore),"no fake Store in production module");

var httpStore=new MemoryFollowUpStore();var scope=new FollowScope();
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=[],EnvironmentName="Testing"});builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers().AddApplicationPart(typeof(CaseFollowUpTasksController).Assembly);
builder.Services.AddAuthentication("follow-test").AddScheme<AuthenticationSchemeOptions,FollowAuthentication>("follow-test",_=>{});
builder.Services.AddSingleton<IPermissionService,FollowPermissions>();builder.Services.AddPermissionAuthorization();
builder.Services.AddSingleton<IFollowUpTaskStore>(httpStore);builder.Services.AddSingleton<ICaseTrackingAccessAuthorizer>(scope);builder.Services.AddSingleton<TimeProvider>(new FollowClock());builder.Services.AddFollowUpTaskModule();
builder.Services.AddSingleton(new StaffSessionOptions(["https://trusted.example"]));builder.Services.AddAntiforgery(o=>o.HeaderName="X-EarlyCare-CSRF");
var app=builder.Build();app.UseMiddleware<PermissionLookupExceptionMiddleware>();app.UseAuthentication();app.UseMiddleware<StaffCookieCsrfMiddleware>();app.UseAuthorization();app.MapControllers();await app.StartAsync();
try
{
    using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
    var jsonOptions=new JsonSerializerOptions(JsonSerializerDefaults.Web);string Json(object o)=>JsonSerializer.Serialize(o,jsonOptions);
    async Task<string> Http(HttpMethod method,int expected,string? payload=null,string? identity="all",Guid? caseId=null,string suffix="",string? code=null,string? cookie=null,string? origin=null)
    {
        using var req=new HttpRequestMessage(method,$"/api/cases/{caseId??FIds.Case}/follow-up-tasks"+suffix);
        if(identity!=null)req.Headers.Add("X-Follow-Test",identity);if(payload!=null)req.Content=new StringContent(payload,Encoding.UTF8,"application/json");
        if(cookie!=null)req.Headers.Add("Cookie",cookie);if(origin!=null)req.Headers.Add("Origin",origin);
        using var res=await client.SendAsync(req);var body=await res.Content.ReadAsStringAsync();
        Check((int)res.StatusCode==expected,$"HTTP {method} {suffix}/{identity}: expected {expected}, got {res.StatusCode}: {body}");
        if(code!=null)Check(body.Contains(code),"safe code "+code);Check(!body.Contains("SECRET-FAILURE"),"no internal details");return body;
    }
    var payload=Json(Valid());Check(await Http(HttpMethod.Get,200)=="[]","HTTP empty array");
    var dto=JsonSerializer.Deserialize<FollowUpTaskDto>(await Http(HttpMethod.Post,201,payload),jsonOptions)!;var id=dto.FollowUpTaskId;
    Check(dto.Status=="PENDING"&&dto.Priority=="NORMAL"&&dto.CreatedByUserId==FIds.User&&dto.CreatedAtUtc==FollowClock.Utc,"HTTP default and trusted audit");
    await Http(HttpMethod.Put,200,Json(Edit()),suffix:"/"+id);
    await Http(HttpMethod.Put,409,Json(Edit()),suffix:"/"+id,code:"REVISION_CONFLICT");
    foreach(var (method,suffix,body) in new[]{(HttpMethod.Get,"",(string?)null),(HttpMethod.Post,"",payload),(HttpMethod.Put,"/"+id,Json(Edit(2))),
        (HttpMethod.Post,"/"+id+"/complete",Json(new FollowUpTaskRevisionRequest(2))),(HttpMethod.Post,"/"+id+"/cancel",Json(new FollowUpTaskRevisionRequest(2)))})
    {
        await Http(method,401,body,identity:null,suffix:suffix);var calls=scope.Calls;
        await Http(method,403,body,identity:"none",suffix:suffix);Check(scope.Calls==calls,"no Permission stops before Scope");
        foreach(var role in new[]{"parent","teacher","admin"})await Http(method,403,body,identity:role,suffix:suffix);
        foreach(var other in new[]{FIds.OtherCase,FIds.ForeignCase,Guid.NewGuid()})await Http(method,404,body,caseId:other,suffix:suffix,code:"CASE_NOT_FOUND");
        await Http(method,503,body,identity:"fault",suffix:suffix,code:"AUTHORIZATION_UNAVAILABLE");
        foreach(var mode in new[]{"deny","wrong-case","wrong-actor","wrong-operation"}){scope.Mode=mode;await Http(method,403,body,suffix:suffix,code:mode=="deny"?"CASE_ACCESS_NOT_INTEGRATED":"FORBIDDEN");}
        scope.Mode="normal";
    }
    await Http(HttpMethod.Get,200,identity:"read");await Http(HttpMethod.Get,200,identity:"medical");
    await Http(HttpMethod.Post,403,payload,identity:"read");await Http(HttpMethod.Get,403,identity:"write");
    await Http(HttpMethod.Get,403,identity:"contact-only");await Http(HttpMethod.Get,403,identity:"appointment-only");
    foreach(var suffix in new[]{"?status=pending","?status=OVERDUE","?page=0","?page=x","?pageSize=101"})await Http(HttpMethod.Get,400,suffix:suffix,code:"INVALID_INPUT");
    var source=httpStore.SeedContact("NO_ANSWER");var linkedPayload=Json(Valid() with{SourceContactRecordId=source});
    var linked=JsonSerializer.Deserialize<FollowUpTaskDto>(await Http(HttpMethod.Post,201,linkedPayload),jsonOptions)!;
    await Http(HttpMethod.Post,409,linkedPayload,code:"SOURCE_CONTACT_ALREADY_LINKED");
    var httpForeignSource=httpStore.SeedContact("NO_ANSWER",FIds.OtherCase);var contacted=httpStore.SeedContact("CONTACTED");
    await Http(HttpMethod.Post,404,Json(Valid() with{SourceContactRecordId=httpForeignSource}),code:"SOURCE_CONTACT_NOT_FOUND");
    await Http(HttpMethod.Post,400,Json(Valid() with{SourceContactRecordId=contacted}),code:"SOURCE_CONTACT_RESULT_NOT_ALLOWED");
    var foreign=MemoryFollowUpStore.Clone(httpStore.Rows[id]);foreign.FollowUpTaskId=Guid.NewGuid();foreign.CaseId=FIds.OtherCase;httpStore.Rows.Add(foreign.FollowUpTaskId,foreign);
    foreach(var action in new[]{"","/complete","/cancel"})await Http(action==""?HttpMethod.Put:HttpMethod.Post,404,action==""?Json(Edit(2)):Json(new FollowUpTaskRevisionRequest(2)),suffix:"/"+foreign.FollowUpTaskId+action,code:"FOLLOW_UP_TASK_NOT_FOUND");
    foreach(var bad in new[]{"{}","null","{",payload[..^1]+",\"createdByUserId\":\""+Guid.NewGuid()+"\"}",payload[..^1]+",\"status\":\"COMPLETED\"}",payload[..^1]+",\"taskId\":\""+Guid.NewGuid()+"\"}"})await Http(HttpMethod.Post,400,bad,code:"INVALID_INPUT");
    await Http(HttpMethod.Put,400,Json(Edit(2))[..^1]+",\"sourceContactRecordId\":null}",suffix:"/"+id,code:"INVALID_INPUT");
    await Http(HttpMethod.Post,400,"{}",suffix:"/"+id+"/complete",code:"INVALID_INPUT");
    foreach(var (method,suffix,body) in new[]{(HttpMethod.Post,"",payload),(HttpMethod.Put,"/"+id,Json(Edit(2))),
        (HttpMethod.Post,"/"+id+"/complete",Json(new FollowUpTaskRevisionRequest(2))),(HttpMethod.Post,"/"+id+"/cancel",Json(new FollowUpTaskRevisionRequest(2)))})
        await Http(method,403,body,suffix:suffix,cookie:"__Host-earlycare-staff=test",origin:"https://trusted.example",code:"CSRF_VALIDATION_FAILED");
    await Http(HttpMethod.Post,403,payload,cookie:"__Host-earlycare-staff=test",code:"ORIGIN_REQUIRED");
    await Http(HttpMethod.Post,403,payload,cookie:"__Host-earlycare-staff=test",origin:"https://evil.example",code:"INVALID_ORIGIN");
    var before=httpStore.Digest();httpStore.Failure="commit";
    await Http(HttpMethod.Put,500,Json(Edit(2)),suffix:"/"+id,code:"INTERNAL_ERROR");Check(httpStore.Digest()==before,"HTTP rollback");
    httpStore.Failure="list";await Http(HttpMethod.Get,503,code:"SERVICE_UNAVAILABLE");httpStore.Failure=null;
    var done=JsonSerializer.Deserialize<FollowUpTaskDto>(await Http(HttpMethod.Post,200,Json(new FollowUpTaskRevisionRequest(2)),suffix:"/"+id+"/complete"),jsonOptions)!;
    Check(done.Status=="COMPLETED"&&done.Revision==3,"HTTP complete");
    await Http(HttpMethod.Post,409,Json(new FollowUpTaskRevisionRequest(3)),suffix:"/"+id+"/cancel",code:"FOLLOW_UP_TASK_NOT_PENDING");
    await Http(HttpMethod.Post,200,Json(new FollowUpTaskRevisionRequest(1)),suffix:"/"+linked.FollowUpTaskId+"/cancel");
    await Http(HttpMethod.Post,409,linkedPayload,code:"SOURCE_CONTACT_ALREADY_LINKED");
    foreach(var method in new[]{HttpMethod.Delete,HttpMethod.Patch})await Http(method,405,suffix:"/"+id);
}
finally{await app.StopAsync();await app.DisposeAsync();}
Console.WriteLine($"PASS: {checks} UC-08 checks; service/source rules, synthetic transactions/concurrency/rollback, MVC/Permission/CSRF doubles, metadata/SQL. No MySQL acceptance.");

static class FIds
{
    public static readonly Guid Case=Guid.Parse("81000000-0000-4000-8000-000000000001"),OtherCase=Guid.Parse("81000000-0000-4000-8000-000000000002"),ForeignCase=Guid.Parse("81000000-0000-4000-8000-000000000003"),Organization=Guid.Parse("82000000-0000-4000-8000-000000000001");
    public static readonly Guid User=FollowPermissions.Id("all");
}
sealed class FollowClock(DateTime? now=null):TimeProvider
{
    public static DateTime Utc=>new(2026,11,26,16,10,0,DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow()=>new(now??Utc);
}
sealed class FailingDtoClock:TimeProvider
{
    private int calls;
    public override DateTimeOffset GetUtcNow(){if(++calls==4)throw new IOException("Synthetic DTO clock failure");return new(FollowClock.Utc);}
}
sealed class MemoryFollowUpStore:IFollowUpTaskStore
{
    public Dictionary<Guid,FollowUpTask> Rows{get;}=[];public Dictionary<Guid,ContactRecord> Contacts{get;}=[];
    public string? Failure{get;set;} public int Opened{get;private set;} public int Rollbacks{get;private set;} public int MaxConcurrentTransactions{get;private set;} private int current;
    private readonly SemaphoreSlim gate=new(1,1);
    public static T Clone<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    public Guid SeedContact(string result,Guid? caseId=null){var id=Guid.NewGuid();Contacts.Add(id,new ContactRecord{ContactRecordId=id,CaseId=caseId??FIds.Case,ContactResult=result});return id;}
    public string Digest()=>JsonSerializer.Serialize(new{Rows=Rows.OrderBy(x=>x.Key),Contacts=Contacts.OrderBy(x=>x.Key)});
    private static bool Visible(CaseTrackingAccess a)=>a.CaseId==FIds.Case&&a.OrganizationId==FIds.Organization;
    public async Task<IReadOnlyList<FollowUpTask>?> ListAsync(CaseTrackingAccess a,DateOnly today,string? status,int skip,int take,CancellationToken ct)
    {
        if(Failure=="list")throw new TimeoutException("SECRET-FAILURE");await gate.WaitAsync(ct);
        try{return !Visible(a)?null:Rows.Values.Where(t=>t.CaseId==a.CaseId&&(status==null||t.Status==status))
            .OrderByDescending(t=>t.Status=="PENDING").ThenByDescending(t=>t.Status=="PENDING"&&t.Priority=="HIGH")
            .ThenByDescending(t=>t.Status=="PENDING"&&t.DueDate<today).ThenBy(t=>t.DueDate).ThenBy(t=>t.FollowUpTaskId.ToString(),StringComparer.Ordinal).Skip(skip).Take(take).Select(Clone).ToArray();}
        finally{gate.Release();}
    }
    public async Task<IFollowUpTaskTransaction?> OpenAsync(CaseTrackingAccess a,CancellationToken ct)
    {
        if(!Visible(a))return null;await gate.WaitAsync(ct);Opened++;current++;MaxConcurrentTransactions=Math.Max(MaxConcurrentTransactions,current);return new Transaction(this,a);
    }
    private sealed class Transaction(MemoryFollowUpStore owner,CaseTrackingAccess access):IFollowUpTaskTransaction
    {
        private readonly Dictionary<Guid,FollowUpTask> rows=owner.Rows.ToDictionary(x=>x.Key,x=>Clone(x.Value));private bool committed;
        public Task<FollowUpTask?> FindAsync(Guid id,CancellationToken ct)=>Task.FromResult(rows.TryGetValue(id,out var row)&&row.CaseId==access.CaseId?row:null);
        public Task<ContactRecord?> SourceAsync(Guid id,CancellationToken ct)=>Task.FromResult(owner.Contacts.TryGetValue(id,out var c)&&c.CaseId==access.CaseId?Clone(c):null);
        public Task<FollowUpTask?> FindBySourceAsync(Guid id,CancellationToken ct)=>Task.FromResult(rows.Values.SingleOrDefault(t=>t.CaseId==access.CaseId&&t.SourceContactRecordId==id));
        public void Add(FollowUpTask t)=>rows.Add(t.FollowUpTaskId,t);
        public async Task CommitAsync(CancellationToken ct)
        {
            await Task.Yield();ct.ThrowIfCancellationRequested();
            if(owner.Failure=="commit")throw new IOException("SECRET-FAILURE");
            if(rows.Values.Where(t=>t.SourceContactRecordId!=null).GroupBy(t=>(t.SourceContactRecordId,t.CaseId)).Any(g=>g.Count()>1))throw new FollowUpTaskOperationException("SOURCE_CONTACT_ALREADY_LINKED","conflict",409);
            foreach(var t in rows.Values.Where(t=>t.SourceContactRecordId!=null))
                if(!owner.Contacts.TryGetValue(t.SourceContactRecordId!.Value,out var c)||c.CaseId!=t.CaseId)throw new Exception("Synthetic composite FK violation");
            owner.Rows.Clear();foreach(var row in rows)owner.Rows.Add(row.Key,Clone(row.Value));committed=true;
        }
        public ValueTask DisposeAsync(){if(!committed)owner.Rollbacks++;owner.current--;owner.gate.Release();return ValueTask.CompletedTask;}
    }
}
sealed class LegacyFollowScope:ICaseTrackingAccessAuthorizer
{
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Task.FromResult(new CaseTrackingAccess(id,FIds.User,FIds.Organization,CaseTrackingOperation.ReadContactRecords));
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Task.FromResult(new CaseTrackingAccess(id,FIds.User,FIds.Organization,CaseTrackingOperation.CreateContactRecord));
    public Task<CaseTrackingAccess> AuthorizeAppointmentWriteAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Task.FromResult(new CaseTrackingAccess(id,FIds.User,FIds.Organization,CaseTrackingOperation.WriteAppointments));
}
sealed class FollowScope:ICaseTrackingAccessAuthorizer
{
    public string Mode{get;set;}="normal";public int Calls{get;private set;}
    private Task<CaseTrackingAccess> Allow(ClaimsPrincipal u,Guid id,CaseTrackingOperation op)
    {
        Calls++;if(Mode=="deny")throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED","無法執行此操作。",403);
        if(id!=FIds.Case)throw new FollowUpTaskOperationException("CASE_NOT_FOUND","找不到可存取的個案。",404);
        return Task.FromResult(new CaseTrackingAccess(Mode=="wrong-case"?FIds.OtherCase:id,Mode=="wrong-actor"?Guid.NewGuid():Guid.Parse(u.FindFirst("userId")!.Value),FIds.Organization,Mode=="wrong-operation"?CaseTrackingOperation.ReadAppointments:op));
    }
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>throw new ContactRecordOperationException("FORBIDDEN","denied",403);
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>throw new ContactRecordOperationException("FORBIDDEN","denied",403);
    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Allow(u,id,CaseTrackingOperation.ReadFollowUpTasks);
    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskWriteAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Allow(u,id,CaseTrackingOperation.WriteFollowUpTasks);
}
sealed class FollowPermissions:IPermissionService
{
    public static Guid Id(string v)=>new(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(v)).AsSpan(0,16));
    public Task<IReadOnlyList<string>> GetPermissionsAsync(Guid id,CancellationToken ct=default)=>Task.FromResult<IReadOnlyList<string>>([]);
    public Task<bool> HasPermissionAsync(Guid id,string code,CancellationToken ct=default)
    {
        if(id==Id("fault"))throw new PermissionLookupException();
        return Task.FromResult(new[]{"all","medical","parent","teacher","admin"}.Any(x=>id==Id(x))||id==Id("read")&&code=="case.follow_up_task.read"||id==Id("write")&&code=="case.follow_up_task.write"||id==Id("contact-only")&&code=="case.contact_record.read"||id==Id("appointment-only")&&code=="case.appointment.write");
    }
}
sealed class FollowAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var v=Request.Headers["X-Follow-Test"].ToString();if(v=="")return Task.FromResult(AuthenticateResult.NoResult());
        var role=v switch{"parent"=>"PARENT","teacher"=>"TEACHER","admin"=>"ADMIN","medical"=>"MEDICAL_STAFF",_=>"CASE_MANAGER"};
        var identity=new ClaimsIdentity([new Claim("userId",FollowPermissions.Id(v).ToString()),new Claim("role",role)],Scheme.Name,"userId","role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name)));
    }
}
