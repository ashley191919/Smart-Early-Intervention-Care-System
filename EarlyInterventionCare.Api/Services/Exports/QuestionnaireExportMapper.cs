using System.Text.Json;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Exports;

namespace EarlyInterventionCare.Api.Services.Exports;

/// <summary>Pure adapter for the existing single-choice snapshot/response contract. Never mutates entities.</summary>
public sealed class QuestionnaireExportMapper
{
    public QuestionnaireExportDocument Map(Guid caseId, string caseCode, Questionnaire questionnaire,
        QuestionnaireVersion version, QuestionnaireTask task, QuestionnaireResponse response, string? authorizedChildName = null)
    {
        ArgumentNullException.ThrowIfNull(questionnaire);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(response);
        if (task.TaskStatus != "SUBMITTED")
            throw Error("TASK_NOT_SUBMITTED", "只能匯出已提交的問卷。");
        if (caseId == Guid.Empty || task.CaseId != caseId || task.TaskId == Guid.Empty ||
            questionnaire.QuestionnaireId == Guid.Empty || version.QuestionnaireVersionId == Guid.Empty ||
            task.QuestionnaireId != questionnaire.QuestionnaireId || version.QuestionnaireId != questionnaire.QuestionnaireId ||
            task.QuestionnaireVersionId != version.QuestionnaireVersionId || response.TaskId != task.TaskId ||
            response.QuestionnaireVersionId != version.QuestionnaireVersionId || response.ResponseId == Guid.Empty ||
            task.RespondentRole is not ("PARENT" or "TEACHER") || version.RespondentRole != task.RespondentRole ||
            version.VersionStatus is not ("PUBLISHED" or "RETIRED") || task.AssignmentRound == 0 ||
            task.CancelledAtUtc is not null || task.SubmittedAtUtc is null ||
            Utc(task.SubmittedAtUtc.Value) != Utc(response.SubmittedAtUtc) || response.FilledOn == default ||
            string.IsNullOrWhiteSpace(response.RespondentName) || string.IsNullOrWhiteSpace(caseCode) ||
            string.IsNullOrWhiteSpace(questionnaire.QuestionnaireCode) || string.IsNullOrWhiteSpace(version.VersionNumber))
            throw Inconsistent();
        try
        {
            using var definition = JsonDocument.Parse(version.DefinitionSnapshot);
            using var answers = JsonDocument.Parse(response.AnswersJson);
            var root = Object(definition.RootElement);
            var formsV2 = false;
            if (root.TryGetProperty("schemaVersion", out var schema))
            {
                if (schema.ValueKind != JsonValueKind.String || schema.GetString() != "forms-v2")
                    throw Unsupported();
                formsV2 = true;
            }
            if (root.TryGetProperty("respondentRole", out var role) && role.GetString() != task.RespondentRole)
                throw Inconsistent();
            var title = Text(root, "title");
            var questions = root.GetProperty("questions").EnumerateArray().ToArray();
            if (questions.Length == 0) throw Inconsistent();
            // The existing XLSX DTO has one selected option per question. Do not flatten typed
            // answers or evaluate conditionals until their export presentation is agreed.
            if (formsV2 && questions.Any(q => Text(Object(q), "type") != "singleChoice" || q.TryGetProperty("enableWhen", out _)))
                throw Unsupported();
            var byId = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var element in answers.RootElement.EnumerateArray())
            {
                var answer = Object(element);
                if (!byId.TryAdd(Text(answer, "questionId"), Text(answer, "optionValue"))) throw Inconsistent();
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var orders = new HashSet<int>();
            var rows = new List<QuestionnaireExportQuestion>();
            foreach (var element in questions)
            {
                var question = Object(element);
                if (Text(question, "type") != "singleChoice")
                    throw Error("QUESTIONNAIRE_FORMAT_UNSUPPORTED", "目前匯出僅支援單選題契約。");
                // Validate the existing contract, without inventing optional-answer or scoring rules.
                var required = question.GetProperty("required").GetBoolean();
                var id = Text(question, "questionId");
                // forms-v2 renders the array and displays each declared order. The existing
                // exporter sorts by order: reject ambiguous layouts rather than renumbering them.
                if (formsV2 && (!question.TryGetProperty("order", out var number) || !number.TryGetInt32(out var declared) ||
                    declared < 1 || rows.Count > 0 && declared <= rows[^1].Order)) throw Unsupported();
                var order = question.GetProperty("order").GetInt32();
                if (order < 1 || !orders.Add(order) || !ids.Add(id)) throw Inconsistent();
                if (!byId.Remove(id, out var code))
                {
                    if (formsV2 && !required) throw Unsupported(); // Valid omission, not corrupt data or a blank answer.
                    throw Inconsistent();
                }
                var options = question.GetProperty("options").EnumerateArray().Select(option =>
                {
                    var obj = Object(option);
                    return new QuestionnaireExportOption(Text(obj, "value"), Text(obj, "label"));
                }).ToArray();
                if (options.Length == 0 || options.Select(o => o.Code).Distinct(StringComparer.Ordinal).Count() != options.Length)
                    throw Inconsistent();
                var selected = options.SingleOrDefault(o => o.Code == code) ?? throw Inconsistent();
                rows.Add(new(order, id, Text(question, "text"), code, selected.Label, Array.AsReadOnly(options)));
            }
            if (byId.Count != 0) throw Inconsistent();
            return new(caseCode, questionnaire.QuestionnaireCode, title, version.VersionNumber, task.RespondentRole,
                task.AssignmentRound, response.RespondentName, response.FilledOn, Utc(response.SubmittedAtUtc),
                response.ResponseId, Array.AsReadOnly(rows.OrderBy(q => q.Order).ToArray()), response.Observation)
            {
                Instructions = OptionalText(root, "instructions"),
                AuthorizedChildName = string.IsNullOrWhiteSpace(authorizedChildName) ? null : authorizedChildName,
                Sections = formsV2 ? ReadFormsV2Sections(root, questions, ids) : ReadSections(root, ids)
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or
            FormatException or OverflowException or ArgumentException)
        {
            throw Inconsistent();
        }
    }

    private static string? OptionalText(JsonElement value, string property) =>
        !value.TryGetProperty(property, out var text) || text.ValueKind == JsonValueKind.Null ? null : text.GetString();

    private static IReadOnlyList<QuestionnaireExportSection> ReadFormsV2Sections(JsonElement root,
        JsonElement[] questions, HashSet<string> ids)
    {
        if (!questions.Any(q => q.TryGetProperty("section", out _))) return ReadSections(root, ids);
        // Main's form-fields renderer starts a header whenever the per-question section changes.
        // Preserve contiguous runs; do not guess mixed missing sections or competing root metadata.
        if (root.TryGetProperty("sections", out _) || root.TryGetProperty("groups", out _) ||
            questions.Any(q => !q.TryGetProperty("section", out var section) || section.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(section.GetString()))) throw Unsupported();
        var result = new List<QuestionnaireExportSection>();
        for (var i = 0; i < questions.Length;)
        {
            var title = Text(questions[i], "section");
            var questionIds = new List<string>();
            do { questionIds.Add(Text(questions[i++], "questionId")); }
            while (i < questions.Length && Text(questions[i], "section") == title);
            result.Add(new(title, null, Array.AsReadOnly(questionIds.ToArray())));
        }
        return Array.AsReadOnly(result.ToArray());
    }

    private static IReadOnlyList<QuestionnaireExportSection> ReadSections(JsonElement root, HashSet<string> ids)
    {
        // Export metadata adapter only; no changes to the questionnaire core contract.
        // Never guess the meaning of legacy index-based groups.
        if (root.TryGetProperty("groups", out _))
            throw Error("QUESTIONNAIRE_FORMAT_UNSUPPORTED", "問卷分區格式尚未確認，不能推測題目分區。");
        if (!root.TryGetProperty("sections", out var sections)) return Array.Empty<QuestionnaireExportSection>();
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        return Array.AsReadOnly(sections.EnumerateArray().Select(element =>
        {
            var section = Object(element);
            var questionIds = section.GetProperty("questionIds").EnumerateArray().Select(q => q.GetString()!).ToArray();
            if (questionIds.Length == 0 || questionIds.Any(id => id is null || !ids.Contains(id) || !assigned.Add(id))) throw Inconsistent();
            return new QuestionnaireExportSection(Text(section, "title"), OptionalText(section, "instructions"), Array.AsReadOnly(questionIds));
        }).ToArray());
    }

    private static JsonElement Object(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            value.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != value.EnumerateObject().Count())
            throw Inconsistent();
        return value;
    }

    private static string Text(JsonElement value, string property)
    {
        var text = value.GetProperty(property).GetString();
        return !string.IsNullOrEmpty(text) ? text : throw Inconsistent();
    }

    // MySQL DATETIME values may be Unspecified even though the storage contract is UTC.
    private static DateTime Utc(DateTime value) => value == default || value.Kind == DateTimeKind.Local
        ? throw Inconsistent() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    private static QuestionnaireExportException Inconsistent() => Error("RESPONSE_DATA_INCONSISTENT", "問卷版本、任務或原始答案資料不一致。");
    private static QuestionnaireExportException Unsupported() => Error("QUESTIONNAIRE_FORMAT_UNSUPPORTED", "此問卷格式尚未支援匯出。");
    private static QuestionnaireExportException Error(string code, string message) => new(code, message);
}
