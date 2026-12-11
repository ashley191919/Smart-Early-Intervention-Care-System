using System.Data;
using System.Data.Common;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.Controllers;

public sealed class ParentMvpErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var (status, code, message) = context.Exception switch
        {
            CaseAccessException e => (e.Status, e.Code, e.Message),
            QuestionnaireWorkflowException e => (e.Status, e.Code, e.Message),
            DbUpdateConcurrencyException => (409, "DRAFT_CONFLICT", "資料已更新，請重新查詢。"),
            MySqlConnector.MySqlException { Number: 1062 } or DbUpdateException { InnerException: MySqlConnector.MySqlException { Number: 1062 } } =>
                (409, "DATA_CONFLICT", "資料已更新，請重新查詢。"),
            DbException or DbUpdateException or TimeoutException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException =>
                (503, "SERVICE_UNAVAILABLE", "資料服務暫時無法使用。"),
            _ => (0, "", "")
        };
        if (status == 0) return;
        context.Result = new ObjectResult(new { code, message, traceId = context.HttpContext.TraceIdentifier }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}

public sealed record ParentBindingInput(string? InvitationCode);

[ApiController, Authorize, ParentMvpErrors, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ParentMvpController(ApplicationDbContext db, IOptions<ParentMvpOptions> options,
    ParentTaskWorkflow tasks, ParentTeacherService teacher, ParentConsentService consent, ParentBindingService bindings,
    TeacherPrivateIngress? teacherPrivateIngress = null) : ControllerBase
{
    [HttpPost("api/parent/bindings"), EnableRateLimiting("parent-binding")]
    public async Task<IActionResult> Bind(ParentBindingInput input, CancellationToken ct)
    {
        RequireEnabled();
        return Ok(new { CaseId = await bindings.BindAsync(User, input.InvitationCode, ct) });
    }

    [HttpGet("api/parent/consent/context")]
    public async Task<IActionResult> ConsentContext(CancellationToken ct)
    {
        RequireEnabled();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var value = await consent.ContextAsync(User, ct);
        await tx.CommitAsync(ct);
        return Ok(value);
    }

    [HttpPost("api/parent/consent")]
    public async Task<IActionResult> RecordConsent(RecordParentConsentRequest input, CancellationToken ct)
    {
        RequireEnabled();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var value = await consent.RecordAsync(User, input, ct);
        await tx.CommitAsync(ct);
        return Ok(value);
    }

    [HttpGet("api/parent/cases/{caseId:guid}/teacher-invitation")]
    public async Task<IActionResult> TeacherContext(Guid caseId, CancellationToken ct)
    { RequireEnabled(); return Ok(await teacher.ContextAsync(User, caseId, ct)); }

    [HttpPost("api/parent/cases/{caseId:guid}/teacher-participation")]
    public async Task<IActionResult> TeacherParticipation(Guid caseId, TeacherParticipationInput input, CancellationToken ct)
    { RequireEnabled(); return Ok(await teacher.ParticipationAsync(User, caseId, input, ct)); }

    [HttpPost("api/parent/cases/{caseId:guid}/teacher-invitation"), EnableRateLimiting("parent-binding")]
    public async Task<IActionResult> TeacherInvitation(Guid caseId, CancellationToken ct)
    { RequireEnabled(); return Ok(await teacher.IssueAsync(User, caseId,
        teacherPrivateIngress?.InvitationOrigin(Request) ?? $"{Request.Scheme}://{Request.Host}", ct)); }

    [HttpGet("api/parent/cases")]
    public async Task<IActionResult> Cases(int page = 1, int pageSize = 20, CancellationToken ct = default)
    { RequireEnabled(); return Ok(await tasks.CasesAsync(User, page, pageSize, ct)); }

    [HttpGet("api/parent/profile")]
    public async Task<IActionResult> Profiles(CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.ProfilesAsync(User, ct)); }

    [HttpGet("api/parent/cases/{caseId:guid}/tasks")]
    public async Task<IActionResult> Tasks(Guid caseId, CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.TasksAsync(User, caseId, ct)); }

    [HttpGet("api/parent/tasks/{taskId:guid}/questionnaire")]
    public async Task<IActionResult> Definition(Guid taskId, CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.DefinitionAsync(User, taskId, ct)); }

    [HttpGet("api/parent/tasks/{taskId:guid}/draft")]
    public async Task<IActionResult> Draft(Guid taskId, CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.GetDraftAsync(User, taskId, ct)); }

    [HttpPut("api/parent/tasks/{taskId:guid}/draft")]
    public async Task<IActionResult> Save(Guid taskId, ParentTaskWriteInput input, CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.SaveDraftAsync(User, taskId, input, ct)); }

    [HttpPost("api/parent/tasks/{taskId:guid}/submit")]
    public async Task<IActionResult> Submit(Guid taskId, ParentTaskWriteInput input, CancellationToken ct)
    {
        RequireEnabled();
        var keys = Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || !Guid.TryParseExact(keys[0], "D", out var key) || key == Guid.Empty)
            throw new CaseAccessException("INVALID_IDEMPOTENCY_KEY", 400, "請重新確認提交識別。");
        return Ok(await tasks.SubmitAsync(User, taskId, key, input, ct));
    }

    [HttpGet("api/parent/tasks/{taskId:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid taskId, CancellationToken ct)
    { RequireEnabled(); return Ok(await tasks.GetReceiptAsync(User, taskId, ct)); }

    [HttpPost("api/cases/{caseId:guid}/guardians/{guardianId:guid}/invitations")]
    public async Task<IActionResult> Invitation(Guid caseId, Guid guardianId,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        RequireEnabled();
        if (!StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext)) return Forbid();
        var actor = await authorizer.AuthorizeAsync(caseId, "case.read", CaseRelationship.CaseManagement, ct);
        return Ok(await bindings.IssueAsync(actor, caseId, guardianId, ct));
    }

    [HttpGet("api/cases/{caseId:guid}/guardians/{guardianId:guid}/invitation-eligibility")]
    public async Task<IActionResult> InvitationEligibility(Guid caseId, Guid guardianId,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        RequireEnabled();
        if (!StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext)) return Forbid();
        var actor = await authorizer.AuthorizeAsync(caseId, "case.read", CaseRelationship.CaseManagement, ct);
        return Ok(await bindings.EligibilityAsync(actor, caseId, guardianId, ct));
    }

    [HttpGet("api/cases/{caseId:guid}/tasks/{taskId:guid}/parent-result")]
    public async Task<IActionResult> MedicalResult(Guid caseId, Guid taskId,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        RequireEnabled();
        if (options.Value.UseDynamicQuestionnaireTasks && !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext))
            return Forbid();
        var actor = await authorizer.AuthorizeAsync(caseId, QuestionnaireResultPermissions.Read, CaseRelationship.CaseRead, ct);
        return Ok(await tasks.MedicalResultAsync(actor, caseId, taskId, ct));
    }

    [HttpGet("api/cases/{caseId:guid}/tasks/{taskId:guid}/parent-result/definition")]
    public async Task<IActionResult> MedicalResultDefinition(Guid caseId, Guid taskId,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        RequireEnabled();
        if (!StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext)) return Forbid();
        var actor = await authorizer.AuthorizeAsync(caseId, QuestionnaireResultPermissions.Read, CaseRelationship.CaseRead, ct);
        return Ok(await tasks.MedicalResultDefinitionAsync(actor, caseId, taskId, ct));
    }

    private void RequireEnabled()
    {
        if (!options.Value.Enabled || (!options.Value.UseDynamicQuestionnaireTasks && options.Value.AllowedTaskIds.Length == 0))
            throw new CaseAccessException("PARENT_ACCESS_NOT_INTEGRATED", 503, "家長服務暫時無法使用。");
        if (!Request.IsHttps)
            throw new CaseAccessException("HTTPS_REQUIRED", 400, "請使用 HTTPS。");
        if (!HttpMethods.IsGet(Request.Method) && (Request.Headers.Origin.Count != 1 ||
            !string.Equals(Request.Headers.Origin[0], $"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase)))
            throw new CaseAccessException("REQUEST_ORIGIN_REJECTED", 403, "請由本系統頁面操作。");
    }
}
