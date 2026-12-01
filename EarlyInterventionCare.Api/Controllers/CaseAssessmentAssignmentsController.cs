using EarlyInterventionCare.Api.DTOs.Assignments;
using EarlyInterventionCare.Api.Services.Assignments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EarlyInterventionCare.Api.Controllers;

// Integration gate: not discovered by the shared Host. Only the isolated HTTP harness explicitly
// adds this controller. Remove NonController only after trusted adapters/policies are integrated.
[NonController]
[ApiController, Authorize]
[Route("api/cases/{caseId:guid}/assessment-assignments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), AssignmentHttpErrors]
public sealed class CaseAssessmentAssignmentsController(IAssignmentService service) : ControllerBase
{
    [HttpGet, Authorize(Policy = "Permission:" + AssignmentPermissions.Read)]
    public async Task<ActionResult<AssignmentSetDto>> Get(Guid caseId, CancellationToken ct)
        => Ok(await service.GetAsync(User, caseId, ct));

    [HttpGet("candidates"), Authorize(Policy = "Permission:" + AssignmentPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<EvaluatorCandidateDto>>> Candidates(Guid caseId,
        [FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await service.CandidatesAsync(User, caseId, search, page, pageSize, ct));

    [HttpGet("history"), Authorize(Policy = "Permission:" + AssignmentPermissions.Read)]
    public async Task<ActionResult<AssignmentHistoryDto>> History(Guid caseId, CancellationToken ct)
    {
        var result = await service.GetAsync(User, caseId, ct);
        return Ok(new AssignmentHistoryDto(result.CaseId, result.Revision, result.History));
    }

    [HttpPut, Authorize(Policy = "Permission:" + AssignmentPermissions.Manage)]
    public async Task<ActionResult<AssignmentSetDto>> Replace(Guid caseId,
        [FromBody] ReplaceAssignmentsRequest request, CancellationToken ct)
        => Ok(await service.ReplaceAsync(User, caseId, request, ct));

    [HttpPost, Authorize(Policy = "Permission:" + AssignmentPermissions.Manage)]
    public async Task<ActionResult<AssignmentSetDto>> Add(Guid caseId,
        [FromBody] AddAssignmentRequest request, CancellationToken ct)
        => Ok(await service.AddAsync(User, caseId, request.EvaluatorUserId!.Value, request.ExpectedRevision!.Value, ct));

    [HttpPost("{assignmentId:guid}/revoke"), Authorize(Policy = "Permission:" + AssignmentPermissions.Manage)]
    public async Task<ActionResult<AssignmentSetDto>> Revoke(Guid caseId, Guid assignmentId,
        [FromBody] RevokeAssignmentRequest request, CancellationToken ct)
        => Ok(await service.RevokeAsync(User, caseId, assignmentId, request.ExpectedRevision!.Value, ct));
}

// Run before ApiController's automatic validation so malformed JSON/binding uses the shared envelope.
public sealed class AssignmentHttpErrorsAttribute : Attribute, IActionFilter, IExceptionFilter, IOrderedFilter
{
    public int Order => -3000;
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = Error(context.HttpContext, 400, "INVALID_INPUT", "請確認分配資料與版本。");
    }
    public void OnActionExecuted(ActionExecutedContext context) { }
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        context.Result = context.Exception is AssignmentOperationException operation
            ? Error(context.HttpContext, operation.Status, operation.Code, operation.Message)
            : Error(context.HttpContext, 500, "INTERNAL_ERROR", "無法完成此操作。");
        context.ExceptionHandled = true;
    }
    private static ObjectResult Error(HttpContext context, int status, string code, string message)
        => new(new { code, message, traceId = context.TraceIdentifier }) { StatusCode = status };
}
