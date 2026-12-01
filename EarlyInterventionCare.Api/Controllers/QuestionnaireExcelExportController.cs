using System.Text.RegularExpressions;
using EarlyInterventionCare.Api.DTOs.Exports;
using EarlyInterventionCare.Api.Services.Exports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EarlyInterventionCare.Api.Controllers;

// Integration gate. Only the isolated harness explicitly discovers this controller.
// Do not remove until trusted authorization/source adapters and permission rules are integrated.
[NonController]
[ApiController, Authorize, QuestionnaireExcelErrors]
[Route("api/cases/{caseId:guid}/tasks/{taskId:guid}/export.xlsx")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class QuestionnaireExcelExportController(IQuestionnaireExportAccessAuthorizer access,
    IQuestionnaireExportSource source, QuestionnaireExportMapper mapper, IExcelExportService exporter) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(byte[]), StatusCodes.Status200OK, QuestionnaireExcelFile.ContentType)]
    public async Task<IActionResult> Download(Guid caseId, Guid taskId, CancellationToken ct)
    {
        var identities = User.Identities.Where(i => i.IsAuthenticated).ToArray();
        var ids = identities.Length == 1 ? identities[0].FindAll("userId").ToArray() : [];
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var actor) || actor == Guid.Empty)
            throw new QuestionnaireExportAccessException("UNAUTHENTICATED", 401);
        if (caseId == Guid.Empty || taskId == Guid.Empty)
            throw new QuestionnaireExportAccessException("INVALID_INPUT", 400);

        var scope = await access.AuthorizeAsync(User, caseId, taskId, ct);
        if (scope is null || scope.ActorUserId != actor || scope.OrganizationId == Guid.Empty ||
            scope.CaseId != caseId || scope.TaskId != taskId)
            throw new QuestionnaireExportAccessException("AUTHORIZATION_UNAVAILABLE", 503);
        var data = await source.ReadAsync(scope, ct);
        if (data is null) throw new QuestionnaireExportAccessException("TASK_NOT_FOUND", 404);
        if (data.CaseId != caseId || data.OrganizationId != scope.OrganizationId || data.Task is null ||
            data.Task.TaskId != taskId || data.Task.CaseId != caseId)
            throw new QuestionnaireExportAccessException("EXPORT_DATA_UNAVAILABLE", 503);
        if (data.Task.TaskStatus != "SUBMITTED")
            throw new QuestionnaireExportException("TASK_NOT_SUBMITTED", "只能匯出已提交的問卷。");
        if (data.Response is null) throw new QuestionnaireExportAccessException("EXPORT_DATA_UNAVAILABLE", 503);

        var document = mapper.Map(caseId, data.CaseCode, data.Questionnaire, data.Version, data.Task,
            data.Response, scope.IncludeChildName ? data.ChildName : null);
        var file = exporter.Export(document);
        // Defend the HTTP header even if a future exporter returns an unsafe filename.
        if (file is null || file.Content is null || file.Content.Length == 0 || file.FileName is null ||
            file.FileName.Length > 240 || !Regex.IsMatch(file.FileName, @"\A[A-Za-z0-9_-]+\.xlsx\z", RegexOptions.CultureInvariant))
            throw new QuestionnaireExportAccessException("EXPORT_DATA_UNAVAILABLE", 503);
        ct.ThrowIfCancellationRequested();
        if (await access.AuthorizeAsync(User, caseId, taskId, ct) != scope)
            throw new QuestionnaireExportAccessException("AUTHORIZATION_UNAVAILABLE", 503);
        ct.ThrowIfCancellationRequested();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Content, QuestionnaireExcelFile.ContentType, file.FileName, enableRangeProcessing: false);
    }
}

public sealed class QuestionnaireExcelErrorsAttribute : Attribute, IActionFilter, IExceptionFilter, IOrderedFilter
{
    public int Order => -3000;
    public void OnActionExecuting(ActionExecutingContext context)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store, no-cache";
        context.HttpContext.Response.Headers.Pragma = "no-cache";
        if (!context.ModelState.IsValid) context.Result = Error(context.HttpContext, 400, "INVALID_INPUT");
    }
    public void OnActionExecuted(ActionExecutedContext context) { }
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var (status, code) = context.Exception switch
        {
            QuestionnaireExportAccessException e when e.Status is 400 or 401 or 403 or 404 or 409 or 503 => (e.Status, e.Code),
            QuestionnaireExportException { Code: "TASK_NOT_SUBMITTED" } => (409, "TASK_NOT_SUBMITTED"),
            QuestionnaireExportException { Code: "QUESTIONNAIRE_FORMAT_UNSUPPORTED" } => (422, "QUESTIONNAIRE_FORMAT_UNSUPPORTED"),
            QuestionnaireExportException e when e.Code is "EXPORT_LIMIT_EXCEEDED" or "EXPORT_TEXT_TOO_LONG" or "EXPORT_TEXT_INVALID" => (422, e.Code),
            QuestionnaireExportException => (503, "EXPORT_DATA_UNAVAILABLE"),
            _ => (503, "EXPORT_UNAVAILABLE")
        };
        context.Result = Error(context.HttpContext, status, code);
        context.ExceptionHandled = true;
    }
    private static ObjectResult Error(HttpContext context, int status, string code)
    {
        context.Response.Headers.CacheControl = "no-store, no-cache";
        context.Response.Headers.Pragma = "no-cache";
        var message = status switch
        {
            400 => "請確認個案及任務識別。", 401 => "請重新登入。", 403 => "無法執行此操作。",
            404 => "找不到可匯出的問卷。", 409 => "只能匯出已提交的問卷。",
            422 => "此份問卷目前無法匯出，請聯絡承辦人員。", _ => "匯出服務暫時無法使用。"
        };
        return new(new { code, message, traceId = context.TraceIdentifier }) { StatusCode = status };
    }
}
