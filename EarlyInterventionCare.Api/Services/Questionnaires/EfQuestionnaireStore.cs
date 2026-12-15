using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Workflow;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

public sealed class EfQuestionnaireStore(ApplicationDbContext db) : IQuestionnaireStore
{
    public async Task<IReadOnlyList<QuestionnaireSummary>> ListAsync(CancellationToken ct, Func<QuestionnaireVersion, bool>? includeVersion = null)
    {
        var forms = await db.Questionnaires.AsNoTracking().OrderBy(q => q.QuestionnaireCode).ToListAsync(ct);
        var versions = await db.QuestionnaireVersions.AsNoTracking().Where(v => v.VersionStatus == "PUBLISHED")
            .OrderBy(v => v.RespondentRole).ThenBy(v => v.VersionNumber).ToListAsync(ct);
        if (includeVersion is not null) versions = versions.Where(includeVersion).ToList();
        return forms.Select(q => new QuestionnaireSummary(q.QuestionnaireId, q.QuestionnaireCode, q.Title,
            versions.Where(v => v.QuestionnaireId == q.QuestionnaireId).Select(v =>
                new QuestionnaireVersionSummary(v.QuestionnaireVersionId, v.RespondentRole, v.VersionNumber, v.VersionStatus)
                { PublishedAtUtc = v.PublishedAtUtc is { } published ? DateTime.SpecifyKind(published, DateTimeKind.Utc) : null }).ToArray())).ToArray();
    }

    public Task<bool> CaseExistsAsync(Guid caseId, CancellationToken ct) => db.Cases.AsNoTracking().AnyAsync(c => c.CaseId == caseId, ct);
    public Task<QuestionnaireVersion?> FindVersionAsync(Guid versionId, CancellationToken ct) =>
        db.QuestionnaireVersions.AsNoTracking().SingleOrDefaultAsync(v => v.QuestionnaireVersionId == versionId, ct);
    public Task<bool> AssignmentExistsAsync(Guid caseId, Guid questionnaireId, string role, uint round, CancellationToken ct) =>
        db.QuestionnaireTasks.AsNoTracking().AnyAsync(t => t.CaseId == caseId && t.QuestionnaireId == questionnaireId &&
            t.RespondentRole == role && t.AssignmentRound == round, ct);

