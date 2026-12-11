using System.Text.Json;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Controllers;

[ApiController, Authorize, ParentMvpErrors, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/cases/{caseId:guid}/tasks/{taskId:guid}/teacher-result")]
public sealed class TeacherResultController(CaseOperationAuthorizer authorizer, SubmittedQuestionnaireSource source) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet]
    public async Task<IActionResult> Result(Guid caseId, Guid taskId, CancellationToken ct)
    {
        var row = await ReadAsync(caseId, taskId, ct);
        var answers = JsonSerializer.Deserialize<QuestionnaireAnswer[]>(row.AnswersJson, Json)
            ?? throw new JsonException("Missing submission answers.");
        return Ok(new
        {
            row.ResponseId, row.CaseId, row.TaskId, row.QuestionnaireVersionId, row.QuestionnaireCode,
            row.VersionNumber, row.RespondentRole, row.AssignmentRound, row.FilledOn,
            SubmittedAtUtc = DateTime.SpecifyKind(row.SubmittedAtUtc, DateTimeKind.Utc),
            Answers = answers, row.Observation, row.RespondentName, row.RespondentRelationship
        });
    }

    [HttpGet("definition")]
    public async Task<IActionResult> Definition(Guid caseId, Guid taskId, CancellationToken ct)
    {
        var row = await ReadAsync(caseId, taskId, ct);
        using var definition = JsonDocument.Parse(row.DefinitionSnapshot);
        return Ok(new { row.ResponseId, row.CaseId, row.TaskId, row.QuestionnaireVersionId,
            DefinitionSnapshot = definition.RootElement.Clone() });
    }

    private async Task<SubmittedQuestionnaire> ReadAsync(Guid caseId, Guid taskId, CancellationToken ct)
    {
        if (!Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(HttpContext))
            throw new CaseAccessException("FORBIDDEN", 403, "請使用醫療端登入。");
        var actor = await authorizer.AuthorizeAsync(caseId, QuestionnaireResultPermissions.Read, CaseRelationship.CaseRead, ct);
        return await source.Query(actor, caseId, taskId, "TEACHER").SingleOrDefaultAsync(ct)
            ?? throw new CaseAccessException("RESPONSE_NOT_FOUND", 404, "找不到已提交的問卷結果。");
    }
}
