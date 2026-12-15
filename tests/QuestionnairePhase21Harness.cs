using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using EarlyInterventionCare.Api.Services.Exports;
using System.Security.Claims;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using EarlyInterventionCare.Api.Controllers;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.AspNetCore.Authorization;
using EarlyInterventionCare.Api.Development;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

// Offline business-rule tests. No database provider, secrets or server startup.
var store = new FakeStore();
var service = new QuestionnaireService(store, new FixedClock());
AssignQuestionnaireRequest Input(Guid? version = null, string role = "TEACHER", int? round = 1, bool? required = true) =>
    new() { QuestionnaireVersionId = version ?? store.Version.QuestionnaireVersionId,
        RespondentRole = role, AssignmentRound = round, IsRequired = required };
var checks = 0;
void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
async Task Error(Func<Task> action, string code, int status)
{
    try { await action(); }
    catch (QuestionnaireOperationException ex) { Check(ex.Code == code && ex.Status == status, code); return; }
    throw new Exception("Expected " + code);
}

Check(typeof(QuestionnairesController).GetCustomAttribute<AuthorizeAttribute>() is not null, "JWT required");
var caseGuard = typeof(QuestionnairesController).GetMethod("CaseAllowed", BindingFlags.NonPublic | BindingFlags.Instance)!;
var developmentController = new QuestionnairesController(service, null!, new TestEnvironment("Development"),
    Options.Create(new ParentMvpOptions()));
var productionController = new QuestionnairesController(service, null!, new TestEnvironment("Production"),
    Options.Create(new ParentMvpOptions { Enabled = true, UseDynamicQuestionnaireTasks = true }));
Check((bool)caseGuard.Invoke(developmentController, new object[] { CoreDevelopmentSeed.CaseId })!, "development fixture allowed");
Check(!(bool)caseGuard.Invoke(developmentController, new object[] { Guid.NewGuid() })!, "other cases fail closed");
Check(!(bool)caseGuard.Invoke(productionController, new object[] { CoreDevelopmentSeed.CaseId })!, "production case operations fail closed");
var context = new DefaultHttpContext();
productionController.ControllerContext = new() { HttpContext = context };
Check(await productionController.Assign(store.CaseId, Input(), default) is UnauthorizedResult, "formal anonymous assignment rejected");
context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", Guid.NewGuid().ToString())], "test"));
context.Request.Scheme = "https";
StaffAuthenticationSource.Set(context, StaffAuthenticationSource.BearerHeader);
Check(await productionController.Assign(store.CaseId, Input(), default) is ForbidResult, "formal Bearer assignment rejected");
StaffAuthenticationSource.Set(context, StaffAuthenticationSource.StaffCookie);
context.Request.Scheme = "http";
Check(await productionController.Assign(store.CaseId, Input(), default) is ForbidResult, "insecure Cookie assignment rejected");
context.Request.Scheme = "https";
Check(await productionController.Assign(CoreDevelopmentSeed.CaseId, Input(), default) is NotFoundResult, "development case excluded in formal mode");
var list = await service.ListAsync();
Check(list.Count == 1 && list[0].Versions.Count == 1, "catalog versions");
Check((await service.ListTasksAsync(store.CaseId)).Count == 0, "empty existing case list");
await Error(async () => { await service.ListTasksAsync(Guid.NewGuid()); }, "CASE_NOT_FOUND", 404);
await Error(async () => { await service.AssignAsync(Guid.Empty, Input()); }, "INVALID_INPUT", 400);
await Error(async () => { await service.AssignAsync(Guid.NewGuid(), Input()); }, "CASE_NOT_FOUND", 404);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(Guid.Empty)); }, "INVALID_INPUT", 400);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(Guid.NewGuid())); }, "VERSION_NOT_FOUND", 404);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(role: "PARENT")); }, "ROLE_MISMATCH", 400);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(role: "DOCTOR")); }, "INVALID_INPUT", 400);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(round: 0)); }, "INVALID_INPUT", 400);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(round: null)); }, "INVALID_INPUT", 400);
await Error(async () => { await service.AssignAsync(store.CaseId, Input(required: null)); }, "INVALID_INPUT", 400);
foreach (var status in new[] { "DRAFT", "RETIRED" })
{
    store.Version.VersionStatus = status;
    await Error(async () => { await service.AssignAsync(store.CaseId, Input()); }, "VERSION_NOT_PUBLISHED", 409);
}
store.Version.VersionStatus = "PUBLISHED";
Check(store.Tasks.Count == 0, "invalid assignments never persisted");
var request = Input(required: false);
Check(Validator.TryValidateObject(request, new ValidationContext(request), new List<ValidationResult>(), true), "false isRequired valid");
store.Version.DefinitionSnapshot = """{"isDevelopment":true}""";
Check((await service.ListAssignableAsync(default)).Count == 0, "development version hidden");
await Error(async () => { await service.AssignAsync(store.CaseId, request, formal: true); }, "VERSION_NOT_ASSIGNABLE", 409);
store.Version.DefinitionSnapshot = """{"title":"Synthetic","instructions":"Test","sourceReference":"Fixture","questions":[{"order":1,"questionId":"Q1","text":"Synthetic question","options":[{"value":"0","label":"No"}]}]}""";
Check((await service.ListAssignableAsync(default)).Single().Versions.Count == 1, "formal published version listed");
var taskId = await service.AssignAsync(store.CaseId, request, formal: true);
var saved = store.Tasks.Single();
Check(taskId != Guid.Empty && saved.TaskId == taskId && saved.TaskStatus == "PENDING", "new UUID and PENDING");
Check(saved.QuestionnaireId == store.Version.QuestionnaireId && !saved.IsRequired, "derive questionnaire, preserve optional");
Check(saved.CreatedAtUtc == FixedClock.Now.UtcDateTime && saved.UpdatedAtUtc == saved.CreatedAtUtc &&
    saved.CreatedAtUtc.Kind == DateTimeKind.Utc && saved.SubmittedAtUtc is null, "UTC timestamps");
