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

// Offline synthetic transaction coordination + isolated loopback MVC. No real MySQL or runtime secrets.
int checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; }
async Task Error(Func<Task> work, string code, int status)
{
    try { await work(); throw new Exception("Expected " + code); }
    catch (AppointmentOperationException e) { Check(e.Code == code && e.Status == status, code); }
    catch (ContactRecordOperationException e) { Check(e.Code == code && e.Status == status, code); }
}
var read = new CaseTrackingAccess(AppIds.Case, AppIds.User, AppIds.Organization, CaseTrackingOperation.ReadAppointments);
var write = read with { Operation = CaseTrackingOperation.WriteAppointments };
CreateAppointmentRequest Valid() => new("2026-11-27", "00:00", "INITIAL", "備註");
UpdateAppointmentRequest Edit(uint revision = 1) => new("2026-11-28", "08:30", "FOLLOW_UP", "更改\r\n保留觀察", revision);
(MemoryAppointmentStore Store, AppointmentService Service) Fixture() { var s = new MemoryAppointmentStore(); return (s, new(s, new AppointmentClock())); }

var f = Fixture();
Check((await f.Service.ListAsync(read)).Count == 0, "empty case returns []");
var created = await f.Service.CreateAsync(write, Valid());
Check(created.Status == "SCHEDULED" && created.Revision == 1 && created.History.Count == 1, "create + history");
Check(created.AssessmentDate == new DateOnly(2026, 11, 27) && created.AssessmentTime == "00:00", "Taipei today; allow elapsed time today");
Check(created.CreatedByUserId == AppIds.User && created.UpdatedByUserId == AppIds.User && created.CreatedAtUtc == AppointmentClock.Utc && created.CreatedAtUtc == created.UpdatedAtUtc, "trusted actor UTC");
Check(created.History[0].ChangeType == "CREATED" && created.History[0].Before == null && created.History[0].After.Revision == 1, "created snapshot");
var changed = await f.Service.UpdateAsync(write, created.AppointmentId, Edit());
Check(changed.Revision == 2 && changed.History.Count == 2 && changed.CreatedAtUtc == created.CreatedAtUtc, "edit increases revision, preserves creation");
Check(changed.History[1].Before == created.History[0].After && changed.History[1].After.Note == "更改\r\n保留觀察", "full before/after chain");
await Error(() => f.Service.UpdateAsync(write, created.AppointmentId, Edit(1)), "REVISION_CONFLICT", 409);
await Error(() => f.Service.CancelAsync(write, created.AppointmentId, new(1)), "REVISION_CONFLICT", 409);
var cancelled = await f.Service.CancelAsync(write, created.AppointmentId, new(2));
Check(cancelled.Status == "CANCELLED" && cancelled.Revision == 3 && cancelled.History.Count == 3, "cancel + history");
Check(cancelled.AssessmentDate == changed.AssessmentDate && cancelled.AssessmentTime == changed.AssessmentTime && cancelled.Note == changed.Note, "cancel preserves original business data");
Check(cancelled.History[2].ChangeType == "CANCELLED" && cancelled.History[2].Before == changed.History[1].After, "cancel before/after");
await Error(() => f.Service.UpdateAsync(write, created.AppointmentId, Edit(3)), "APPOINTMENT_NOT_SCHEDULED", 409);
await Error(() => f.Service.CancelAsync(write, created.AppointmentId, new(3)), "APPOINTMENT_NOT_SCHEDULED", 409);
var replacement = await f.Service.CreateAsync(write, Valid());
Check(replacement.AppointmentId != created.AppointmentId && f.Store.Rows.Count == 2 && f.Store.Changes.Count == 4, "new UUID after cancellation, old row/history retained");
await Error(() => f.Service.CreateAsync(write, Valid()), "ACTIVE_APPOINTMENT_EXISTS", 409);
Check((await f.Service.ListAsync(read)).Count == 2, "list includes cancelled records");
Check((await f.Service.ListAsync(read, 2, 1)).Count == 1 && (await f.Service.ListAsync(read, 3, 1)).Count == 0, "pagination");
var ordered = await f.Service.ListAsync(read);
var orderKeys = ordered.Select(x => $"{x.AssessmentDate:yyyy-MM-dd}T{x.AssessmentTime}:{x.AppointmentId:D}").ToArray();
Check(orderKeys.SequenceEqual(orderKeys.OrderByDescending(x => x, StringComparer.Ordinal)), "date/time/ID order");
foreach (var type in new[] { "INITIAL", "FOLLOW_UP", "OTHER", "EARLY_INTERVENTION" })
{
    var t = Fixture(); var a = await t.Service.CreateAsync(write, Valid() with { AssessmentType = type });
    Check(a.AssessmentType == type && a.History[0].After.AssessmentType == type, "all 4 assessment types");
}
foreach (var request in new[] { Valid() with { AssessmentDate = null }, Valid() with { AssessmentTime = null }, Valid() with { AssessmentType = null },
    Valid() with { AssessmentDate = "" }, Valid() with { AssessmentTime = "" }, Valid() with { AssessmentType = "" },
    Valid() with { AssessmentDate = "2026-11-26" }, Valid() with { AssessmentDate = "2026-02-29" }, Valid() with { AssessmentDate = "2026-11-31" },
    Valid() with { AssessmentDate = "2026-1-01" }, Valid() with { AssessmentDate = "2026/11/27" }, Valid() with { AssessmentDate = "0001-01-01" },
    Valid() with { AssessmentDate = "10000-01-01" }, Valid() with { AssessmentDate = " 2026-11-27" },
    Valid() with { AssessmentTime = "24:00" }, Valid() with { AssessmentTime = "12:60" }, Valid() with { AssessmentTime = "1:00" },
    Valid() with { AssessmentTime = "00:00:00" }, Valid() with { AssessmentType = "initial" }, Valid() with { AssessmentType = "UNKNOWN" },
    Valid() with { Note = new string('中',501) }, Valid() with { Note = new string(' ',501) } })
{
    var t = Fixture(); await Error(() => t.Service.CreateAsync(write, request), "INVALID_INPUT", 400);
    Check(t.Store.Opened == 0 && t.Store.Rows.Count == 0, "invalid input rejected before transaction");
}
await Error(() => f.Service.CreateAsync(write, null), "INVALID_INPUT", 400);
foreach (var note in new string?[] { null, "", " \t\r\n", new string('中',500), string.Concat(Enumerable.Repeat("😀",250)), "  第一行\r\n第二行\n第三行\r第四行  " })
{
    var t = Fixture(); var a = await t.Service.CreateAsync(write, Valid() with { Note = note });
    Check(a.Note == (string.IsNullOrWhiteSpace(note) ? null : note.Trim()), "note max/Unicode/CRLF and outer trim");
    Check(a.History[0].After.Note == a.Note, "snapshot preserves note exactly");
}
Check((await Fixture().Service.CreateAsync(write, Valid() with { AssessmentDate = "2028-02-29", AssessmentTime = "23:59" })).AssessmentDate.Year == 2028, "future leap date allowed");
foreach (var rev in new uint?[] { null, 0 })
{
    await Error(() => f.Service.UpdateAsync(write, replacement.AppointmentId, Edit() with { ExpectedRevision = rev }), "INVALID_INPUT", 400);
    await Error(() => f.Service.CancelAsync(write, replacement.AppointmentId, new(rev)), "INVALID_INPUT", 400);
}
await Error(() => f.Service.UpdateAsync(write, Guid.NewGuid(), Edit()), "APPOINTMENT_NOT_FOUND", 404);
await Error(() => f.Service.CancelAsync(write, Guid.NewGuid(), new(1)), "APPOINTMENT_NOT_FOUND", 404);
await Error(() => f.Service.ListAsync(read with { CaseId = AppIds.OtherCase }), "CASE_NOT_FOUND", 404);
await Error(() => f.Service.CreateAsync(write with { OrganizationId = Guid.NewGuid() }, Valid()), "CASE_NOT_FOUND", 404);
await Error(() => f.Service.CreateAsync(read, Valid()), "FORBIDDEN", 403);
await Error(() => f.Service.UpdateAsync(read, replacement.AppointmentId, Edit()), "FORBIDDEN", 403);
await Error(() => f.Service.CancelAsync(read, replacement.AppointmentId, new(1)), "FORBIDDEN", 403);
await Error(() => f.Service.ListAsync(write), "FORBIDDEN", 403);
await Error(() => f.Service.CreateAsync(write with { Operation = CaseTrackingOperation.CreateContactRecord }, Valid()), "FORBIDDEN", 403);
foreach (var (page,size) in new[] { (0,20),(100001,20),(1,0),(1,101) }) await Error(() => f.Service.ListAsync(read,page,size),"INVALID_INPUT",400);
Check((await f.Service.ListAsync(read,100000,100)).Count==0,"max page safe");
var ties=Fixture();
for(var n=0;n<3;n++)
{
    var item=await ties.Service.CreateAsync(write,Valid());
    if(n<2)await ties.Service.CancelAsync(write,item.AppointmentId,new(1));
}
var tieIds=(await ties.Service.ListAsync(read)).Select(x=>x.AppointmentId.ToString()).ToArray();
Check(tieIds.SequenceEqual(tieIds.OrderByDescending(x=>x,StringComparer.Ordinal)),"same-date/time records use stable ID");
var precision=Fixture();
var precise=await new AppointmentService(precision.Store,new AppointmentClock(AppointmentClock.Utc.AddTicks(7))).CreateAsync(write,Valid());
Check(precise.CreatedAtUtc==AppointmentClock.Utc,"audit precision matches datetime(6)");

