using System.Data.Common;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.Services.CaseTracking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, Authorize(Roles = "CASE_MANAGER,MEDICAL_STAFF")]
[Route("api/cases/{caseId:guid}/follow-up-tasks")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), FollowUpTaskErrors]
public sealed class CaseFollowUpTasksController(FollowUpTaskService service, ICaseTrackingAccessAuthorizer authorizer) : ControllerBase
{
    [HttpGet, Authorize(Policy = "Permission:case.follow_up_task.read")]
    public async Task<ActionResult<IReadOnlyList<FollowUpTaskDto>>> List(Guid caseId, int page = 1, int pageSize = 20, string? status = null, CancellationToken ct = default)
        => Ok(await service.ListAsync(await Scope(caseId, false, ct), page, pageSize, status, ct));

    [HttpGet("by-source/{contactRecordId:guid}"), Authorize(Policy = "Permission:case.follow_up_task.read")]
    public async Task<IActionResult> BySource(Guid caseId, Guid contactRecordId,
        [FromServices] ApplicationDbContext db, CancellationToken ct)
    {
        var scope = await Scope(caseId, false, ct);
        var item = await (from task in db.Set<FollowUpTask>().AsNoTracking()
                          join record in db.Cases.AsNoTracking() on task.CaseId equals record.CaseId
                          where record.CaseId == scope.CaseId && record.OrganizationId == scope.OrganizationId &&
                              task.SourceContactRecordId == contactRecordId
                          select new { task.FollowUpTaskId, task.SourceContactRecordId, task.DueDate,
                              task.Status, task.Revision }).SingleOrDefaultAsync(ct);
        return Ok(new { FollowUpTask = item });
    }
    [HttpPost, Authorize(Policy = "Permission:case.follow_up_task.write")]
    public async Task<ActionResult<FollowUpTaskDto>> Create(Guid caseId, CreateFollowUpTaskRequest request, CancellationToken ct = default)
        => StatusCode(201, await service.CreateAsync(await Scope(caseId, true, ct), request, ct));
    [HttpPut("{followUpTaskId:guid}"), Authorize(Policy = "Permission:case.follow_up_task.write")]
    public async Task<ActionResult<FollowUpTaskDto>> Update(Guid caseId, Guid followUpTaskId, UpdateFollowUpTaskRequest request, CancellationToken ct = default)
        => Ok(await service.UpdateAsync(await Scope(caseId, true, ct), followUpTaskId, request, ct));
    [HttpPost("{followUpTaskId:guid}/complete"), Authorize(Policy = "Permission:case.follow_up_task.write")]
    public async Task<ActionResult<FollowUpTaskDto>> Complete(Guid caseId, Guid followUpTaskId, FollowUpTaskRevisionRequest request, CancellationToken ct = default)
        => Ok(await service.CompleteAsync(await Scope(caseId, true, ct), followUpTaskId, request, ct));
    [HttpPost("{followUpTaskId:guid}/cancel"), Authorize(Policy = "Permission:case.follow_up_task.write")]
    public async Task<ActionResult<FollowUpTaskDto>> Cancel(Guid caseId, Guid followUpTaskId, FollowUpTaskRevisionRequest request, CancellationToken ct = default)
        => Ok(await service.CancelAsync(await Scope(caseId, true, ct), followUpTaskId, request, ct));
    private async Task<CaseTrackingAccess> Scope(Guid caseId, bool write, CancellationToken ct)
    {
        var identities = User.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (identities.Length != 1) throw new FollowUpTaskOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        var ids = identities[0].FindAll("userId").ToArray();
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var actor) || actor == Guid.Empty)
            throw new FollowUpTaskOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        if (!identities[0].FindAll(identities[0].RoleClaimType).Any(c => c.Value is "CASE_MANAGER" or "MEDICAL_STAFF"))
            throw new FollowUpTaskOperationException("FORBIDDEN", "無法執行此操作。", 403);
        if (caseId == Guid.Empty) throw new FollowUpTaskOperationException("INVALID_INPUT", "個案識別碼無效。", 400);
        var op = write ? CaseTrackingOperation.WriteFollowUpTasks : CaseTrackingOperation.ReadFollowUpTasks;
        var scope = write ? await authorizer.AuthorizeFollowUpTaskWriteAsync(User, caseId, ct) : await authorizer.AuthorizeFollowUpTaskReadAsync(User, caseId, ct);
        ContactRecordService.ValidateAccess(scope, op);
        if (scope.CaseId != caseId || scope.ActorUserId != actor) throw new FollowUpTaskOperationException("FORBIDDEN", "無法執行此操作。", 403);
        return scope;
    }
}

public sealed class FollowUpTaskErrorsAttribute : Attribute, IActionFilter, IExceptionFilter, IOrderedFilter
{
    public int Order => -3000;
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = new BadRequestObjectResult(new { code = "INVALID_INPUT", message = "請確認待辦欄位、版本及分頁參數。", traceId = context.HttpContext.TraceIdentifier });
    }
    public void OnActionExecuted(ActionExecutedContext context) { }
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var (status, code, message) = context.Exception switch
        {
            FollowUpTaskOperationException e => (e.Status, e.Code, e.Message),
            CaseAccessException e => (e.Status, e.Code, e.Message),
            ContactRecordOperationException e => (e.Status, e.Code, e.Message),
            DbException or DbUpdateException or TimeoutException => (503, "SERVICE_UNAVAILABLE", "後續待辦服務暫時無法使用。"),
            _ => (500, "INTERNAL_ERROR", "無法完成此操作。")
        };
        context.Result = new ObjectResult(new { code, message, traceId = context.HttpContext.TraceIdentifier }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
