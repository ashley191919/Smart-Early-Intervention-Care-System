using System.Data.Common;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Questionnaires;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Controllers;

public sealed class QuestionnaireErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is CaseAccessException access)
            context.Result = new ObjectResult(new { code = access.Code, message = access.Message }) { StatusCode = access.Status };
        else if (context.Exception is QuestionnaireOperationException operation)
            context.Result = new ObjectResult(new { code = operation.Code, message = operation.Message }) { StatusCode = operation.Status };
        else if (context.Exception is DbException or DbUpdateException or TimeoutException)
            context.Result = new ObjectResult(new { code = "SERVICE_UNAVAILABLE", message = "問卷服務暫時無法使用。" }) { StatusCode = 503 };
        else return;
        context.ExceptionHandled = true;
    }
}

[ApiController]
[Authorize]
[QuestionnaireErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class QuestionnairesController(QuestionnaireService service, ApplicationDbContext db,
    IWebHostEnvironment environment, IOptions<ParentMvpOptions> options) : ControllerBase
{
    [HttpGet("api/questionnaires")]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var denied = await CheckUser(ct);
        return denied ?? Ok(await service.ListAsync(ct));
    }

    [HttpGet("api/cases/{caseId:guid}/tasks")]
    public async Task<IActionResult> Tasks(Guid caseId, [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        var denied = await CheckCaseReadAsync(caseId, authorizer, ct);
        return denied ?? Ok(await service.ListTasksAsync(caseId, ct));
    }

    [HttpGet("api/cases/{caseId:guid}/questionnaire-versions")]
    public async Task<IActionResult> Versions(Guid caseId, [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        if (CheckFormalRequest(caseId) is { } denied) return denied;
        await authorizer.AuthorizeAsync(caseId, AssessmentRoundService.ManagePermission, CaseRelationship.CaseManagement, ct);
        return Ok(await service.ListAssignableAsync(ct));
    }

    [HttpGet("api/cases/{caseId:guid}/tasks/completion")]
    public async Task<IActionResult> Completion(Guid caseId, [FromServices] CaseOperationAuthorizer authorizer,
        [FromServices] AssessmentRoundService rounds, CancellationToken ct)
    {
        var denied = await CheckCaseReadAsync(caseId, authorizer, ct);
        if (denied is not null) return denied;
        var completion = await service.CompletionAsync(caseId, ct);
        return Ok(CaseAllowed(caseId) ? completion : completion with { CurrentRound = await rounds.ReadAsync(caseId, ct) });
    }

    [HttpPost("api/cases/{caseId:guid}/tasks")]
    public async Task<IActionResult> Assign(Guid caseId, AssignQuestionnaireRequest request, CancellationToken ct)
    {
        var formal = !CaseAllowed(caseId);
        if (formal && CheckFormalRequest(caseId) is { } denied) return denied;
        var actor = await HttpContext.RequestServices.GetRequiredService<CaseOperationAuthorizer>()
            .AuthorizeAsync(caseId, AssessmentRoundService.ManagePermission, CaseRelationship.CaseManagement, ct);
        var taskId = await service.AssignAsync(caseId, request, ct, formal, actor.OrganizationId);
        return CreatedAtAction(nameof(Tasks), new { caseId }, new { taskId, caseId,
            request.QuestionnaireVersionId, request.RespondentRole, request.AssignmentRound, request.IsRequired, taskStatus = "PENDING" });
    }

    [HttpPost("api/cases/{caseId:guid}/tasks/batch")]
    public async Task<IActionResult> AssignBatch(Guid caseId, AssignQuestionnaireBatchRequest request,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        if (CheckFormalRequest(caseId) is { } denied) return denied;
        var actor = await authorizer.AuthorizeAsync(caseId, AssessmentRoundService.ManagePermission,
            CaseRelationship.CaseManagement, ct);
        var result = await service.AssignBatchAsync(caseId, actor.OrganizationId, request.Items, ct);
        return result.Replayed ? Ok(result) : CreatedAtAction(nameof(Tasks), new { caseId }, result);
    }

    private async Task<IActionResult?> CheckCaseReadAsync(Guid caseId, CaseOperationAuthorizer authorizer,
        CancellationToken ct)
    {
        if (CaseAllowed(caseId)) return await CheckUser(ct);
        if (CheckFormalRequest(caseId) is { } denied) return denied;
        await authorizer.AuthorizeAsync(caseId, "questionnaire.task.read", CaseRelationship.CaseRead, ct);
        return null;
    }

    private IActionResult? CheckFormalRequest(Guid caseId)
    {
        if (options.Value is not { Enabled: true, UseDynamicQuestionnaireTasks: true } || caseId == CoreDevelopmentSeed.CaseId)
            return NotFound();
        if (User.Identity?.IsAuthenticated != true) return Unauthorized();
        if (!Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext))
            return Forbid();
        return null;
    }

    private bool CaseAllowed(Guid caseId) => environment.IsDevelopment() && caseId == CoreDevelopmentSeed.CaseId;

    private async Task<IActionResult?> CheckUser(CancellationToken ct)
    {
        var claims = User.FindAll("userId").ToArray();
        if (claims.Length != 1 || !Guid.TryParse(claims[0].Value, out var userId) || userId == Guid.Empty) return Unauthorized();
        var account = await (from user in db.Users.AsNoTracking()
            join role in db.Roles.AsNoTracking() on user.RoleId equals role.Id
            where user.Id == userId select new { user.Status, role.Name }).SingleOrDefaultAsync(ct);
        if (account is null || account.Status != "ACTIVE") return Unauthorized();
        return account.Name is "ADMIN" or "CASE_MANAGER" ? null : Forbid();
    }
}
