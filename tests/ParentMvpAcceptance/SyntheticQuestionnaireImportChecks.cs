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

        check(await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (5, 0), "imports five synthetic versions");
        db.ChangeTracker.Clear();
        check(await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (0, 5),
            "repeat import recognizes MySQL-normalized JSON without duplicate rows");
        check(await db.QuestionnaireTasks.CountAsync() == countBefore, "import does not assign tasks");
        var rows = await db.QuestionnaireVersions.AsNoTracking().Where(v => v.VersionNumber.StartsWith("synth-")).ToListAsync();
        check(rows.Count == 5 && rows.Count(v => v.RespondentRole == "PARENT") == 4 &&
            rows.Count(v => v.RespondentRole == "TEACHER") == 1 &&
            rows.All(v => v.VersionStatus == "PUBLISHED" && v.PublishedAtUtc != null &&
                JsonNode.Parse(v.DefinitionSnapshot)!["syntheticAcceptanceOnly"]!.GetValue<bool>()),
            "all five versions are published with the catalog roles and synthetic acceptance marking");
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
            check(rejected && await SyntheticQuestionnaireImport.ImportAsync(db, directory) == (0, 5),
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
            "all five imported versions appear in the formal assignment catalog");
        foreach (var row in rows)
            await service.AssignAsync(ids.Case, new AssignQuestionnaireRequest
            {
                QuestionnaireVersionId = row.QuestionnaireVersionId, RespondentRole = row.RespondentRole,
                AssignmentRound = 1, IsRequired = false
            }, formal: true);
        var tasks = await service.ListTasksAsync(ids.Case);
        check(rows.All(row => tasks.Any(task => task.QuestionnaireVersionId == row.QuestionnaireVersionId &&
            task.RespondentRole == row.RespondentRole && task.TaskStatus == "PENDING")),
            "formal assignment service creates a pending task for each imported version");
    }
}
