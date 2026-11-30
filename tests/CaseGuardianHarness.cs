using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text.Encodings.Web;
using EarlyInterventionCare.Api.Services.Questionnaires;
using System.Security.Claims;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Models.Authentication;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
var checks=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;}
async Task Error(Func<Task> action,string code){try{await action();}catch(CaseAccessException e){Check(e.Code==code,code);return;}throw new Exception("Expected "+code);}
// Disposable SQLite relational store; normalize provider-specific column affinities only.
// Production mapping is separately inspected with Pomelo below. No application DB/secrets touched.
using var conn=new SqliteConnection("Data Source=:memory:");await conn.OpenAsync();
await using var conventionDb=new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
var builder=new ModelBuilder(Microsoft.EntityFrameworkCore.Metadata.Conventions.ConventionSet.CreateConventionSet(conventionDb));builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);AuthorizationSeed.Seed(builder);
foreach(var e in builder.Model.GetEntityTypes())
{
 e.SetCollation(null);
 foreach(var p in e.GetProperties())
 {
  p.SetCollation(null);var t=Nullable.GetUnderlyingType(p.ClrType)??p.ClrType;
  p.SetColumnType(t==typeof(byte[])?"BLOB":t==typeof(bool)||t==typeof(int)||t==typeof(uint)?"INTEGER":"TEXT");
 }
}
var testModel=builder.FinalizeModel();
var options=new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).UseModel(testModel).Options;
await using var db=new ApplicationDbContext(options);await db.Database.EnsureCreatedAsync();
var clock=new Clock();var access=new CaseAccessService(db);var service=new CaseGuardianService(db,access,clock);
var org=new Organization{Id=Guid.NewGuid(),Code="TEST",Name="Test",Status="ACTIVE"};var otherOrg=new Organization{Id=Guid.NewGuid(),Code="OTHER",Name="Other",Status="ACTIVE"};db.Organizations.AddRange(org,otherOrg);await db.SaveChangesAsync();
async Task<CaseActor> Account(string role,string name,string phone,bool verified,Guid organization)
{
 var email=name=="parent"?"guardian@example.invalid":name+"@example.invalid";
 var r=await db.Roles.SingleAsync(x=>x.Name==role);var u=new User{Id=Guid.NewGuid(),RoleId=r.Id,OrganizationId=organization,Username=name,Phone=phone,Email=email,NormalizedEmail=email,EmailVerifiedAtUtc=verified?clock.GetUtcNow().UtcDateTime:null,PasswordHash="test-only-not-a-password"};db.Users.Add(u);await db.SaveChangesAsync();return await access.ActorAsync(Principal(u.Id));
}
ClaimsPrincipal Principal(Guid id)=>new(new ClaimsIdentity(new[]{new Claim("userId",id.ToString()),new Claim("role","ADMIN")},"test"));
var staff=await Account("CASE_MANAGER","staff","0900000000",false,org.Id);var parent=await Account("PARENT","parent","0911111111",true,org.Id);var wrong=await Account("PARENT","wrong","0922222222",true,org.Id);var unverified=await Account("PARENT","unverified","0933333333",false,org.Id);var outsider=await Account("CASE_MANAGER","outsider","0944444444",false,otherOrg.Id);
Check(parent.Role=="PARENT","DB role wins over forged claim");
var c=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="測試孩子",BirthDate=new(2022,1,1),Sex="UNKNOWN"});Check(c.CaseStatus=="NEW","new case state");
await CaseCreateIntegrationChecks.ServiceAsync(db, options, service, staff, parent, outsider, Check);
Check((await service.ListAsync(parent)).Count==0,"unbound parent sees no cases");
await Error(async()=>{await service.ReadAsync(parent,c.CaseId);},"CASE_NOT_FOUND");await Error(async()=>{await service.ReadAsync(outsider,c.CaseId);},"CASE_NOT_FOUND");
await Error(async()=>{await service.CreateAsync(parent,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="不能新增",BirthDate=new(2020,1,1)});},"FORBIDDEN");
await Error(async()=>{await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="未來",BirthDate=new(2100,1,1)});},"INVALID_INPUT");
await Error(async()=>{await service.CreateAsync(staff,new CaseInput{ChildName="缺必填",BirthDate=new(2020,1,1)});},"INVALID_INPUT");
await Error(async()=>{await service.CreateAsync(staff,new CaseInput{NationalId="A123456788",Address="測試地址",ChildName="錯誤檢查碼",BirthDate=new(2020,1,1)});},"INVALID_INPUT");
await Error(async()=>{await service.CreateAsync(staff,new CaseInput{NationalId="A923456789",Address="測試地址",ChildName="不符國民身分證格式",BirthDate=new(2020,1,1)});},"INVALID_INPUT");
var updated=await service.UpdateAsync(staff,c.CaseId,new CaseUpdateInput{NationalId="A123456789",Address="測試地址",ChildName="修改孩子",BirthDate=c.BirthDate,Sex=c.Sex,Revision=c.Revision});Check(updated.Revision==1&&updated.CaseStatus=="NEW","revision without workflow changes");
await Error(async()=>{await service.UpdateAsync(staff,c.CaseId,new CaseUpdateInput{NationalId="A123456789",Address="測試地址",ChildName="舊版",BirthDate=c.BirthDate,Sex=c.Sex,Revision=0});},"REVISION_CONFLICT");
var g=await service.AddGuardianAsync(staff,c.CaseId,new GuardianInput{Email="guardian@example.invalid",DisplayName="測試家長",Phone="+886911111111",Relationship="MOTHER",IsPrimaryContact=true});Check(g.Phone==parent.Phone,"phone normalization");
await Error(async()=>{await service.AddGuardianAsync(staff,c.CaseId,new GuardianInput{Email="second@example.invalid",DisplayName="第二位",Phone="0999999999",Relationship="OTHER"});},"PRIMARY_CONTACT_EXISTS");
await Error(async()=>{await service.AddGuardianAsync(staff,c.CaseId,new GuardianInput{DisplayName="錯誤Email",Email="invalid-address",Phone="0999999999",Relationship="OTHER"});},"INVALID_EMAIL");
var invite=await service.InviteAsync(staff,c.CaseId,g.GuardianId);Check(invite.Code.Length==32,"128-bit invitation");Check((await db.ParentBindingInvitations.AsNoTracking().SingleAsync()).CodeHash!=invite.Code,"hash only storage");
Check((await db.ParentBindingInvitations.AsNoTracking().SingleAsync()).TargetEmailNormalized=="guardian@example.invalid","invitation bound to normalized email");
await db.ParentBindingInvitations.Where(i=>i.InvitationId==invite.InvitationId).ExecuteUpdateAsync(s=>s.SetProperty(i=>i.TargetEmailNormalized,(string?)null));
await Error(async()=>{await service.BindAsync(parent,invite.Code);},"INVITATION_UNAVAILABLE");
await db.ParentBindingInvitations.Where(i=>i.InvitationId==invite.InvitationId).ExecuteUpdateAsync(s=>s.SetProperty(i=>i.TargetEmailNormalized,"guardian@example.invalid"));
Check(parent.EmailVerified&&!parent.PhoneVerified,"Email scope does not require phone verification");
await Error(async()=>{await service.BindAsync(unverified,invite.Code);},"EMAIL_VERIFICATION_REQUIRED");await Error(async()=>{await service.BindAsync(wrong,invite.Code);},"INVITATION_UNAVAILABLE");Check((await db.ParentBindingInvitations.AsNoTracking().SingleAsync()).ConsumedAtUtc==null,"wrong email does not consume");
await service.BindAsync(parent,invite.Code);Check((await service.ListAsync(parent)).Single().CaseId==c.CaseId,"bound child list");
var ownRelations=(await service.ParentCasesAsync(parent)).Single().Relationships;Check(ownRelations.Count==1&&ownRelations[0].Relationship=="MOTHER"&&ownRelations[0].IsPrimaryContact,"parent own relation and primary contact");
Check((await service.ParentCasesAsync(wrong)).Count==0,"unbound parent has no relation data");await Error(async()=>{await service.BindAsync(parent,invite.Code);},"INVITATION_UNAVAILABLE");Check((await db.ParentBindingInvitations.AsNoTracking().SingleAsync()).ConsumedByUserId==parent.UserId,"consumed with account");
var profile=(await service.ProfilesAsync(parent)).Single();await service.UpdateProfileAsync(parent,profile.GuardianId,new ProfileInput{DisplayName="家長新姓名",Revision=profile.Revision});Check((await service.ProfilesAsync(parent)).Single().DisplayName=="家長新姓名","own contact update");
var medicalProfile=(await service.GuardiansAsync(staff,c.CaseId)).Single();
await Error(async()=>{await service.UpdateGuardianAsync(staff,c.CaseId,g.GuardianId,new GuardianUpdateInput{Email="changed@example.invalid",DisplayName="家長",Phone=parent.Phone!,Relationship="MOTHER",Revision=medicalProfile.Revision});},"EMAIL_CHANGE_REQUIRES_REVERIFICATION");
await service.UpdateGuardianAsync(staff,c.CaseId,g.GuardianId,new GuardianUpdateInput{Email="guardian@example.invalid",DisplayName="醫護確認姓名",Phone=parent.Phone!,Relationship="GUARDIAN",Revision=medicalProfile.Revision});Check((await service.GuardiansAsync(staff,c.CaseId)).Single().Relationship=="GUARDIAN","medical guardian update");
await Error(async()=>{await service.UpdateGuardianAsync(staff,c.CaseId,g.GuardianId,new GuardianUpdateInput{Email="guardian@example.invalid",DisplayName="舊版",Phone=parent.Phone!,Relationship="GUARDIAN",Revision=medicalProfile.Revision});},"REVISION_CONFLICT");
await Error(async()=>{await service.UpdateProfileAsync(wrong,g.GuardianId,new ProfileInput{DisplayName="越權",Revision=0});},"PROFILE_NOT_FOUND");
var form=new Questionnaire{QuestionnaireId=Guid.NewGuid(),QuestionnaireCode="TEST",Title="測試問卷"};db.Questionnaires.Add(form);
var v=new QuestionnaireVersion{QuestionnaireVersionId=Guid.NewGuid(),QuestionnaireId=form.QuestionnaireId,RespondentRole="TEACHER",VersionNumber="1",VersionStatus="PUBLISHED",DefinitionSnapshot="{}"};db.QuestionnaireVersions.Add(v);
var task=new QuestionnaireTask{TaskId=Guid.NewGuid(),CaseId=c.CaseId,QuestionnaireId=form.QuestionnaireId,QuestionnaireVersionId=v.QuestionnaireVersionId,RespondentRole="TEACHER",AssignmentRound=1,TaskStatus="SUBMITTED",IsRequired=true};db.QuestionnaireTasks.Add(task);await db.SaveChangesAsync();
var completion=(await service.TeacherCompletionAsync(parent,c.CaseId)).Single();Check(completion.IsCompleted,"teacher status only");Check(typeof(TeacherCompletionDto).GetProperties().Length==4&&!JsonSerializer.Serialize(completion).Contains("Answer"),"no teacher answers/scores/notes");Check(!await access.CanWriteParentTaskAsync(Principal(parent.UserId),task.TaskId),"parent cannot write teacher task");
var pv=new QuestionnaireVersion{QuestionnaireVersionId=Guid.NewGuid(),QuestionnaireId=form.QuestionnaireId,RespondentRole="PARENT",VersionNumber="1",VersionStatus="PUBLISHED",DefinitionSnapshot="{}"};db.QuestionnaireVersions.Add(pv);var pt=new QuestionnaireTask{TaskId=Guid.NewGuid(),CaseId=c.CaseId,QuestionnaireId=form.QuestionnaireId,QuestionnaireVersionId=pv.QuestionnaireVersionId,RespondentRole="PARENT",AssignmentRound=1,TaskStatus="PENDING"};db.QuestionnaireTasks.Add(pt);await db.SaveChangesAsync();Check(await access.CanWriteParentTaskAsync(Principal(parent.UserId),pt.TaskId),"16 parent scope interface");
var archiveTask=new QuestionnaireTask{TaskId=Guid.NewGuid(),CaseId=c.CaseId,QuestionnaireId=form.QuestionnaireId,QuestionnaireVersionId=pv.QuestionnaireVersionId,RespondentRole="PARENT",AssignmentRound=2,TaskStatus="SUBMITTED"};
db.QuestionnaireTasks.Add(archiveTask);db.QuestionnaireDrafts.Add(new QuestionnaireDraft{TaskId=pt.TaskId,QuestionnaireVersionId=pv.QuestionnaireVersionId,AnswersJson="{\"Q1\":\"1\"}"});var archivedResponse=new QuestionnaireResponse{ResponseId=Guid.NewGuid(),TaskId=archiveTask.TaskId,QuestionnaireVersionId=pv.QuestionnaireVersionId,RespondentName="保存紀錄",AnswersJson="{\"Q1\":\"2\"}",PayloadHash=new byte[32],IdempotencyKey=Guid.NewGuid(),FilledOn=new(2026,10,13)};db.QuestionnaireResponses.Add(archivedResponse);await db.SaveChangesAsync();
Check(await access.CanReadParentTaskAsync(Principal(parent.UserId),archiveTask.TaskId),"submitted parent task is readable in active scope");Check(!await access.CanWriteParentTaskAsync(Principal(parent.UserId),archiveTask.TaskId),"submitted parent task cannot be changed");
await service.RevokeLinkAsync(staff,c.CaseId,g.GuardianId);Check(!await access.CanReadAsync(Principal(parent.UserId),c.CaseId),"revocation read immediately denied");Check(!await access.CanWriteParentTaskAsync(Principal(parent.UserId),pt.TaskId),"revocation blocks parent form");await Error(async()=>{await service.TeacherCompletionAsync(parent,c.CaseId);},"CASE_NOT_FOUND");
Check(!await access.CanReadParentTaskAsync(Principal(parent.UserId),archiveTask.TaskId),"revocation blocks submitted task reads");Check(await db.QuestionnaireDrafts.AnyAsync(d=>d.TaskId==pt.TaskId)&&await db.QuestionnaireResponses.AnyAsync(r=>r.ResponseId==archivedResponse.ResponseId),"revocation retains drafts and responses");
await service.LinkGuardianAsync(staff,c.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="GUARDIAN"});Check(!await access.CanReadAsync(Principal(parent.UserId),c.CaseId),"medical reapproval still requires new binding");await service.BindAsync(parent,(await service.InviteAsync(staff,c.CaseId,g.GuardianId)).Code);Check(await access.CanReadParentTaskAsync(Principal(parent.UserId),archiveTask.TaskId),"new approved binding restores task read scope");Check(await db.QuestionnaireDrafts.AnyAsync(d=>d.TaskId==pt.TaskId)&&await db.QuestionnaireResponses.AnyAsync(r=>r.ResponseId==archivedResponse.ResponseId),"rebind keeps original records");await service.RevokeLinkAsync(staff,c.CaseId,g.GuardianId);

