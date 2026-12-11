using System.Data.Common;
using EarlyInterventionCare.Api.DTOs.Cases;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
namespace EarlyInterventionCare.Api.Controllers;
public sealed class CaseErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is CaseAccessException e) context.Result = new ObjectResult(new { code = e.Code, message = e.Message }) { StatusCode = e.Status };
        else if (context.Exception is DbUpdateConcurrencyException) context.Result = new ObjectResult(new { code = "REVISION_CONFLICT", message = "資料已更新，請重新載入再修改。" }) { StatusCode = 409 };
        else if (context.Exception is MySqlConnector.MySqlException { Number: 1062 }
            or DbUpdateException { InnerException: MySqlConnector.MySqlException { Number: 1062 } })
            context.Result = new ObjectResult(new { code = "DATA_CONFLICT", message = "資料已存在或已被其他操作更新，請重新載入。" }) { StatusCode = 409 };
        else if (context.Exception is DbException or DbUpdateException or TimeoutException) context.Result = new ObjectResult(new { code = "SERVICE_UNAVAILABLE", message = "個案服務暫時無法使用。" }) { StatusCode = 503 };
        else return;
        context.ExceptionHandled = true;
    }
}
[ApiController, Authorize, CaseErrors, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CasesController(CaseAccessService access, CaseGuardianService service) : ControllerBase
{
    [HttpGet("api/cases")]
    public async Task<IActionResult> List([FromServices] CaseOperationAuthorizer authorizer,
        int page = 1, int pageSize = 20, CancellationToken ct = default)
        => Ok(await service.ListAsync(await authorizer.AuthorizeReadScopeAsync("case.read", ct), page, pageSize, ct));

    [HttpGet("api/cases/search")]
    public async Task<IActionResult> Search([FromServices] CaseOperationAuthorizer authorizer,
        [FromQuery] CaseSearchQuery query, CancellationToken ct)
        => Ok(await service.SearchAsync(await authorizer.AuthorizeReadScopeAsync("case.read", ct), query, ct));

    [HttpGet("api/cases/{caseId:guid}")]
    public async Task<IActionResult> Detail(Guid caseId, [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
        => Ok(await service.DetailAsync(await authorizer.AuthorizeReadScopeAsync("case.read", ct), caseId, ct));

    [HttpGet("api/cases/{caseId:guid}/sensitive")]
    public async Task<IActionResult> Sensitive(Guid caseId, [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        if (!Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext)) return Forbid();
        await authorizer.AuthorizeActorAsync("case.read", ct);
        await authorizer.AuthorizeActorAsync("case.update", ct);
        var actor = await authorizer.AuthorizeAsync(caseId, CaseGuardianService.SensitiveReadPermission,
            CaseRelationship.CaseManagement, ct);
        return Ok(await service.ReadSensitiveAsync(new(actor, access.TenantCases(actor)), caseId, ct));
    }

    [HttpPost("api/cases")]
    public async Task<IActionResult> Create(CaseCreateInput input, CancellationToken ct) { var c = await service.CreateAsync(await access.MedicalActorAsync(User, ct), input, ct); return CreatedAtAction(nameof(Detail), new { caseId = c.CaseId }, c); }

    [HttpPut("api/cases/{caseId:guid}"), Authorize(Policy = "Permission:case.update")]
    public async Task<IActionResult> Update(Guid caseId, CaseUpdateInput input,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        var actor = await authorizer.AuthorizeAsync(caseId, "case.update", CaseRelationship.CaseManagement, ct);
        return Ok(await service.UpdateAsync(actor, caseId, input, ct));
    }

    [HttpGet("api/cases/{caseId:guid}/parent-binding-status"), Authorize(Policy = "Permission:case.read")]
    public async Task<IActionResult> PrimaryBindingStatus(Guid caseId,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        var actor = await authorizer.AuthorizeAsync(caseId, "case.read", CaseRelationship.CaseManagement, ct);
        return Ok(await service.PrimaryBindingStatusAsync(actor, caseId, ct));
    }

    [HttpPut("api/cases/{caseId:guid}/primary-contact"), Authorize(Policy = "Permission:case.update")]
    public async Task<IActionResult> UpdatePrimaryContact(Guid caseId, PrimaryContactUpdateInput input,
        [FromServices] CaseOperationAuthorizer authorizer, CancellationToken ct)
    {
        if (!Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext)) return Forbid();
        var actor = await authorizer.AuthorizeAsync(caseId, "case.update", CaseRelationship.CaseManagement, ct);
        return Ok(await service.UpdatePrimaryContactAsync(actor, caseId, input, ct));
    }

    [HttpGet("api/guardians")]
    public async Task<IActionResult> Contacts([FromServices] CaseOperationAuthorizer authorizer, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var actor = await authorizer.AuthorizeActorAsync("case.read", ct);
        return Ok(await service.ContactListAsync(actor, page, pageSize, ct));
    }
}
