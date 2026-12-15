using System.Text.Json.Nodes;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Questionnaires;
using Microsoft.EntityFrameworkCore;

internal static class SyntheticQuestionnaireImportChecks
{
    internal static async Task RunAsync(DbContextOptions<ApplicationDbContext> options, FixtureIds ids,
        Action<bool, string> check)
    {
        var directory = Path.GetFullPath("EarlyInterventionCare.Api/wwwroot/forms");
        await using var db = new ApplicationDbContext(options);
        var original = await db.QuestionnaireVersions.AsNoTracking().SingleAsync(v => v.QuestionnaireVersionId == ids.Version);
        var countBefore = await db.QuestionnaireTasks.CountAsync();

        check(await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (10, 0), "imports ten synthetic role versions");
        db.ChangeTracker.Clear();
        check(await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (0, 10),
            "repeat import recognizes MySQL-normalized JSON without duplicate rows");
        check(await db.QuestionnaireTasks.CountAsync() == countBefore, "import does not assign tasks");
        var rows = await db.QuestionnaireVersions.AsNoTracking().Where(v => v.VersionNumber.StartsWith("synth-")).ToListAsync();
        check(rows.Count == 10 && rows.Count(v => v.RespondentRole == "PARENT") == 5 &&
            rows.Count(v => v.RespondentRole == "TEACHER") == 5 &&
            rows.All(v => v.VersionStatus == "PUBLISHED" && v.PublishedAtUtc != null &&
                JsonNode.Parse(v.DefinitionSnapshot)!["syntheticAcceptanceOnly"]!.GetValue<bool>()),
            "all ten versions are published with the catalog roles and synthetic acceptance marking");
        check(rows.GroupBy(v => v.QuestionnaireId).Count() == 5 &&
            rows.GroupBy(v => v.QuestionnaireId).All(group => group.Select(v => v.RespondentRole).Order().SequenceEqual(["PARENT", "TEACHER"])),
            "each questionnaire has separate parent and teacher versions");
        var unchanged = await db.QuestionnaireVersions.AsNoTracking().SingleAsync(v => v.QuestionnaireVersionId == ids.Version);
        check(unchanged.DefinitionSnapshot == original.DefinitionSnapshot && unchanged.VersionStatus == original.VersionStatus,
            "existing published version is unchanged");

        var staging = Directory.CreateTempSubdirectory("earlycare-form-conflict-");
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
                File.Copy(file, Path.Combine(staging.FullName, Path.GetFileName(file)));
            var changed = Path.Combine(staging.FullName, "fjuh_school.json");
            var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(changed))!;
            snapshot["instructions"] = "Changed synthetic collision fixture";
            await File.WriteAllTextAsync(changed, snapshot.ToJsonString());
            var rejected = false;
            try { await SyntheticQuestionnaireImport.ImportAsync(db, staging.FullName); }
            catch (InvalidOperationException error) when (error.Message == "IMPORT_EXISTING_VERSION_CONFLICT") { rejected = true; }
            check(rejected && await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (0, 10),
                "same key with changed snapshot is rejected and the original remains intact");
        }
        finally
        {
            foreach (var file in staging.EnumerateFiles()) file.Delete();
            staging.Delete();
        }

        var service = new QuestionnaireService(new EfQuestionnaireStore(db), TimeProvider.System);
        var assignable = (await service.ListAssignableAsync(default)).SelectMany(form => form.Versions).ToArray();
        check(rows.All(v => assignable.Any(item => item.QuestionnaireVersionId == v.QuestionnaireVersionId)),
            "all ten imported versions appear in the formal assignment catalog");
        var record = await db.Cases.SingleAsync(c => c.CaseId == ids.Case);
        record.CurrentAssignmentRound = 1;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var requests = rows.Select(row => new AssignQuestionnaireRequest
        {
            QuestionnaireVersionId = row.QuestionnaireVersionId, RespondentRole = row.RespondentRole,
            AssignmentRound = 1, IsRequired = true
        }).ToArray();
        var first = await service.AssignBatchAsync(ids.Case, ids.Organization, requests, default);
        var retry = await service.AssignBatchAsync(ids.Case, ids.Organization, requests, default);
        check(!first.Replayed && retry.Replayed && first.Items.Count == 10 && retry.Items.Count == 10,
            "ten-role batch assignment is atomic and an identical retry replays the saved tasks");
        var tasks = await service.ListTasksAsync(ids.Case);
        check(rows.All(row => tasks.Any(task => task.QuestionnaireVersionId == row.QuestionnaireVersionId &&
            task.RespondentRole == row.RespondentRole && task.TaskStatus == "PENDING")),
            "formal assignment service creates one pending task per code and role");
    }
}
