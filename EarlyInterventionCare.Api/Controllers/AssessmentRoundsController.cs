using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, Authorize, CaseErrors, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/cases/{caseId:guid}")]
public sealed class AssessmentRoundsController(AssessmentRoundService rounds, CaseOperationAuthorizer access,
    IOptions<ParentMvpOptions> options) : ControllerBase
{
    [HttpPost("assessment-round/next")]
    public Task<IActionResult> Next(Guid caseId, AssessmentRoundChange input, CancellationToken ct) =>
        Change(caseId, input, AssessmentRoundAction.OpenNext, ct);

    [HttpPost("assessment-round/confirm")]
    public Task<IActionResult> Confirm(Guid caseId, AssessmentRoundChange input, CancellationToken ct) =>
        Change(caseId, input, AssessmentRoundAction.Confirm, ct);

    [HttpPost("assessment-round/reopen")]
    public Task<IActionResult> Reopen(Guid caseId, AssessmentRoundChange input, CancellationToken ct) =>
        Change(caseId, input, AssessmentRoundAction.Reopen, ct);

    [HttpPost("tasks/{taskId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid caseId, Guid taskId, CancelQuestionnaireTaskRequest input, CancellationToken ct)
    {
        if (CheckTransport(caseId) is { } denied) return denied;
        var actor = await access.AuthorizeAsync(caseId, AssessmentRoundService.ManagePermission, CaseRelationship.CaseManagement, ct);
        return Ok(await rounds.CancelAsync(actor, caseId, taskId, input.Reason, ct));
    }

    private async Task<IActionResult> Change(Guid caseId, AssessmentRoundChange input, AssessmentRoundAction action,
        CancellationToken ct)
    {
        if (CheckTransport(caseId) is { } denied) return denied;
        var actor = await access.AuthorizeAsync(caseId, AssessmentRoundService.ManagePermission, CaseRelationship.CaseManagement, ct);
        return Ok(await rounds.ChangeAsync(actor, caseId, input.ExpectedRevision!.Value, action, ct));
    }

    private IActionResult? CheckTransport(Guid caseId)
    {
        if (options.Value is not { Enabled: true, UseDynamicQuestionnaireTasks: true } || caseId == CoreDevelopmentSeed.CaseId)
            return NotFound();
        return Request.IsHttps && StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext) ? null : Forbid();
    }
}