// Simulated transactions never publish one side without the other; not a MySQL engine test.
foreach (var failure in new[] { "after-appointment", "commit" })
foreach (var action in new[] { "create", "update", "cancel" })
{
    var t = Fixture(); AppointmentDto? a = null;
    if (action != "create") a = await t.Service.CreateAsync(write, Valid());
    var before = t.Store.Digest(); t.Store.Failure = failure;
    try
    {
        if (action == "create") await t.Service.CreateAsync(write, Valid());
        else if (action == "update") await t.Service.UpdateAsync(write, a!.AppointmentId, Edit());
        else await t.Service.CancelAsync(write, a!.AppointmentId, new(1));
        throw new Exception("Expected simulated commit failure");
    }
    catch (IOException) { Check(t.Store.Digest() == before && t.Store.Rollbacks == 1, "rollback preserves row AND history: " + action + "/" + failure); }
}
var competition = Fixture();
var outcomes = await Task.WhenAll(Enumerable.Range(0,20).Select(async _ =>
{
    try { await competition.Service.CreateAsync(write, Valid()); return "created"; }
    catch (AppointmentOperationException e) { return e.Code; }
}));
Check(outcomes.Count(x=>x=="created")==1 && outcomes.Count(x=>x=="ACTIVE_APPOINTMENT_EXISTS")==19, "20 competing creates yield exactly 1 active appointment");
Check(competition.Store.Rows.Count==1 && competition.Store.Changes.Count==1 && competition.Store.MaxConcurrentTransactions==1,"serialized empty-case creation with one history");
var race = Fixture(); var raceRow = await race.Service.CreateAsync(write, Valid());
var races = await Task.WhenAll(new Func<Task<AppointmentDto>>[] { ()=>race.Service.UpdateAsync(write,raceRow.AppointmentId,Edit()), ()=>race.Service.CancelAsync(write,raceRow.AppointmentId,new(1)) }
    .Select(async work=>{try {await work();return "ok";}catch(AppointmentOperationException e){return e.Code;}}));
