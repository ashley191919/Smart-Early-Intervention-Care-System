using System.Text.Json;
using System.Text.Json.Nodes;
using EarlyInterventionCare.Api.Services.Exports;

static class ExcelExportFormsV2Checks
{
    // Synthetic fixtures transcribe the forms-v2 wire shape observed at origin/main f7c563a.
    // No copy of main's validator, production JSON, DB or answer semantics is introduced.
    public static void Run(Action<bool, string> check)
    {
        static QuestionnaireExportSource Form(JsonArray? questions = null, object? answers = null)
        {
            var data = ExportFixture.Create();
            data.Version.DefinitionSnapshot = new JsonObject
            {
                ["schemaVersion"] = "forms-v2", ["title"] = "合成 forms-v2", ["respondentRole"] = "TEACHER",
                ["questions"] = questions ?? new JsonArray(Choice("Q-B"), Choice("Q-A"))
            }.ToJsonString();
            data.Response!.AnswersJson = JsonSerializer.Serialize(answers ?? new[]
                { new { questionId = "Q-A", optionValue = "02" }, new { questionId = "Q-B", optionValue = "01" } });
            return data;
        }
        void Error(QuestionnaireExportSource data, string code)
        {
            try { ExportFixture.Map(data); }
            catch (QuestionnaireExportException ex) { check(ex.Code == code, "forms-v2 " + code); return; }
            throw new Exception("Expected " + code);
        }
        var complete = Form(); var before = JsonSerializer.Serialize(complete);
        var doc = ExportFixture.Map(complete);
        check(doc.Questions.Select(q => q.QuestionId).SequenceEqual(new[] { "Q-B", "Q-A" }), "forms-v2 array order agrees with original declared order");
        check(doc.Questions.Select(q => q.Order).SequenceEqual(new[] { 1, 2 }), "forms-v2 original display numbers retained");
        check(doc.Questions[0].AnswerCode == "01" && doc.Questions[0].AnswerText == "否" && doc.Questions[1].AnswerCode == "02", "forms-v2 answers mapped by questionId");
        check(JsonSerializer.Serialize(complete) == before, "forms-v2 source unchanged");
        var optional = Choice("Q-A"); optional["required"] = false;
        check(ExportFixture.Map(Form(new JsonArray(optional), new[] { new { questionId = "Q-A", optionValue = "02" } })).Questions.Count == 1, "answered optional singleChoice supported");
        optional = Choice("Q-A"); optional["required"] = false;
        Error(Form(new JsonArray(optional), Array.Empty<object>()), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        Error(Form(new JsonArray(Choice("Q-A")), Array.Empty<object>()), "RESPONSE_DATA_INCONSISTENT");

        foreach (var type in new[] { "multiChoice", "text", "textarea", "date", "number" })
        {
            var question = Choice("Q-A"); question["type"] = type;
            if (type is "text" or "textarea") { question.Remove("options"); question["maxLength"] = 100; }
            if (type == "date") question.Remove("options");
            if (type == "number") { question.Remove("options"); question["min"] = 0; question["max"] = 10; }
            var value = type switch { "multiChoice" => "[\"01\",\"02\"]", "date" => "2026-12-01", "number" => "1.25", _ => "原始文字" };
            Error(Form(new JsonArray(question), new[] { new { questionId = "Q-A", optionValue = value } }), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        }
        foreach (var useValues in new[] { false, true })
        {
            var conditional = Choice("Q-A");
            conditional["enableWhen"] = useValues
                ? new JsonObject { ["questionId"] = "Q-B", ["values"] = new JsonArray("01", "02") }
                : new JsonObject { ["questionId"] = "Q-B", ["value"] = "01" };
            Error(Form(new JsonArray(Choice("Q-B"), conditional)), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        }
        var unknown = Form();
        unknown.Version.DefinitionSnapshot = unknown.Version.DefinitionSnapshot.Replace("forms-v2", "forms-v3");
        Error(unknown, "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        var noOrder = Choice("Q-A"); noOrder.Remove("order");
        Error(Form(new JsonArray(noOrder), new[] { new { questionId = "Q-A", optionValue = "02" } }), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        Error(Form(new JsonArray(Choice("Q-A"), Choice("Q-B"))), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        var section = Choice("Q-A"); section["section"] = "原始分區";
        var sectionDoc = ExportFixture.Map(Form(new JsonArray(section), new[] { new { questionId = "Q-A", optionValue = "02" } }));
        check(sectionDoc.Sections.Single().Title == "原始分區" && sectionDoc.Sections.Single().QuestionIds.Single() == "Q-A", "forms-v2 per-question section preserved");
        var first = Choice("Q-B"); first["section"] = "第一區";
        var second = Choice("Q-A"); second["section"] = "第二區";
        var grouped = ExportFixture.Map(Form(new JsonArray(first, second)));
        check(grouped.Sections.Select(s => s.Title).SequenceEqual(new[] { "第一區", "第二區" }), "forms-v2 section runs preserve array order");
        var missingSection = Choice("Q-A");
        first = Choice("Q-B"); first["section"] = "第一區";
        Error(Form(new JsonArray(first, missingSection)), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
        var badAnswer = Form(answers: new[] { new { questionId = "Q-A", optionValue = "unknown" }, new { questionId = "Q-B", optionValue = "01" } });
        Error(badAnswer, "RESPONSE_DATA_INCONSISTENT");
        var duplicate = Form(answers: new[] { new { questionId = "Q-A", optionValue = "01" }, new { questionId = "Q-A", optionValue = "02" } });
        Error(duplicate, "RESPONSE_DATA_INCONSISTENT");
        var legacy = ExportFixture.Map(ExportFixture.Create());
        check(legacy.Questions.Select(q => q.QuestionId).SequenceEqual(new[] { "Q-A", "Q-B" }), "legacy explicit order retained");
    }

    private static JsonObject Choice(string id) => new()
    {
        ["questionId"] = id, ["order"] = id == "Q-B" ? 1 : 2,
        ["text"] = "原始題目 " + id, ["type"] = "singleChoice", ["required"] = true,
        ["options"] = new JsonArray(new JsonObject { ["value"] = "01", ["label"] = "否" },
            new JsonObject { ["value"] = "02", ["label"] = "是" })
    };
}
