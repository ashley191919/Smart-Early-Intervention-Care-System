using EarlyInterventionCare.Api.ParentModule;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, ParentMvpErrors, Route("api/teacher-workspace"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherWorkspaceController(ParentTeacherService grants, TeacherQuestionnaireWorkflowService workflow) : ControllerBase
{
    private const string CookieName = "EarlyCare.Teacher";
    private CookieOptions Cookie => new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/api/teacher-workspace", IsEssential = true };
    private string? Token => Request.Cookies[CookieName];
    private void CheckRequest()
    {
        if (!Request.IsHttps) throw new CaseAccessException("HTTPS_REQUIRED", 400, "請使用 HTTPS。");
        if (!HttpMethods.IsGet(Request.Method) && (Request.Headers.Origin.Count != 1 ||
            !string.Equals(Request.Headers.Origin[0], $"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase)))
            throw new CaseAccessException("INVALID_ORIGIN", 403, "請由本網站操作。");
    }
    [HttpPost("verify"), EnableRateLimiting("teacher-workspace-code")]
    public async Task<IActionResult> Verify(VerifyWorkspaceCodeRequest input, CancellationToken ct)
    {
        CheckRequest();
        await grants.LogoutAsync(Token, ct); Response.Cookies.Delete(CookieName, Cookie);
        var token = await grants.VerifyAsync(input.Code, ct);
        Response.Cookies.Append(CookieName, token, Cookie);
        return Ok(new { workspaceUrl = "/teacher-workspace.html?mode=parent-authorized" });
    }
    [HttpGet("task")]
    public async Task<IActionResult> Workspace(CancellationToken ct)
    { CheckRequest(); return Ok(await grants.WorkspaceAsync(Token, ct)); }
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    { CheckRequest(); await grants.LogoutAsync(Token, ct); Response.Cookies.Delete(CookieName, Cookie); return NoContent(); }
    [HttpGet("tasks/{taskId:guid}/draft")]
    public async Task<IActionResult> Draft(Guid taskId, CancellationToken ct)
    { CheckRequest(); return Ok(await workflow.GetDraftAsync(Token, taskId, ct)); }
    [HttpPut("tasks/{taskId:guid}/draft"), RequestSizeLimit(262144)]
    public async Task<IActionResult> Save(Guid taskId, SaveQuestionnaireDraftRequest input, CancellationToken ct)
    { CheckRequest(); return Ok(await workflow.SaveDraftAsync(Token, taskId, input, HttpContext.TraceIdentifier, ct)); }
    [HttpPost("tasks/{taskId:guid}/submit"), RequestSizeLimit(262144)]
    public async Task<IActionResult> Submit(Guid taskId, QuestionnaireSubmission input, CancellationToken ct)
    {
        CheckRequest();
        if (Request.Headers["Idempotency-Key"].Count != 1 || !Guid.TryParseExact(Request.Headers["Idempotency-Key"], "D", out var key) || key == Guid.Empty)
            throw new CaseAccessException("INVALID_INPUT", 400, "請確認提交識別碼。");
        return Ok(await workflow.SubmitAsync(Token, taskId, key, input, HttpContext.TraceIdentifier, ct));
    }
    [HttpGet("tasks/{taskId:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid taskId, CancellationToken ct)
    { CheckRequest(); return Ok(await workflow.GetReceiptAsync(Token, taskId, ct)); }
}