await Error(async () => { await service.AssignAsync(store.CaseId, Input()); }, "ASSIGNMENT_EXISTS", 409);
store.Version.QuestionnaireVersionId = Guid.NewGuid();
await Error(async () => { await service.AssignAsync(store.CaseId, Input()); }, "ASSIGNMENT_EXISTS", 409);
saved.TaskStatus = "SUBMITTED";
await Error(async () => { await service.AssignAsync(store.CaseId, Input()); }, "ASSIGNMENT_EXISTS", 409);
Check(saved.TaskStatus == "SUBMITTED", "never reopen submitted task");
store.RejectInsert = true;
await Error(async () => { await service.AssignAsync(store.CaseId, Input(round: 2)); }, "ASSIGNMENT_EXISTS", 409);
store.RejectInsert = false;
await service.AssignAsync(store.CaseId, Input(round: 2));
store.Version.RespondentRole = "PARENT";
await service.AssignAsync(store.CaseId, Input(role: "PARENT"));
Check((await service.ListTasksAsync(store.CaseId)).Count == 3, "round/role separation");
Check(store.Case.CaseStatus == "WAITING_FORM", "case status unchanged");
var organization = Guid.NewGuid();
var valid = Input(role: "PARENT");
await Error(() => service.AssignBatchAsync(store.CaseId, organization, [], default), "INVALID_INPUT", 400);
await Error(() => service.AssignBatchAsync(store.CaseId, organization, [valid, Input(role: "PARENT", round: 2)], default), "INVALID_INPUT", 400);
await Error(() => service.AssignBatchAsync(store.CaseId, organization, [valid, valid], default), "DUPLICATE_BATCH_ITEM", 400);
await Error(() => service.AssignBatchAsync(store.CaseId, organization, [valid, Input(role: "TEACHER")], default), "ROLE_MISMATCH", 400);
Check(store.Tasks.Count == 3, "invalid batches make no writes");
Console.WriteLine("PASS: rejects empty, mixed-round, duplicate and role-mismatched batches before writing.");
Console.WriteLine("PASS: offline Phase 2-1 assignment validation, PENDING/UTC, duplicate/version/round/role rules, concurrent-duplicate result, listing and unchanged Case Status.");