Check(races.Count(x=>x=="ok")==1 && races.Count(x=>x=="REVISION_CONFLICT")==1 && race.Store.Changes.Count==2,"edit/cancel expectedRevision race");
var corrupt = Fixture(); var corruptRow=await corrupt.Service.CreateAsync(write,Valid());
corrupt.Store.Changes[0].AfterSnapshotJson="{}";
await Error(()=>corrupt.Service.ListAsync(read),"APPOINTMENT_HISTORY_INCONSISTENT",500);
await Error(()=>corrupt.Service.UpdateAsync(write,corruptRow.AppointmentId,Edit()),"APPOINTMENT_HISTORY_INCONSISTENT",500);
var past = Fixture(); var pastRow=await past.Service.CreateAsync(write,Valid());
// Historical records may be read/cancelled even when business clock has moved forward.
var futureService=new AppointmentService(past.Store,new AppointmentClock(new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc)));
Check((await futureService.ListAsync(read)).Single().AssessmentDate==pastRow.AssessmentDate,"past appointment still visible");
await Error(()=>futureService.UpdateAsync(write,pastRow.AppointmentId,Edit()),"INVALID_INPUT",400);
Check((await futureService.CancelAsync(write,pastRow.AppointmentId,new(1))).Status=="CANCELLED","past appointment can be cancelled");
var defaultAccess=new DenyAllCaseTrackingAccessAuthorizer();
await Error(()=>defaultAccess.AuthorizeAppointmentReadAsync(new(),AppIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);
await Error(()=>defaultAccess.AuthorizeAppointmentWriteAsync(new(),AppIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);
ICaseTrackingAccessAuthorizer legacy=new LegacyContactScope();
await Error(()=>legacy.AuthorizeAppointmentWriteAsync(new(),AppIds.Case,default),"CASE_ACCESS_NOT_INTEGRATED",403);

using(var db=new ApplicationDbContextFactory().CreateDbContext([]))
{
    var model=db.GetService<IDesignTimeModel>().Model;
    Check(model.GetRelationalModel().Tables.Count(t=>t.Name!="follow_up_tasks")==22,"UC-07 baseline 22 tables excluding UC-08");
    var a=model.FindEntityType(typeof(Appointment))!; var h=model.FindEntityType(typeof(AppointmentChange))!;
    Check(a.GetProperties().Count()==13 && h.GetProperties().Count()==8,"13 appointment + 8 change columns");
    Check(a.FindProperty("Revision")!.IsConcurrencyToken,"application-managed revision concurrency token");
    Check(a.FindProperty("ActiveCaseId")!.GetComputedColumnSql()=="CASE WHEN status = 'SCHEDULED' THEN case_id ELSE NULL END" && a.FindProperty("ActiveCaseId")!.GetIsStored()==true,"stored active-case computation");
    Check(a.GetIndexes().Single(i=>i.GetDatabaseName()=="uq_appointments_active_case").IsUnique,"DB unique active appointment");
    Check(h.GetIndexes().Single(i=>i.GetDatabaseName()=="uq_appointment_changes_revision").IsUnique,"unique per-appointment history revision");
    Check(a.GetForeignKeys().Count()==3 && h.GetForeignKeys().Count()==2 && a.GetForeignKeys().Concat(h.GetForeignKeys()).All(x=>x.DeleteBehavior==DeleteBehavior.Restrict),"5 restrict FKs");
    Check(a.GetIndexes().Count()==4 && h.GetIndexes().Count()==2 && a.GetCheckConstraints().Count()==4 && h.GetCheckConstraints().Count()==3,"indexes and checks");
    Check(h.FindProperty("BeforeSnapshotJson")!.IsNullable && !h.FindProperty("AfterSnapshotJson")!.IsNullable && h.FindProperty("AfterSnapshotJson")!.GetColumnType()=="json","controlled JSON nullability");
    foreach(var entity in new[]{a,h}) foreach(var p in entity.GetProperties().Where(p=>p.ClrType==typeof(Guid)||p.ClrType==typeof(Guid?)))
        Check(p.GetColumnType()=="char(36)" && p.GetCollation()=="ascii_bin","UUID mapping "+p.Name);
    var assembly=db.GetService<IMigrationsAssembly>(); var snapshot=db.GetService<IModelRuntimeInitializer>().Initialize(assembly.ModelSnapshot!.Model,true);
    var ops=db.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot.GetRelationalModel(),model.GetRelationalModel())
        .Where(o=>!(o is CreateTableOperation ft && ft.Name=="follow_up_tasks") && !(o is CreateIndexOperation fi && fi.Table=="follow_up_tasks")).ToArray();
    var names=new[]{"appointments","appointment_changes"};
    var own=ops.Where(o=>o is CreateTableOperation t && names.Contains(t.Name) || o is CreateIndexOperation i && names.Contains(i.Table)).ToArray();
    Check(snapshot.GetRelationalModel().Tables.Count()==15 && assembly.Migrations.Count==4 && ops.Length==38 && own.Length==8,"30 existing + 2 tables/6 indexes = 38");
    var ef=new EfAppointmentStore(db);
    var query=(IQueryable<Appointment>)typeof(EfAppointmentStore).GetMethod("Records",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(ef,[read])!;
    var sql=query.Skip(20).Take(20).ToQueryString();
    Check(sql.Contains("organization_id")&&sql.Contains("case_id")&&sql.Contains("EXISTS")&&sql.Contains("LIMIT")&&sql.Contains("assessment_date` DESC"),"real scoped paged appointment SQL");
    Check(sql.Contains("assessment_time` DESC")&&sql.Contains("appointment_id` DESC"),"real time/ID SQL tie ordering");
    var historyQuery=(IQueryable<AppointmentChange>)typeof(EfAppointmentStore).GetMethod("Changes",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(ef,[read,new[]{created.AppointmentId}])!;
    var historySql=historyQuery.ToQueryString();
    Check(historySql.Contains("organization_id")&&historySql.Contains("case_id")&&historySql.Contains("revision"),"history SQL retains case/org scope");
    db.Cases.Add(new CaseRecord{CaseId=AppIds.OtherCase});
    try{await ef.OpenAsync(write,default);throw new Exception("Expected dirty UoW rejection");}
    catch(InvalidOperationException e){Check(e.Message.Contains("clean unit of work"),"EF rejects unrelated pending Case changes before DB open");}
}
var registrations=new ServiceCollection();registrations.AddContactRecordModule();registrations.AddAppointmentModule();
Check(registrations.Single(d=>d.ServiceType==typeof(ICaseTrackingAccessAuthorizer)).ImplementationType==typeof(DenyAllCaseTrackingAccessAuthorizer),"shared production DenyAll unchanged");
Check(registrations.Single(d=>d.ServiceType==typeof(IAppointmentStore)).ImplementationType==typeof(EfAppointmentStore),"production EF Store, no fake");

// Real MVC/authorization middleware, exclusively test identities/scopes/stores on loopback.
var httpStore=new MemoryAppointmentStore();var scope=new AppointmentScope();
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=[],EnvironmentName="Testing"});
builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers().AddApplicationPart(typeof(CaseAppointmentsController).Assembly);
builder.Services.AddAuthentication("app-test").AddScheme<AuthenticationSchemeOptions,AppointmentAuthentication>("app-test",_=>{});
builder.Services.AddSingleton<IPermissionService,AppointmentPermissions>();builder.Services.AddPermissionAuthorization();
builder.Services.AddSingleton<IAppointmentStore>(httpStore);builder.Services.AddSingleton<ICaseTrackingAccessAuthorizer>(scope);
builder.Services.AddSingleton<TimeProvider>(new AppointmentClock());builder.Services.AddAppointmentModule();
builder.Services.AddSingleton(new StaffSessionOptions(["https://trusted.example"]));builder.Services.AddAntiforgery(o=>o.HeaderName="X-EarlyCare-CSRF");
var app=builder.Build();app.UseMiddleware<PermissionLookupExceptionMiddleware>();app.UseAuthentication();app.UseMiddleware<StaffCookieCsrfMiddleware>();app.UseAuthorization();app.MapControllers();
await app.StartAsync();
try
{
    using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
    var jsonOptions=new JsonSerializerOptions(JsonSerializerDefaults.Web);
    string Json(object value)=>JsonSerializer.Serialize(value,jsonOptions);
    async Task<string> Http(HttpMethod method,int expected,string? payload=null,string? identity="all",Guid? caseId=null,string suffix="",string? code=null,string? cookie=null,string? origin=null,string? csrf=null)
    {
        using var req=new HttpRequestMessage(method,$"/api/cases/{caseId??AppIds.Case}/appointments"+suffix);
        if(identity!=null)req.Headers.Add("X-Appointment-Test",identity);
        if(payload!=null)req.Content=new StringContent(payload,Encoding.UTF8,"application/json");
        if(cookie!=null)req.Headers.Add("Cookie",cookie);if(origin!=null)req.Headers.Add("Origin",origin);if(csrf!=null)req.Headers.Add("X-EarlyCare-CSRF",csrf);
        using var res=await client.SendAsync(req);var body=await res.Content.ReadAsStringAsync();
        Check((int)res.StatusCode==expected,$"HTTP {method} {suffix}/{identity}: expected {expected}, got {res.StatusCode}: {body}");
        if(code!=null)Check(body.Contains(code),"safe code "+code);Check(!body.Contains("SECRET-FAILURE"),"no private failure leak");return body;
    }
    var createPayload=Json(Valid());
    Check(await Http(HttpMethod.Get,200)=="[]","HTTP empty array");
    var dto=JsonSerializer.Deserialize<AppointmentDto>(await Http(HttpMethod.Post,201,createPayload),jsonOptions)!;
    var id=dto.AppointmentId;
    Check(dto.CreatedByUserId==AppIds.User&&dto.History.Count==1,"HTTP server audit/history");
    await Http(HttpMethod.Post,409,createPayload,code:"ACTIVE_APPOINTMENT_EXISTS");
    var updated=JsonSerializer.Deserialize<AppointmentDto>(await Http(HttpMethod.Put,200,Json(Edit()),suffix:"/"+id),jsonOptions)!;
    Check(updated.History[1].Before==dto.History[0].After,"HTTP before/after history");
    await Http(HttpMethod.Put,409,Json(Edit()),suffix:"/"+id,code:"REVISION_CONFLICT");
    foreach(var (method,suffix,payload) in new[]{(HttpMethod.Get,"",(string?)null),(HttpMethod.Post,"",createPayload),(HttpMethod.Put,"/"+id,Json(Edit(2))),(HttpMethod.Post,"/"+id+"/cancel",Json(new CancelAppointmentRequest(2)))})
    {
        await Http(method,401,payload,identity:null,suffix:suffix);
        var calls=scope.Calls;await Http(method,403,payload,identity:"none",suffix:suffix);Check(scope.Calls==calls,"missing Permission stops before Scope");
        foreach(var role in new[]{"parent","teacher","admin"})await Http(method,403,payload,identity:role,suffix:suffix);
        foreach(var wrongCase in new[]{AppIds.OtherCase,AppIds.ForeignCase,Guid.NewGuid()})await Http(method,404,payload,caseId:wrongCase,suffix:suffix,code:"CASE_NOT_FOUND");
        await Http(method,503,payload,identity:"fault",suffix:suffix,code:"AUTHORIZATION_UNAVAILABLE");
        foreach(var mode in new[]{"deny","wrong-case","wrong-actor","wrong-operation"})
        {scope.Mode=mode;await Http(method,403,payload,suffix:suffix,code:mode=="deny"?"CASE_ACCESS_NOT_INTEGRATED":"FORBIDDEN");}
        scope.Mode="normal";
    }
    await Http(HttpMethod.Get,200,identity:"read");
    await Http(HttpMethod.Get,200,identity:"medical");
    await Http(HttpMethod.Post,403,createPayload,identity:"read");
    await Http(HttpMethod.Get,403,identity:"write");
    await Http(HttpMethod.Get,403,identity:"contact-only");
    await Http(HttpMethod.Put,404,Json(Edit(2)),suffix:"/"+Guid.NewGuid(),code:"APPOINTMENT_NOT_FOUND");
    await Http(HttpMethod.Post,404,Json(new CancelAppointmentRequest(2)),suffix:"/"+Guid.NewGuid()+"/cancel",code:"APPOINTMENT_NOT_FOUND");
    var foreign=MemoryAppointmentStore.Clone(httpStore.Rows[id]);foreign.AppointmentId=Guid.NewGuid();foreign.CaseId=AppIds.OtherCase;httpStore.Rows.Add(foreign.AppointmentId,foreign);
    await Http(HttpMethod.Put,404,Json(Edit(2)),suffix:"/"+foreign.AppointmentId,code:"APPOINTMENT_NOT_FOUND");
    await Http(HttpMethod.Post,404,Json(new CancelAppointmentRequest(2)),suffix:"/"+foreign.AppointmentId+"/cancel",code:"APPOINTMENT_NOT_FOUND");
    foreach(var q in new[]{"?page=0","?pageSize=101","?page=x"})await Http(HttpMethod.Get,400,suffix:q,code:"INVALID_INPUT");
    foreach(var bad in new[]{"{}","null","{",createPayload[..^1]+",\"createdByUserId\":\""+Guid.NewGuid()+"\"}",createPayload[..^1]+",\"history\":[]}",createPayload[..^1]+",\"status\":\"CANCELLED\"}"})
        await Http(HttpMethod.Post,400,bad,code:"INVALID_INPUT");
    await Http(HttpMethod.Put,400,Json(Edit() with{ExpectedRevision=null}),suffix:"/"+id,code:"INVALID_INPUT");
    await Http(HttpMethod.Post,400,"{}",suffix:"/"+id+"/cancel",code:"INVALID_INPUT");
    foreach(var (method,suffix,payload) in new[]{(HttpMethod.Post,"",createPayload),(HttpMethod.Put,"/"+id,Json(Edit(2))),(HttpMethod.Post,"/"+id+"/cancel",Json(new CancelAppointmentRequest(2)))})
        await Http(method,403,payload,suffix:suffix,cookie:"__Host-earlycare-staff=test",origin:"https://trusted.example",code:"CSRF_VALIDATION_FAILED");
    var before=httpStore.Digest();httpStore.Failure="commit";
    await Http(HttpMethod.Put,500,Json(Edit(2)),suffix:"/"+id,code:"INTERNAL_ERROR");
    Check(httpStore.Digest()==before,"HTTP failure rolled back appointment/history");httpStore.Failure="list";
    await Http(HttpMethod.Get,503,code:"SERVICE_UNAVAILABLE");httpStore.Failure=null;
    var final=JsonSerializer.Deserialize<AppointmentDto>(await Http(HttpMethod.Post,200,Json(new CancelAppointmentRequest(2)),suffix:"/"+id+"/cancel"),jsonOptions)!;
    Check(final.Status=="CANCELLED"&&final.History.Count==3,"HTTP cancellation retains chain");
    await Http(HttpMethod.Post,409,Json(new CancelAppointmentRequest(3)),suffix:"/"+id+"/cancel",code:"APPOINTMENT_NOT_SCHEDULED");
    var again=JsonSerializer.Deserialize<AppointmentDto>(await Http(HttpMethod.Post,201,createPayload),jsonOptions)!;
    Check(again.AppointmentId!=id,"HTTP recreate doesn't overwrite cancelled row");
    foreach(var method in new[]{HttpMethod.Delete,HttpMethod.Patch})await Http(method,405,suffix:"/"+id);
}
finally{await app.StopAsync();await app.DisposeAsync();}
Console.WriteLine($"PASS: {checks} UC-07 checks; synthetic transaction/concurrency/rollback, MVC/Permission/CSRF doubles, metadata/SQL. No real MySQL acceptance.");

static class AppIds
{
    public static readonly Guid Case=Guid.Parse("71000000-0000-4000-8000-000000000001");
    public static readonly Guid OtherCase=Guid.Parse("71000000-0000-4000-8000-000000000002");
    public static readonly Guid ForeignCase=Guid.Parse("71000000-0000-4000-8000-000000000003");
    public static readonly Guid Organization=Guid.Parse("72000000-0000-4000-8000-000000000001");
    public static readonly Guid User=AppointmentPermissions.Id("all");
}
sealed class AppointmentClock(DateTime? now=null):TimeProvider
{
    public static DateTime Utc=>new(2026,11,26,16,10,0,DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow()=>new(now??Utc);
}
sealed class MemoryAppointmentStore:IAppointmentStore
{
    public Dictionary<Guid,Appointment> Rows{get;}=[];
    public List<AppointmentChange> Changes{get;}=[];
    public string? Failure{get;set;}
    public int Opened{get;private set;} public int Rollbacks{get;private set;} public int Commits{get;private set;}
    public int MaxConcurrentTransactions{get;private set;} private int current;
    private readonly SemaphoreSlim gate=new(1,1);
    public static T Clone<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    public string Digest()=>JsonSerializer.Serialize(new{Rows=Rows.OrderBy(x=>x.Key),Changes});
    private static bool Visible(CaseTrackingAccess a)=>a.CaseId==AppIds.Case&&a.OrganizationId==AppIds.Organization;
    public async Task<IReadOnlyList<AppointmentAggregate>?> ListAsync(CaseTrackingAccess a,int skip,int take,CancellationToken ct)
    {
        if(Failure=="list")throw new TimeoutException("SECRET-FAILURE");
        await gate.WaitAsync(ct);
        try{return !Visible(a)?null:Rows.Values.Where(x=>x.CaseId==a.CaseId).OrderByDescending(x=>x.AssessmentDate).ThenByDescending(x=>x.AssessmentTime)
            .ThenByDescending(x=>x.AppointmentId.ToString(),StringComparer.Ordinal).Skip(skip).Take(take)
            .Select(x=>new AppointmentAggregate(Clone(x),Changes.Where(h=>h.AppointmentId==x.AppointmentId).OrderBy(h=>h.Revision).Select(Clone).ToArray())).ToArray();}
        finally{gate.Release();}
    }
    public async Task<IAppointmentTransaction?> OpenAsync(CaseTrackingAccess a,CancellationToken ct)
    {
        if(!Visible(a))return null;
        await gate.WaitAsync(ct);Opened++;current++;MaxConcurrentTransactions=Math.Max(MaxConcurrentTransactions,current);
        return new Transaction(this,a);
    }
    private sealed class Transaction(MemoryAppointmentStore owner,CaseTrackingAccess access):IAppointmentTransaction
    {
        private readonly Dictionary<Guid,Appointment> rows=owner.Rows.ToDictionary(x=>x.Key,x=>Clone(x.Value));
        private readonly List<AppointmentChange> history=owner.Changes.Select(Clone).ToList();
        private bool committed;
        public Task<Appointment?> FindActiveAsync(CancellationToken ct)=>Task.FromResult(rows.Values.SingleOrDefault(a=>a.CaseId==access.CaseId&&a.Status=="SCHEDULED"));
        public Task<Appointment?> FindAsync(Guid id,CancellationToken ct)=>Task.FromResult(rows.TryGetValue(id,out var a)&&a.CaseId==access.CaseId?a:null);
        public Task<IReadOnlyList<AppointmentChange>> HistoryAsync(Guid id,CancellationToken ct)=>Task.FromResult<IReadOnlyList<AppointmentChange>>(history.Where(h=>h.AppointmentId==id).ToArray());
        public void Add(Appointment a)=>rows.Add(a.AppointmentId,a);
        public void AddChange(AppointmentChange c)=>history.Add(c);
        public async Task CommitAsync(CancellationToken ct)
        {
            await Task.Yield();ct.ThrowIfCancellationRequested();
            if(owner.Failure=="after-appointment")throw new IOException("SECRET-FAILURE after appointment stage; before history publish");
            if(rows.Values.Where(a=>a.Status=="SCHEDULED").GroupBy(a=>a.CaseId).Any(g=>g.Count()>1))throw new AppointmentOperationException("ACTIVE_APPOINTMENT_EXISTS","conflict",409);
            if(history.GroupBy(h=>(h.AppointmentId,h.Revision)).Any(g=>g.Count()>1))throw new AppointmentOperationException("REVISION_CONFLICT","conflict",409);
            if(owner.Failure=="commit")throw new IOException("SECRET-FAILURE commit");
            owner.Rows.Clear();foreach(var row in rows)owner.Rows.Add(row.Key,Clone(row.Value));
            owner.Changes.Clear();owner.Changes.AddRange(history.Select(Clone));owner.Commits++;committed=true;
        }
        public ValueTask DisposeAsync(){if(!committed)owner.Rollbacks++;owner.current--;owner.gate.Release();return ValueTask.CompletedTask;}
    }
}
sealed class LegacyContactScope:ICaseTrackingAccessAuthorizer
{
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Task.FromResult(new CaseTrackingAccess(id,AppIds.User,AppIds.Organization,CaseTrackingOperation.ReadContactRecords));
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Task.FromResult(new CaseTrackingAccess(id,AppIds.User,AppIds.Organization,CaseTrackingOperation.CreateContactRecord));
}
sealed class AppointmentScope:ICaseTrackingAccessAuthorizer
{
    public string Mode{get;set;}="normal";public int Calls{get;private set;}
    private Task<CaseTrackingAccess> Allow(ClaimsPrincipal u,Guid id,CaseTrackingOperation op)
    {
        Calls++;if(Mode=="deny")throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED","無法執行此操作。",403);
        if(id!=AppIds.Case)throw new AppointmentOperationException("CASE_NOT_FOUND","找不到可存取的個案。",404);
        return Task.FromResult(new CaseTrackingAccess(Mode=="wrong-case"?AppIds.OtherCase:id,Mode=="wrong-actor"?Guid.NewGuid():Guid.Parse(u.FindFirst("userId")!.Value),AppIds.Organization,
            Mode=="wrong-operation"?CaseTrackingOperation.ReadContactRecords:op));
    }
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>throw new ContactRecordOperationException("FORBIDDEN","denied",403);
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>throw new ContactRecordOperationException("FORBIDDEN","denied",403);
    public Task<CaseTrackingAccess> AuthorizeAppointmentReadAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Allow(u,id,CaseTrackingOperation.ReadAppointments);
    public Task<CaseTrackingAccess> AuthorizeAppointmentWriteAsync(ClaimsPrincipal u,Guid id,CancellationToken ct)=>Allow(u,id,CaseTrackingOperation.WriteAppointments);
}
sealed class AppointmentPermissions:IPermissionService
{
    public static Guid Id(string v)=>new(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(v)).AsSpan(0,16));
    public Task<IReadOnlyList<string>> GetPermissionsAsync(Guid id,CancellationToken ct=default)=>Task.FromResult<IReadOnlyList<string>>([]);
    public Task<bool> HasPermissionAsync(Guid id,string code,CancellationToken ct=default)
    {
        if(id==Id("fault"))throw new PermissionLookupException();
        return Task.FromResult(new[]{"all","medical","parent","teacher","admin"}.Any(x=>id==Id(x))||id==Id("read")&&code=="case.appointment.read"||id==Id("write")&&code=="case.appointment.write"||id==Id("contact-only")&&code=="case.contact_record.read");
    }
}
sealed class AppointmentAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> o,ILoggerFactory log,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(o,log,encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var v=Request.Headers["X-Appointment-Test"].ToString();if(v=="")return Task.FromResult(AuthenticateResult.NoResult());
        var role=v switch{"parent"=>"PARENT","teacher"=>"TEACHER","admin"=>"ADMIN","medical"=>"MEDICAL_STAFF",_=>"CASE_MANAGER"};
        var identity=new ClaimsIdentity([new Claim("userId",AppointmentPermissions.Id(v).ToString()),new Claim("role",role)],Scheme.Name,"userId","role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name)));
    }
}
