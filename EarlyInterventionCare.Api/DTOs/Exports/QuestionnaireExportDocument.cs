namespace EarlyInterventionCare.Api.DTOs.Exports;

// No credentials, grant IDs, hashes or clinical scores. Optional child name must be authorized by the caller.
public sealed record QuestionnaireExportDocument(
    string CaseCode, string QuestionnaireCode, string Title, string VersionNumber,
    string RespondentRole, uint AssignmentRound, string RespondentName, DateOnly FilledOn,
    DateTime SubmittedAtUtc, Guid ResponseId, IReadOnlyList<QuestionnaireExportQuestion> Questions,
    string? Observation)
{
    public string? Instructions { get; init; }
    public string? AuthorizedChildName { get; init; }
    public IReadOnlyList<QuestionnaireExportSection> Sections { get; init; } = Array.Empty<QuestionnaireExportSection>();
}

public sealed record QuestionnaireExportSection(string Title, string? Instructions, IReadOnlyList<string> QuestionIds);

public sealed record QuestionnaireExportQuestion(int Order, string QuestionId, string Text,
    string AnswerCode, string AnswerText, IReadOnlyList<QuestionnaireExportOption> Options)
{
    public string Type { get; init; } = "singleChoice";
    public string AnswerState { get; init; } = "ANSWERED";
    public IReadOnlyList<string>? SelectedCodes { get; init; }
}

public sealed record QuestionnaireExportOption(string Code, string Label);

public sealed record QuestionnaireExcelFile(string FileName, byte[] Content)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
