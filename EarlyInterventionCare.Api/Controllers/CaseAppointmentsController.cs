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
[Route("api/cases/{caseId:guid}/appointments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), AppointmentErrors]
public sealed class CaseAppointmentsController(AppointmentService service, ICaseTrackingAccessAuthorizer authorizer) : ControllerBase
{
    [HttpGet, Authorize(Policy = "Permission:case.appointment.read")]
    public async Task<ActionResult<IReadOnlyList<AppointmentDto>>> List(Guid caseId, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var scope = await Scope(caseId, false, ct);
        return Ok(await service.ListAsync(scope, page, pageSize, ct));
    }

    [HttpGet("current"), Authorize(Policy = "Permission:case.appointment.read")]
    public async Task<IActionResult> Current(Guid caseId, [FromServices] ApplicationDbContext db,
        [FromServices] TimeProvider clock, CancellationToken ct)
    {
        var scope = await Scope(caseId, false, ct);
        var local = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).DateTime;
        var day = DateOnly.FromDateTime(local);
        var time = TimeOnly.FromDateTime(local);
        var item = await (from appointment in db.Set<Appointment>().AsNoTracking()
                          join record in db.Cases.AsNoTracking() on appointment.CaseId equals record.CaseId
                          where record.CaseId == scope.CaseId && record.OrganizationId == scope.OrganizationId &&
                              appointment.Status == "SCHEDULED" &&
                              (appointment.AssessmentDate > day ||
                               appointment.AssessmentDate == day && appointment.AssessmentTime >= time)
                          orderby appointment.AssessmentDate, appointment.AssessmentTime, appointment.AppointmentId
                          select new CurrentAppointmentSummary(appointment.AppointmentId, appointment.AssessmentDate,
                              appointment.AssessmentTime, appointment.AssessmentType, appointment.Status, appointment.Revision))
            .FirstOrDefaultAsync(ct);
        return Ok(new { Appointment = item });
    }
    [HttpPost, Authorize(Policy = "Permission:case.appointment.write")]
    public async Task<ActionResult<AppointmentDto>> Create(Guid caseId, CreateAppointmentRequest request, CancellationToken ct = default)
        => StatusCode(201, await service.CreateAsync(await Scope(caseId, true, ct), request, ct));
    [HttpPut("{appointmentId:guid}"), Authorize(Policy = "Permission:case.appointment.write")]
    public async Task<ActionResult<AppointmentDto>> Update(Guid caseId, Guid appointmentId, UpdateAppointmentRequest request, CancellationToken ct = default)
        => Ok(await service.UpdateAsync(await Scope(caseId, true, ct), appointmentId, request, ct));
    [HttpPost("{appointmentId:guid}/cancel"), Authorize(Policy = "Permission:case.appointment.write")]
    public async Task<ActionResult<AppointmentDto>> Cancel(Guid caseId, Guid appointmentId, CancelAppointmentRequest request, CancellationToken ct = default)
        => Ok(await service.CancelAsync(await Scope(caseId, true, ct), appointmentId, request, ct));

    private async Task<CaseTrackingAccess> Scope(Guid caseId, bool write, CancellationToken ct)
    {
        var identities = User.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (identities.Length != 1) throw new AppointmentOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        var ids = identities[0].FindAll("userId").ToArray();
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var actor) || actor == Guid.Empty)
            throw new AppointmentOperationException("UNAUTHENTICATED", "請重新登入。", 401);
        if (!identities[0].FindAll(identities[0].RoleClaimType).Any(c => c.Value is "CASE_MANAGER" or "MEDICAL_STAFF"))
            throw new AppointmentOperationException("FORBIDDEN", "無法執行此操作。", 403);
        if (caseId == Guid.Empty) throw new AppointmentOperationException("INVALID_INPUT", "個案識別碼無效。", 400);
        var op = write ? CaseTrackingOperation.WriteAppointments : CaseTrackingOperation.ReadAppointments;
        var scope = write ? await authorizer.AuthorizeAppointmentWriteAsync(User, caseId, ct) : await authorizer.AuthorizeAppointmentReadAsync(User, caseId, ct);
        ContactRecordService.ValidateAccess(scope, op);
        if (scope.CaseId != caseId || scope.ActorUserId != actor) throw new AppointmentOperationException("FORBIDDEN", "無法執行此操作。", 403);
        return scope;
    }
}

public sealed class AppointmentErrorsAttribute : Attribute, IActionFilter, IExceptionFilter, IOrderedFilter
{
    public int Order => -3000;
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = new BadRequestObjectResult(new { code = "INVALID_INPUT", message = "請確認預約欄位、版本及分頁參數。", traceId = context.HttpContext.TraceIdentifier });
    }
    public void OnActionExecuted(ActionExecutedContext context) { }
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var (status, code, message) = context.Exception switch
        {
            AppointmentOperationException e => (e.Status, e.Code, e.Message),
            CaseAccessException e => (e.Status, e.Code, e.Message),
            ContactRecordOperationException e => (e.Status, e.Code, e.Message),
            DbException or DbUpdateException or TimeoutException => (503, "SERVICE_UNAVAILABLE", "預約服務暫時無法使用。"),
            _ => (500, "INTERNAL_ERROR", "無法完成此操作。")
        };
        context.Result = new ObjectResult(new { code, message, traceId = context.HttpContext.TraceIdentifier }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
