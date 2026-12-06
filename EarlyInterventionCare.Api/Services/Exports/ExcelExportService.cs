using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;
using EarlyInterventionCare.Api.DTOs.Exports;

namespace EarlyInterventionCare.Api.Services.Exports;

/// <summary>Creates editable, formula-free XLSX files in memory. No IO, authorization, DB or scoring.</summary>
public sealed class ExcelExportService : IExcelExportService
{
    public QuestionnaireExcelFile Export(QuestionnaireExportDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Validate(document);
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("問卷填答結果");
        sheet.ShowGridLines = false;
        sheet.Style.Font.FontName = "Microsoft JhengHei";
        sheet.Style.Font.FontSize = 11;
        sheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        sheet.Style.Alignment.WrapText = true;
        var questions = document.Questions.OrderBy(q => q.Order).ToArray();
        // Six is a readability threshold, not an answer-count restriction. Larger sets use option rows.
        var optionColumns = Math.Max(2, questions.Where(Matrix).Select(q => q.Options.Count).DefaultIfEmpty(2).Max());
        var paperColumns = optionColumns + 2;
        sheet.Column(1).Width = 8;
        sheet.Column(2).Width = 50;
        for (var i = 3; i <= paperColumns; i++) sheet.Column(i).Width = 52.0 / optionColumns;
        for (var i = 1; i <= 3; i++) sheet.Column(paperColumns + i).Width = 26;
        var row = 1;
        Block(sheet, ref row, document.Title, paperColumns, heading: true, centered: true);
        row++;
        Block(sheet, ref row, "填答基本資訊", paperColumns, heading: true);
        string[][] fields = [
            ["個案編號", document.CaseCode],
            ["問卷版本", document.VersionNumber], ["填答者身分", document.RespondentRole == "PARENT" ? "家長" : "教師"],
            ["評估輪次", document.AssignmentRound.ToString(CultureInfo.InvariantCulture)],
            ["填表人", document.RespondentName], ["填表日期", document.FilledOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)],
            ["提交時間（臺灣）", new DateTimeOffset(document.SubmittedAtUtc).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)],
            ["提交時間（UTC）", document.SubmittedAtUtc.ToString("O", CultureInfo.InvariantCulture)]
        ];
        if (document.AuthorizedChildName is not null)
            fields = [fields[0], ["兒童姓名", document.AuthorizedChildName], ..fields.Skip(1)];
        foreach (var field in fields)
        {
            // Separate cells preserve literal identity values; no inference or authorization takes place here.
            Put(sheet, row, 1, 2, field[0], bold: true);
            Put(sheet, row, 3, paperColumns, field[1]);
            row++;
        }
        row++;
        if (!string.IsNullOrEmpty(document.Instructions))
        {
            Block(sheet, ref row, "填答說明", paperColumns, heading: true);
            Block(sheet, ref row, document.Instructions, paperColumns);
            row++;
        }
        Block(sheet, ref row, "問卷填答結果", paperColumns, heading: true);
        var firstHeader = row;
        var sections = document.Sections.SelectMany(section => section.QuestionIds.Select(id => (id, section)))
            .ToDictionary(x => x.id, x => x.section, StringComparer.Ordinal);
        QuestionnaireExportSection? previousSection = null;
        for (var i = 0; i < questions.Length;)
        {
            var question = questions[i];
            sections.TryGetValue(question.QuestionId, out var section);
            if (section is not null && section != previousSection)
            {
                Block(sheet, ref row, section.Title, paperColumns, heading: true);
                if (!string.IsNullOrEmpty(section.Instructions)) Block(sheet, ref row, section.Instructions, paperColumns);
            }
            previousSection = section;
            if (question.AnswerState != "ANSWERED" || question.Type is not ("singleChoice" or "multiChoice"))
            {
                var start = row;
                Put(sheet, row, 1, 1, question.Order.ToString(CultureInfo.InvariantCulture), centered: true);
                Block(sheet, ref row, question.Text, paperColumns, firstColumn: 2);
                TraceHeader(sheet, start - 1, paperColumns); Trace(sheet, start, paperColumns, question);
                Block(sheet, ref row, question.AnswerState == "NOT_APPLICABLE" ? "不適用（條件未啟用）" :
                    question.AnswerState == "UNANSWERED" ? "未填寫（選填）" : question.AnswerText, paperColumns, firstColumn: 2);
                i++;
            }
            else if (Matrix(question))
            {
                var end = i + 1;
                while (end < questions.Length && Matrix(questions[end]) &&
                    question.Options.SequenceEqual(questions[end].Options) &&
                    sections.GetValueOrDefault(questions[end].QuestionId) == section) end++;
                var headerRow = row++;
                Put(sheet, headerRow, 1, 1, "題號", bold: true, centered: true);
                Put(sheet, headerRow, 2, 2, "評估項目", bold: true);
                TraceHeader(sheet, headerRow, paperColumns);
                for (var option = 0; option < question.Options.Count; option++)
                    Put(sheet, headerRow, option + 3, option == question.Options.Count - 1 ? paperColumns : option + 3,
                        question.Options[option].Label, bold: true, centered: true);
                Shade(sheet.Range(headerRow, 1, headerRow, paperColumns));
                for (; i < end; i++)
                {
                    question = questions[i];
                    Put(sheet, row, 1, 1, question.Order.ToString(CultureInfo.InvariantCulture), centered: true);
                    Put(sheet, row, 2, 2, question.Text);
                    Trace(sheet, row, paperColumns, question);
                    for (var option = 0; option < question.Options.Count; option++)
                        Put(sheet, row, option + 3, option == question.Options.Count - 1 ? paperColumns : option + 3,
                            Selected(question, question.Options[option].Code) ? "☑" : "☐", centered: true, mark: true);
                    row++;
                }
            }
            else
            {
                var start = row;
                Put(sheet, row, 1, 1, question.Order.ToString(CultureInfo.InvariantCulture), centered: true);
                Block(sheet, ref row, question.Text, paperColumns, firstColumn: 2);
                TraceHeader(sheet, start - 1, paperColumns);
                Trace(sheet, start, paperColumns, question);
                foreach (var option in question.Options)
                {
                    var optionStart = row;
                    Block(sheet, ref row, option.Label, paperColumns, firstColumn: 2, centered: true);
                    Put(sheet, optionStart, 1, 1, Selected(question, option.Code) ? "☑" : "☐", centered: true, mark: true);
                }
                i++;
            }
            row++;
        }
        Block(sheet, ref row, "補充觀察", paperColumns, heading: true);
        Block(sheet, ref row, string.IsNullOrWhiteSpace(document.Observation) ? "未填寫" : document.Observation, paperColumns);
        // Freeze only the title, never the metadata block.
        sheet.SheetView.FreezeRows(1);
        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        sheet.PageSetup.FitToPages(1, 0); // One page wide; long questionnaires retain as many pages as needed.
        sheet.PageSetup.Margins.Top = 0.35;
        sheet.PageSetup.Margins.Bottom = 0.35;
        sheet.PageSetup.Margins.Left = 0.25;
        sheet.PageSetup.Margins.Right = 0.25;
        sheet.PageSetup.PrintAreas.Add(1, 1, row - 1, paperColumns);
        var uniform = document.Sections.Count == 0 && questions.All(q => Matrix(q) && q.Options.SequenceEqual(questions[0].Options));
        sheet.PageSetup.SetRowsToRepeatAtTop(uniform ? firstHeader : 1, uniform ? firstHeader : 1);
        sheet.PageSetup.Footer.Right.AddText(XLHFPredefinedText.PageNumber);
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        PreserveText(workbook, output);
        return new(FileName(document), output.ToArray());
    }

    private static bool Selected(QuestionnaireExportQuestion q, string code) => q.SelectedCodes?.Contains(code, StringComparer.Ordinal) ?? q.AnswerCode == code;
    private static bool Matrix(QuestionnaireExportQuestion question) => question.AnswerState == "ANSWERED" &&
        question.Type is "singleChoice" or "multiChoice" && question.Options.Count is > 0 and <= 6 &&
        Height(question.Text, 50) <= 300 && question.Options.All(o => Height(o.Label, 52.0 / Math.Max(2, question.Options.Count)) <= 160);

    private static void TraceHeader(IXLWorksheet sheet, int row, int paperColumns)
    {
        Put(sheet, row, paperColumns + 1, paperColumns + 1, "questionId", bold: true);
        Put(sheet, row, paperColumns + 2, paperColumns + 2, "原始答案代碼", bold: true);
        Put(sheet, row, paperColumns + 3, paperColumns + 3, "原始選項代碼（依選項順序）", bold: true);
    }

    private static void Trace(IXLWorksheet sheet, int row, int paperColumns, QuestionnaireExportQuestion question)
    {
        WriteText(sheet.Cell(row, paperColumns + 1), question.QuestionId);
        WriteText(sheet.Cell(row, paperColumns + 2), question.AnswerCode);
        WriteText(sheet.Cell(row, paperColumns + 3), System.Text.Json.JsonSerializer.Serialize(question.Options.Select(o => o.Code)));
    }

    private static void Shade(IXLRange range) => range.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EEED");

    private static void Put(IXLWorksheet sheet, int row, int from, int to, string value, bool bold = false, bool centered = false, bool mark = false)
    {
        CheckRow(row);
        var range = sheet.Range(row, from, row, to);
        if (from != to) range.Merge();
        WriteText(sheet.Cell(row, from), value);
        range.Style.Font.Bold = bold;
        range.Style.Alignment.Horizontal = centered ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        if (mark) { range.Style.Font.FontName = "Segoe UI Symbol"; range.Style.Font.FontSize = 14; }
        Border(range);
        var width = Enumerable.Range(from, to - from + 1).Sum(i => sheet.Column(i).Width);
        sheet.Row(row).Height = Math.Max(sheet.Row(row).Height, Height(value, width));
    }

    private static void Block(IXLWorksheet sheet, ref int row, string value, int paperColumns, bool heading = false,
        bool centered = false, int firstColumn = 1)
    {
        CheckText(value);
        var width = Enumerable.Range(firstColumn, paperColumns - firstColumn + 1).Sum(i => sheet.Column(i).Width);
        foreach (var chunk in Chunks(value, width))
        {
            Put(sheet, row, firstColumn, paperColumns, chunk, bold: heading, centered: centered);
            if (heading) Shade(sheet.Range(row, firstColumn, row, paperColumns));
            if (row == 1) { sheet.Row(row).Height = Math.Max(40, sheet.Row(row).Height); sheet.Cell(row, firstColumn).Style.Font.FontSize = 16; }
            row++;
        }
    }

    // Split display rows without inserting/removing a single source character. This avoids Excel's
    // 409pt row-height ceiling clipping long descriptions/observations; concatenation restores the original.
    private static IEnumerable<string> Chunks(string value, double width)
    {
        var limit = Math.Max(1, width - 5);
        var start = 0;
        var index = 0;
        var line = 1;
        var used = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var newline = rune.Value == '\n' || rune.Value == '\r' && (index + 1 == value.Length || value[index + 1] != '\n');
            var size = rune.Value > 127 ? 2 : 1;
            var wraps = !newline && rune.Value != '\r' && used + size > limit;
            if ((newline || wraps) && line == 18 && index > start)
            {
                yield return value[start..index];
                start = index; line = 1; used = 0;
            }
            if (newline || wraps) { line++; used = 0; }
            if (!newline && rune.Value != '\r') used += size;
            index += rune.Utf16SequenceLength;
        }
        yield return value[start..];
    }

    private static void Border(IXLRange range)
    {
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.OutsideBorderColor = XLColor.FromHtml("#AEB9B6");
    }

    private static void CheckRow(int row)
    {
        if (row > 1_048_576) throw new QuestionnaireExportException("EXPORT_LIMIT_EXCEEDED", "資料超過 Excel 工作表列數限制。");
    }

    private static void WriteText(IXLCell cell, string value)
    {
        CheckText(value);
        cell.Style.NumberFormat.Format = "@";
        // A single text run avoids Value's leading-apostrophe stripping and preserves
        // the full 32,767-character cell limit. No input ever goes through a formula API.
        cell.CreateRichText().AddText(value);
        cell.Style.IncludeQuotePrefix = true;
    }

    private static double Height(string value, double width)
    {
        var lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Sum(line => Math.Max(1,
            (int)Math.Ceiling(line.EnumerateRunes().Sum(rune => rune.Value > 127 ? 2 : 1) / Math.Max(1, width - 3))));
        return Math.Min(409, Math.Max(32, lines * 18 + 12));
    }

    private static void Validate(QuestionnaireExportDocument document)
    {
        if (document.RespondentRole is not ("PARENT" or "TEACHER") || document.AssignmentRound == 0 ||
            document.ResponseId == Guid.Empty || document.SubmittedAtUtc == default || document.SubmittedAtUtc.Kind != DateTimeKind.Utc ||
            document.FilledOn == default || document.Questions is null || document.Questions.Count == 0 ||
            new[] { document.CaseCode, document.QuestionnaireCode, document.Title, document.VersionNumber, document.RespondentName }.Any(string.IsNullOrWhiteSpace))
            throw InvalidDocument();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        long optionCount = 0;
        foreach (var question in document.Questions)
        {
            if (question is null || string.IsNullOrEmpty(question.QuestionId) || question.Order < 1 ||
                !ids.Add(question.QuestionId) || !orders.Add(question.Order) || question.Options is null ||
                string.IsNullOrEmpty(question.Text) || question.AnswerCode is null || question.AnswerText is null ||
                question.Options.Any(o => o is null || string.IsNullOrEmpty(o.Code) || string.IsNullOrEmpty(o.Label)) ||
                question.Options.Select(o => o.Code).Distinct(StringComparer.Ordinal).Count() != question.Options.Count ||
                !ValidAnswer(question)) throw InvalidDocument();
            optionCount += question.Options.Count;
            CheckText(question.QuestionId);
            CheckText(question.Text);
            CheckText(question.AnswerCode);
            CheckText(question.AnswerText);
            foreach (var option in question.Options) { CheckText(option.Code); CheckText(option.Label); }
        }
        if (document.Sections is null || document.AuthorizedChildName is not null && string.IsNullOrWhiteSpace(document.AuthorizedChildName)) throw InvalidDocument();
        var orderedIds = document.Questions.OrderBy(q => q.Order).Select(q => q.QuestionId).ToArray();
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in document.Sections)
        {
            if (section is null || string.IsNullOrEmpty(section.Title) || section.QuestionIds is null || section.QuestionIds.Count == 0 ||
                section.QuestionIds.Any(id => !ids.Contains(id) || !assigned.Add(id))) throw InvalidDocument();
            var positions = section.QuestionIds.Select(id => Array.IndexOf(orderedIds, id)).ToArray();
            if (positions.Max() - positions.Min() + 1 != positions.Length) throw InvalidDocument();
        }
        // Title/metadata/header/spacing/observation occupy 18 rows in the single-sheet layout.
        if (document.Questions.Count > 1_048_558 || optionCount > 1_048_575)
            throw new QuestionnaireExportException("EXPORT_LIMIT_EXCEEDED", "資料超過 Excel 工作表列數限制。");
    }

    private static bool ValidAnswer(QuestionnaireExportQuestion q)
    {
        if (q.Type is not ("singleChoice" or "multiChoice" or "text" or "textarea" or "date" or "number")) return false;
        if (q.AnswerState is "UNANSWERED" or "NOT_APPLICABLE")
            return q.SelectedCodes is { Count: 0 } && q.AnswerCode == "" && q.AnswerText == "";
        if (q.AnswerState != "ANSWERED") return false;
        if (q.Type == "singleChoice") return q.Options.Any(o=>o.Code==q.AnswerCode && o.Label==q.AnswerText) &&
            (q.SelectedCodes is null || q.SelectedCodes.SequenceEqual(new[]{q.AnswerCode}));
        if (q.Type == "multiChoice") return MultiValueMatches(q) && q.SelectedCodes is { Count: > 0 } &&
            q.SelectedCodes.Distinct(StringComparer.Ordinal).Count()==q.SelectedCodes.Count &&
            q.SelectedCodes.All(c=>q.Options.Any(o=>o.Code==c)) &&
            q.AnswerText==string.Join("\n",q.Options.Where(o=>q.SelectedCodes.Contains(o.Code,StringComparer.Ordinal)).Select(o=>o.Label));
        return q.Options.Count==0 && q.SelectedCodes is { Count: 0 } && q.AnswerCode==q.AnswerText && q.AnswerText.Length>0;
    }

    private static bool MultiValueMatches(QuestionnaireExportQuestion q)
    {
        try
        {
            var values = System.Text.Json.JsonSerializer.Deserialize<string[]>(q.AnswerCode);
            return values is not null && q.SelectedCodes is not null && values.Length == q.SelectedCodes.Count &&
                values.Distinct(StringComparer.Ordinal).Count() == values.Length && values.All(v=>q.SelectedCodes.Contains(v,StringComparer.Ordinal));
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    private static void CheckText(string value)
    {
        if (value.Length > 32767)
            throw new QuestionnaireExportException("EXPORT_TEXT_TOO_LONG", "原始文字超過 Excel 單一儲存格限制，未產生或截斷檔案。");
        try { XmlConvert.VerifyXmlChars(value); }
        catch (XmlException) { throw new QuestionnaireExportException("EXPORT_TEXT_INVALID", "原始文字含 Excel 不支援的字元，未修改原始內容。"); }
    }

    private static void PreserveText(XLWorkbook workbook, MemoryStream output)
    {
        // ClosedXML 0.105.1 normalizes line endings when saving/loading rich text.
        // Store single plain shared-string text nodes, preserving CR via XML references.
        // Paths are generated by this new workbook, never supplied by a caller/template.
        using var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var originals = new Dictionary<int, string>();
        foreach (var sheet in workbook.Worksheets)
        {
            var entry = zip.GetEntry($"xl/worksheets/sheet{sheet.Position}.xml")!;
            using var stream = entry.Open();
            var xml = XDocument.Load(stream);
            foreach (var element in xml.Descendants(ns + "c").Where(c => (string?)c.Attribute("t") == "s"))
            {
                var index = int.Parse(element.Element(ns + "v")!.Value, CultureInfo.InvariantCulture);
                originals[index] = sheet.Cell((string)element.Attribute("r")!).GetString();
            }
        }
        var shared = zip.GetEntry("xl/sharedStrings.xml")!;
        XDocument strings;
        using (var stream = shared.Open()) strings = XDocument.Load(stream);
        var items = strings.Root!.Elements(ns + "si").ToArray();
        foreach (var (index, original) in originals)
        {
            var text = Regex.Replace(original, "_x[0-9a-fA-F]{4}_", m => "_x005F_" + m.Value[1..]);
            items[index].ReplaceNodes(new XElement(ns + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text));
        }
        using var destination = shared.Open();
        destination.SetLength(0);
        using var writer = XmlWriter.Create(destination, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize
        });
        strings.Save(writer);
    }

    private static string FileName(QuestionnaireExportDocument document)
    {
        static string Part(string text)
        {
            // Explicit portable allowlist, no paths, CR/LF, Unicode controls or platform-specific invalid characters.
            var safe = new string(text.Take(32).Select(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' ? c : '_').ToArray());
            return string.IsNullOrWhiteSpace(safe) ? "case" : safe;
        }
        return $"{Part(document.CaseCode)}_{Part(document.QuestionnaireCode)}_{document.RespondentRole}_R{document.AssignmentRound}_v{Part(document.VersionNumber)}_{document.SubmittedAtUtc:yyyyMMddTHHmmssZ}_{document.ResponseId:N}.xlsx";
    }

    private static QuestionnaireExportException InvalidDocument() => new("EXPORT_DOCUMENT_INVALID", "匯出資料模型不完整或不一致。");
}
