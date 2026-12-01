using System.IdentityModel.Tokens.Jwt;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Exports;
using EarlyInterventionCare.Api.Security;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Exports;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.IdentityModel.Tokens;

int checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
ExcelExportFormsV2Checks.Run(Check);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", Args = [] });
builder.Configuration.Sources.Clear(); builder.Configuration.AddInMemoryCollection();
builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
var access = new ExportTestAccess(); var source = new ExportTestSource(); var exporter = new ExportTestExporter();
var mvc = builder.Services.AddControllers().AddApplicationPart(typeof(QuestionnaireExcelExportController).Assembly);
var defaultControllers = new ControllerFeature(); mvc.PartManager.PopulateFeature(defaultControllers);
Check(!defaultControllers.Controllers.Contains(typeof(QuestionnaireExcelExportController).GetTypeInfo()), "NonController excluded from default Host discovery");
mvc.PartManager.FeatureProviders.Clear(); mvc.PartManager.FeatureProviders.Add(new ExportOnlyControllers());
builder.Services.AddSingleton<IQuestionnaireExportAccessAuthorizer>(access);
builder.Services.AddSingleton<IQuestionnaireExportSource>(source);
builder.Services.AddSingleton<IExcelExportService>(exporter);
builder.Services.AddSingleton<QuestionnaireExportMapper>();
// Real JWT signature/lifetime validation with a fresh test key; no production keys or login service.
var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false; o.IncludeErrorDetails = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = "export-test", ValidateAudience = true, ValidAudience = "export-test",
        ValidateIssuerSigningKey = true, IssuerSigningKey = key, ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
        NameClaimType = "userId", RoleClaimType = "role"
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = c =>
        {
            if (!c.Request.Headers.ContainsKey("Authorization")) c.Token = StaffCookieTokenReader.Read(c.Request, true);
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
Check(!builder.Services.Any(d => d.ServiceType == typeof(ApplicationDbContext)), "isolated host has no DbContext registration");
Check(!typeof(QuestionnaireExcelExportController).Assembly.GetTypes().Any(t => t.Name.StartsWith("ExportTest", StringComparison.Ordinal)), "test adapters absent from product assembly");
await using var app = builder.Build();
app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
await app.StartAsync();
try
{
    using var client = new HttpClient(new HttpClientHandler { UseCookies = false })
    { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
    string Token(Guid? id = null, bool expired = false, bool duplicate = false) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: "export-test", audience: "export-test", claims: new[] { new Claim("userId", (id ?? ExportTestIds.Manager).ToString()), new Claim("role", "CASE_MANAGER") }
            .Concat(duplicate ? new[] { new Claim("userId", Guid.NewGuid().ToString()) } : Array.Empty<Claim>()),
        notBefore: DateTime.UtcNow.AddHours(-2), expires: DateTime.UtcNow.AddHours(expired ? -1 : 1), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)));
    string Path(Guid? caseId = null, Guid? taskId = null) => $"/api/cases/{caseId ?? ExportTestIds.Case}/tasks/{taskId ?? ExportTestIds.Task}/export.xlsx";
    async Task<byte[]> Send(int expected, string? code = null, string? token = "default", string? path = null, bool cookie = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path ?? Path());
        if (token == "default") token = Token();
        if (token is not null)
        {
            if (cookie) request.Headers.TryAddWithoutValidation("Cookie", StaffSessionCookieDefaults.Name + "=" + token);
            else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        using var response = await client.SendAsync(request);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if ((int)response.StatusCode != expected) throw new Exception($"Expected {expected}, got {(int)response.StatusCode}: {Encoding.UTF8.GetString(bytes)}");
        Check(true, "HTTP " + expected + (code is null ? "" : " " + code));
        if (expected == 200)
        {
            Check(response.Content.Headers.ContentType?.MediaType == QuestionnaireExcelFile.ContentType, "XLSX content type");
            Check(response.Content.Headers.ContentDisposition?.DispositionType == "attachment", "attachment response");
            var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
            Check(name is not null && System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9_-]+\.xlsx\z") && name.Length <= 240, "safe ASCII filename with xlsx extension");
            Check(!name!.Contains("Injected:") && !name.Contains("..") && !name.Contains("合成"), "no path, header injection or personal name in filename");
            Check(response.Headers.CacheControl?.NoStore == true && response.Headers.Pragma.Any(v => v.Name == "no-cache"), "download no-store and no-cache");
            Check(response.Headers.GetValues("X-Content-Type-Options").Single() == "nosniff", "nosniff");
            Check(response.Headers.ETag is null && !response.Headers.AcceptRanges.Any(), "no validators or partial-download support");
        }
        else
        {
            Check(response.Content.Headers.ContentDisposition is null && response.Content.Headers.ContentType?.MediaType != QuestionnaireExcelFile.ContentType &&
                !(bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K'), "denied/error response contains no file");
            if (code is not null)
            {
                var text = Encoding.UTF8.GetString(bytes); var error = JsonDocument.Parse(bytes).RootElement;
                Check(error.GetProperty("code").GetString() == code && !string.IsNullOrWhiteSpace(error.GetProperty("traceId").GetString()), "fixed error envelope with traceId");
                Check(!text.Contains("synthetic secret") && !text.Contains("合成填答者") && !text.Contains("原始觀察"), "no source answers or internal exception details");
                Check(response.Headers.CacheControl?.NoStore == true, "error no-store");
            }
        }
        return bytes;
    }
    var initialReads = source.Reads;
    await Send(401, token: null); await Send(401, token: "tampered.jwt"); await Send(401, token: Token(expired: true));
    await Send(401, "UNAUTHENTICATED", Token(duplicate: true));
    foreach (var actor in new[] { ExportTestIds.Parent, ExportTestIds.Teacher, ExportTestIds.Denied })
        await Send(403, "FORBIDDEN", Token(actor));
    await Send(401, "UNAUTHENTICATED", Token(ExportTestIds.Inactive));
    await Send(404, "TASK_NOT_FOUND", Token(ExportTestIds.ForeignActor));
    await Send(404, "TASK_NOT_FOUND", path: Path(ExportTestIds.OtherCase));
    await Send(404, "TASK_NOT_FOUND", path: Path(taskId: ExportTestIds.OtherTask));
    await Send(400, "INVALID_INPUT", path: Path(Guid.Empty));
    Check(source.Reads == initialReads && exporter.Calls == 0, "unauthorized requests never read source or generate workbook");
    access.CorruptScope = true; await Send(503, "AUTHORIZATION_UNAVAILABLE"); access.CorruptScope = false;
    Check(source.Reads == initialReads, "mismatched authorization scope rejected before data retrieval");

    var original = JsonSerializer.Serialize(source.Data);
    var file = await Send(200);
    VerifyWorkbook(file, includeName: false);
    Check(JsonSerializer.Serialize(source.Data) == original, "download leaves original entities unchanged");
    access.IncludeChildName = true;
    VerifyWorkbook(await Send(200, cookie: true), includeName: true);
    access.IncludeChildName = false;
    // Exercise the supported forms-v2 subset through the real HTTP/mapper/exporter pipeline.
    source.Data = ExportFixture.Create();
    var form = JsonNode.Parse(source.Data.Version.DefinitionSnapshot)!.AsObject();
    form["schemaVersion"] = "forms-v2";
    form["questions"] = new JsonArray(form["questions"]!.AsArray().OrderBy(q => q!["order"]!.GetValue<int>()).Select(q => q!.DeepClone()).ToArray());
    foreach (var question in form["questions"]!.AsArray())
        question!["section"] = question["order"]!.GetValue<int>() == 1 ? "原始分區甲" : "原始分區乙";
    source.Data.Version.DefinitionSnapshot = form.ToJsonString();
    var formsFile = await Send(200);
    VerifyWorkbook(formsFile, includeName: false);
    using (var formsBook = new XLWorkbook(new MemoryStream(formsFile)))
        Check(formsBook.Worksheets.Single().CellsUsed().Any(c => c.GetString() == "原始分區甲") &&
            formsBook.Worksheets.Single().CellsUsed().Any(c => c.GetString() == "原始分區乙"), "forms-v2 section titles retained in downloaded workbook");
    var optionalForm = JsonNode.Parse(source.Data.Version.DefinitionSnapshot)!;
    optionalForm["questions"]![0]!["required"] = false;
    source.Data.Version.DefinitionSnapshot = optionalForm.ToJsonString();
    source.Data.Response!.AnswersJson = JsonSerializer.Serialize(new[] { new { questionId = "Q-B", optionValue = "01" } });
    await Send(422, "QUESTIONNAIRE_FORMAT_UNSUPPORTED");

    source.Data = null; await Send(404, "TASK_NOT_FOUND");
    source.Data = ExportFixture.Create() with { CaseId = ExportTestIds.OtherCase }; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create() with { OrganizationId = ExportTestIds.OtherOrganization }; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create(); source.Data.Task.TaskId = ExportTestIds.OtherTask; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create(); source.Data.Response!.QuestionnaireVersionId = Guid.NewGuid(); await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create(); source.Data.Response!.TaskId = ExportTestIds.OtherTask; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create() with { Response = null }; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    source.Data = ExportFixture.Create() with { Response = null }; source.Data.Task.TaskStatus = "PENDING"; await Send(409, "TASK_NOT_SUBMITTED");
    source.Data = ExportFixture.Create(); source.Data.Version.DefinitionSnapshot = source.Data.Version.DefinitionSnapshot.Replace("singleChoice", "multiChoice");
    await Send(422, "QUESTIONNAIRE_FORMAT_UNSUPPORTED");
    source.Data = ExportFixture.Create(); source.Data.Response!.Observation = new string('中', 32768); await Send(422, "EXPORT_TEXT_TOO_LONG");
    source.Data = ExportFixture.Create(); source.Data.Response!.Observation = "invalid\u0001"; await Send(422, "EXPORT_TEXT_INVALID");
    source.Data = ExportFixture.Create();
    source.Fail = true; await Send(503, "EXPORT_UNAVAILABLE"); source.Fail = false;
    access.Fail = true; await Send(503, "EXPORT_UNAVAILABLE"); access.Fail = false;
    exporter.Fail = true; await Send(503, "EXPORT_UNAVAILABLE"); exporter.Fail = false;
    foreach (var unsafeName in new[] { "../response.xlsx", "response\r\nX-Injected: true.xlsx", "wrong.xls", "=formula.xlsx", "姓名.xlsx", new string('a', 241) + ".xlsx" })
    {
        exporter.OverrideName = unsafeName; await Send(503, "EXPORT_DATA_UNAVAILABLE");
    }
    exporter.OverrideName = null;
    access.Calls = 0; access.DenyRecheck = true;
    await Send(403, "FORBIDDEN"); access.DenyRecheck = false;
    Check(access.Calls == 2, "authorization rechecked before returning bytes");
    Console.WriteLine($"ExcelExportHttpHarness PASS: {checks} checks; synthetic JWT/Cookie and data only, no database.");

    void VerifyWorkbook(byte[] bytes, bool includeName)
    {
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheets.Single();
        Check(!workbook.IsProtected && !sheet.Protection.IsProtected, "download opens as editable XLSX");
        var cells = sheet.CellsUsed().ToArray();
        Check(cells.Any(c => c.GetString() == "合成歷史問卷") && !cells.Any(c => c.GetString() == "不得取代舊版本的目錄標題"), "immutable historical title, not current catalogue");
        Check(cells.Any(c => c.GetString() == "僅授權時可見的合成姓名") == includeName, "child name disclosure separately authorized");
        Check(cells.All(c => !c.HasFormula && !c.HasHyperlink), "formula-like source values are literal text, no hyperlinks");
        var qRow = cells.Single(c => c.GetString() == "Q-A").Address.RowNumber;
        Check(sheet.Cell(qRow, 3).GetString() == "☐" && sheet.Cell(qRow, 4).GetString() == "☑", "Q-A answer matches original code 02");
        var marker = cells.First(c => c.GetString() == "☑"); marker.Value = "☐";
        using var edited = new MemoryStream(); workbook.SaveAs(edited);
        using var reopened = new XLWorkbook(new MemoryStream(edited.ToArray()));
        Check(reopened.Worksheet(sheet.Name).Cell(marker.Address.RowNumber, marker.Address.ColumnNumber).GetString() == "☐", "download can be edited, saved and reopened");
        Check(cells.Any(c => c.GetString().StartsWith("=HYPERLINK")), "formula text preserved");
        using var package = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        Check(!new OpenXmlValidator().Validate(package).Any(), "valid OpenXML package");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Check(!zip.Entries.Any(e => e.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("externalLinks", StringComparison.OrdinalIgnoreCase)), "no macros or external links");
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")))
        {
            using var stream = entry.Open(); var xml = XDocument.Load(stream);
            Check(!xml.Descendants(ns + "f").Any() && !xml.Descendants().Attributes("TargetMode").Any(a => a.Value == "External"), "no formula XML or external relationship: " + entry.FullName);
        }
    }
}
finally { await app.StopAsync(); }

sealed class ExportOnlyControllers : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        => feature.Controllers.Add(typeof(QuestionnaireExcelExportController).GetTypeInfo());
}
