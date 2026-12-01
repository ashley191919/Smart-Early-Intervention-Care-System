using System.Security.Claims;
using System.Text.Json;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Exports;
using EarlyInterventionCare.Api.Services.Exports;

// Synthetic dependencies compiled only into this executable. No production registrations.
static class ExportTestIds
{
    public static readonly Guid Manager = Guid.NewGuid(), Parent = Guid.NewGuid(), Teacher = Guid.NewGuid(),
        Denied = Guid.NewGuid(), ForeignActor = Guid.NewGuid(), Inactive = Guid.NewGuid(),
        Organization = Guid.NewGuid(), OtherOrganization = Guid.NewGuid(), Case = Guid.NewGuid(),
        Task = Guid.NewGuid(), OtherCase = Guid.NewGuid(), OtherTask = Guid.NewGuid();
}

sealed class ExportTestAccess : IQuestionnaireExportAccessAuthorizer
{
    public int Calls;
    public bool Fail, IncludeChildName, DenyRecheck, CorruptScope;
    public Task<QuestionnaireExportScope> AuthorizeAsync(ClaimsPrincipal principal, Guid caseId, Guid taskId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Calls++;
        if (Fail) throw new InvalidOperationException("synthetic secret auth error");
        var id = Guid.Parse(principal.FindFirst("userId")!.Value);
        if (id == ExportTestIds.Inactive) throw new QuestionnaireExportAccessException("UNAUTHENTICATED", 401);
        // A synthetic current-account/operation-permission decision, never client role claims.
        if (id == ExportTestIds.Parent || id == ExportTestIds.Teacher || id == ExportTestIds.Denied || DenyRecheck && Calls % 2 == 0)
            throw new QuestionnaireExportAccessException("FORBIDDEN", 403);
        if (id != ExportTestIds.Manager && id != ExportTestIds.ForeignActor)
            throw new QuestionnaireExportAccessException("FORBIDDEN", 403);
        var org = id == ExportTestIds.ForeignActor ? ExportTestIds.OtherOrganization : ExportTestIds.Organization;
        if (org != ExportTestIds.Organization || caseId != ExportTestIds.Case || taskId != ExportTestIds.Task)
            throw new QuestionnaireExportAccessException("TASK_NOT_FOUND", 404);
        return System.Threading.Tasks.Task.FromResult(new QuestionnaireExportScope(id, org,
            CorruptScope ? ExportTestIds.OtherCase : caseId, taskId, IncludeChildName));
    }
}

sealed class ExportTestSource : IQuestionnaireExportSource
{
    public int Reads;
    public bool Fail;
    public QuestionnaireExportSource? Data = ExportFixture.Create();
    public Task<QuestionnaireExportSource?> ReadAsync(QuestionnaireExportScope scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Reads++;
        if (Fail) throw new InvalidOperationException("synthetic secret database error");
        if (scope.CaseId != ExportTestIds.Case || scope.TaskId != ExportTestIds.Task || scope.OrganizationId != ExportTestIds.Organization)
            throw new Exception("Reader received an invalid scope");
        return Task.FromResult(Data);
    }
}

sealed class ExportTestExporter : IExcelExportService
{
    public string? OverrideName;
    public bool Fail;
    public int Calls;
    public QuestionnaireExcelFile Export(QuestionnaireExportDocument document)
    {
        Calls++;
        if (Fail) throw new InvalidOperationException("synthetic secret exporter error");
        var file = new ExcelExportService().Export(document);
        return OverrideName is null ? file : file with { FileName = OverrideName };
    }
}

static class ExportFixture
{
    public static QuestionnaireExportSource Create()
    {
        var qid = Guid.NewGuid(); var vid = Guid.NewGuid();
        var time = new DateTime(2026, 12, 2, 1, 2, 3, DateTimeKind.Utc);
        var questionnaire = new Questionnaire { QuestionnaireId = qid, QuestionnaireCode = "SYNTHETIC", Title = "不得取代舊版本的目錄標題" };
        var version = new QuestionnaireVersion { QuestionnaireVersionId = vid, QuestionnaireId = qid, RespondentRole = "TEACHER",
            VersionNumber = "1.0", VersionStatus = "RETIRED", DefinitionSnapshot = JsonSerializer.Serialize(new
            {
                title = "合成歷史問卷", respondentRole = "TEACHER", instructions = "原始說明",
                questions = new[] { Question("Q-B", 2, "第二題"), Question("Q-A", 1, "=HYPERLINK(\"https://example.invalid\",\"測試\")") }
            }) };
        var task = new QuestionnaireTask { CaseId = ExportTestIds.Case, TaskId = ExportTestIds.Task, QuestionnaireId = qid,
            QuestionnaireVersionId = vid, RespondentRole = "TEACHER", AssignmentRound = 2, TaskStatus = "SUBMITTED", SubmittedAtUtc = time };
        var response = new QuestionnaireResponse { ResponseId = Guid.NewGuid(), TaskId = task.TaskId, QuestionnaireVersionId = vid,
            RespondentName = "合成填答者", FilledOn = new(2026, 12, 1), SubmittedAtUtc = time, Observation = "@SUM(1,2)\r\n原始觀察",
            AnswersJson = JsonSerializer.Serialize(new[] { new { questionId = "Q-B", optionValue = "01" }, new { questionId = "Q-A", optionValue = "02" } }) };
        return new(ExportTestIds.Case, ExportTestIds.Organization, "CASE-../\r\nInjected:example", questionnaire, version, task, response, "僅授權時可見的合成姓名");
    }
    public static object Question(string id, int order, string text) => new
    {
        questionId = id, order, text, type = "singleChoice", required = true,
        options = new[] { new { value = "01", label = "否" }, new { value = "02", label = "+測試選項" } }
    };
    public static QuestionnaireExportDocument Map(QuestionnaireExportSource data) => new QuestionnaireExportMapper().Map(
        data.CaseId, data.CaseCode, data.Questionnaire, data.Version, data.Task, data.Response!);
}
