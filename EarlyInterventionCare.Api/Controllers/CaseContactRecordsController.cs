using System.Data.Common;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.DTOs.CaseTracking;
using EarlyInterventionCare.Api.Services.CaseTracking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, Authorize(Roles = "CASE_MANAGER,MEDICAL_STAFF")]
[Route("api/cases/{caseId:guid}/contact-records")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), ContactRecordErrors]
public sealed class CaseContactRecordsController(ContactRecordService service, ICaseTrackingAccessAuthorizer authorizer) : ControllerBase
{
    [HttpGet, Authorize(Policy = "Permission:case.contact_record.read")]
    public async Task<ActionResult<IReadOnlyList<ContactRecordDto>>> List(Guid caseId, int page = 1,
        int pageSize = ContactRecordService.DefaultPageSize, CancellationToken ct = default)
    {
        var userId = Actor(caseId);
        var access = await authorizer.AuthorizeReadAsync(User, caseId, ct);
        VerifyScope(access, userId, caseId, CaseTrackingOperation.ReadContactRecords);
        return Ok(await service.ListAsync(access, page, pageSize, ct));
    }

    [HttpPost, Authorize(Policy = "Permission:case.contact_record.create")]
    public async Task<ActionResult<ContactRecordDto>> Create(Guid caseId, CreateContactRecordRequest request, CancellationToken ct = default)
    {
        var userId = Actor(caseId);
        var access = await authorizer.AuthorizeCreateAsync(User, caseId, ct);
        VerifyScope(access, userId, caseId, CaseTrackingOperation.CreateContactRecord);
        return StatusCode(201, await service.CreateAsync(access, request, ct));
    }

    private Guid Actor(Guid caseId)
    {
        var identities = User.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (identities.Length != 1) throw new ContactRecordOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        var ids = identities[0].FindAll("userId").ToArray();
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var userId) || userId == Guid.Empty)
            throw new ContactRecordOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        var roles = identities[0].FindAll(identities[0].RoleClaimType).Select(c => c.Value);
        if (!roles.Any(role => role is "CASE_MANAGER" or "MEDICAL_STAFF"))
            throw new ContactRecordOperationException("FORBIDDEN", "無法執行此操作。", 403);
        if (caseId == Guid.Empty) throw new ContactRecordOperationException("INVALID_INPUT", "個案識別碼無效。", 400);
        return userId;
    }

    private static void VerifyScope(CaseTrackingAccess access, Guid actor, Guid caseId, CaseTrackingOperation operation)
    {
        ContactRecordService.ValidateAccess(access, operation);
        if (access.CaseId != caseId || access.ActorUserId != actor)
            throw new ContactRecordOperationException("FORBIDDEN", "無法執行此操作。", 403);
    }
}

// Scoped to this module; preserve existing filters and error contracts elsewhere.
public sealed class ContactRecordErrorsAttribute : Attribute, IActionFilter, IExceptionFilter, IOrderedFilter
{
    public int Order => -3000;
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = new BadRequestObjectResult(new { code = "INVALID_INPUT", message = "請確認聯絡紀錄欄位及分頁參數。", traceId = context.HttpContext.TraceIdentifier });
    }
    public void OnActionExecuted(ActionExecutedContext context) { }
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var (status, code, message) = context.Exception switch
        {
            CaseAccessException e => (e.Status, e.Code, e.Message),
            ContactRecordOperationException e => (e.Status, e.Code, e.Message),
            DbException or DbUpdateException or TimeoutException => (503, "SERVICE_UNAVAILABLE", "聯絡紀錄服務暫時無法使用。"),
            _ => (500, "INTERNAL_ERROR", "無法完成此操作。")
        };
        context.Result = new ObjectResult(new { code, message, traceId = context.HttpContext.TraceIdentifier }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
