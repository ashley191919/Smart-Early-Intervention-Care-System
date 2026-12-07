using System.Security.Claims;
using EarlyInterventionCare.Api.Data.Entities;

namespace EarlyInterventionCare.Api.Services.Exports;

// Server-owned scope, never constructed from request fields or role/organization claims.
public sealed record QuestionnaireExportScope(Guid ActorUserId, Guid OrganizationId, Guid CaseId,
    Guid TaskId, bool IncludeChildName = false);

/// <summary>Integration port only: no production implementation or registration.</summary>
public interface IQuestionnaireExportAccessAuthorizer
{
    // Must check the current active medical account/organization, approved export Permission,
    // case-specific ownership/assignment scope and task membership (including respondent role).
    // Deny parents/teachers, including a parent's request for teacher answers. Conceal inaccessible
    // cases/tasks with 404. Outages must throw, never return an authorized scope or empty success.
    // Future adapters must coordinate a consistent read/revalidation with the data source.
    Task<QuestionnaireExportScope> AuthorizeAsync(ClaimsPrincipal principal, Guid caseId, Guid taskId,
        CancellationToken ct);
}

public interface IQuestionnaireExportSource
{
    // Read persisted, original response + immutable version, for precisely this authorized scope.
    // No draft, client answers, latest-version substitution or fixture fallback. Return null if task absent.
    // Caller supplies no child name. Load case code/name from this same scoped case; include the
    // name only when separately authorized. Use detached/consistent snapshots; never modify entities.
    Task<QuestionnaireExportSource?> ReadAsync(QuestionnaireExportScope scope, CancellationToken ct);
}

// Internal server data, not an HTTP DTO or a new EF model.
public sealed record QuestionnaireExportSource(Guid CaseId, Guid OrganizationId, string CaseCode,
    Questionnaire Questionnaire, QuestionnaireVersion Version, QuestionnaireTask Task,
    QuestionnaireResponse? Response, string? ChildName = null);

public sealed class QuestionnaireExportAccessException(string code, int status) : Exception
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
