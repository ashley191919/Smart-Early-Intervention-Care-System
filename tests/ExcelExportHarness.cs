using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Exports;
using EarlyInterventionCare.Api.Services.Exports;

// Offline only: no host, secrets, sockets, DbContext, clinical scoring or real patient data.
var checks = 0;
void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
void Error(Action action, string code)
{
    try { action(); }
    catch (QuestionnaireExportException exception) { Check(exception.Code == code, $"Expected {code}, got {exception.Code}"); return; }
    throw new Exception("Expected " + code);
}
var mapper = new QuestionnaireExportMapper();
IExcelExportService exporter = new ExcelExportService();
QuestionnaireExportDocument Map(Fixture f, string? name = null) => mapper.Map(f.Task.CaseId, f.CaseCode, f.Questionnaire, f.Version, f.Task, f.Response, name);
XLWorkbook Read(QuestionnaireExcelFile file) => new(new MemoryStream(file.Content, writable: false));
IXLWorksheet Result(XLWorkbook book) => book.Worksheet("問卷填答結果");
int PaperColumns(IXLWorksheet sheet) => sheet.PageSetup.PrintAreas.Single().RangeAddress.LastAddress.ColumnNumber;
int QuestionRow(IXLWorksheet sheet, QuestionnaireExportQuestion q) => sheet.Column(PaperColumns(sheet) + 1).CellsUsed()
    .Single(c => c.GetString() == q.QuestionId && sheet.Cell(c.Address.RowNumber, PaperColumns(sheet) + 2).GetString() == q.AnswerCode).Address.RowNumber;
int ObservationHeading(IXLWorksheet sheet) => sheet.Column(1).CellsUsed().Last(c => c.GetString() == "補充觀察").Address.RowNumber;
IEnumerable<IXLCell> ObservationCells(XLWorkbook book)
{
    var sheet = Result(book);
    return Enumerable.Range(ObservationHeading(sheet) + 1, sheet.PageSetup.PrintAreas.Single().RangeAddress.LastAddress.RowNumber - ObservationHeading(sheet))
        .Select(row => sheet.Cell(row, 1));
}
string Observation(XLWorkbook book) => string.Concat(ObservationCells(book).Select(c => c.GetString()));

string[] payloads = ["=1+1", "+SUM(1,2)", "-1+2", "@SUM(1,2)", "  =1+1", "\t=1+1", "\n=1+1",
    "'原始單引號", "00123", "https://example.invalid/", "繁體中文\r\n第二行\n第三行", "'", "''=1", "_x000D_", "😀",
    "\r=1+1", "_x000D_\r\n_x005F_\n結尾  "];
foreach (var payload in payloads)
{
    var f = Fixture.Create("PARENT", 2);
    f.CaseCode = payload; f.Response.RespondentName = payload; f.Response.Observation = payload;
    f.SetDefinition([Fixture.Question(payload, 7, payload, [new { value = payload, label = payload, score = 999 }])], payload);
    f.SetAnswers([new { questionId = payload, optionValue = payload }]);
    var document = Map(f, payload) with { Instructions = payload };
    var file = exporter.Export(document);
    using var book = Read(file);
    var sheet = Result(book); var row = QuestionRow(sheet, document.Questions.Single()); var cols = PaperColumns(sheet);
    foreach (var cell in new[] { sheet.Cell("A1"), sheet.Cell(row, 2), sheet.Cell(row - 1, 3),
        sheet.Cell(row, cols + 1), sheet.Cell(row, cols + 2) }.Concat(ObservationCells(book)))
        Check(cell.DataType == XLDataType.Text && cell.GetString() == payload && !cell.HasFormula && cell.Style.IncludeQuotePrefix,
            "Literal text/prefix round-trip: " + JsonSerializer.Serialize(payload));
    Check(sheet.CellsUsed().Where(c => c.GetString() == payload).Count() >= 9, "Identity, instructions and literal source text preserved");
    Check(sheet.Cell(row, 3).GetString() == "☑", "Selected option is an editable literal marker");
    Check(!file.FileName.Any(c => Path.GetInvalidFileNameChars().Contains(c)), "Portable filename");
    InspectPackage(file.Content);
}