// Completion is read-only and uses the existing task source, including all rounds.
async Task Completion(string name, (bool Required, string Status)[] inputs,
    int required, int submitted, int pending, int inProgress, bool complete)
{
    store.Tasks.Clear();
    foreach (var input in inputs)
        store.Tasks.Add(new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = store.CaseId,
            IsRequired = input.Required, TaskStatus = input.Status });
    // An unfinished required task belonging to another case must not affect this case.
    store.Tasks.Add(new QuestionnaireTask { TaskId = Guid.NewGuid(), CaseId = Guid.NewGuid(),
        IsRequired = true, TaskStatus = "PENDING" });
    var before = store.Tasks.Select(t => (t.TaskId, t.TaskStatus, t.IsRequired)).ToArray();
    var result = await service.CompletionAsync(store.CaseId);
    Check(result == new CaseTasksCompletionResponse(store.CaseId, inputs.Length, required,
        submitted, pending, inProgress, complete), "completion " + name);
    Check(before.SequenceEqual(store.Tasks.Select(t => (t.TaskId, t.TaskStatus, t.IsRequired))) &&
        store.Case.CaseStatus == "WAITING_FORM", "completion never writes " + name);
}
await Completion("A", new[] { (true, "SUBMITTED"), (true, "SUBMITTED"), (true, "IN_PROGRESS") }, 3, 2, 0, 1, false);
await Completion("B", new[] { (true, "SUBMITTED"), (true, "SUBMITTED"), (true, "SUBMITTED") }, 3, 3, 0, 0, true);
await Completion("C empty", Array.Empty<(bool, string)>(), 0, 0, 0, 0, false);
await Completion("C optional only", new[] { (false, "SUBMITTED") }, 0, 0, 0, 0, false);
await Completion("D", new[] { (true, "SUBMITTED"), (false, "PENDING"), (false, "IN_PROGRESS"), (false, "CANCELLED") }, 1, 1, 0, 0, true);
await Completion("E", new[] { (true, "SUBMITTED"), (true, "CANCELLED") }, 2, 1, 0, 0, false);
await Completion("pending", new[] { (true, "PENDING"), (true, "IN_PROGRESS") }, 2, 0, 1, 1, false);
await Completion("unknown fails closed", new[] { (true, "UNKNOWN") }, 1, 0, 0, 0, false);
await Error(async () => { await service.CompletionAsync(Guid.Empty); }, "INVALID_INPUT", 400);
await Error(async () => { await service.CompletionAsync(Guid.NewGuid()); }, "CASE_NOT_FOUND", 404);
var route = typeof(QuestionnairesController).GetMethod(nameof(QuestionnairesController.Completion))!
    .GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpGetAttribute>();
Check(route?.Template == "api/cases/{caseId:guid}/tasks/completion", "completion GET route");
Console.WriteLine("PASS: completion A-E, empty/optional, pending, unknown status, case isolation, read-only and invalid/missing case checks.");

// Recommendation-only additions use actual service/formal definition validation, no DB or host.
var recommendationStart = checks;
var recommendations = new FakeStore();
const string definition = """{"title":"Synthetic","instructions":"Test","sourceReference":"Fixture","questions":[{"order":1,"type":"singleChoice","required":true,"questionId":"Q1","text":"Synthetic question","options":[{"value":"0","label":"No"}]}]}""";
var first = recommendations.Version;
first.RespondentRole = "PARENT"; first.DefinitionSnapshot = definition; first.PublishedAtUtc = FixedClock.Now.UtcDateTime.AddDays(-2);
var recommendationService = new QuestionnaireService(recommendations, new FixedClock());
async Task<Guid?> Recommended(Guid form, string role = "PARENT") =>
    (await recommendationService.ListAssignableAsync(default)).Single(f => f.QuestionnaireId == form).RecommendedVersions.Single(r => r.RespondentRole == role).QuestionnaireVersionId;
