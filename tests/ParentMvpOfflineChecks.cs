using System.Reflection;
using System.Security.Claims;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Options;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

internal static class ParentMvpOfflineChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        using var db = new ApplicationDbContextFactory().CreateDbContext([]);
        var otp = new OtpContractStub();
        var tokens = new JwtTokenService(new JwtOptions
        {
            Issuer = "offline", Audience = "offline", ExpirationMinutes = 5
        }, new SymmetricSecurityKey(new byte[32]));
        var login = new ParentEmailAuthenticationService(db, otp, tokens, TimeProvider.System);
        var options = new ParentMvpOptions();
        var http = new DefaultHttpContext();
        var controller = new ParentEmailAuthenticationController(login, Microsoft.Extensions.Options.Options.Create(options))
        { ControllerContext = new ControllerContext { HttpContext = http } };
        const string syntheticEmail = "parent@example.invalid";
        var request = new ParentEmailOtpRequest { Email = syntheticEmail };
        check(await controller.RequestCode(request, default) is ObjectResult { StatusCode: 503 } && otp.Requests == 0,
            "disabled Parent OTP stops at HTTP contract guard");
        options.Enabled = true;
        check(await controller.RequestCode(request, default) is BadRequestObjectResult && otp.Requests == 0,
            "Parent OTP requires HTTPS");
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("staging.example.invalid");
        http.Request.Headers.Origin = "https://other.example.invalid";
        check(await controller.RequestCode(request, default) is ObjectResult { StatusCode: 403 } && otp.Requests == 0,
            "Parent OTP rejects a foreign origin");
        http.Request.Headers.Origin = "https://staging.example.invalid";
        check(await controller.RequestCode(request, default) is OkObjectResult { Value: ParentEmailChallenge } &&
            otp.Requests == 1 && otp.LastEmail == syntheticEmail, "same-origin OTP follows 11 request DTO and delivery contract");
        await Reject(async () => { await login.VerifyAsync(new string('0', 64), "000000"); }, "OTP_INVALID", 401, check);

        var mailbox = new SyntheticParentOtpDelivery();
        await mailbox.DeliverAsync(syntheticEmail, "010101", default);
        check(mailbox.TakeForTest() == "010101" && mailbox.TakeForTest() == null, "synthetic mailbox is in memory and one-use");
        await Reject(() => mailbox.DeliverAsync("parent@example.com", "010101", default), "EMAIL_LOGIN_UNAVAILABLE", 503, check);
        var id = Guid.NewGuid();
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        check(jwt.ReadJwtToken(tokens.CreateParentOtpToken(id, "synthetic").AccessToken).Claims.Any(c =>
            c.Type == "parent_auth" && c.Value == "email_otp") &&
            !jwt.ReadJwtToken(tokens.CreateToken(id, "synthetic", "PARENT").AccessToken).Claims.Any(c => c.Type == "parent_auth"),
            "OTP session is distinguishable from generic medical or password JWT");
        var parent = new ParentActorProvider(db);
        var generic = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", id.ToString()),new Claim("role","PARENT")],
            "fixture", "username","role"));
        await Reject(async () => { await parent.ResolveAsync(generic); }, "UNAUTHENTICATED", 401, check);
        var fakeMedical = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", id.ToString()),new Claim("role","CASE_MANAGER"),
            new Claim("parent_auth","email_otp")], "fixture","username","role"));
        await Reject(async () => { await parent.ResolveAsync(fakeMedical); }, "UNAUTHENTICATED", 401, check);
        var sql = parent.ReadableCases(new CaseActor(id,Guid.NewGuid(),"PARENT")).ToQueryString();
        check(sql.Contains("parent_user_id") && sql.Contains("bound_at_utc") && sql.Contains("revoked_at_utc") &&
            sql.Contains("link_status") && sql.Contains("organization_id") && !sql.Contains("is_primary_contact"),
            "SQL scope requires existing verified binding and never substitutes primary contact");

        var version = Guid.NewGuid();
        var task = new QuestionnaireTask { TaskId = Guid.NewGuid(), QuestionnaireVersionId = version };
        var draft = new QuestionnaireDraft { Revision = 1 };
        var input = new ParentTaskWriteInput(version,"1","synthetic","2021-01-01",[],null,"MOTHER");
        var revision = typeof(ParentTaskWorkflow).GetMethod("RequireRevision",BindingFlags.Static|BindingFlags.NonPublic)!;
        revision.Invoke(null,[input, task, draft]);
        check(true,"current draft revision is accepted");
        await Reject(() => CheckRevision(input with {ExpectedRevision="0"}), "DRAFT_CONFLICT",409,check);
        await Reject(() => CheckRevision(input with {QuestionnaireVersionId=Guid.NewGuid()}), "VERSION_CHANGED",409,check);
        Task CheckRevision(ParentTaskWriteInput value)
        {
            try { revision.Invoke(null,[value, task, draft]); }
            catch (TargetInvocationException e) when (e.InnerException is CaseAccessException error) { throw error; }
            return Task.CompletedTask;
        }

        var content = new ValidatedQuestionnaireContent("synthetic", new DateOnly(2021,1,1), [new("q1","yes")],null);
        var hash = typeof(ParentTaskWorkflow).GetMethod("PayloadHash",BindingFlags.Static|BindingFlags.NonPublic)!;
        byte[] Digest(string relationship, ValidatedQuestionnaireContent value) =>
            (byte[])hash.Invoke(null,[task.TaskId,version,relationship,value])!;
        check(Digest("MOTHER",content).SequenceEqual(Digest("MOTHER",content)) &&
            !Digest("MOTHER",content).SequenceEqual(Digest("CAREGIVER",content)) &&
            !Digest("MOTHER",content).SequenceEqual(Digest("MOTHER",content with { Answers = [new("q1","no")] })),
            "parent replay hashes include both normalized answers and relationship");
        check(db.Model.FindEntityType(typeof(QuestionnaireResponse))!.GetIndexes().Any(i => i.IsUnique &&
            i.Properties.Count == 1 && i.Properties[0].Name == nameof(QuestionnaireResponse.TaskId)),
            "unique task response protects against concurrent duplicate submissions");
        var routes = typeof(ParentMvpController).GetMethods().Concat(typeof(CasesController).GetMethods())
            .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>())
            .SelectMany(a => a.HttpMethods.Select(method => method + " " + a.Template)).ToArray();
        check(routes.Length == routes.Distinct().Count() &&
            routes.Contains("PUT api/parent/tasks/{taskId:guid}/draft") &&
            routes.Contains("POST api/parent/tasks/{taskId:guid}/submit") &&
            routes.Contains("GET api/cases/{caseId:guid}/tasks/{taskId:guid}/parent-result"),
            "parent UI endpoints and medical read route are unique");
    }

    private static async Task Reject(Func<Task> action, string code, int status, Action<bool,string> check)
    {
        try { await action(); }
        catch (CaseAccessException e) { check(e.Code == code && e.Status == status, code); return; }
        check(false, code);
    }

    private sealed class OtpContractStub : IParentEmailVerification
    {
        public int Requests { get; private set; }
        public string? LastEmail { get; private set; }
        public Task<ParentEmailChallenge> RequestAsync(string email, CancellationToken ct)
        {
            Requests++;
            LastEmail = email;
            return Task.FromResult(new ParentEmailChallenge(new string('0',64),DateTimeOffset.UtcNow.AddMinutes(5),60));
        }
        public Task<VerifiedParentEmail?> VerifyAsync(string challengeId, string code, CancellationToken ct) =>
            Task.FromResult<VerifiedParentEmail?>(null);
    }
}