var parent = Fixture.Create("PARENT", 1);
var teacher = Fixture.UniformTeacher();
var mixed = Fixture.Create("TEACHER", 3);
mixed.CaseCode = "CASE-SYNTHETIC-003";
var samples = new[] { (parent, Map(parent, "虛構幼兒甲")), (teacher, Map(teacher, "虛構幼兒乙")), (mixed, Map(mixed)) };
var parentDocument = samples[0].Item2;
var teacherDocument = samples[1].Item2;
foreach (var (f, document) in samples)
{
    var before = JsonSerializer.Serialize(f);
    var file = exporter.Export(document);
    Check(before == JsonSerializer.Serialize(f), "Export never changes original entities");
    using var book = Read(file);
    VerifySourceResults(book, f, document);
    var sheet = Result(book); var cols = PaperColumns(sheet);
    Check(sheet.Cell("A1").Style.Alignment.Horizontal == XLAlignmentHorizontalValues.Center && sheet.Cell("A1").Style.Font.Bold, "Centered bold title");
    Check(sheet.SheetView.SplitRow == 1 && sheet.SheetView.SplitColumn == 0, "Only title frozen");
    Check(sheet.PageSetup.PaperSize == XLPaperSize.A4Paper && sheet.PageSetup.PagesWide == 1 && sheet.PageSetup.PagesTall == 0, "A4 one page wide, unlimited page height");
    Check(sheet.PageSetup.PrintAreas.Single().RangeAddress.LastAddress.ColumnNumber == cols && sheet.LastColumnUsed()!.ColumnNumber() > cols,
        "Raw source mapping stays in same worksheet outside paper print area");
    Check(!book.IsProtected && !sheet.Protection.IsProtected, "Editable workbook and worksheet");
    Check(sheet.CellsUsed().All(c => !c.HasFormula && !c.HasHyperlink && c.Style.Alignment.WrapText), "No formulas/hyperlinks; wrapped text");
    Check(!sheet.CellsUsed().Any(c => c.GetString() == "總分" || c.GetString() == "分量表"), "No invented scoring");
    Check(document.AuthorizedChildName is null
        ? !sheet.CellsUsed().Any(c => c.GetString() == "兒童姓名")
        : sheet.CellsUsed().Any(c => c.GetString() == document.AuthorizedChildName), "Only caller-authorized child name displayed");
    InspectPackage(file.Content);
    var q = document.Questions[0]; var row = QuestionRow(sheet, q);
    var mark = sheet.CellsUsed().First(c => c.Address.RowNumber >= row && c.GetString() == "☑");
    mark.Value = "☐";
    var markAddress = mark.Address.ToString()!;
    ObservationCells(book).First().Value = "醫護離線編輯後另存";
    using var edited = new MemoryStream(); book.SaveAs(edited); edited.Position = 0;
    using var reopened = new XLWorkbook(edited);
    Check(Result(reopened).Cell(markAddress).GetString() == "☐", "Checkbox marker can be edited, saved and reopened");
    Check(Observation(reopened).StartsWith("醫護離線編輯後另存"), "Observation can be edited and saved");
    using var original = Read(file);
    VerifySourceResults(original, f, document);
    Check(before == JsonSerializer.Serialize(f), "Offline workbook edits leave system source unchanged");
    Check(!file.FileName.Contains(f.Response.RespondentName) && file.FileName.StartsWith(f.CaseCode + "_"), "Filename uses case code, no person name");
}
Check(parentDocument.Questions.Count != teacherDocument.Questions.Count && parentDocument.VersionNumber != teacherDocument.VersionNumber, "Different counts and versions");
Check(parentDocument.Questions[0].QuestionId == "Q-B" && parentDocument.Questions[0].Order == 2 && parentDocument.Questions[0].AnswerCode == "01", "Snapshot order, not answer storage index");
void Bad(Action<Fixture> mutate, string code = "RESPONSE_DATA_INCONSISTENT")
{
    var fixture = Fixture.Create("PARENT", 1);
    mutate(fixture);
    Error(() => Map(fixture), code);
}
Bad(f => f.Task.TaskStatus = "PENDING", "TASK_NOT_SUBMITTED");
Bad(f => f.Task.TaskStatus = "IN_PROGRESS", "TASK_NOT_SUBMITTED");
Bad(f => f.Task.TaskStatus = "CANCELLED", "TASK_NOT_SUBMITTED");
Bad(f => f.Response.QuestionnaireVersionId = Guid.NewGuid());
Bad(f => f.Response.TaskId = Guid.NewGuid());
Bad(f => f.Task.CaseId = Guid.Empty);
Bad(f => f.Version.QuestionnaireId = Guid.NewGuid());
Bad(f => f.Version.RespondentRole = "TEACHER");
Bad(f => f.Version.VersionStatus = "DRAFT");
Bad(f => f.Task.SubmittedAtUtc = null);
Bad(f => f.Response.SubmittedAtUtc = f.Response.SubmittedAtUtc.AddSeconds(1));
Bad(f => f.Response.SubmittedAtUtc = default);
Bad(f => f.Task.CancelledAtUtc = DateTime.UtcNow);
Bad(f => f.Task.AssignmentRound = 0);
Bad(f => f.Response.AnswersJson = "[");
Bad(f => f.Version.DefinitionSnapshot = "null");
Bad(f => f.SetAnswers([new { questionId = "unknown", optionValue = "01" }]));
Bad(f => f.SetAnswers([new { questionId = "Q-A", optionValue = "x" }, new { questionId = "Q-B", optionValue = "01" }]));
Bad(f => f.SetAnswers([new { questionId = "Q-A", optionValue = "01" }, new { questionId = "Q-A", optionValue = "01" }]));
Bad(f => f.SetAnswers([new { questionId = "Q-A", optionValue = "01" }]));
Bad(f => f.Response.AnswersJson = "[{\"questionId\":\"Q-A\",\"questionId\":\"Q-B\",\"optionValue\":\"01\"}]");
Bad(f => f.SetDefinition([Fixture.Question("Q-A", 1, "題一", Fixture.Options(2)), Fixture.Question("Q-A", 2, "題二", Fixture.Options(2))]));
Bad(f => f.SetDefinition([Fixture.Question("Q-A", 1, "題一", Fixture.Options(2)), Fixture.Question("Q-B", 1, "題二", Fixture.Options(2))]));
Bad(f => f.SetDefinition([Fixture.Question("Q-A", 1, "題一", [new { value = "01", label = "甲" }, new { value = "01", label = "乙" }])]));
foreach (var type in new[] { "text", "multipleChoice", "number", "matrix" })
    Bad(f => f.SetDefinition([Fixture.Question("Q-A", 1, "不支援", Fixture.Options(2), type)]), "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
var retired = Fixture.Create("TEACHER", 5);
retired.Version.VersionStatus = "RETIRED";
Check(Map(retired).AssignmentRound == 5, "Historical retired version remains exportable");
var unspecified = Fixture.Create("PARENT", 1);
unspecified.Task.SubmittedAtUtc = DateTime.SpecifyKind(unspecified.Task.SubmittedAtUtc!.Value, DateTimeKind.Unspecified);
unspecified.Response.SubmittedAtUtc = DateTime.SpecifyKind(unspecified.Response.SubmittedAtUtc, DateTimeKind.Unspecified);
Check(Map(unspecified).SubmittedAtUtc.Kind == DateTimeKind.Utc, "DB UTC contract accepts Unspecified");
Error(() => exporter.Export(parentDocument with { Observation = new string('中', 32768) }), "EXPORT_TEXT_TOO_LONG");
Error(() => exporter.Export(parentDocument with { Observation = "invalid\u0001" }), "EXPORT_TEXT_INVALID");
Error(() => exporter.Export(parentDocument with { Questions = [] }), "EXPORT_DOCUMENT_INVALID");

var maxText = new string('中', 32767);
foreach (var text in new[] { maxText, "'" + new string('中', 32766), new string('中', 32765) + "\r\n" })
    using (var book = Read(exporter.Export(parentDocument with { Observation = text })))
    {
        Check(Observation(book) == text, "Long observation including newline and apostrophe is not truncated");
        Check(ObservationCells(book).All(c => c.Worksheet.Row(c.Address.RowNumber).Height <= 409), "Long observations split into readable rows");
    }
foreach (var blank in new string?[] { null, "", " \t\r\n" })
{
    var f = Fixture.Create("PARENT", 1); f.Response.Observation = blank;
    var doc = Map(f);
    using var book = Read(exporter.Export(doc));
    Check(Observation(book) == "未填寫", "Blank observation keeps explicit section/marker");
    Check(doc.Observation == blank && f.Response.Observation == blank, "Blank marker never changes raw source");
}
var longDocument = parentDocument with { Questions = Enumerable.Range(1, 60).Select(i => parentDocument.Questions[0] with { Order = i * 2, QuestionId = "LONG-" + i }).ToArray() };
using (var book = Read(exporter.Export(longDocument)))
{
    var sheet = Result(book);
    Check(QuestionRow(sheet, longDocument.Questions.Last()) > QuestionRow(sheet, longDocument.Questions.First()) && Observation(book) == longDocument.Observation, "Long questionnaire remains complete");
    Check(sheet.PageSetup.PagesTall == 0 && sheet.PageSetup.FirstRowToRepeatAtTop > 1, "Uniform scale repeats correct option header across pages");
}
var longQuestion = parentDocument.Questions[0] with { Text = string.Concat(Enumerable.Repeat("這是完整的長題目，請依據實際觀察選擇。\r\n", 80)), Options = [new("01", new string('中', 1500)), new("02", "第二個完整選項")], AnswerCode = "02", AnswerText = "第二個完整選項" };
using (var book = Read(exporter.Export(parentDocument with { Questions = [longQuestion] })))
    VerifyQuestion(Result(book), longQuestion);
var manyOptions = Enumerable.Range(1, 9).Select(i => new QuestionnaireExportOption(i.ToString("00"), "不同選項 " + i)).ToArray();
var manyQuestion = parentDocument.Questions[0] with { Options = manyOptions, AnswerCode = "09", AnswerText = manyOptions.Last().Label };
using (var book = Read(exporter.Export(parentDocument with { Questions = [manyQuestion] })))
    VerifyQuestion(Result(book), manyQuestion);
var oddLabels = new[] { new QuestionnaireExportOption("x", "同名選項"), new QuestionnaireExportOption("y", "同名選項") };
using (var book = Read(exporter.Export(parentDocument with { Questions = [parentDocument.Questions[0] with { Options = oddLabels, AnswerCode = "y", AnswerText = "同名選項" }] })))
    VerifyQuestion(Result(book), parentDocument.Questions[0] with { Options = oddLabels, AnswerCode = "y", AnswerText = "同名選項" });
Bad(f => f.Version.DefinitionSnapshot = f.Version.DefinitionSnapshot[..^1] + ",\"groups\":{\"0\":\"未知分區契約\"}}", "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
var sectionFixture = Fixture.Create("PARENT", 1);
var sourceRoot = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sectionFixture.Version.DefinitionSnapshot)!;
sourceRoot["sections"] = JsonSerializer.SerializeToElement(new[] { new { title = "原始分區甲", instructions = "分區原始說明\r\n第二行", questionIds = new[] { "Q-B" } } });
sectionFixture.Version.DefinitionSnapshot = JsonSerializer.Serialize(sourceRoot);
var sectionDocument = Map(sectionFixture);
using (var book = Read(exporter.Export(sectionDocument)))
{
    VerifySourceResults(book, sectionFixture, sectionDocument);
    Check(Result(book).CellsUsed().Any(c => c.GetString() == "原始分區甲") && Result(book).CellsUsed().Any(c => c.GetString() == "分區原始說明\r\n第二行"), "Existing explicit section metadata retained");
}
var invalidSection = parentDocument with { Sections = [new("錯誤範圍", null, ["no-such-question"])] };
Error(() => exporter.Export(invalidSection), "EXPORT_DOCUMENT_INVALID");
Error(() => exporter.Export(teacherDocument with { Sections = [new("不連續題目", null, ["SCALE-1", "SCALE-3"])] }), "EXPORT_DOCUMENT_INVALID");
var disclosureFixture = Fixture.Create("PARENT", 1);
var disclosureRoot = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(disclosureFixture.Version.DefinitionSnapshot)!;
disclosureRoot["childName"] = JsonSerializer.SerializeToElement("不得從快照自動揭露");
disclosureFixture.Version.DefinitionSnapshot = JsonSerializer.Serialize(disclosureRoot);
Check(Map(disclosureFixture).AuthorizedChildName is null, "No child name inferred from untrusted snapshot");
using (var book = Read(exporter.Export(Map(disclosureFixture))))
    Check(!Result(book).CellsUsed().Any(c => c.GetString() == "不得從快照自動揭露"), "Only caller-authorized identity is exported");

if (args.Length != 0)
{
    if (args.Length != 2 || args[0] != "--samples") throw new ArgumentException("Usage: --samples <absolute-external-directory>");
    var output = Path.GetFullPath(args[1]);
    var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
    if (!Path.IsPathFullyQualified(args[1]) || output.Equals(repo, StringComparison.OrdinalIgnoreCase) || output.StartsWith(repo.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("External sample directory required.");
    Directory.CreateDirectory(output);
    foreach (var (f, doc) in samples)
    {
        var file = exporter.Export(doc); var path = Path.Combine(output, file.FileName);
        using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) destination.Write(file.Content);
        using var saved = new XLWorkbook(path);
        VerifySourceResults(saved, f, doc); InspectPackage(File.ReadAllBytes(path));
        Console.WriteLine("Sample: " + path);
        Console.WriteLine($"Reopened: one sheet, {doc.Questions.Count} complete questions/options, correct editable markers and nonempty observation.");
    }
}
Console.WriteLine($"ExcelExportHarness PASS: {checks} checks. No database or HTTP host used.");

void VerifySourceResults(XLWorkbook book, Fixture f, QuestionnaireExportDocument doc)
{
    using var snapshot = JsonDocument.Parse(f.Version.DefinitionSnapshot);
    using var raw = JsonDocument.Parse(f.Response.AnswersJson);
    var questions = snapshot.RootElement.GetProperty("questions").EnumerateArray().OrderBy(q => q.GetProperty("order").GetInt32()).ToArray();
    var answers = raw.RootElement.EnumerateArray().ToDictionary(a => a.GetProperty("questionId").GetString()!, a => a.GetProperty("optionValue").GetString()!);
    var sheet = Result(book);
    Check(book.Worksheets.Count == 1 && doc.Questions.Count == questions.Length, "One sheet; every original question present");
    for (var i = 0; i < questions.Length; i++)
    {
        var source = questions[i]; var id = source.GetProperty("questionId").GetString()!;
        var expected = source.GetProperty("options").EnumerateArray().Select(o => new QuestionnaireExportOption(o.GetProperty("value").GetString()!, o.GetProperty("label").GetString()!)).ToArray();
        var q = doc.Questions[i];
        Check(q.QuestionId == id && q.Text == source.GetProperty("text").GetString() && q.AnswerCode == answers[id] && q.Options.SequenceEqual(expected) && q.AnswerText == expected.Single(o => o.Code == answers[id]).Label, "Mapper independently matches original definition and answers");
        VerifyQuestion(sheet, q);
    }
    Check(Observation(book) == f.Response.Observation && doc.Observation == f.Response.Observation && !string.IsNullOrWhiteSpace(doc.Observation), "Full nonempty observation and line endings preserved");
    if (!string.IsNullOrEmpty(doc.Instructions)) Check(sheet.CellsUsed().Any(c => c.GetString() == doc.Instructions), "Original instructions retained");
    Check(sheet.PageSetup.PrintAreas.Single().RangeAddress.LastAddress.RowNumber >= ObservationHeading(sheet) + 1, "Observation included in print range");
}

void VerifyQuestion(IXLWorksheet sheet, QuestionnaireExportQuestion q)
{
    var row = QuestionRow(sheet, q); var cols = PaperColumns(sheet);
    Check(sheet.Cell(row, 1).GetString() == q.Order.ToString(CultureInfo.InvariantCulture), "Original question order retained");
    Check(sheet.Cell(row, cols + 1).GetString() == q.QuestionId && sheet.Cell(row, cols + 2).GetString() == q.AnswerCode &&
        sheet.Cell(row, cols + 3).GetString() == JsonSerializer.Serialize(q.Options.Select(o => o.Code)), "Original ID, answer and option code mapping preserved");
    if (!sheet.Cell(row, 2).IsMerged())
    {
        Check(sheet.Cell(row, 2).GetString() == q.Text, "Full original question text");
        var header = Enumerable.Range(1, row - 1).Last(r => sheet.Cell(r, 1).GetString() == "題號" && sheet.Cell(r, 2).GetString() == "評估項目");
        for (var i = 0; i < q.Options.Count; i++)
        {
            Check(sheet.Cell(header, i + 3).GetString() == q.Options[i].Label, "Correct per-group option label");
            VerifyMark(sheet.Cell(row, i + 3), q.Options[i].Code == q.AnswerCode);
        }
        Check(sheet.Row(row).Height <= 409 && !sheet.Row(row).IsHidden, "Readable visible matrix row");
    }
    else
    {
        var cursor = row; var originalText = "";
        while (originalText.Length < q.Text.Length) originalText += sheet.Cell(cursor++, 2).GetString();
        Check(originalText == q.Text, "Long original question text reconstructed exactly");
        foreach (var option in q.Options)
        {
            VerifyMark(sheet.Cell(cursor, 1), option.Code == q.AnswerCode);
            var label = "";
            while (label.Length < option.Label.Length) label += sheet.Cell(cursor++, 2).GetString();
            Check(label == option.Label, "Complete per-question option label retained across display rows");
        }
    }
}
void VerifyMark(IXLCell cell, bool selected)
{
    Check(cell.GetString() == (selected ? "☑" : "☐") && cell.DataType == XLDataType.Text && !cell.HasFormula, "Correct editable selected/unselected marker");
    Check(cell.Style.Alignment.Horizontal == XLAlignmentHorizontalValues.Center, "Centered option marker");
}
void InspectPackage(byte[] bytes)
{
    using (var package = SpreadsheetDocument.Open(new MemoryStream(bytes), false)) Check(!new OpenXmlValidator().Validate(package).Any(), "Valid OpenXML package");
    using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
    XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    Check(!zip.Entries.Any(e => e.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("externalLinks", StringComparison.OrdinalIgnoreCase)), "No macros or external links");
    foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")))
    {
        using var stream = entry.Open(); var xml = XDocument.Load(stream);
        Check(!xml.Descendants(ns + "f").Any(), "No formula XML");
        Check(!xml.Descendants().Attributes("TargetMode").Any(a => a.Value == "External"), "No external relationships");
        Check(!xml.Descendants(ns + "sheetProtection").Any() && !xml.Descendants(ns + "workbookProtection").Any(), "No protection XML");
        Check(!xml.Descendants().Any(e => e.Value.Contains("SENSITIVE-GRANT") || e.Value.Contains("SENSITIVE-HASH")), "No secret fields");
    }
}
sealed class Fixture
{
    public string CaseCode { get; set; } = "CASE-SYNTHETIC-001";
    public Questionnaire Questionnaire { get; set; } = new();
    public QuestionnaireVersion Version { get; set; } = new();
    public QuestionnaireTask Task { get; set; } = new();
    public QuestionnaireResponse Response { get; set; } = new();
    public static object[] Options(int count) => Enumerable.Range(1, count)
        .Select(i => (object)new { value = i.ToString("00"), label = new[] { "未觀察到", "偶爾出現", "經常出現", "持續出現" }[i - 1] }).ToArray();
    public static object Question(string id, int order, string text, object[] options, string type = "singleChoice") =>
        new { questionId = id, order, text, type, required = true, options };
    public void SetDefinition(object[] questions, string title = "生活參與觀察表（虛構）") =>
        Version.DefinitionSnapshot = JsonSerializer.Serialize(new { title, instructions = "請依近期實際觀察勾選每題一個選項。\r\n此為虛構測試問卷。", respondentRole = Task.RespondentRole, questions });
    public void SetAnswers(object[] answers) => Response.AnswersJson = JsonSerializer.Serialize(answers);
    public static Fixture Create(string role, uint round)
    {
        var teacher = role == "TEACHER";
        var result = new Fixture { CaseCode = teacher ? "CASE-SYNTHETIC-002" : "CASE-SYNTHETIC-001" };
        result.Questionnaire = new() { QuestionnaireId = Guid.NewGuid(), QuestionnaireCode = teacher ? "CLASS_OBSERVATION" : "DAILY_PARTICIPATION", Title = "目前目錄名稱（不應取代舊快照）" };
        result.Version = new() { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = result.Questionnaire.QuestionnaireId,
            RespondentRole = role, VersionNumber = teacher ? "2.1.0" : "1.0.0", VersionStatus = "PUBLISHED", ScoringDefinition = null };
        var submitted = new DateTime(2026, 11, 26, 1, 2, 3, DateTimeKind.Utc);
        result.Task = new() { TaskId = Guid.NewGuid(), CaseId = Guid.NewGuid(), QuestionnaireId = result.Questionnaire.QuestionnaireId,
            QuestionnaireVersionId = result.Version.QuestionnaireVersionId, RespondentRole = role, AssignmentRound = round,
            TaskStatus = "SUBMITTED", SubmittedAtUtc = submitted };
        result.Response = new() { ResponseId = Guid.NewGuid(), TaskId = result.Task.TaskId, QuestionnaireVersionId = result.Version.QuestionnaireVersionId,
            RespondentName = teacher ? "虛構教師乙" : "虛構家長甲", FilledOn = new(2026, 11, 25), SubmittedAtUtc = submitted,
            Observation = teacher ? "團體活動時會主動邀請同伴。\n在轉換活動前提供提醒，可順利參與下一個活動。\n補充：此份資料完全虛構。" : "在家能主動收拾玩具。\n需要較多時間適應新的活動。\n補充：此份資料完全虛構。",
            PayloadHash = System.Text.Encoding.UTF8.GetBytes("SENSITIVE-HASH"), SubmittedByGrantId = teacher ? Guid.NewGuid() : null };
        object[] questions = [Question("Q-A", 8, "能否在活動結束後，依提示完成整理並回到原本的位置？", Options(teacher ? 4 : 2)),
            Question("Q-B", 2, "在熟悉情境中，是否能主動表達自己的需求？", Options(3))];
        object[] answers = [new { questionId = "Q-A", optionValue = teacher ? "04" : "02" }, new { questionId = "Q-B", optionValue = "01" }];
        if (teacher)
        {
            questions = [..questions, Question("Q-C", 5, "團體活動中，是否能輪流使用教具並與同伴合作？", Options(2))];
            answers = [..answers, new { questionId = "Q-C", optionValue = "02" }];
        }
        result.SetDefinition(questions, teacher ? "班級互動觀察表（虛構）" : "生活參與觀察表（虛構）");
        result.SetAnswers(answers);
        return result;
    }

    public static Fixture UniformTeacher()
    {
        var f = Create("TEACHER", 2);
        f.CaseCode = "CASE-SYNTHETIC-002";
        f.Questionnaire.QuestionnaireCode = "CLASS_SCALE";
        var options = new object[] { new { value = "0", label = "從不" }, new { value = "1", label = "偶爾" },
            new { value = "2", label = "經常" }, new { value = "3", label = "非常經常" } };
        f.SetDefinition(Enumerable.Range(1, 5).Reverse().Select(i => Question("SCALE-" + i, i,
            new[] { "能依序參與團體活動。", "會主動向同伴表達需求。", "在提醒後能等待輪流。", "願意嘗試新的課堂活動。", "活動結束後能整理教具。" }[i - 1], options)).ToArray(), "班級參與觀察量表（虛構）");
        f.SetAnswers(Enumerable.Range(1, 5).Reverse().Select(i => (object)new { questionId = "SCALE-" + i, optionValue = (i % 4).ToString(CultureInfo.InvariantCulture) }).ToArray());
        return f;
    }
}
