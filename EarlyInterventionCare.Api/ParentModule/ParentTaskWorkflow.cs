using EarlyInterventionCare.Api.Services.Workflow;
using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.ParentModule;

public sealed record ParentTaskWriteInput(Guid QuestionnaireVersionId, string? ExpectedRevision,
    string? RespondentName, string? FilledOn, QuestionnaireAnswer?[]? Answers, string? Observation,
    string? RespondentRelationship);

public sealed record ParentQuestionnaireReceipt(Guid ResponseId, Guid TaskId, Guid QuestionnaireVersionId,
    DateTime SubmittedAtUtc, string TaskStatus, bool Replayed);

public sealed class ParentTaskWorkflow(ApplicationDbContext db, ParentActorProvider actors, ParentConsentService consent,
    QuestionnaireAnswerValidator validator, IOptions<ParentMvpOptions> options, TimeProvider clock, CaseAccessService caseAccess, ICaseStatusWorkflowService? statusWorkflow = null)
{
    private const string HashVersion = "parent-v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // InnoDB SERIALIZABLE reads retain locks over eligibility and task rows until commit.
    // Competing writers can lose to a deadlock or revision conflict; no automatic retry.
    private async Task<T> WithTask<T>(ClaimsPrincipal principal, Guid taskId,
        Func<CaseActor, QuestionnaireTask, QuestionnaireVersion, Task<T>> action, CancellationToken ct, bool submitting = false)
    {
        if (taskId == Guid.Empty || (!options.Value.UseDynamicQuestionnaireTasks && !options.Value.AllowedTaskIds.Contains(taskId))) throw Missing();
        // Resolve the lock key before any SERIALIZABLE task/consent reads.
        var caseId = submitting && options.Value.UseDynamicQuestionnaireTasks && statusWorkflow is not null
            ? await db.QuestionnaireTasks.AsNoTracking().Where(t => t.TaskId == taskId).Select(t => (Guid?)t.CaseId).SingleOrDefaultAsync(ct)
            : null;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (caseId.HasValue) await EfCaseStatusWorkflowStore.LockAsync(db, caseId.Value, ct);
        var actor = await actors.ResolveAsync(principal, ct);
        // ReadableCases is no-tracking; explicitly retain tracking on the outer writer query.
        var dynamicTasks = options.Value.UseDynamicQuestionnaireTasks;
        var task = await db.QuestionnaireTasks.Where(t => t.TaskId == taskId && t.RespondentRole == "PARENT" &&
            (t.TaskStatus == "PENDING" || t.TaskStatus == "IN_PROGRESS" || t.TaskStatus == "SUBMITTED") &&
            (!dynamicTasks || t.CaseId != CoreDevelopmentSeed.CaseId) && actors.ReadableCases(actor).Any(c => c.CaseId == t.CaseId))
            .AsTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        await consent.RequireAsync(actor, task.CaseId, ct);
        if (await db.QuestionnaireDrafts.AnyAsync(d => d.TaskId == taskId &&
                (d.ParentAuthorUserId == null || d.ParentAuthorUserId != actor.UserId || d.LastSavedByGrantId != null), ct) ||
            await db.QuestionnaireResponses.AnyAsync(r => r.TaskId == taskId &&
                (r.ParentAuthorUserId == null || r.ParentAuthorUserId != actor.UserId || r.SubmittedByGrantId != null), ct))
            throw Missing();
        var version = await db.QuestionnaireVersions.AsNoTracking().SingleOrDefaultAsync(v =>
            v.QuestionnaireVersionId == task.QuestionnaireVersionId && v.QuestionnaireId == task.QuestionnaireId &&
            v.RespondentRole == "PARENT" && v.VersionStatus == "PUBLISHED", ct) ?? throw Missing();
        var result = await action(actor, task, version);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<object> CasesAsync(ClaimsPrincipal user, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100) throw Error("INVALID_PAGE", 400);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var actor = await actors.ResolveAsync(user, ct);
        var cases = await actors.ReadableCases(actor).OrderBy(c => c.CaseId).Skip((page - 1) * pageSize)
            .Take(pageSize).ToListAsync(ct);
        foreach (var c in cases) await consent.RequireAsync(actor, c.CaseId, ct);
        var ids = cases.Select(c => c.CaseId).ToArray();
        var relations = await BoundLinks(actor).Where(x => ids.Contains(x.CaseId)).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return cases.Select(c => new { c.CaseId, c.CaseCode, c.ChildName, c.BirthDate, c.Sex,
            NationalId = (string?)null, Address = (string?)null, c.CaseStatus, c.Revision,
            CreatedAtUtc = Utc(c.CreatedAtUtc), UpdatedAtUtc = Utc(c.UpdatedAtUtc),
            Relationships = relations.Where(r => r.CaseId == c.CaseId)
                .Select(r => new { r.GuardianId, r.Relationship, r.IsPrimaryContact }).ToArray() }).ToArray();
    }

    public async Task<object> ProfilesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var actor = await actors.ResolveAsync(user, ct);
        var caseIds = await actors.ReadableCases(actor).Select(c => c.CaseId).ToArrayAsync(ct);
        foreach (var id in caseIds) await consent.RequireAsync(actor, id, ct);
        var links = BoundLinks(actor).Where(x => caseIds.Contains(x.CaseId));
        var data = await db.Guardians.AsNoTracking().Where(g => links.Any(x => x.GuardianId == g.GuardianId))
            .OrderBy(g => g.GuardianId).Select(g => new { g.GuardianId, g.DisplayName, g.Phone, g.Email, g.Revision }).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return data;
    }

    private IQueryable<CaseGuardian> BoundLinks(CaseActor actor) =>
        from link in db.CaseGuardians.AsNoTracking()
        join guardian in db.Guardians on link.GuardianId equals guardian.GuardianId
        where link.LinkStatus == "ACTIVE" && link.BoundAtUtc != null && link.RevokedAtUtc == null &&
            guardian.ParentUserId == actor.UserId && guardian.OrganizationId == actor.OrganizationId
        select link;

    public async Task<object> TasksAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var actor = await actors.ResolveAsync(user, ct);
        if (!await actors.ReadableCases(actor).AnyAsync(c => c.CaseId == caseId, ct)) throw Missing();
        await consent.RequireAsync(actor, caseId, ct);
        var allowedTaskIds = options.Value.AllowedTaskIds;
        var dynamicTasks = options.Value.UseDynamicQuestionnaireTasks;
        var rows = await (from t in db.QuestionnaireTasks
                          join v in db.QuestionnaireVersions on t.QuestionnaireVersionId equals v.QuestionnaireVersionId
                          join q in db.Questionnaires on t.QuestionnaireId equals q.QuestionnaireId
                          where (dynamicTasks ? t.CaseId != CoreDevelopmentSeed.CaseId : allowedTaskIds.Contains(t.TaskId)) && t.CaseId == caseId && t.RespondentRole == "PARENT" &&
                              v.RespondentRole == "PARENT" && v.VersionStatus == "PUBLISHED" && v.QuestionnaireId == q.QuestionnaireId &&
                              (t.TaskStatus == "PENDING" || t.TaskStatus == "IN_PROGRESS" ||
                                  (t.TaskStatus == "SUBMITTED" && db.QuestionnaireResponses.Any(r => r.TaskId == t.TaskId && r.ParentAuthorUserId == actor.UserId)))
                          select new { t.TaskId, t.CaseId, t.QuestionnaireId, t.QuestionnaireVersionId,
                              QuestionnaireTitle = q.Title, v.VersionNumber, t.RespondentRole,
                              t.TaskStatus, t.IsRequired, t.AssignmentRound }).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return rows;
    }

    public Task<object> DefinitionAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        WithTask<object>(user, id, async (actor, task, version) =>
        {
            await RequireOwnResponseIfSubmitted(actor, task, ct);
            var title = await db.Questionnaires.Where(q => q.QuestionnaireId == task.QuestionnaireId).Select(q => q.Title).SingleAsync(ct);
            validator.Validate(version.DefinitionSnapshot, new(task.QuestionnaireVersionId, null, null, [], null),
                DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(8)), complete: false);
            using var document = JsonDocument.Parse(version.DefinitionSnapshot);
            var root = document.RootElement;
            var structured = StructuredFormValidator.Supports(root);
            object questions = structured ? root.GetProperty("questions").EnumerateArray().Select(q => { var node = System.Text.Json.Nodes.JsonNode.Parse(q.GetRawText())!; node["requiredOnSubmit"] = q.GetProperty("required").GetBoolean(); return node; }).ToArray() : root.GetProperty("questions").EnumerateArray().Select((q, n) => new
            {
                QuestionId = q.GetProperty("questionId").GetString(), Text = q.GetProperty("text").GetString(),
                Type = "singleChoice", Order = n + 1, RequiredOnSubmit = true,
                Options = q.GetProperty("options").EnumerateArray().Select(o => new
                {
                    Value = o.GetProperty("value").GetString(), Label = o.GetProperty("label").GetString()
                }).ToArray()
            }).ToArray();
            return new { task.TaskId, task.QuestionnaireId, task.QuestionnaireVersionId, Title = title,
                version.VersionNumber, SourceReference = root.TryGetProperty("sourceReference", out var source) && source.ValueKind == JsonValueKind.String ? source.GetString() : null, SchemaVersion = structured ? "forms-v2" : null, Instructions = root.TryGetProperty("instructions", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null, Questions = questions };
        }, ct);

    public Task<object> GetDraftAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        WithTask<object>(user, id, async (actor, task, _) =>
        {
            EnsureWritable(task);
            return Draft(task, await FindDraft(actor, task, ct));
        }, ct);

    public Task<object> SaveDraftAsync(ClaimsPrincipal user, Guid id, ParentTaskWriteInput input, CancellationToken ct) =>
        WithTask<object>(user, id, async (actor, task, version) =>
        {
            EnsureWritable(task);
            var row = await FindDraft(actor, task, ct);
            RequireRevision(input, task, row);
            var content = Validate(input, version, complete: false);
            if (row == null)
            {
                row = new() { TaskId = id, QuestionnaireVersionId = task.QuestionnaireVersionId, ParentAuthorUserId = actor.UserId };
                db.Add(row);
            }
            row.RespondentName = content.RespondentName;
            row.RespondentRelationship = input.RespondentRelationship;
            row.FilledOn = content.FilledOn;
            row.AnswersJson = content.AnswersJson;
            row.Observation = content.Observation;
            row.Revision = checked(row.Revision + 1);
            task.UpdatedAtUtc = row.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
            task.TaskStatus = "IN_PROGRESS";
            await db.SaveChangesAsync(ct);
            return Draft(task, row);
        }, ct);

    public Task<ParentQuestionnaireReceipt> SubmitAsync(ClaimsPrincipal user, Guid id, Guid key, ParentTaskWriteInput input, CancellationToken ct) =>
        WithTask(user, id, async (actor, task, version) =>
        {
            if (key == Guid.Empty) throw Error("INVALID_IDEMPOTENCY_KEY", 400);
            if (input.QuestionnaireVersionId != task.QuestionnaireVersionId) throw Error("VERSION_CHANGED", 409);
            var content = Validate(input, version, complete: true);
            var hash = PayloadHash(id, version.QuestionnaireVersionId, input.RespondentRelationship!, content);
            var existing = await db.QuestionnaireResponses.AsNoTracking().SingleOrDefaultAsync(r => r.TaskId == id, ct);
            if (existing != null)
            {
                if (existing.ParentAuthorUserId != actor.UserId) throw Missing();
                if (existing.IdempotencyKey != key) throw Error("ALREADY_SUBMITTED", 409);
                if (existing.HashVersion != HashVersion) throw Error("IDEMPOTENCY_VERSION_UNSUPPORTED", 409);
                if (!CryptographicOperations.FixedTimeEquals(existing.PayloadHash, hash)) throw Error("IDEMPOTENCY_CONFLICT", 409);
                return Receipt(existing, true);
            }
            EnsureWritable(task);
            var draft = await FindDraft(actor, task, ct);
            RequireRevision(input, task, draft);
            var now = clock.GetUtcNow().UtcDateTime;
            var response = new QuestionnaireResponse
            {
                ResponseId = Guid.NewGuid(), TaskId = id, QuestionnaireVersionId = version.QuestionnaireVersionId,
                ParentAuthorUserId = actor.UserId, RespondentName = content.RespondentName!,
                RespondentRelationship = input.RespondentRelationship, FilledOn = content.FilledOn!.Value,
                AnswersJson = content.AnswersJson, Observation = content.Observation, IdempotencyKey = key,
                PayloadHash = hash, HashVersion = HashVersion, SubmittedAtUtc = now
            };
            db.Add(response);
            task.TaskStatus = "SUBMITTED";
            task.SubmittedAtUtc = task.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);
            if (statusWorkflow is not null && options.Value.UseDynamicQuestionnaireTasks)
            {
                await statusWorkflow.EvaluateAndApplyAsync(new(task.CaseId, task.AssignmentRound, id,
                    response.ResponseId, response.ResponseId.ToString("N")), ct);
                await db.SaveChangesAsync(ct);
            }
            return Receipt(response, false);
        }, ct, submitting: true);

    public Task<ParentQuestionnaireReceipt> GetReceiptAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        WithTask(user, id, async (actor, task, _) =>
        {
            var row = await db.QuestionnaireResponses.AsNoTracking().SingleOrDefaultAsync(x =>
                x.TaskId == task.TaskId && x.ParentAuthorUserId == actor.UserId && task.TaskStatus == "SUBMITTED", ct);
            return row is null ? throw Error("RESPONSE_NOT_FOUND", 404) : Receipt(row, false);
        }, ct);

    public async Task<object> MedicalResultAsync(CaseActor actor, Guid caseId, Guid taskId, CancellationToken ct)
    {
        var row = await SubmittedParentResults(actor, caseId, taskId)
            .Select(result => new { result.ResponseId, result.QuestionnaireVersionId, result.SubmittedAtUtc, result.AnswersJson,
                result.QuestionnaireCode, result.VersionNumber, result.AssignmentRound, result.RespondentRole,
                result.RespondentName, result.RespondentRelationship, result.FilledOn, result.Observation })
            .SingleOrDefaultAsync(ct)
            ?? throw Error("RESPONSE_NOT_FOUND", 404);
        return new { row.ResponseId, caseId, taskId, row.QuestionnaireVersionId,
            SubmittedAtUtc = Utc(row.SubmittedAtUtc), Answers = ReadAnswers(row.AnswersJson),
            row.QuestionnaireCode, row.VersionNumber, row.AssignmentRound, row.RespondentRole,
            row.RespondentName, row.RespondentRelationship, row.FilledOn, row.Observation };
    }

    public async Task<object> MedicalResultDefinitionAsync(CaseActor actor, Guid caseId, Guid taskId, CancellationToken ct)
    {
        var row = await SubmittedParentResults(actor, caseId, taskId)
            .Select(result => new { result.ResponseId, result.QuestionnaireVersionId, result.DefinitionSnapshot })
            .SingleOrDefaultAsync(ct) ?? throw Error("RESPONSE_NOT_FOUND", 404);
        using var definition = JsonDocument.Parse(row.DefinitionSnapshot);
        return new { row.ResponseId, caseId, taskId, row.QuestionnaireVersionId,
            DefinitionSnapshot = definition.RootElement.Clone() };
    }

    private IQueryable<SubmittedQuestionnaire> SubmittedParentResults(CaseActor actor, Guid caseId, Guid taskId)
    {
        var dynamicTasks = options.Value.UseDynamicQuestionnaireTasks;
        if (taskId == Guid.Empty || (!dynamicTasks && !options.Value.AllowedTaskIds.Contains(taskId))) throw Missing();

        return new SubmittedQuestionnaireSource(db, caseAccess).Query(actor, caseId, taskId, "PARENT",
            includeDevelopmentParentCase: !dynamicTasks);
    }

    private async Task RequireOwnResponseIfSubmitted(CaseActor actor, QuestionnaireTask task, CancellationToken ct)
    {
        if (task.TaskStatus == "SUBMITTED" && !await db.QuestionnaireResponses.AnyAsync(r =>
            r.TaskId == task.TaskId && r.ParentAuthorUserId == actor.UserId, ct)) throw Missing();
    }

    private async Task<QuestionnaireDraft?> FindDraft(CaseActor actor, QuestionnaireTask task, CancellationToken ct)
    {
        var draft = await db.QuestionnaireDrafts.SingleOrDefaultAsync(d => d.TaskId == task.TaskId, ct);
        if (draft != null && (draft.ParentAuthorUserId != actor.UserId || draft.LastSavedByGrantId != null)) throw Missing();
        return draft;
    }

    internal static void RequireRevision(ParentTaskWriteInput input, QuestionnaireTask task, QuestionnaireDraft? draft)
    {
        if (input.QuestionnaireVersionId != task.QuestionnaireVersionId) throw Error("VERSION_CHANGED", 409);
        if (!ulong.TryParse(input.ExpectedRevision, NumberStyles.None, CultureInfo.InvariantCulture, out var expected) ||
            input.ExpectedRevision != expected.ToString(CultureInfo.InvariantCulture))
            throw Error("INVALID_INPUT", 400);
        if (expected != (draft?.Revision ?? 0)) throw Error("DRAFT_CONFLICT", 409);
    }

    private ValidatedQuestionnaireContent Validate(ParentTaskWriteInput input, QuestionnaireVersion version, bool complete)
    {
        if (input.RespondentRelationship is null ? complete :
            input.RespondentRelationship is not ("FATHER" or "MOTHER" or "GRANDPARENT" or "RELATIVE" or "GUARDIAN" or "CAREGIVER" or "OTHER"))
            throw Error("INVALID_INPUT", 400);
        return validator.Validate(version.DefinitionSnapshot, new(input.QuestionnaireVersionId, input.RespondentName,
            input.FilledOn, input.Answers, input.Observation), DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(8)), complete);
    }

    internal static byte[] PayloadHash(Guid task, Guid version, string relationship, ValidatedQuestionnaireContent content) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { relationship, Content = content.SubmissionHash(task, version) }));

    private static object Draft(QuestionnaireTask task, QuestionnaireDraft? row) => new
    {
        task.TaskId, task.QuestionnaireVersionId, Revision = (row?.Revision ?? 0).ToString(CultureInfo.InvariantCulture),
        RespondentName = row?.RespondentName, RespondentRelationship = row?.RespondentRelationship, FilledOn = row?.FilledOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Answers = row == null ? Array.Empty<QuestionnaireAnswer>() : ReadAnswers(row.AnswersJson), Observation = row?.Observation,
        UpdatedAtUtc = row == null ? (DateTime?)null : Utc(row.UpdatedAtUtc), task.TaskStatus
    };

    private static QuestionnaireAnswer[] ReadAnswers(string value) =>
        JsonSerializer.Deserialize<QuestionnaireAnswer[]>(value, Json) ?? throw Error("SERVICE_UNAVAILABLE", 503);
    private static ParentQuestionnaireReceipt Receipt(QuestionnaireResponse row, bool replayed) =>
        new(row.ResponseId, row.TaskId, row.QuestionnaireVersionId, Utc(row.SubmittedAtUtc), "SUBMITTED", replayed);
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    private static void EnsureWritable(QuestionnaireTask task)
    {
        if (task.TaskStatus is not ("PENDING" or "IN_PROGRESS")) throw Error("ALREADY_SUBMITTED", 409);
    }
    private static CaseAccessException Missing() => Error("TASK_NOT_FOUND", 404);
    private static CaseAccessException Error(string code, int status) => new(code, status, "無法完成問卷操作，請重新確認資料。");
}
