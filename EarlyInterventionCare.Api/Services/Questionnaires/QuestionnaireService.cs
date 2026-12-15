using System.Text.Json;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

public sealed class QuestionnaireOperationException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

// Caller must enforce user/case access before using case operations.
public sealed class QuestionnaireService(IQuestionnaireStore store, TimeProvider clock)
{
    private static QuestionnaireOperationException Error(string code, string message, int status) => new(code, message, status);
    public Task<IReadOnlyList<QuestionnaireSummary>> ListAsync(CancellationToken ct = default) => store.ListAsync(ct);

    private readonly QuestionnaireAnswerValidator definitionValidator = new();

    public async Task<IReadOnlyList<QuestionnaireSummary>> ListAssignableAsync(CancellationToken ct)
    {
        var forms = await store.ListAsync(ct, IsFormalVersion);
        var now = clock.GetUtcNow().UtcDateTime;
        return forms.Where(form => form.Versions.Count > 0).Select(form => form with
        {
            RecommendedVersions = new[] { "PARENT", "TEACHER" }.Select(role =>
                new QuestionnaireVersionRecommendation(role, Recommend(form.Versions.Where(v =>
                    v.RespondentRole == role && v.VersionStatus == "PUBLISHED").ToArray(), now))).ToArray()
        }).ToArray();
    }

    private static Guid? Recommend(QuestionnaireVersionSummary[] versions, DateTime now)
    {
        // Missing/future publication information could conceal the actual latest version.
        if (versions.Length == 0 || versions.Any(v => v.PublishedAtUtc is null ||
            v.PublishedAtUtc == default(DateTime) || v.PublishedAtUtc > now)) return null;
        var latest = versions.Max(v => v.PublishedAtUtc);
        var candidates = versions.Where(v => v.PublishedAtUtc == latest).ToArray();
        // No authoritative secondary publication sequence exists; ties remain unresolved.
        return candidates.Length == 1 ? candidates[0].QuestionnaireVersionId : null;
    }

