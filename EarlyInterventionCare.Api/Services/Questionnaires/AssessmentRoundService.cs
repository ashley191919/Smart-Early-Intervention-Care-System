using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

public enum AssessmentRoundAction { OpenNext, Confirm, Reopen }

public sealed class AssessmentRoundService(ApplicationDbContext db, EfCaseStatusWorkflowStore workflow, TimeProvider clock)
{
    public const string ManagePermission = "form.assign";

    public async Task<CurrentAssessmentRoundDto> ReadAsync(Guid caseId, CancellationToken ct)
    {
        var record = await db.Cases.AsNoTracking().SingleAsync(c => c.CaseId == caseId, ct);
        return await DtoAsync(record, ct);
    }

    public async Task<CurrentAssessmentRoundDto> ChangeAsync(CaseActor actor, Guid caseId, uint expectedRevision,
        AssessmentRoundAction action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var record = await LockAsync(actor, caseId, ct);
        if (record.Revision != expectedRevision || record.Revision == uint.MaxValue)
            throw Conflict("REVISION_CONFLICT", "個案版本已變更，請重新查詢。");
        if (record.CaseStatus is CaseStatusPolicy.FormCompleted or CaseStatusPolicy.Completed)
            throw Conflict("ROUND_STATUS_LOCKED", "此個案狀態不可開啟或修改輪次。");

        switch (action)
        {
            case AssessmentRoundAction.OpenNext:
                if (record.CurrentAssignmentRound >= int.MaxValue)
                    throw Conflict("ROUND_LIMIT", "已達輪次上限。");
                record.CurrentAssignmentRound++;
                record.AssignmentsConfirmedAtUtc = null;
                break;
            case AssessmentRoundAction.Confirm when !record.AssignmentsConfirmedAtUtc.HasValue:
                record.AssignmentsConfirmedAtUtc = clock.GetUtcNow().UtcDateTime;
                await workflow.EvaluateCurrentAsync(record, ct);
                break;
            case AssessmentRoundAction.Reopen when record.AssignmentsConfirmedAtUtc.HasValue:
                record.AssignmentsConfirmedAtUtc = null;
                break;
            default:
                throw Conflict("ROUND_STATE_CONFLICT", "指派確認狀態已變更。");
        }

        record.Revision++;
        record.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        var result = await DtoAsync(record, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<CancelQuestionnaireTaskResponse> CancelAsync(CaseActor actor, Guid caseId, Guid taskId,
        string? reason, CancellationToken ct)
    {
        reason = reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            throw new CaseAccessException("INVALID_INPUT", 400, "請填寫取消原因。");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var record = await LockAsync(actor, caseId, ct);
        var task = await db.QuestionnaireTasks.SingleOrDefaultAsync(t => t.TaskId == taskId && t.CaseId == caseId, ct)
            ?? throw new CaseAccessException("TASK_NOT_FOUND", 404, "找不到任務。");
        if (record.CurrentAssignmentRound != task.AssignmentRound)
            throw Conflict("ROUND_NOT_CURRENT", "只能取消當前輪次的任務。");
        if (record.CaseStatus is CaseStatusPolicy.FormCompleted or CaseStatusPolicy.Completed)
            throw Conflict("ROUND_STATUS_LOCKED", "此個案狀態不可取消任務。");
        if (record.AssignmentsConfirmedAtUtc.HasValue)
            throw Conflict("ROUND_ASSIGNMENT_CLOSED", "請先重新開啟指派，再取消任務。");
        if (task.TaskStatus is not ("PENDING" or "IN_PROGRESS") ||
            await db.QuestionnaireResponses.AnyAsync(x => x.TaskId == taskId, ct))
            throw Conflict("TASK_NOT_CANCELLABLE", "只能取消未提交的任務。");

        var now = clock.GetUtcNow().UtcDateTime;
        task.TaskStatus = "CANCELLED";
        task.CancelledAtUtc = task.UpdatedAtUtc = now;
        task.CancelledByUserId = actor.UserId;
        task.CancellationReason = reason;
        await db.SaveChangesAsync(ct);
        // Cancellation runs under the case lock in an open round. The workflow remains
        // gated until confirmation, when it re-evaluates all required, uncancelled tasks.
        await workflow.EvaluateCurrentAsync(record, ct);
        await db.SaveChangesAsync(ct);
        var status = await DtoAsync(record, ct);
        await tx.CommitAsync(ct);
        return new(caseId, taskId, task.TaskStatus, reason, actor.UserId, now, status);
    }

    private async Task<CaseRecord> LockAsync(CaseActor actor, Guid caseId, CancellationToken ct)
    {
        var record = await EfCaseStatusWorkflowStore.LockAsync(db, caseId, ct);
        if (record is null || record.OrganizationId != actor.OrganizationId)
            throw new CaseAccessException("CASE_NOT_FOUND", 404, "找不到個案。");
        if (!record.CurrentAssignmentRound.HasValue)
            throw Conflict("CURRENT_ROUND_UNCONFIRMED", "需先確認此個案的當前輪次。");
        return record;
    }

    private async Task<CurrentAssessmentRoundDto> DtoAsync(CaseRecord record, CancellationToken ct)
    {
        var round = record.CurrentAssignmentRound;
        var required = round.HasValue
            ? await db.QuestionnaireTasks.Where(t => t.CaseId == record.CaseId && t.AssignmentRound == round &&
                t.IsRequired && t.TaskStatus != "CANCELLED").Select(t => t.TaskStatus).ToArrayAsync(ct)
            : [];
        var submitted = required.Count(s => s == "SUBMITTED");
        return new(round, record.AssignmentsConfirmedAtUtc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
            record.Revision, record.CaseStatus, required.Length, submitted, record.AssignmentsConfirmedAtUtc.HasValue && required.Length > 0 && submitted == required.Length);
    }

    private static CaseAccessException Conflict(string code, string message) => new(code, 409, message);
}