var second=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="第二個孩子",BirthDate=new(2021,1,1)});var sg=await service.LinkGuardianAsync(staff,second.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="GUARDIAN"});Check(!await access.CanReadAsync(Principal(parent.UserId),second.CaseId),"shared contact does not automatically grant child access");var expired=await service.InviteAsync(staff,second.CaseId,sg.GuardianId);Check(expired.ExpiresAtUtc==null,"invitation has no expiry");
await db.ParentBindingInvitations.Where(i=>i.InvitationId==expired.InvitationId).ExecuteUpdateAsync(s=>s.SetProperty(i=>i.ExpiresAtUtc,clock.GetUtcNow().UtcDateTime.AddDays(-1)));
await Error(async()=>{await service.BindAsync(parent,expired.Code);},"INVITATION_UNAVAILABLE");var revoked=await service.InviteAsync(staff,second.CaseId,sg.GuardianId);await service.RevokeInviteAsync(staff,revoked.InvitationId);await Error(async()=>{await service.BindAsync(parent,revoked.Code);},"INVITATION_UNAVAILABLE");
var valid=await service.InviteAsync(staff,second.CaseId,sg.GuardianId);clock.Advance(TimeSpan.FromDays(365));await service.BindAsync(parent,valid.Code);Check((await service.ListAsync(parent)).Single().CaseId==second.CaseId,"another child bound");
var third=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="第三個孩子",BirthDate=new(2020,1,1)});var tg=await service.LinkGuardianAsync(staff,third.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="FATHER"});await service.BindAsync(parent,(await service.InviteAsync(staff,third.CaseId,tg.GuardianId)).Code);Check((await service.ListAsync(parent)).Count==2,"one parent multiple children");Check(sg.GuardianId==tg.GuardianId,"same contact shared across children");
await service.UpdateProfileAsync(parent,g.GuardianId,new ProfileInput{DisplayName="共用家長姓名",Revision=(await service.ProfilesAsync(parent)).Single().Revision});Check((await service.GuardiansAsync(staff,third.CaseId)).Single().DisplayName=="共用家長姓名","contact edits shared across children");
// A case may have multiple caregivers; uniqueness applies only to its active primary contact.
var contactsCase=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="多照顧者測試",BirthDate=new(2020,1,1)});
var primaryContact=await service.AddGuardianAsync(staff,contactsCase.CaseId,new GuardianInput{DisplayName="主要照顧者",Phone="0966666666",Email="primary@example.invalid",Relationship="MOTHER",IsPrimaryContact=true});
var secondaryContact=await service.AddGuardianAsync(staff,contactsCase.CaseId,new GuardianInput{DisplayName="其他照顧者",Phone="0977777777",Email="secondary@example.invalid",Relationship="FATHER",IsPrimaryContact=false});
Check((await service.GuardiansAsync(staff,contactsCase.CaseId)).Count==2&&!secondaryContact.IsPrimaryContact,"multiple caregivers preserve primary designation");
await Error(async()=>{await service.UpdateGuardianAsync(staff,contactsCase.CaseId,secondaryContact.GuardianId,new GuardianUpdateInput{DisplayName="其他照顧者",Phone=secondaryContact.Phone,Email=secondaryContact.Email,Relationship="FATHER",IsPrimaryContact=true,Revision=secondaryContact.Revision});},"PRIMARY_CONTACT_EXISTS");
await Error(async()=>{await service.UpdateGuardianAsync(staff,contactsCase.CaseId,secondaryContact.GuardianId,new GuardianUpdateInput{DisplayName="其他照顧者",Phone=primaryContact.Phone,Email=secondaryContact.Email,Relationship="FATHER",IsPrimaryContact=false,Revision=secondaryContact.Revision});},"CONTACT_ALREADY_EXISTS");
await service.UpdateGuardianAsync(staff,contactsCase.CaseId,secondaryContact.GuardianId,new GuardianUpdateInput{DisplayName="修改其他照顧者",Phone=secondaryContact.Phone,Email=secondaryContact.Email,Relationship="FATHER",IsPrimaryContact=false,Revision=secondaryContact.Revision});
Check(!(await service.GuardiansAsync(staff,contactsCase.CaseId)).Single(x=>x.GuardianId==secondaryContact.GuardianId).IsPrimaryContact,"secondary update never silently promotes contact");
var extraLink=await service.LinkGuardianAsync(staff,contactsCase.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="RELATIVE",IsPrimaryContact=false});
Check(!extraLink.IsPrimaryContact,"existing shared caregiver can be added as secondary");
await Error(async()=>{await service.LinkGuardianAsync(staff,contactsCase.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="RELATIVE",IsPrimaryContact=false});},"LINK_ALREADY_EXISTS");
await service.RevokeLinkAsync(staff,contactsCase.CaseId,g.GuardianId);
extraLink=await service.LinkGuardianAsync(staff,contactsCase.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="RELATIVE",IsPrimaryContact=false});
Check(!extraLink.IsPrimaryContact&&!await access.CanReadAsync(Principal(parent.UserId),contactsCase.CaseId),"secondary reapproval still requires per-child binding");
await service.RevokeLinkAsync(staff,contactsCase.CaseId,g.GuardianId);
// Reuse the revoked row to exercise the database's primary-contact index independently of prechecks.
try{await db.CaseGuardians.Where(l=>l.CaseId==contactsCase.CaseId&&l.GuardianId==g.GuardianId).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.LinkStatus,"ACTIVE").SetProperty(l=>l.IsPrimaryContact,true));throw new Exception("Second primary unexpectedly persisted");}
catch(SqliteException e)when(e.SqliteErrorCode==19){Check(true,"database unique constraint rejects second active primary");}
// Actual HTTP routing, authorization and JSON projection through an isolated TestServer.
var browserFixture=args.Contains("--serve-browser-fixture");
var apiBuilder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Development",WebRootPath=Path.GetFullPath("EarlyInterventionCare.Api/wwwroot")});
if(browserFixture)apiBuilder.WebHost.UseUrls("http://127.0.0.1:5182");else apiBuilder.WebHost.UseTestServer();
apiBuilder.Logging.ClearProviders();
apiBuilder.Services.AddControllers().AddApplicationPart(typeof(EarlyInterventionCare.Api.Controllers.CasesController).Assembly);
apiBuilder.Services.AddScoped(_=>new ApplicationDbContext(options));apiBuilder.Services.AddScoped<CaseAccessService>();apiBuilder.Services.AddScoped<CaseGuardianService>();apiBuilder.Services.AddSingleton<TimeProvider>(clock);
apiBuilder.Services.AddScoped<IQuestionnaireStore,EfQuestionnaireStore>();apiBuilder.Services.AddScoped<QuestionnaireService>();
apiBuilder.Services.AddSingleton<EarlyInterventionCare.Api.Services.Authentication.IParentSmsVerification,EarlyInterventionCare.Api.Services.Authentication.ParentSmsUnavailable>();
apiBuilder.Services.AddSingleton(new EarlyInterventionCare.Api.Services.Authentication.JwtTokenService(new(){Issuer="fixture",Audience="fixture"},new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))));
apiBuilder.Services.AddScoped<EarlyInterventionCare.Api.Services.Authentication.ParentOtpAuthenticationService>();
apiBuilder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions,TestAuth>("Test",_=>{});apiBuilder.Services.AddAuthorization();
apiBuilder.Services.AddRateLimiter(o=>{foreach(var name in new[]{"parent-binding","parent-otp-request","parent-otp-verify"})o.AddFixedWindowLimiter(name,x=>{x.PermitLimit=100;x.Window=TimeSpan.FromMinutes(1);});});
await using var app=apiBuilder.Build();
if(browserFixture)
{
 // Only this disposable test executable hosts fixture authentication; never registered in the application.
 await db.Cases.Where(x=>x.CaseId==second.CaseId).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.CaseStatus,"WAITING_FORM"));
 foreach(var item in new[]{(Round:1u,Status:"PENDING"),(Round:2u,Status:"IN_PROGRESS"),(Round:3u,Status:"SUBMITTED")})db.QuestionnaireTasks.Add(new QuestionnaireTask{TaskId=Guid.NewGuid(),CaseId=second.CaseId,QuestionnaireId=form.QuestionnaireId,QuestionnaireVersionId=pv.QuestionnaireVersionId,RespondentRole="PARENT",AssignmentRound=item.Round,TaskStatus=item.Status,IsRequired=true});
 await db.SaveChangesAsync();
 app.UseDefaultFiles();app.UseStaticFiles();
 string fixtureScenario = "normal"; int fixtureBindingRequests = 0;
 app.MapGet("/fixture-scenario/{scenario}",(string scenario)=>{
  if(!new[]{"normal","forbidden","expired","unavailable","slow-binding"}.Contains(scenario))return Results.BadRequest();
  fixtureScenario=scenario;fixtureBindingRequests=0;return Results.Text("Disposable fixture scenario: "+scenario);
 });
 app.MapGet("/fixture-binding-count",()=>Results.Text(fixtureBindingRequests.ToString()));
 app.Use(async(context,next)=>{
  if(context.Request.Path.StartsWithSegments("/api/parent")){
   var scenario=fixtureScenario;
   if(scenario is "forbidden" or "expired" or "unavailable"){
    context.Response.StatusCode=scenario=="forbidden"?403:scenario=="expired"?401:503;
    context.Response.ContentType="text/html";await context.Response.WriteAsync("Fixture response");return;
   }
   if(scenario=="slow-binding"&&context.Request.Method=="POST"&&context.Request.Path=="/api/parent/bindings"){
    System.Threading.Interlocked.Increment(ref fixtureBindingRequests);
    await Task.Delay(1500);context.Response.StatusCode=400;
    await context.Response.WriteAsJsonAsync(new{message="邀請碼無效，請確認後再試。",code="FIXTURE_INVALID_CODE"});return;
   }
  }
  await next();
 });
 app.MapGet("/fixture-login",()=>Results.Content("<html><meta charset='utf-8'><script src='/js/parent-session.js'></script><script>EarlyCareParentSession.signIn({role:'PARENT',accessToken:'"+parent.UserId+"'});</script></html>","text/html"));
 app.MapPost("/fixture-profile-change",async()=>{await using var context=new ApplicationDbContext(options);await context.Guardians.Where(g=>g.GuardianId==sg.GuardianId).ExecuteUpdateAsync(s=>s.SetProperty(g=>g.DisplayName,"其他工作階段更新姓名").SetProperty(g=>g.Revision,g=>g.Revision+1));return Results.NoContent();});
}
app.UseAuthentication();app.UseAuthorization();app.UseRateLimiter();app.MapControllers();await app.StartAsync();
if(browserFixture){Console.WriteLine("Disposable SQLite browser fixture: http://127.0.0.1:5182/fixture-login; no real MySQL, SMS or login credentials.");await app.WaitForShutdownAsync();return;}
var client=app.GetTestClient();
Check((await client.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"HTTP anonymous 401");
client.DefaultRequestHeaders.Add("X-Test-User",parent.UserId.ToString());
Check((await client.GetAsync("/api/parent/cases")).IsSuccessStatusCode,"HTTP bound cases");
Check((await client.GetAsync("/api/cases/"+c.CaseId)).StatusCode==HttpStatusCode.NotFound,"HTTP revoked case hidden");
Check((await client.PostAsync("/api/cases",new StringContent("{\"childName\":\"X\",\"birthDate\":\"2020-01-01\",\"sex\":\"UNKNOWN\",\"nationalId\":\"A123456789\",\"address\":\"測試地址\"}",System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.Forbidden,"HTTP parent cannot create case");
client.DefaultRequestHeaders.Remove("X-Test-User");client.DefaultRequestHeaders.Add("X-Test-User",staff.UserId.ToString());
var invalidCaseResponse=await client.PostAsync("/api/cases",new StringContent("{\"childName\":\"錯誤檢查碼\",\"birthDate\":\"2020-01-01\",\"sex\":\"UNKNOWN\",\"nationalId\":\"A123456788\",\"address\":\"測試地址\"}",System.Text.Encoding.UTF8,"application/json"));
Check(invalidCaseResponse.StatusCode==HttpStatusCode.BadRequest,"HTTP validates national-ID checksum without trusting frontend");
var forgedCaseJson=JsonSerializer.Serialize(new { childName="API測試孩子",birthDate="2020-01-01",sex="UNKNOWN",nationalId="A123456789",address="測試地址",caseId=Guid.NewGuid(),organizationId=otherOrg.Id,caseStatus="COMPLETED" });
var createdResponse=await client.PostAsync("/api/cases",new StringContent(forgedCaseJson,System.Text.Encoding.UTF8,"application/json"));
Check(createdResponse.StatusCode==HttpStatusCode.Created,"HTTP medical creates case");
var createdCase=JsonSerializer.Deserialize<CaseDto>(await createdResponse.Content.ReadAsStringAsync(),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
Check(createdCase.CaseStatus=="NEW"&&(await service.ReadAsync(staff,createdCase.CaseId)).OrganizationId==staff.OrganizationId,"HTTP server chooses status and organization despite spoofed fields");
Check((await client.GetAsync("/api/cases?page=1&pageSize=100")).IsSuccessStatusCode,"HTTP medical case list");
Check((await client.GetAsync("/api/cases?page=0")).StatusCode==HttpStatusCode.BadRequest,"HTTP invalid pagination rejected");
var updateJson=JsonSerializer.Serialize(new { childName="API修改孩子",birthDate="2020-01-01",sex="UNKNOWN",nationalId="A123456789",address="修改測試地址",revision=createdCase.Revision });
Check((await client.PutAsync($"/api/cases/{createdCase.CaseId}",new StringContent(updateJson,System.Text.Encoding.UTF8,"application/json"))).IsSuccessStatusCode,"HTTP medical updates core data");
Check((await client.PutAsync($"/api/cases/{createdCase.CaseId}",new StringContent(updateJson,System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.Conflict,"HTTP stale core update rejected");
await CaseCreateIntegrationChecks.HttpAsync(client, staff, parent, outsider, Check);
Check((await client.GetAsync($"/api/cases/{c.CaseId}/tasks/completion")).IsSuccessStatusCode,"16 completion real Case scope");
client.DefaultRequestHeaders.Remove("X-Test-User");client.DefaultRequestHeaders.Add("X-Test-User",outsider.UserId.ToString());
Check((await client.GetAsync($"/api/cases/{c.CaseId}/tasks/completion")).StatusCode==HttpStatusCode.Forbidden,"16 cross-organization summary forbidden");
Check((await client.GetAsync($"/api/cases/{createdCase.CaseId}")).StatusCode==HttpStatusCode.NotFound,"HTTP cross-organization case hidden");
client.DefaultRequestHeaders.Remove("X-Test-User");client.DefaultRequestHeaders.Add("X-Test-User",unverified.UserId.ToString());Check((await client.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Forbidden,"HTTP unverified phone 403");
await app.StopAsync();
// A second isolated HTTP host uses actual JWT signature/issuer/audience/lifetime validation.
// Test keys exist only in memory; no User Secrets, SMS or real database is accessed.
var jwtOptions=new EarlyInterventionCare.Api.Options.JwtOptions{Issuer="case-tests",Audience="parent-tests",ExpirationMinutes=30};
var testKey=new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
var tokens=new EarlyInterventionCare.Api.Services.Authentication.JwtTokenService(jwtOptions,testKey);
var testSms=new TestSms();
var emailBrowserFixture=args.Contains("--serve-email-browser-fixture");
var emailHttpSender=new EmailTestSender();
var emailHttpVerifier=new EarlyInterventionCare.Api.Services.Email.ParentEmailVerification(emailHttpSender,emailBrowserFixture?TimeProvider.System:clock);
var emailHttpSettings=new EarlyInterventionCare.Api.Controllers.ParentEmailLoginOptions();
var otpParent=await Account("PARENT","otp-parent","0955555555",false,org.Id);
var jwtBuilder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Development",WebRootPath=Path.GetFullPath("EarlyInterventionCare.Api/wwwroot")});
if(emailBrowserFixture)jwtBuilder.WebHost.UseUrls("http://127.0.0.1:5183");else jwtBuilder.WebHost.UseTestServer();jwtBuilder.Logging.ClearProviders();
jwtBuilder.Services.AddControllers().AddApplicationPart(typeof(EarlyInterventionCare.Api.Controllers.CasesController).Assembly);
jwtBuilder.Services.AddScoped(_=>new ApplicationDbContext(options));jwtBuilder.Services.AddScoped<CaseAccessService>();jwtBuilder.Services.AddScoped<CaseGuardianService>();jwtBuilder.Services.AddSingleton<TimeProvider>(clock);
jwtBuilder.Services.AddScoped<IQuestionnaireStore,EfQuestionnaireStore>();jwtBuilder.Services.AddScoped<QuestionnaireService>();
jwtBuilder.Services.AddParentQuestionnaireDefinitions();
// Legacy checks and the browser fixture use synthetic consent. The Email HTTP account
// must record its own consent through the API before the protected flow can continue.
var consentFixture = new EarlyInterventionCare.Api.ParentModule.ConsentDocumentVersion {
 DocumentVersionId=Guid.NewGuid(),DocumentCode="LEGACY_REGRESSION_ONLY",Version="test-1",Title="合成回歸測試文件",
 Content="隔離測試使用，並非院方核准同意本文。",ScopeCode="ACCOUNT",ApprovalStatus="APPROVED",
 ApprovalReference="ISOLATED REGRESSION TEST ONLY",ApprovedAtUtc=clock.GetUtcNow().UtcDateTime.AddDays(-1),EffectiveFromUtc=clock.GetUtcNow().UtcDateTime.AddDays(-1)};
consentFixture.ContentHash=EarlyInterventionCare.Api.ParentModule.ParentConsentService.Hash(consentFixture.Content);
db.Add(consentFixture);
foreach(var testUser in await db.Users.AsNoTracking().Where(u => emailBrowserFixture || u.Id != otpParent.UserId).ToListAsync())db.Add(new EarlyInterventionCare.Api.ParentModule.ParentConsentRecord {
 ConsentId=Guid.NewGuid(),DocumentVersionId=consentFixture.DocumentVersionId,ActorUserId=testUser.Id,OrganizationId=testUser.OrganizationId,
 ScopeKey="ACCOUNT",DocumentContentHash=consentFixture.ContentHash,DataUseDecision="AGREED",TeacherParticipation="UNDECIDED",
 RequestId=Guid.NewGuid(),RecordedAtUtc=clock.GetUtcNow().UtcDateTime});
await db.SaveChangesAsync();
jwtBuilder.Services.PostConfigure<EarlyInterventionCare.Api.ParentModule.ParentModuleOptions>(o=>{
 o.ConsentEnabled=true;o.DocumentVersionId=consentFixture.DocumentVersionId;o.ScopeCode="ACCOUNT";});
jwtBuilder.Services.AddSingleton(tokens);jwtBuilder.Services.AddSingleton<EarlyInterventionCare.Api.Services.Authentication.IParentSmsVerification>(testSms);
jwtBuilder.Services.AddScoped<EarlyInterventionCare.Api.Services.Authentication.ParentOtpAuthenticationService>();
jwtBuilder.Services.AddSingleton<EarlyInterventionCare.Api.Services.Email.IParentEmailVerification>(emailHttpVerifier);
jwtBuilder.Services.AddSingleton<IOptions<EarlyInterventionCare.Api.Controllers.ParentEmailLoginOptions>>(Options.Create(emailHttpSettings));
jwtBuilder.Services.AddScoped<EarlyInterventionCare.Api.Services.Authentication.ParentEmailAuthenticationService>();
jwtBuilder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o=>
{
 o.MapInboundClaims=false;o.IncludeErrorDetails=false;
 o.TokenValidationParameters=new Microsoft.IdentityModel.Tokens.TokenValidationParameters{ValidateIssuerSigningKey=true,IssuerSigningKey=testKey,ValidAlgorithms=new[]{Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256},ValidateIssuer=true,ValidIssuer=jwtOptions.Issuer,ValidateAudience=true,ValidAudience=jwtOptions.Audience,ValidateLifetime=true,RequireExpirationTime=true,RequireSignedTokens=true,ClockSkew=TimeSpan.FromSeconds(30),RoleClaimType="role",NameClaimType="username"};
});
jwtBuilder.Services.AddAuthorization();jwtBuilder.Services.AddRateLimiter(o=>{foreach(var name in new[]{"parent-binding","parent-otp-request","parent-otp-verify"})o.AddFixedWindowLimiter(name,l=>{l.PermitLimit=100;l.Window=TimeSpan.FromMinutes(1);});});
await using(var jwtApp=jwtBuilder.Build())
{
 if(emailBrowserFixture){
  emailHttpSettings.Enabled=true;jwtApp.UseDefaultFiles();jwtApp.UseStaticFiles();jwtApp.MapGet("/fixture-email-code",()=>Results.Text(emailHttpSender.Code));
  if(args.Contains("--parent-login-acceptance")){
   // Disposable browser acceptance data only; never included in the product Host.
   var browserCase=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",ChildName="Email綁定合成孩子",BirthDate=new(2022,1,1)});
   var browserGuardian=await service.AddGuardianAsync(staff,browserCase.CaseId,new GuardianInput{
    DisplayName="Email合成家長",Email="otp-parent@example.invalid",Phone="0980000061",Relationship="MOTHER"});
   var browserInvitation=await service.InviteAsync(staff,browserCase.CaseId,browserGuardian.GuardianId);
   jwtApp.MapGet("/fixture-binding-invitation",()=>Results.Json(new{invitationCode=browserInvitation.Code,caseId=browserCase.CaseId}));
  }
  if(args.Contains("--definition-browser-data")){
   // Synthetic fixture only: no routes or authentication shortcuts in the actual application.
   await db.Users.Where(u=>u.Id==otpParent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.EmailVerifiedAtUtc,DateTime.UtcNow));
   var definitionCase=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="隔離驗收地址",ChildName="讀題驗收孩子",BirthDate=new(2022,1,1)});
   var definitionGuardian=await service.AddGuardianAsync(staff,definitionCase.CaseId,new GuardianInput{DisplayName="隔離驗收家長",Email="otp-parent@example.invalid",Phone="0955555555",Relationship="GUARDIAN"});
   var definitionInvite=await service.InviteAsync(staff,definitionCase.CaseId,definitionGuardian.GuardianId);
   await service.BindAsync(await access.ActorAsync(Principal(otpParent.UserId)),definitionInvite.Code);
   var definitionForm=new Questionnaire{QuestionnaireId=Guid.NewGuid(),QuestionnaireCode="BROWSER_DEFINITION",Title="家長觀察問卷"};
   var definitionVersion=new QuestionnaireVersion{QuestionnaireVersionId=Guid.NewGuid(),QuestionnaireId=definitionForm.QuestionnaireId,RespondentRole="PARENT",VersionNumber="1.0",VersionStatus="RETIRED",DefinitionSnapshot=JsonSerializer.Serialize(new{title="家長觀察問卷",instructions="請依孩子過去一星期的日常情況，閱讀各題目與選項。",questions=Enumerable.Range(1,12).Select(i=>new{questionId="q"+i,order=i,text="孩子在日常活動中能夠專注參與並完成活動（第 "+i+" 題）",type="singleChoice",required=true,options=new[]{new{value="0",label="完全沒有"},new{value="1",label="有一點"},new{value="2",label="還算不少"},new{value="3",label="非常多"}}})})};
   var definitionTask=new QuestionnaireTask{TaskId=Guid.NewGuid(),CaseId=definitionCase.CaseId,QuestionnaireId=definitionForm.QuestionnaireId,QuestionnaireVersionId=definitionVersion.QuestionnaireVersionId,RespondentRole="PARENT",AssignmentRound=1,TaskStatus="PENDING"};
   db.Questionnaires.Add(definitionForm);db.QuestionnaireVersions.Add(definitionVersion);db.QuestionnaireTasks.Add(definitionTask);await db.SaveChangesAsync();
   var definitionToken=tokens.CreateToken(otpParent.UserId,"fixture-parent","PARENT").AccessToken;
   jwtApp.MapGet("/fixture-parent-login",()=>Results.Content("<script>sessionStorage.setItem('earlycare.parent.accessToken',"+JsonSerializer.Serialize(definitionToken)+");location.replace('/parent-workspace.html?mode=account');</script>","text/html"));
   string definitionScenario="normal";
   jwtApp.MapGet("/fixture-definition-state/{state}",(string state)=>{definitionScenario=state;return Results.Text(state);});
   jwtApp.Use(async(context,next)=>{
    if(context.Request.Path.StartsWithSegments("/api/parent/tasks")&&context.Request.Path.Value!.EndsWith("/questionnaire")){
     if(definitionScenario=="slow")await Task.Delay(1500);
     if(definitionScenario is "unavailable" or "revoked" or "expired"){
      context.Response.StatusCode=definitionScenario=="unavailable"?503:definitionScenario=="revoked"?404:401;
      await context.Response.WriteAsJsonAsync(new{code="FIXTURE_UNAVAILABLE",message="問卷目前無法載入，請重新載入確認。"});return;
     }
    }
    await next();
   });
  }
 }
 jwtApp.UseAuthentication();jwtApp.UseAuthorization();jwtApp.UseRateLimiter();jwtApp.MapControllers();await jwtApp.StartAsync();
 if(emailBrowserFixture){Console.WriteLine("Disposable SQLite/JWT Email fixture: http://127.0.0.1:5183/?role=parent; approved test mailbox otp-parent@example.invalid. Code available only on /fixture-email-code. Test sender, no real email or MySQL.");await jwtApp.WaitForShutdownAsync();return;}
 var jwtClient=jwtApp.GetTestClient();
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"JWT anonymous denied");
 var requestJson=new StringContent("{\"phone\":\"0955555555\"}",System.Text.Encoding.UTF8,"application/json");
 Check((await jwtClient.PostAsync("/api/parent/auth/otp/request",requestJson)).StatusCode==HttpStatusCode.ServiceUnavailable,"unconfigured SMS never pretends to send code");
 Check((await jwtClient.PostAsync("/api/parent/auth/otp/verify",new StringContent("{\"challengeId\":\"fake\",\"code\":\"123456\"}",System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.ServiceUnavailable,"unconfigured verification cannot issue JWT");
 Check((await db.Users.AsNoTracking().SingleAsync(u=>u.Id==otpParent.UserId)).PhoneVerifiedAtUtc is null,"SMS unavailable does not verify phone");
 testSms.Configured=true;
 var challengeResponse=await jwtClient.PostAsync("/api/parent/auth/otp/request",new StringContent("{\"phone\":\"+886955555555\"}",System.Text.Encoding.UTF8,"application/json"));
 var challengeBody=await challengeResponse.Content.ReadAsStringAsync();
 var challenge=JsonSerializer.Deserialize<EarlyInterventionCare.Api.Services.Authentication.ParentOtpChallenge>(challengeBody,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
 Check(challengeResponse.IsSuccessStatusCode&&!challengeBody.Contains("654321")&&!challengeBody.Contains("0955555555"),"OTP API returns no phone or secret code");
 Check((await jwtClient.PostAsync("/api/parent/auth/otp/verify",new StringContent(JsonSerializer.Serialize(new{challengeId=challenge.ChallengeId,code="000000"}),System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.Unauthorized,"incorrect SMS proof rejected");
 var verifiedResponse=await jwtClient.PostAsync("/api/parent/auth/otp/verify",new StringContent(JsonSerializer.Serialize(new{challengeId=challenge.ChallengeId,code="654321",phone=parent.Phone,userId=parent.UserId,organizationId=otherOrg.Id}),System.Text.Encoding.UTF8,"application/json"));
 var login=JsonSerializer.Deserialize<EarlyInterventionCare.Api.Services.Authentication.ParentOtpLoginResponse>(await verifiedResponse.Content.ReadAsStringAsync(),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
 Check(verifiedResponse.IsSuccessStatusCode&&login.UserId==otpParent.UserId&&login.Role=="PARENT","OTP login trusts provider phone, not forged client identity");
 Check((await db.Users.AsNoTracking().SingleAsync(u=>u.Id==otpParent.UserId)).PhoneVerifiedAtUtc.HasValue,"provider proof updates verified timestamp");
 Check((await jwtClient.PostAsync("/api/parent/auth/otp/verify",new StringContent(JsonSerializer.Serialize(new{challengeId=challenge.ChallengeId,code="654321"}),System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.Unauthorized,"provider single-use proof cannot replay");
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",login.AccessToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Forbidden,"legacy phone OTP cannot grant Email scope");
 Check((await db.Users.AsNoTracking().SingleAsync(u=>u.Id==otpParent.UserId)).EmailVerifiedAtUtc is null,"phone proof cannot mark Email verified");
 jwtClient.DefaultRequestHeaders.Authorization=null;
 var parentToken=tokens.CreateToken(parent.UserId,"test-parent","ADMIN").AccessToken; // forged role cannot overrule DB
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",parentToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).IsSuccessStatusCode,"signed JWT reads bound parent cases using current DB role");
 Check((await jwtClient.PostAsync("/api/cases",new StringContent(forgedCaseJson,System.Text.Encoding.UTF8,"application/json"))).StatusCode==HttpStatusCode.Forbidden,"JWT parent claiming ADMIN cannot create case");
 Check((await jwtClient.GetAsync($"/api/cases/{c.CaseId}")).StatusCode==HttpStatusCode.NotFound,"JWT revoked child hidden");
 var wrongKey=new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",new EarlyInterventionCare.Api.Services.Authentication.JwtTokenService(jwtOptions,wrongKey).CreateToken(parent.UserId,"test","PARENT").AccessToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"JWT wrong signature denied");
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",new EarlyInterventionCare.Api.Services.Authentication.JwtTokenService(new(){Issuer="wrong-issuer",Audience=jwtOptions.Audience},testKey).CreateToken(parent.UserId,"test","PARENT").AccessToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"JWT wrong issuer denied");
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",new EarlyInterventionCare.Api.Services.Authentication.JwtTokenService(new(){Issuer=jwtOptions.Issuer,Audience="wrong-audience"},testKey).CreateToken(parent.UserId,"test","PARENT").AccessToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"JWT wrong audience denied");
 var expiredJwt=new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(jwtOptions.Issuer,jwtOptions.Audience,new[]{new Claim("userId",parent.UserId.ToString())},DateTime.UtcNow.AddHours(-2),DateTime.UtcNow.AddHours(-1),new Microsoft.IdentityModel.Tokens.SigningCredentials(testKey,Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256));
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(expiredJwt));
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"JWT expired token denied");
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",tokens.CreateToken(unverified.UserId,"unverified","PARENT").AccessToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Forbidden,"JWT signature alone does not verify phone");
 await db.Users.Where(u=>u.Id==parent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"DISABLED"));
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",parentToken);
 Check((await jwtClient.GetAsync("/api/parent/cases")).StatusCode==HttpStatusCode.Unauthorized,"already issued JWT blocked after account disabled");
 await db.Users.Where(u=>u.Id==parent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"ACTIVE"));
 jwtClient.DefaultRequestHeaders.Authorization=null;
 StringContent EmailJson(object body)=>new(JsonSerializer.Serialize(body),System.Text.Encoding.UTF8,"application/json");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/request",EmailJson(new{email="otp-parent@example.invalid"}))).StatusCode==HttpStatusCode.ServiceUnavailable,"Email API disabled before migration sends nothing");
 Check(emailHttpSender.Count==0,"disabled gate makes zero delivery calls");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/verify",EmailJson(new{challengeId="fake",code="123456"}))).StatusCode==HttpStatusCode.ServiceUnavailable,"disabled gate cannot issue JWT");
 emailHttpSettings.Enabled=true;
 Check((await jwtClient.PostAsync("/api/parent/auth/email/request",EmailJson(new{email="invalid"}))).StatusCode==HttpStatusCode.BadRequest,"Email HTTP validation");
 jwtClient.DefaultRequestHeaders.Add("Origin","https://untrusted.example");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/request",EmailJson(new{email="otp-parent@example.invalid"}))).StatusCode==HttpStatusCode.Forbidden,"cross-origin mail request denied");
 Check(emailHttpSender.Count==0,"cross-origin request sends nothing");
 jwtClient.DefaultRequestHeaders.Remove("Origin");
 var httpEmailRequest=await jwtClient.PostAsync("/api/parent/auth/email/request",EmailJson(new{email="otp-parent@example.invalid",userId=parent.UserId,organizationId=otherOrg.Id}));
 var httpEmailBody=await httpEmailRequest.Content.ReadAsStringAsync();
 var httpEmailChallenge=JsonSerializer.Deserialize<EarlyInterventionCare.Api.Services.Email.ParentEmailChallenge>(httpEmailBody,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
 Check(httpEmailRequest.IsSuccessStatusCode&&httpEmailRequest.Headers.CacheControl?.NoStore==true,"Email request no-store response");
 using(var httpEmailDocument=JsonDocument.Parse(httpEmailBody))Check(httpEmailDocument.RootElement.EnumerateObject().Count()==3&&!httpEmailDocument.RootElement.TryGetProperty("code",out _),"Email HTTP never returns code or account identity");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/request",EmailJson(new{email="OTP-PARENT@EXAMPLE.INVALID"}))).StatusCode==HttpStatusCode.TooManyRequests,"Email resend throttle over HTTP");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/verify",EmailJson(new{challengeId=httpEmailChallenge.ChallengeId,code="000000"==emailHttpSender.Code?"999999":"000000"}))).StatusCode==HttpStatusCode.Unauthorized,"wrong Email OTP over HTTP");
 var httpEmailVerified=await jwtClient.PostAsync("/api/parent/auth/email/verify",EmailJson(new{challengeId=httpEmailChallenge.ChallengeId,code=emailHttpSender.Code,email=parent.Email,userId=parent.UserId,organizationId=otherOrg.Id}));
 var httpEmailLogin=JsonSerializer.Deserialize<EarlyInterventionCare.Api.Services.Authentication.ParentOtpLoginResponse>(await httpEmailVerified.Content.ReadAsStringAsync(),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
 Check(httpEmailVerified.IsSuccessStatusCode&&httpEmailLogin.UserId==otpParent.UserId,"Email HTTP trusts proof not forged Email/user/org");
 jwtClient.DefaultRequestHeaders.Authorization=new("Bearer",httpEmailLogin.AccessToken);
 var emailBoundCase=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="隔離驗收地址",ChildName="Email綁定驗收",BirthDate=new(2022,1,1)});
 var emailGuardian=await service.AddGuardianAsync(staff,emailBoundCase.CaseId,new GuardianInput{DisplayName="Email測試家長",Email="otp-parent@example.invalid",Phone="0955555555",Relationship="GUARDIAN"});
 var emailInvite=await service.InviteAsync(staff,emailBoundCase.CaseId,emailGuardian.GuardianId);
 var consentJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
 using var preConsentCases = await jwtClient.GetAsync("/api/parent/cases");
 Check(preConsentCases.StatusCode == HttpStatusCode.Forbidden &&
       (await preConsentCases.Content.ReadAsStringAsync()).Contains("CONSENT_REQUIRED"),
     "an Email-issued JWT cannot read cases before consent");
 using var prematureBinding = await jwtClient.PostAsync("/api/parent/bindings", EmailJson(new { invitationCode = emailInvite.Code }));
 Check(prematureBinding.StatusCode == HttpStatusCode.Forbidden &&
       (await prematureBinding.Content.ReadAsStringAsync()).Contains("CONSENT_REQUIRED"),
     "an Email-issued JWT cannot redeem the invitation before account consent");
 using var consentBootstrap = await jwtClient.GetAsync("/api/parent/consent/context");
 var consentContext = JsonSerializer.Deserialize<ConsentContextResponse>(
     await consentBootstrap.Content.ReadAsStringAsync(), consentJsonOptions)!;
 Check(consentBootstrap.IsSuccessStatusCode && consentContext.Document.DocumentVersionId == consentFixture.DocumentVersionId &&
       consentContext.Document.Version == consentFixture.Version && consentContext.Targets.Single().ConsentId is null,
     "the newly verified Email account receives the current test document without pre-recorded consent");
 var consentRequest = new RecordParentConsentRequest(consentContext.Document.DocumentVersionId,
     consentContext.Document.ContentHash, null, "AGREED", "DECLINED", Guid.NewGuid());
 using var staleConsent = await jwtClient.PostAsync("/api/parent/consent",
     EmailJson(consentRequest with { ContentHash = new string('0', 64) }));
 Check(staleConsent.StatusCode == HttpStatusCode.Conflict &&
       (await staleConsent.Content.ReadAsStringAsync()).Contains("CONSENT_VERSION_CHANGED") &&
       !await db.Set<ParentConsentRecord>().AnyAsync(r => r.ActorUserId == otpParent.UserId),
     "a stale document hash cannot create a consent record");
 using var recordedConsent = await jwtClient.PostAsync("/api/parent/consent", EmailJson(consentRequest));
 var consentReceipt = JsonSerializer.Deserialize<ParentConsentReceipt>(
     await recordedConsent.Content.ReadAsStringAsync(), consentJsonOptions)!;
 Check(recordedConsent.IsSuccessStatusCode && consentReceipt.DocumentVersionId == consentFixture.DocumentVersionId &&
       consentReceipt.DataUseDecision == "AGREED" && consentReceipt.TeacherParticipation == "DECLINED",
     "the verified parent can agree to data use while declining teacher participation");
 await using (var readbackDb = new ApplicationDbContext(options))
 {
     var storedConsent = await readbackDb.Set<ParentConsentRecord>().AsNoTracking()
         .SingleAsync(r => r.ConsentId == consentReceipt.ConsentId);
     Check(storedConsent.ActorUserId == otpParent.UserId && storedConsent.OrganizationId == org.Id &&
           storedConsent.DocumentVersionId == consentFixture.DocumentVersionId &&
           storedConsent.DocumentContentHash == consentFixture.ContentHash && storedConsent.ScopeKey == "ACCOUNT" &&
           storedConsent.DataUseDecision == "AGREED" && storedConsent.TeacherParticipation == "DECLINED",
         "a fresh database context reads the recorded actor, scope, document version and teacher choice");
 }
 using var consentReadbackClient = jwtApp.GetTestClient();
 consentReadbackClient.DefaultRequestHeaders.Authorization = new("Bearer", httpEmailLogin.AccessToken);
 using var readback = await consentReadbackClient.GetAsync("/api/parent/consent/context");
 var savedContext = JsonSerializer.Deserialize<ConsentContextResponse>(
     await readback.Content.ReadAsStringAsync(), consentJsonOptions)!;
 Check(readback.IsSuccessStatusCode && savedContext.Document.Version == consentFixture.Version &&
       savedContext.Targets.Single() is { DataUseDecision: "AGREED", TeacherParticipation: "DECLINED" } saved &&
       saved.ConsentId == consentReceipt.ConsentId,
     "a new HTTP client reads back the stored consent and document version");
 Check((await jwtClient.GetAsync("/api/parent/cases")).IsSuccessStatusCode,"Email-issued JWT passes signature and DB scope");
 Check(await(await jwtClient.GetAsync("/api/parent/cases")).Content.ReadAsStringAsync()=="[]","Email HTTP login does not auto-bind children");
 Check((await jwtClient.PostAsync("/api/parent/bindings",EmailJson(new{invitationCode=emailInvite.Code}))).IsSuccessStatusCode,"Email JWT redeems targeted invitation over HTTP");
 var emailBoundList=await(await jwtClient.GetAsync("/api/parent/cases")).Content.ReadAsStringAsync();
 Check(emailBoundList.Contains(emailBoundCase.CaseId.ToString())&&!emailBoundList.Contains(second.CaseId.ToString()),"Email login only reads its explicitly bound child");
 Check((await jwtClient.PostAsync("/api/parent/bindings",EmailJson(new{invitationCode=emailInvite.Code}))).StatusCode==HttpStatusCode.BadRequest,"Email invitation cannot replay over HTTP");
 checks += await ParentDefinitionIntegrationChecks.RunAsync(jwtClient, options, otpParent.UserId, emailBoundCase.CaseId, emailGuardian.GuardianId, tokens);
 await service.RevokeLinkAsync(staff,emailBoundCase.CaseId,emailGuardian.GuardianId);
 Check(await(await jwtClient.GetAsync("/api/parent/cases")).Content.ReadAsStringAsync()=="[]","Email JWT loses child scope after binding revoked");
 Check(await db.CaseGuardians.AsNoTracking().AnyAsync(l=>l.CaseId==emailBoundCase.CaseId&&l.LinkStatus=="REVOKED"),"Email revoke retains relationship record");
 Check((await jwtClient.PostAsync("/api/parent/auth/email/verify",EmailJson(new{challengeId=httpEmailChallenge.ChallengeId,code=emailHttpSender.Code}))).StatusCode==HttpStatusCode.Unauthorized,"Email HTTP proof replay denied");
 Check((await db.Users.AsNoTracking().SingleAsync(u=>u.Id==otpParent.UserId)).EmailVerifiedAtUtc.HasValue,"Email HTTP saves verified timestamp");

 using var medicalClient = jwtApp.GetTestClient();
 Check((await medicalClient.GetAsync("/api/cases")).StatusCode == HttpStatusCode.Unauthorized,
     "medical Case GET denies anonymous requests");
 medicalClient.DefaultRequestHeaders.Authorization = new("Bearer",
     new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(expiredJwt));
 Check((await medicalClient.GetAsync($"/api/cases/{c.CaseId}")).StatusCode == HttpStatusCode.Unauthorized,
     "medical Case detail denies expired JWT");

 var medicalStaff = await Account("MEDICAL_STAFF", "medical-reader", "0966666666", false, org.Id);
 medicalClient.DefaultRequestHeaders.Authorization = new("Bearer",
     tokens.CreateToken(outsider.UserId, "outside-reader", outsider.Role).AccessToken);
 var emptyCaseList = await medicalClient.GetAsync("/api/cases");
 Check(emptyCaseList.StatusCode == HttpStatusCode.OK && await emptyCaseList.Content.ReadAsStringAsync() == "[]",
     "authenticated staff with no visible cases gets an empty array");
 var outsideCase = await service.CreateAsync(outsider, new CaseInput
 {
     ChildName = "跨院所測試孩子", NationalId = "A123456789", Address = "隔離測試地址", BirthDate = new(2022, 1, 1)
 });
 var caseJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
 foreach (var medicalActor in new[] { staff, medicalStaff })
 {
     medicalClient.DefaultRequestHeaders.Authorization = new("Bearer",
         tokens.CreateToken(medicalActor.UserId, "medical-reader", medicalActor.Role).AccessToken);
     var medicalListResponse = await medicalClient.GetAsync("/api/cases?page=1&pageSize=100");
     var medicalCases = JsonSerializer.Deserialize<CaseDto[]>(await medicalListResponse.Content.ReadAsStringAsync(), caseJsonOptions);
     Check(medicalListResponse.StatusCode == HttpStatusCode.OK && medicalCases is not null &&
         medicalCases.Any(item => item.CaseId == c.CaseId) && medicalCases.All(item => item.CaseId != outsideCase.CaseId),
         $"{medicalActor.Role} Case list only contains visible cases");

     var medicalDetail = await medicalClient.GetAsync($"/api/cases/{c.CaseId}");
     Check(medicalDetail.StatusCode == HttpStatusCode.OK &&
         JsonSerializer.Deserialize<CaseDto>(await medicalDetail.Content.ReadAsStringAsync(), caseJsonOptions)?.CaseId == c.CaseId,
         $"{medicalActor.Role} reads the in-scope Case detail");

     var foreignDetail = await medicalClient.GetAsync($"/api/cases/{outsideCase.CaseId}");
     using var foreignBody = JsonDocument.Parse(await foreignDetail.Content.ReadAsStringAsync());
     Check(foreignDetail.StatusCode == HttpStatusCode.NotFound &&
         foreignBody.RootElement.GetProperty("code").GetString() == "CASE_NOT_FOUND",
         $"{medicalActor.Role} cannot discover a cross-organization Case");
 }
 await jwtApp.StopAsync();
}
// Email proof must select an approved account, never infer a child or organization.
var emailMail=new EmailTestSender();
var emailVerification=new EarlyInterventionCare.Api.Services.Email.ParentEmailVerification(emailMail,clock);
var emailLogin=new EarlyInterventionCare.Api.Services.Authentication.ParentEmailAuthenticationService(db,emailVerification,tokens,clock);
async Task<EarlyInterventionCare.Api.Services.Authentication.ParentOtpLoginResponse> EmailLogin(string email)
{
 var proof=await emailLogin.RequestAsync(email);return await emailLogin.VerifyAsync(proof.ChallengeId,emailMail.Code);
}
var emailProof=await emailLogin.RequestAsync("OTP-PARENT@EXAMPLE.INVALID");
var emailCode=emailMail.Code;
await Error(async()=>{await emailLogin.VerifyAsync(emailProof.ChallengeId,"invalid");},"OTP_INVALID");
var emailResult=await emailLogin.VerifyAsync(emailProof.ChallengeId,emailCode);
Check(emailResult.UserId==otpParent.UserId&&emailResult.Role=="PARENT"&&!string.IsNullOrEmpty(emailResult.AccessToken),"Email proof issues JWT for approved account only");
var emailAccount=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==otpParent.UserId);
Check(emailAccount.EmailVerifiedAtUtc.HasValue,"Email proof updates EmailVerifiedAtUtc");
var emailActor=await access.ActorAsync(Principal(otpParent.UserId));
Check(emailActor.EmailVerified&&(await service.ParentCasesAsync(emailActor)).Count==0,"Email verification does not auto-bind children");
await Error(async()=>{await emailLogin.VerifyAsync(emailProof.ChallengeId,emailCode);},"OTP_INVALID");
await Error(async()=>{await EmailLogin("unknown@example.invalid");},"PARENT_ACCOUNT_NOT_READY");
Check(!await db.Users.AnyAsync(u=>u.NormalizedEmail=="unknown@example.invalid"),"unknown Email never creates account");
await Error(async()=>{await EmailLogin("staff@example.invalid");},"PARENT_ACCOUNT_NOT_READY");
await db.Users.Where(u=>u.Id==wrong.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"DISABLED"));
await Error(async()=>{await EmailLogin("wrong@example.invalid");},"PARENT_ACCOUNT_NOT_READY");
await db.Users.Where(u=>u.Id==wrong.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"ACTIVE"));
await db.Organizations.Where(o=>o.Id==org.Id).ExecuteUpdateAsync(s=>s.SetProperty(o=>o.Status,"DISABLED"));
await Error(async()=>{await EmailLogin("unverified@example.invalid");},"PARENT_ACCOUNT_NOT_READY");
await db.Organizations.Where(o=>o.Id==org.Id).ExecuteUpdateAsync(s=>s.SetProperty(o=>o.Status,"ACTIVE"));
var ambiguous=await Account("PARENT","ambiguous","0988888888",false,otherOrg.Id);
await db.Users.Where(u=>u.Id==ambiguous.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Email,"guardian@example.invalid").SetProperty(u=>u.NormalizedEmail,"guardian@example.invalid"));
await Error(async()=>{await EmailLogin("guardian@example.invalid");},"PARENT_ACCOUNT_NOT_READY");
await db.Users.Where(u=>u.Id==ambiguous.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Email,"ambiguous@example.invalid").SetProperty(u=>u.NormalizedEmail,"ambiguous@example.invalid"));
await db.Users.Where(u=>u.Id==unverified.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.PhoneVerifiedAtUtc,clock.GetUtcNow().UtcDateTime));
var phoneOnlyActor=await access.ActorAsync(Principal(unverified.UserId));
Check(phoneOnlyActor.PhoneVerified&&!phoneOnlyActor.EmailVerified,"phone proof never grants Email verification");
await Error(async()=>{await service.ParentCasesAsync(phoneOnlyActor);},"EMAIL_VERIFICATION_REQUIRED");
await db.Users.Where(u=>u.Id==parent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Email,"changed@example.invalid"));
Check(!(await access.ActorAsync(Principal(parent.UserId))).EmailVerified,"mismatched login email invalidates scope");
await db.Users.Where(u=>u.Id==parent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Email,"guardian@example.invalid"));

