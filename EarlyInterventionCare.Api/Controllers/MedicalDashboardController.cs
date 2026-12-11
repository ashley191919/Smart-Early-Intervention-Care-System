using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, Authorize, CaseErrors, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/medical/dashboard")]
public sealed class MedicalDashboardController(MedicalDashboardService dashboard) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardSnapshot>> Get(string filter = "all", int? pageSize = null,
        string? cursor = null, int? page = null, string? snapshot = null, CancellationToken ct = default)
    {
        if (!Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext))
            return Forbid();
        if (Request.Query.ContainsKey("orgId") || Request.Query.ContainsKey("organizationId") || Request.Query.ContainsKey("userId"))
            throw new CaseAccessException("INVALID_INPUT", 400, "儀表板範圍由登入身分決定。");
        if ((cursor is null && Request.Query.ContainsKey("cursor")) ||
            (snapshot is null && Request.Query.ContainsKey("snapshot")) ||
            (page is null && Request.Query.ContainsKey("page")) ||
            (pageSize is null && Request.Query.ContainsKey("pageSize")))
            throw new CaseAccessException("INVALID_INPUT", 400, "請確認分頁游標。");
        return Ok(await dashboard.ReadAsync(filter, pageSize ?? (page.HasValue ? 10 : 20), cursor, ct, page, snapshot));
    }
}
