using System.Globalization;
using System.Text.Json;
using EarlyInterventionCare.Api.DTOs.Questionnaires;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

// Opt-in snapshot protocol. Legacy scale snapshots keep their original validator.
public static class StructuredFormValidator
{
    private static readonly HashSet<string> Types = ["singleChoice", "multiChoice", "text", "textarea", "date", "number"];
    public static bool Supports(JsonElement root) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var s) && s.ValueKind == JsonValueKind.String && s.GetString() == "forms-v2";
    public static QuestionnaireAnswer[] Validate(JsonElement root, QuestionnaireAnswer?[]? input, bool complete)
    {
        var questions = root.GetProperty("questions").EnumerateArray().ToArray();
        if (questions.Length is 0 or > 300) throw BadDefinition();
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var q in questions)
        {
            var id = q.GetProperty("questionId").GetString()!;
            var type = q.GetProperty("type").GetString()!;
            if (string.IsNullOrWhiteSpace(id) || !Types.Contains(type) || !map.TryAdd(id, q) ||
                q.GetProperty("required").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw BadDefinition();
            if (q.TryGetProperty("enableWhen", out var when) &&
                (!map.TryGetValue(when.GetProperty("questionId").GetString()!, out var previous) ||
                 previous.GetProperty("questionId").GetString() == id || previous.GetProperty("type").GetString() != "singleChoice")) throw BadDefinition();
            if (type.EndsWith("Choice", StringComparison.Ordinal))
            {
                var opts = q.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString()!).ToArray();
                if (opts.Length == 0 || opts.Any(string.IsNullOrWhiteSpace) || opts.Distinct(StringComparer.Ordinal).Count() != opts.Length) throw BadDefinition();
            }
        }
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in input ?? [])
            if (a?.QuestionId is null || a.OptionValue is null || !map.ContainsKey(a.QuestionId) || !answers.TryAdd(a.QuestionId, a.OptionValue)) throw BadAnswers();
        var normalized = new List<QuestionnaireAnswer>();
        foreach (var q in questions)
        {
            var id = q.GetProperty("questionId").GetString()!;
            var enabled = Enabled(q, answers);
            if (!answers.TryGetValue(id, out var value))
            {
                if (complete && enabled && q.GetProperty("required").GetBoolean()) throw BadAnswers();
                continue;
            }
            if (!enabled || value.Length > 4000) throw BadAnswers();
            var type = q.GetProperty("type").GetString();
            switch (type)
            {
                case "singleChoice":
                    if (!Options(q).Contains(value, StringComparer.Ordinal)) throw BadAnswers();
                    break;
                case "multiChoice":
                    string[] selected;
                    try { selected = JsonSerializer.Deserialize<string[]>(value) ?? throw BadAnswers(); }
                    catch (JsonException) { throw BadAnswers(); }
                    if (selected.Length == 0 || selected.Distinct(StringComparer.Ordinal).Count() != selected.Length ||
                        selected.Any(x => x is null || !Options(q).Contains(x, StringComparer.Ordinal))) throw BadAnswers();
                    value = JsonSerializer.Serialize(Options(q).Where(x => selected.Contains(x, StringComparer.Ordinal)).ToArray());
                    break;
                case "date":
                    if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw BadAnswers();
                    break;
                case "number":
                    if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ||
                        n < q.GetProperty("min").GetDecimal() || n > q.GetProperty("max").GetDecimal()) throw BadAnswers();
                    break;
                default:
                    if (string.IsNullOrWhiteSpace(value) || value.Length > q.GetProperty("maxLength").GetInt32() ||
                        value.Any(c => char.IsControl(c) && !(type == "textarea" && c is '\n' or '\r' or '\t'))) throw BadAnswers();
                    break;
            }
            normalized.Add(new(id, value));
        }
        return normalized.OrderBy(x => x.QuestionId, StringComparer.Ordinal).ToArray();
    }
    private static string[] Options(JsonElement q) => q.GetProperty("options").EnumerateArray().Select(x => x.GetProperty("value").GetString()!).ToArray();
    private static bool Enabled(JsonElement q, Dictionary<string, string> answers)
    {
        if (!q.TryGetProperty("enableWhen", out var when)) return true;
        if (!answers.TryGetValue(when.GetProperty("questionId").GetString()!, out var value)) return false;
        return when.TryGetProperty("values", out var values) ? values.EnumerateArray().Any(v => v.GetString() == value) : when.GetProperty("value").GetString() == value;
    }
    private static InvalidOperationException BadDefinition() => new("Structured questionnaire definition is invalid.");
    private static QuestionnaireWorkflowException BadAnswers() => new("INVALID_ANSWERS", "請確認表單的必填欄位、選項、日期及數值。");
}