// Two independent relational contexts redeem the same code; only one succeeds.
var raceCase=await service.CreateAsync(staff,new CaseInput{NationalId="A123456789",Address="測試地址",ChildName="競爭綁定",BirthDate=new(2020,1,1)});
var raceGuardian=await service.LinkGuardianAsync(staff,raceCase.CaseId,g.GuardianId,new GuardianLinkInput{Relationship="GUARDIAN"});var raceInvite=await service.InviteAsync(staff,raceCase.CaseId,raceGuardian.GuardianId);
var file=Path.Combine(Path.GetTempPath(),"earlycare-binding-test-"+Guid.NewGuid().ToString("N")+".db");
try{
 using(var copy=new SqliteConnection("Data Source="+file)){copy.Open();conn.BackupDatabase(copy);}
 async Task<bool> Redeem(){await using var raceDb=new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Data Source="+file+";Default Timeout=5").UseModel(testModel).Options);var scope=new CaseAccessService(raceDb);try{await new CaseGuardianService(raceDb,scope,clock).BindAsync(parent,raceInvite.Code);return true;}catch(CaseAccessException e)when(e.Code=="INVITATION_UNAVAILABLE"){return false;}}
 var races=await Task.WhenAll(Task.Run(Redeem),Task.Run(Redeem));Check(races.Count(ok=>ok)==1,"concurrent invitation redemption exactly once");
 await using var readBack=new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Data Source="+file).UseModel(testModel).Options);Check((await readBack.ParentBindingInvitations.AsNoTracking().SingleAsync(i=>i.InvitationId==raceInvite.InvitationId)).ConsumedByUserId==parent.UserId,"binding persists in fresh context");
}finally{SqliteConnection.ClearAllPools();File.Delete(file);}
await ExistingPrimaryContactChecks.ServiceAsync(db, options, service, staff, parent, outsider, Check);
await LegacyCaseIdentifierChecks.RunAsync(db, options, service, client, staff, parent, outsider, Check);
await GuardianDirectoryAccessChecks.RunAsync(db, service, client, staff, outsider, Check);
var principal=Principal(parent.UserId);await db.Users.Where(u=>u.Id==parent.UserId).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.Status,"DISABLED"));await Error(async()=>{await access.ActorAsync(principal);},"UNAUTHENTICATED");
await using var mysql=new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseMySql("Server=localhost;Database=offline;User=x;Password=x",new MySqlServerVersion(new Version(8,4,11))).Options);
Check(mysql.Model.FindEntityType(typeof(CaseGuardian))!.FindPrimaryKey()!.Properties.Count==2,"production composite key");Check(mysql.Model.FindEntityType(typeof(ParentBindingInvitation))!.GetIndexes().Any(i=>i.IsUnique),"production unique hash");Check(mysql.Model.GetEntityTypes().SelectMany(e=>e.GetForeignKeys()).All(f=>f.DeleteBehavior==DeleteBehavior.Restrict),"restricted deletes");
Console.WriteLine($"PASS: {checks} relational Case/Guardian/Email checks; account proof, scope, binding/replay/expiry/revoke, profile revision, teacher privacy, multi-child and disabled account. MySQL mapping inspected; no real DB migration performed.");
sealed class Clock:TimeProvider{DateTimeOffset now=new(2026,10,13,0,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>now;public void Advance(TimeSpan duration)=>now+=duration;}

sealed class EmailTestSender:EarlyInterventionCare.Api.Services.Email.IParentEmailSender
{
 public string Code="";public int Count;
 public Task SendCodeAsync(string email,string code,int validMinutes,CancellationToken ct=default){Count++;Code=code;return Task.CompletedTask;}
}

// Provider double exists solely inside this executable; never registered by the application.
sealed class TestSms:EarlyInterventionCare.Api.Services.Authentication.IParentSmsVerification
{
 public bool Configured {get;set;}
 readonly Dictionary<string,string> pending=new();
 public Task<EarlyInterventionCare.Api.Services.Authentication.ParentOtpChallenge> RequestAsync(string phone,CancellationToken ct)
 {
  if(!Configured)return new EarlyInterventionCare.Api.Services.Authentication.ParentSmsUnavailable().RequestAsync(phone,ct);
  var id=Guid.NewGuid().ToString("N");pending[id]=phone;
  return Task.FromResult(new EarlyInterventionCare.Api.Services.Authentication.ParentOtpChallenge(id,DateTimeOffset.UtcNow.AddMinutes(5),60));
 }
 public Task<EarlyInterventionCare.Api.Services.Authentication.VerifiedParentPhone?> VerifyAsync(string id,string code,CancellationToken ct)
 {
  if(!Configured)return new EarlyInterventionCare.Api.Services.Authentication.ParentSmsUnavailable().VerifyAsync(id,code,ct);
  if(code=="654321"&&pending.Remove(id,out var phone))return Task.FromResult<EarlyInterventionCare.Api.Services.Authentication.VerifiedParentPhone?>(new(phone));
  return Task.FromResult<EarlyInterventionCare.Api.Services.Authentication.VerifiedParentPhone?>(null);
 }
}

sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
{
 protected override Task<AuthenticateResult> HandleAuthenticateAsync()
 {
  string id=Request.Headers["X-Test-User"].ToString();
  if(string.IsNullOrEmpty(id)&&Request.Headers.Authorization.ToString().StartsWith("Bearer "))id=Request.Headers.Authorization.ToString()[7..];
  if(!Guid.TryParse(id,out _))return Task.FromResult(AuthenticateResult.NoResult());
  var identity=new ClaimsIdentity(new[]{new Claim("userId",id.ToString()),new Claim("role","ADMIN")},Scheme.Name);
  return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name)));
 }
}
