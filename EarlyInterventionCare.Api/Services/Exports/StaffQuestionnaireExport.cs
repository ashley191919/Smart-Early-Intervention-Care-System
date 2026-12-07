using System.Data;
using System.Security.Claims;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Exports;

internal sealed class StaffQuestionnaireExportAuthorizer(CaseOperationAuthorizer authorizer,
    EfQuestionnaireExportSource source, IHttpContextAccessor http) : IQuestionnaireExportAccessAuthorizer
{
    public async Task<QuestionnaireExportScope> AuthorizeAsync(ClaimsPrincipal principal, Guid caseId, Guid taskId,
        CancellationToken ct)
    {
        var context = http.HttpContext;
        if (context is null || !context.Request.IsHttps || !StaffAuthenticationSource.IsValidatedStaffCookie(context))
            throw new QuestionnaireExportAccessException("FORBIDDEN", 403);
        CaseActor actor;
        try
        {
            actor = await authorizer.AuthorizeAsync(caseId, QuestionnaireResultPermissions.Export, CaseRelationship.CaseRead, ct);
        }
        catch (CaseAccessException error)
        {
            throw new QuestionnaireExportAccessException(error.Status == 404 ? "TASK_NOT_FOUND" : error.Code, error.Status);
        }

        var scope = new QuestionnaireExportScope(actor.UserId, actor.OrganizationId, caseId, taskId);
        if (!await source.ScopedTasks(scope).AnyAsync(ct))
            throw new QuestionnaireExportAccessException("TASK_NOT_FOUND", 404);
        return scope;
    }
}

internal sealed class EfQuestionnaireExportSource(ApplicationDbContext db, SubmittedQuestionnaireSource submissions)
    : IQuestionnaireExportSource
{
    internal IQueryable<QuestionnaireTask> ScopedTasks(QuestionnaireExportScope scope) =>
        from task in db.QuestionnaireTasks.AsNoTracking()
        join record in db.Cases.AsNoTracking() on task.CaseId equals record.CaseId
        where task.TaskId == scope.TaskId && record.CaseId == scope.CaseId &&
            record.OrganizationId == scope.OrganizationId && record.CaseId != CoreDevelopmentSeed.CaseId &&
            (task.RespondentRole == "PARENT" || task.RespondentRole == "TEACHER")
        select task;

    public async Task<QuestionnaireExportSource?> ReadAsync(QuestionnaireExportScope scope, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var metadata = await (
            from task in ScopedTasks(scope)
            join record in db.Cases.AsNoTracking() on task.CaseId equals record.CaseId
            join questionnaire in db.Questionnaires.AsNoTracking() on task.QuestionnaireId equals questionnaire.QuestionnaireId
            join version in db.QuestionnaireVersions.AsNoTracking() on task.QuestionnaireVersionId equals version.QuestionnaireVersionId
            select new { task, record.CaseCode, questionnaire, version }).SingleOrDefaultAsync(ct);
        if (metadata is null)
            return null;
        if (metadata.task.TaskStatus != "SUBMITTED")
            throw new QuestionnaireExportAccessException("TASK_NOT_SUBMITTED", 409);

        var actor = new CaseActor(scope.ActorUserId, scope.OrganizationId, string.Empty);
        // Reuse the same author/Grant, task, timestamp and historical version checks as the results API.
        var submission = await submissions.Query(actor, scope.CaseId, scope.TaskId, metadata.task.RespondentRole)
            .SingleOrDefaultAsync(ct) ?? throw new QuestionnaireExportAccessException("EXPORT_DATA_UNAVAILABLE", 503);
        var response = await db.QuestionnaireResponses.AsNoTracking()
            .SingleAsync(original => original.ResponseId == submission.ResponseId, ct);

        await transaction.CommitAsync(ct);
        return new(scope.CaseId, scope.OrganizationId, metadata.CaseCode, metadata.questionnaire,
            metadata.version, metadata.task, response);
    }
}
