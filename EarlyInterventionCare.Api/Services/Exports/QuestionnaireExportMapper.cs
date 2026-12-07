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
            if (formsV2) return MapStructured(root, questions, answers.RootElement, caseCode, questionnaire,
                version, task, response, authorizedChildName);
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

    // Export-only interpretation of 1628974 StructuredFormValidator's stored string values.
    // Raw values remain untouched, including multiChoice JSON order and decimal spelling.
    private static QuestionnaireExportDocument MapStructured(JsonElement root, JsonElement[] questions,
        JsonElement answers, string caseCode, Questionnaire questionnaire, QuestionnaireVersion version,
        QuestionnaireTask task, QuestionnaireResponse response, string? childName)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in answers.EnumerateArray())
            if (!values.TryAdd(Text(Object(a), "questionId"), Text(a, "optionValue"))) throw Inconsistent();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var definitions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var rows = new List<QuestionnaireExportQuestion>();
        foreach (var element in questions)
        {
            var q = Object(element); var id = Text(q, "questionId"); var type = Text(q, "type");
            var required = q.GetProperty("required").GetBoolean();
            if (!ids.Add(id)) throw Inconsistent();
            if (!q.TryGetProperty("order", out var orderJson) || !orderJson.TryGetInt32(out var order) ||
                order < 1 || rows.Count > 0 && order <= rows[^1].Order) throw Unsupported();
            if (type is not ("singleChoice" or "multiChoice" or "text" or "textarea" or "date" or "number")) throw Unsupported();
            var enabled = true;
            if (q.TryGetProperty("enableWhen", out var when))
            {
                Object(when); var source = Text(when, "questionId");
                if (!definitions.TryGetValue(source, out var previous) || Text(previous, "type") != "singleChoice") throw Unsupported();
                var allowed = when.TryGetProperty("values", out var allowedJson)
                    ? allowedJson.EnumerateArray().Select(x => x.GetString() ?? throw Inconsistent()).ToArray()
                    : new[] { Text(when, "value") };
                if (allowed.Length == 0 || allowed.Any(x => !previous.GetProperty("options").EnumerateArray().Any(o => Text(o,"value") == x))) throw Inconsistent();
                enabled = values.TryGetValue(source, out var parentValue) && allowed.Contains(parentValue, StringComparer.Ordinal);
            }
            definitions.Add(id, q);
            var options = type.EndsWith("Choice", StringComparison.Ordinal)
                ? q.GetProperty("options").EnumerateArray().Select(o => new QuestionnaireExportOption(Text(Object(o),"value"),Text(o,"label"))).ToArray()
                : Array.Empty<QuestionnaireExportOption>();
            if (type.EndsWith("Choice", StringComparison.Ordinal) && (options.Length == 0 || options.Select(o=>o.Code).Distinct(StringComparer.Ordinal).Count()!=options.Length)) throw Inconsistent();
            var present = values.TryGetValue(id, out var raw);
            if (present && (!enabled || raw!.Length > 4000) || !present && enabled && required) throw Inconsistent();
            var selected = Array.Empty<string>(); var label = "";
            if (present)
            {
                switch (type)
                {
                    case "singleChoice":
                        label = options.SingleOrDefault(o=>o.Code==raw)?.Label ?? throw Inconsistent(); selected = [raw!]; break;
                    case "multiChoice":
                        var input = JsonSerializer.Deserialize<string[]>(raw!) ?? throw Inconsistent();
                        if (input.Length==0 || input.Distinct(StringComparer.Ordinal).Count()!=input.Length || input.Any(x=>!options.Any(o=>o.Code==x))) throw Inconsistent();
                        selected = options.Where(o=>input.Contains(o.Code,StringComparer.Ordinal)).Select(o=>o.Code).ToArray();
                        label = string.Join("\n",options.Where(o=>selected.Contains(o.Code,StringComparer.Ordinal)).Select(o=>o.Label)); break;
                    case "date":
                        if (!DateOnly.TryParseExact(raw,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _)) throw Inconsistent(); label=raw!; break;
                    case "number":
                        if (!decimal.TryParse(raw,System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var number) || number<q.GetProperty("min").GetDecimal() || number>q.GetProperty("max").GetDecimal()) throw Inconsistent(); label=raw!; break;
                    default:
                        if (string.IsNullOrWhiteSpace(raw) || raw.Length>q.GetProperty("maxLength").GetInt32() || raw.Any(c=>char.IsControl(c)&&!(type=="textarea"&&c is '\n' or '\r' or '\t'))) throw Inconsistent(); label=raw; break;
                }
            }
            rows.Add(new(order,id,Text(q,"text"),raw??"",label,Array.AsReadOnly(options))
            { Type=type, SelectedCodes=Array.AsReadOnly(selected), AnswerState=present?"ANSWERED":enabled?"UNANSWERED":"NOT_APPLICABLE" });
        }
        if (values.Keys.Any(id=>!ids.Contains(id))) throw Inconsistent();
        return new(caseCode,questionnaire.QuestionnaireCode,Text(root,"title"),version.VersionNumber,task.RespondentRole,
            task.AssignmentRound,response.RespondentName,response.FilledOn,Utc(response.SubmittedAtUtc),response.ResponseId,
            Array.AsReadOnly(rows.ToArray()),response.Observation)
        { Instructions=OptionalText(root,"instructions"),AuthorizedChildName=string.IsNullOrWhiteSpace(childName)?null:childName,
          Sections=ReadFormsV2Sections(root,questions,ids) };
    }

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