    public async Task<bool> InsertAsync(QuestionnaireTask task, CancellationToken ct)
    {
        db.QuestionnaireTasks.Add(task);
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlException { Number: 1062 } mysql &&
            mysql.Message.Contains("uq_tasks_assignment", StringComparison.Ordinal))
        {
            db.Entry(task).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<bool> InsertFormalAsync(QuestionnaireTask task, CancellationToken ct, Guid? organizationId = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var record = await EfCaseStatusWorkflowStore.LockAsync(db, task.CaseId, ct)
            ?? throw new QuestionnaireOperationException("CASE_NOT_FOUND", "找不到個案。", 404);
        if (organizationId.HasValue && record.OrganizationId != organizationId)
            throw new QuestionnaireOperationException("CASE_NOT_FOUND", "找不到個案。", 404);
        if (record.CurrentAssignmentRound != task.AssignmentRound)
            throw new QuestionnaireOperationException("ROUND_NOT_CURRENT", "只能指派至確認的當前輪次。", 409);
        if (record.AssignmentsConfirmedAtUtc.HasValue || record.CaseStatus is CaseStatusPolicy.FormCompleted or CaseStatusPolicy.Completed)
            throw new QuestionnaireOperationException("ROUND_ASSIGNMENT_CLOSED", "此輪指派已關閉。", 409);
        var saved = await InsertAsync(task, ct);
        if (saved) await tx.CommitAsync(ct);
        return saved;
    }

    public async Task<IReadOnlyList<CaseTaskResponse>> ListTasksAsync(Guid caseId, CancellationToken ct)
    {
        var rows = await (from task in db.QuestionnaireTasks.AsNoTracking()
            join version in db.QuestionnaireVersions.AsNoTracking() on task.QuestionnaireVersionId equals version.QuestionnaireVersionId
            join form in db.Questionnaires.AsNoTracking() on task.QuestionnaireId equals form.QuestionnaireId
            where task.CaseId == caseId
            orderby task.AssignmentRound, form.QuestionnaireCode, task.RespondentRole, task.TaskId
            select new { task, form.Title, version.VersionNumber }).ToListAsync(ct);
        return rows.Select(r => new CaseTaskResponse(r.task.TaskId, r.task.CaseId, r.task.QuestionnaireId,
            r.task.QuestionnaireVersionId, r.Title, r.VersionNumber, r.task.RespondentRole, r.task.AssignmentRound,
            r.task.IsRequired, r.task.TaskStatus, Utc(r.task.CreatedAtUtc), Utc(r.task.UpdatedAtUtc),
            r.task.SubmittedAtUtc is { } submitted ? Utc(submitted) : null)
        {
            CancelledAtUtc = r.task.CancelledAtUtc is { } cancelled ? Utc(cancelled) : null,
            CancelledByUserId = r.task.CancelledByUserId,
            CancellationReason = r.task.CancellationReason
        }).ToArray();
    }

    public async Task<AssignQuestionnaireBatchResponse> InsertBatchAsync(Guid caseId, Guid organizationId,
        IReadOnlyList<QuestionnaireTask> tasks, Func<QuestionnaireVersion, bool> canAssign, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var record = await EfCaseStatusWorkflowStore.LockAsync(db, caseId, ct);
        if (record is null || record.OrganizationId != organizationId)
            throw new QuestionnaireOperationException("CASE_NOT_FOUND", "找不到個案。", 404);
        var round = tasks[0].AssignmentRound;
        var ids = tasks.Select(task => task.QuestionnaireId).Distinct().ToArray();
        var existing = await db.QuestionnaireTasks.AsNoTracking().Where(t => t.CaseId == caseId &&
            t.AssignmentRound == round && ids.Contains(t.QuestionnaireId)).ToDictionaryAsync(
                t => (t.QuestionnaireId, t.RespondentRole), ct);
        var matches = tasks.Select(t => existing.GetValueOrDefault((t.QuestionnaireId, t.RespondentRole))).ToArray();
        if (matches.Any(t => t is not null))
        {
            if (!tasks.Zip(matches).All(pair => pair.Second is { } saved &&
                saved.QuestionnaireVersionId == pair.First.QuestionnaireVersionId &&
                saved.IsRequired == pair.First.IsRequired && saved.TaskStatus != "CANCELLED"))
                throw new QuestionnaireOperationException("ASSIGNMENT_EXISTS", "批次與既有任務衝突，未新增任務。", 409);
            await tx.CommitAsync(ct);
            return new(true, matches.Select(task => Assigned(task!)).ToArray());
        }
        if (record.CurrentAssignmentRound != round)
            throw new QuestionnaireOperationException("ROUND_NOT_CURRENT", "只能指派至確認的當前輪次。", 409);
        if (record.AssignmentsConfirmedAtUtc.HasValue || record.CaseStatus is CaseStatusPolicy.FormCompleted or CaseStatusPolicy.Completed)
            throw new QuestionnaireOperationException("ROUND_ASSIGNMENT_CLOSED", "此輪指派已關閉。", 409);
        foreach (var id in tasks.Select(t => t.QuestionnaireVersionId).Distinct().Order())
        {
            var rows = await db.QuestionnaireVersions.FromSqlInterpolated(
                $"SELECT * FROM questionnaire_versions WHERE questionnaire_version_id = {id.ToString()} FOR SHARE")
                .AsNoTracking().ToListAsync(ct);
            if (rows.SingleOrDefault() is not { } version || !canAssign(version))
                throw new QuestionnaireOperationException("VERSION_NOT_ASSIGNABLE", "此版本目前無法正式指派。", 409);
        }
        db.QuestionnaireTasks.AddRange(tasks);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlException { Number: 1062 } mysql &&
            mysql.Message.Contains("uq_tasks_assignment", StringComparison.Ordinal))
        {
            throw new QuestionnaireOperationException("ASSIGNMENT_EXISTS", "批次與既有任務衝突，未新增任務。", 409);
        }
        await tx.CommitAsync(ct);
        return new(false, tasks.Select(Assigned).ToArray());
    }

    private static AssignedQuestionnaire Assigned(QuestionnaireTask task) =>
        new(task.TaskId, task.QuestionnaireVersionId, task.RespondentRole, task.AssignmentRound, task.TaskStatus);
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