Check(await Recommended(first.QuestionnaireId) == first.QuestionnaireVersionId, "sole reliable published version recommended");
Check(await Recommended(first.QuestionnaireId, "TEACHER") is null, "missing role has no recommendation");
QuestionnaireVersion Clone(Guid form, string role, DateTime? published, string number) => new()
{
    QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = form, RespondentRole = role,
    VersionStatus = "PUBLISHED", VersionNumber = number, DefinitionSnapshot = definition,
    CreatedAtUtc = FixedClock.Now.UtcDateTime.AddYears(1), PublishedAtUtc = published
};
var newer = Clone(first.QuestionnaireId, "PARENT", FixedClock.Now.UtcDateTime.AddDays(-1), "0-not-sortable");
recommendations.AdditionalVersions.Add(newer);
Check(await Recommended(first.QuestionnaireId) == newer.QuestionnaireVersionId, "latest publication wins over creation/version ordering");
recommendations.ReverseCatalog = true;
Check(await Recommended(first.QuestionnaireId) == newer.QuestionnaireVersionId, "recommendation independent of source order");recommendations.ReverseCatalog = false;
var foreign = Clone(Guid.NewGuid(), "TEACHER", FixedClock.Now.UtcDateTime, "other");recommendations.AdditionalVersions.Add(foreign);
Check(await Recommended(first.QuestionnaireId) == newer.QuestionnaireVersionId, "other questionnaire/role cannot replace recommendation");
Check(await Recommended(foreign.QuestionnaireId, "TEACHER") == foreign.QuestionnaireVersionId, "role recommendation remains scoped");
var sameFormTeacher = Clone(first.QuestionnaireId, "TEACHER", FixedClock.Now.UtcDateTime, "teacher");recommendations.AdditionalVersions.Add(sameFormTeacher);
Check(await Recommended(first.QuestionnaireId) == newer.QuestionnaireVersionId, "newer other-role version cannot replace parent recommendation");
Check(await Recommended(first.QuestionnaireId, "TEACHER") == sameFormTeacher.QuestionnaireVersionId, "same-form teacher recommendation independent");
var tie = Clone(first.QuestionnaireId, "PARENT", newer.PublishedAtUtc, "99");recommendations.AdditionalVersions.Add(tie);
Check(await Recommended(first.QuestionnaireId) is null, "equal latest publication cannot be resolved safely");recommendations.AdditionalVersions.Reverse();
Check(await Recommended(first.QuestionnaireId) is null, "equal-time outcome stable under reverse order");recommendations.AdditionalVersions.Remove(tie);
var unknown = Clone(first.QuestionnaireId, "PARENT", null, "unknown");recommendations.AdditionalVersions.Add(unknown);
Check(await Recommended(first.QuestionnaireId) is null, "unknown publication could be latest and blocks recommendation");unknown.PublishedAtUtc = FixedClock.Now.UtcDateTime.AddDays(1);
Check(await Recommended(first.QuestionnaireId) is null, "future publication is not reliable");unknown.PublishedAtUtc = default(DateTime);
Check(await Recommended(first.QuestionnaireId) is null, "default publication is not reliable");recommendations.AdditionalVersions.Remove(unknown);
var draft = Clone(first.QuestionnaireId, "PARENT", FixedClock.Now.UtcDateTime, "draft");draft.VersionStatus = "DRAFT";recommendations.AdditionalVersions.Add(draft);
var invalid = Clone(first.QuestionnaireId, "PARENT", FixedClock.Now.UtcDateTime, "invalid");invalid.DefinitionSnapshot = "{}";recommendations.AdditionalVersions.Add(invalid);
Check(await Recommended(first.QuestionnaireId) == newer.QuestionnaireVersionId, "draft and invalid definition not selected");
var response = new QuestionnaireResponse { ResponseId = Guid.NewGuid(), TaskId = Guid.NewGuid(), QuestionnaireVersionId = first.QuestionnaireVersionId, RespondentName = "Synthetic", FilledOn = new DateOnly(2026, 10, 8), AnswersJson = """[{"questionId":"Q1","optionValue":"0"}]""", SubmittedAtUtc = FixedClock.Now.UtcDateTime };
var historical = new QuestionnaireTask { TaskId = response.TaskId, CaseId = recommendations.CaseId, QuestionnaireId = first.QuestionnaireId, QuestionnaireVersionId = first.QuestionnaireVersionId, RespondentRole = "PARENT", AssignmentRound = 1, TaskStatus = "SUBMITTED", SubmittedAtUtc = response.SubmittedAtUtc };
var originalSnapshot = first.DefinitionSnapshot;
await recommendationService.ListAssignableAsync(default);
Check(historical.QuestionnaireVersionId == first.QuestionnaireVersionId && response.QuestionnaireVersionId == first.QuestionnaireVersionId && first.DefinitionSnapshot == originalSnapshot, "history and snapshots unchanged by recommendation");
var exported = new QuestionnaireExportMapper().Map(recommendations.CaseId, "SYNTH-HISTORY", new Questionnaire { QuestionnaireId = first.QuestionnaireId, QuestionnaireCode = "SYNTH", Title = "Synthetic" }, first, historical, response);
Check(exported.VersionNumber == first.VersionNumber, "historical Excel uses original version despite newer recommendation");
first.VersionStatus = "RETIRED";
Check(new QuestionnaireExportMapper().Map(recommendations.CaseId, "SYNTH-HISTORY", new Questionnaire { QuestionnaireId = first.QuestionnaireId, QuestionnaireCode = "SYNTH", Title = "Synthetic" }, first, historical, response).VersionNumber == first.VersionNumber, "retired historical version remains exportable");
first.VersionStatus = "PUBLISHED";
var json = JsonSerializer.Serialize((await recommendationService.ListAssignableAsync(default)).First(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
using (var doc = JsonDocument.Parse(json)) Check(doc.RootElement.TryGetProperty("versions", out _) && doc.RootElement.TryGetProperty("recommendedVersions", out _) && doc.RootElement.GetProperty("versions")[0].TryGetProperty("versionNumber", out _), "additive JSON preserves existing fields");
var legacy = JsonSerializer.Deserialize<LegacyForm>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
Check(legacy is not null && legacy.QuestionnaireId != Guid.Empty && legacy.Versions.Count > 0 && !string.IsNullOrWhiteSpace(legacy.Versions[0].VersionNumber), "legacy DTO ignores additive recommendation/publication fields");
Console.WriteLine($"PASS: recommendation and historical export checks={checks-recommendationStart}; total offline checks={checks}.");

// Export the real service result for the optional loopback synthetic preview.
if (args is ["--preview-catalog", var output])
{
    var preview = new FakeStore();
    var titles = new[] { "克氏行為量表", "輔大醫院早期療育兒童家長對早期療育服務滿意度調查表", "輔仁大學附設醫院 早療評估個案基本資料（家長版）", "SNAP-IV 評量表", "自編學校行為問卷" };
    var entities = new List<QuestionnaireVersion>();
    for (var i = 0; i < 5; i++) foreach (var role in new[] { "PARENT", "TEACHER" })
    {
        var row = Clone(Guid.Parse($"30000000-0000-4000-8000-{i+20:D12}"), role, FixedClock.Now.UtcDateTime.AddDays(-2), "fixture-old");
        row.QuestionnaireVersionId = Guid.Parse($"60000000-0000-4000-8000-{i*2+(role=="PARENT"?20:21):D12}"); entities.Add(row);
    }
    var latest = Clone(entities[6].QuestionnaireId, "PARENT", FixedClock.Now.UtcDateTime.AddDays(-1), "fixture-new");latest.QuestionnaireVersionId = Guid.Parse("60000000-0000-4000-8000-000000000099");entities.Add(latest);
    preview.Version.VersionStatus = "DRAFT";preview.AdditionalVersions.AddRange(entities);
    var catalog = await new QuestionnaireService(preview, new FixedClock()).ListAssignableAsync(default);
    var named = catalog.Select(form => form with { Title = titles[int.Parse(form.QuestionnaireId.ToString()[^12..])-20] }).ToArray();
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(named, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    Console.WriteLine("PASS: synthetic preview catalog exported from actual backend service.");
}

sealed class FixedClock : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 10, 9, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}
sealed class TestEnvironment(string name) : IWebHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "Phase21Tests";
    public string ContentRootPath { get; set; } = "";
    public string WebRootPath { get; set; } = "";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
sealed class FakeStore : IQuestionnaireStore
{
    public Guid CaseId => Case.CaseId;
    public CaseRecord Case { get; } = new() { CaseId = Guid.NewGuid(), CaseStatus = "WAITING_FORM" };
    public QuestionnaireVersion Version { get; } = new() { QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = Guid.NewGuid(),
        VersionStatus = "PUBLISHED", RespondentRole = "TEACHER", VersionNumber = "1.0.0" };
    public List<QuestionnaireTask> Tasks { get; } = new();
    public bool RejectInsert { get; set; }
    public List<QuestionnaireVersion> AdditionalVersions { get; } = new();
    public bool ReverseCatalog { get; set; }
    public Task<IReadOnlyList<QuestionnaireSummary>> ListAsync(CancellationToken ct, Func<QuestionnaireVersion, bool>? includeVersion = null)
    {
        var versions = new[] { Version }.Concat(AdditionalVersions).Where(v => v.VersionStatus == "PUBLISHED" && (includeVersion is null || includeVersion(v)));
        if (ReverseCatalog) versions = versions.Reverse();
        return Task.FromResult<IReadOnlyList<QuestionnaireSummary>>(versions.GroupBy(v => v.QuestionnaireId).Select(g =>
            new QuestionnaireSummary(g.Key, "SYNTH-" + g.Key.ToString("N"), "合成問卷", g.Select(v =>
                new QuestionnaireVersionSummary(v.QuestionnaireVersionId, v.RespondentRole, v.VersionNumber, v.VersionStatus)
                { PublishedAtUtc = v.PublishedAtUtc }).ToArray())).ToArray());
    }
    public Task<bool> CaseExistsAsync(Guid id, CancellationToken ct) => Task.FromResult(id == CaseId);
    public Task<QuestionnaireVersion?> FindVersionAsync(Guid id, CancellationToken ct) => Task.FromResult(id == Version.QuestionnaireVersionId ? Version : null);
    public Task<bool> AssignmentExistsAsync(Guid id, Guid questionnaire, string role, uint round, CancellationToken ct) => Task.FromResult(
        Tasks.Any(t => t.CaseId == id && t.QuestionnaireId == questionnaire && t.RespondentRole == role && t.AssignmentRound == round));
    public Task<bool> InsertAsync(QuestionnaireTask task, CancellationToken ct)
    {
        if (RejectInsert) return Task.FromResult(false);
        Tasks.Add(task); return Task.FromResult(true);
    }
    public Task<IReadOnlyList<CaseTaskResponse>> ListTasksAsync(Guid id, CancellationToken ct) => Task.FromResult<IReadOnlyList<CaseTaskResponse>>(
        Tasks.Where(t => t.CaseId == id).Select(t => new CaseTaskResponse(t.TaskId, t.CaseId, t.QuestionnaireId,
            t.QuestionnaireVersionId, "SNAP-IV", "1.0.0", t.RespondentRole, t.AssignmentRound, t.IsRequired,
            t.TaskStatus, t.CreatedAtUtc, t.UpdatedAtUtc, t.SubmittedAtUtc)).ToArray());
}

sealed record LegacyVersion(Guid QuestionnaireVersionId, string RespondentRole, string VersionNumber, string VersionStatus);
sealed record LegacyForm(Guid QuestionnaireId, string QuestionnaireCode, string Title, IReadOnlyList<LegacyVersion> Versions);
