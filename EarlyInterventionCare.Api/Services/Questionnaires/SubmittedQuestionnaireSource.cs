using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

internal sealed record SubmittedQuestionnaire(
    Guid ResponseId, Guid CaseId, string CaseCode, Guid TaskId, Guid QuestionnaireId,
    Guid QuestionnaireVersionId, string QuestionnaireCode, string VersionNumber, string RespondentRole,
    uint AssignmentRound, DateTime SubmittedAtUtc,
    string DefinitionSnapshot, string AnswersJson, string RespondentName, DateOnly FilledOn,
    string? RespondentRelationship, string? Observation);

// This source enforces Case Scope and submission provenance. Its caller must authenticate Staff
// and authorize the specific use of the data before reading it.
internal sealed class SubmittedQuestionnaireSource(ApplicationDbContext db, CaseAccessService caseAccess)
{
    internal IQueryable<SubmittedQuestionnaire> Query(CaseActor actor, Guid caseId, Guid taskId,
        string respondentRole, bool includeDevelopmentParentCase = false)
    {
        var cases = caseAccess.ReadableCases(actor);
        if (!includeDevelopmentParentCase || respondentRole != "PARENT")
            cases = cases.Where(c => c.CaseId != CoreDevelopmentSeed.CaseId);

        return from c in cases
               join task in db.QuestionnaireTasks.AsNoTracking() on c.CaseId equals task.CaseId
               join response in db.QuestionnaireResponses.AsNoTracking() on task.TaskId equals response.TaskId
               join version in db.QuestionnaireVersions.AsNoTracking() on response.QuestionnaireVersionId equals version.QuestionnaireVersionId
               join questionnaire in db.Questionnaires.AsNoTracking() on version.QuestionnaireId equals questionnaire.QuestionnaireId
               where c.CaseId == caseId && task.TaskId == taskId && task.TaskStatus == "SUBMITTED" &&
                   task.RespondentRole == respondentRole && version.RespondentRole == respondentRole &&
                   version.QuestionnaireId == task.QuestionnaireId &&
                   response.QuestionnaireVersionId == task.QuestionnaireVersionId &&
                   task.SubmittedAtUtc == response.SubmittedAtUtc &&
                   (respondentRole == "PARENT" && response.ParentAuthorUserId != null && response.SubmittedByGrantId == null ||
                    respondentRole == "TEACHER" && response.ParentAuthorUserId == null &&
                    (from link in db.TeacherGrantTasks
                     join grant in db.TeacherGrants on link.GrantId equals grant.GrantId
                     where link.GrantId == response.SubmittedByGrantId && link.TaskId == task.TaskId &&
                         link.CaseId == c.CaseId && link.RespondentRole == "TEACHER" &&
                         grant.CaseId == c.CaseId && grant.RespondentRole == "TEACHER" && !grant.IsDevelopment &&
                         grant.IssuedByUserId != null && grant.ConsentReferenceId != null
                     select link).Any())
               select new SubmittedQuestionnaire(response.ResponseId, c.CaseId, c.CaseCode, task.TaskId,
                   task.QuestionnaireId, response.QuestionnaireVersionId, questionnaire.QuestionnaireCode, version.VersionNumber,
                   task.RespondentRole, task.AssignmentRound,
                   response.SubmittedAtUtc, version.DefinitionSnapshot, response.AnswersJson, response.RespondentName,
                   response.FilledOn, response.RespondentRelationship, response.Observation);
    }
}