    internal bool IsFormalVersion(QuestionnaireVersion version)
    {
        if (version.VersionStatus != "PUBLISHED" || version.RespondentRole is not ("PARENT" or "TEACHER"))
            return false;
        try
        {
            using var definition = JsonDocument.Parse(version.DefinitionSnapshot);
            var root = definition.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                (root.TryGetProperty("isDevelopment", out var dev) && dev.ValueKind != JsonValueKind.False)) return false;
            definitionValidator.Validate(version.DefinitionSnapshot, new(version.QuestionnaireVersionId, null, null, [], null),
                DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), complete: false);
            if (version.RespondentRole == "TEACHER")
                _ = EarlyInterventionCare.Api.Development.TeacherWorkspaceService.Map(new QuestionnaireTask
                {
                    TaskId = Guid.Empty, QuestionnaireId = version.QuestionnaireId
                }, version, "");
            else if (!StructuredFormValidator.Supports(root))
                foreach (var question in root.GetProperty("questions").EnumerateArray())
                {
                    if (string.IsNullOrWhiteSpace(question.GetProperty("text").GetString())) return false;
                    foreach (var option in question.GetProperty("options").EnumerateArray())
                        if (string.IsNullOrWhiteSpace(option.GetProperty("label").GetString())) return false;
                }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or
            QuestionnaireWorkflowException or FormatException or ArgumentException) { return false; }
    }

    public async Task<IReadOnlyList<CaseTaskResponse>> ListTasksAsync(Guid caseId, CancellationToken ct = default)
    {
        await RequireCase(caseId, ct);
        return await store.ListTasksAsync(caseId, ct);
    }

    public async Task<CaseTasksCompletionResponse> CompletionAsync(Guid caseId, CancellationToken ct = default)
    {
        // Reuse the same case-scoped task query; no status transition or answer access.
        var tasks = await ListTasksAsync(caseId, ct);
        var required = tasks.Where(t => t.IsRequired).ToArray();
        var submitted = required.Count(t => t.TaskStatus == "SUBMITTED");
        return new(caseId, tasks.Count, required.Length, submitted,
            required.Count(t => t.TaskStatus == "PENDING"),
            required.Count(t => t.TaskStatus == "IN_PROGRESS"),
            required.Length > 0 && submitted == required.Length);
    }

    public async Task<Guid> AssignAsync(Guid caseId, AssignQuestionnaireRequest input, CancellationToken ct = default, bool formal = false, Guid? organizationId = null)
    {
        if (input.QuestionnaireVersionId is null || input.QuestionnaireVersionId == Guid.Empty ||
            input.RespondentRole is not ("PARENT" or "TEACHER") || input.AssignmentRound is null or < 1 || input.IsRequired is null)
            throw Error("INVALID_INPUT", "請提供有效的版本、填答角色、正整數輪次與必要性。", 400);
        await RequireCase(caseId, ct);
        var version = await store.FindVersionAsync(input.QuestionnaireVersionId.Value, ct)
            ?? throw Error("VERSION_NOT_FOUND", "找不到問卷版本。", 404);
        if (version.VersionStatus != "PUBLISHED") throw Error("VERSION_NOT_PUBLISHED", "只能指派已發布版本。", 409);
        if (formal && !IsFormalVersion(version)) throw Error("VERSION_NOT_ASSIGNABLE", "此版本目前無法正式指派。", 409);
        if (version.RespondentRole != input.RespondentRole) throw Error("ROLE_MISMATCH", "版本與填答角色不符。", 400);
        var round = (uint)input.AssignmentRound.Value;
        if (await store.AssignmentExistsAsync(caseId, version.QuestionnaireId, input.RespondentRole, round, ct))
            throw Duplicate();
        var now = clock.GetUtcNow().UtcDateTime;
        var task = new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = caseId,
            QuestionnaireId = version.QuestionnaireId, QuestionnaireVersionId = version.QuestionnaireVersionId,
            RespondentRole = input.RespondentRole, AssignmentRound = round, IsRequired = input.IsRequired.Value,
            TaskStatus = "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now };
        if (!(formal ? await store.InsertFormalAsync(task, ct, organizationId) : await store.InsertAsync(task, ct))) throw Duplicate();
        return task.TaskId;
    }

    public async Task<AssignQuestionnaireBatchResponse> AssignBatchAsync(Guid caseId, Guid organizationId,
        IReadOnlyList<AssignQuestionnaireRequest> items, CancellationToken ct)
    {
        if (items is null || items.Count is < 1 or > 50 || items.Any(item => item is null ||
            item.QuestionnaireVersionId is null || item.QuestionnaireVersionId == Guid.Empty ||
            item.RespondentRole is not ("PARENT" or "TEACHER") || item.AssignmentRound is null or < 1 ||
            item.AssignmentRound != items[0].AssignmentRound || item.IsRequired != true))
            throw Error("INVALID_INPUT", "請提供同一輪次的有效必要問卷。", 400);

        var now = clock.GetUtcNow().UtcDateTime;
        var tasks = new List<QuestionnaireTask>(items.Count);
        var keys = new HashSet<(Guid, string)>();
        foreach (var item in items)
        {
            var version = await store.FindVersionAsync(item.QuestionnaireVersionId!.Value, ct)
                ?? throw Error("VERSION_NOT_FOUND", "找不到問卷版本。", 404);
            if (version.RespondentRole != item.RespondentRole)
                throw Error("ROLE_MISMATCH", "版本與填答角色不符。", 400);
            if (!keys.Add((version.QuestionnaireId, item.RespondentRole)))
                throw Error("DUPLICATE_BATCH_ITEM", "同一批次不可重複指派同種問卷與角色。", 400);
            tasks.Add(new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = caseId,
                QuestionnaireId = version.QuestionnaireId, QuestionnaireVersionId = version.QuestionnaireVersionId,
                RespondentRole = item.RespondentRole, AssignmentRound = (uint)item.AssignmentRound!.Value,
                IsRequired = true, TaskStatus = "PENDING", CreatedAtUtc = now, UpdatedAtUtc = now });
        }
        return await store.InsertBatchAsync(caseId, organizationId, tasks, IsFormalVersion, ct);
    }

    private static QuestionnaireOperationException Duplicate() => Error("ASSIGNMENT_EXISTS", "同個案、問卷、角色與輪次的任務已存在。", 409);
    private async Task RequireCase(Guid caseId, CancellationToken ct)
    {
        if (caseId == Guid.Empty) throw Error("INVALID_INPUT", "個案識別碼無效。", 400);
        if (!await store.CaseExistsAsync(caseId, ct)) throw Error("CASE_NOT_FOUND", "找不到個案。", 404);
    }
}
