using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.Questionnaires;

internal static class SyntheticQuestionnaireImport
{
    internal const string Command = "--import-synthetic-questionnaire-versions";
    private const string PreviewSchema = "earlycare_three_way_v2_acceptance_synthetic";
    private static readonly Dictionary<(string Code, string Role), string> Allowed = new()
    {
        [("SNAP_IV", "PARENT")] = "snap_iv.json",
        [("SNAP_IV", "TEACHER")] = "snap_iv_teacher_technical.json",
        [("CLANCY", "PARENT")] = "clancy.json",
        [("CLANCY", "TEACHER")] = "clancy_teacher_technical.json",
        [("FJUH_INTAKE", "PARENT")] = "fjuh_intake.json",
        [("FJUH_INTAKE", "TEACHER")] = "fjuh_intake_teacher_technical.json",
        [("FJUH_SATISFACTION", "PARENT")] = "fjuh_satisfaction.json",
        [("FJUH_SATISFACTION", "TEACHER")] = "fjuh_satisfaction_teacher_technical.json",
        [("FJUH_SCHOOL", "PARENT")] = "fjuh_school_parent_technical.json",
        [("FJUH_SCHOOL", "TEACHER")] = "fjuh_school.json"
    };

    internal static async Task<int> RunAsync(string[] args)
    {
        var stage = "target";
        try
        {
            if (args.Length != 1 ||
                !Guid.TryParse(Environment.GetEnvironmentVariable("EARLYCARE_IMPORT_MYSQL_UUID"), out var expectedUuid) ||
                expectedUuid == Guid.Empty)
                throw new InvalidOperationException("IMPORT_EXPLICIT_TARGET_REQUIRED");

            var connection = new MySqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("EARLYCARE_IMPORT_CONNECTION") ?? "");
            if (!IsApprovedTarget(connection))
                throw new InvalidOperationException("IMPORT_TARGET_REJECTED");

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0, 46))).Options;
            await using var db = new ApplicationDbContext(options);
            await db.Database.OpenConnectionAsync();
            await using var identity = db.Database.GetDbConnection().CreateCommand();
            identity.CommandText = "SELECT @@server_uuid;";
            if (!Guid.TryParse(Convert.ToString(await identity.ExecuteScalarAsync()), out var actualUuid) || actualUuid != expectedUuid)
                throw new InvalidOperationException("IMPORT_SERVER_UUID_MISMATCH");

            stage = "schema";
            if ((await db.Database.GetPendingMigrationsAsync()).Any())
                throw new InvalidOperationException("IMPORT_SCHEMA_NOT_READY");

            stage = "import";
            var result = await ImportAsync(db, Path.Combine(AppContext.BaseDirectory, "wwwroot", "forms"));
            Console.WriteLine($"Synthetic acceptance only: {result.Created} published; {result.Existing} already present.");
            return 0;
        }
        catch (Exception error)
        {
            // Report operation errors without printing connection strings, SQL parameters, or file content.
            var reason = error is InvalidOperationException && error.Message.StartsWith("IMPORT_", StringComparison.Ordinal)
                ? error.Message : error.GetType().Name;
            Console.Error.WriteLine($"Synthetic questionnaire import failed at {stage} ({reason}).");
            return 1;
        }
    }

    internal static bool IsApprovedTarget(MySqlConnectionStringBuilder connection) =>
        connection.Server == "127.0.0.1" &&
        (connection.Port == 33386 && connection.Database == PreviewSchema ||
            connection.Port is 33376 or 33377 or 33378 &&
            connection.Database.StartsWith("earlycare_parent_acceptance_", StringComparison.Ordinal)) &&
        !string.IsNullOrWhiteSpace(connection.UserID) && !connection.UserID.Equals("root", StringComparison.OrdinalIgnoreCase) &&
        connection.ConnectionProtocol == MySqlConnectionProtocol.Sockets &&
        connection.ServerRedirectionMode == MySqlServerRedirectionMode.Disabled;

    internal static async Task<(int Created, int Existing)> ImportAsync(ApplicationDbContext db, string directory)
    {
        var catalog = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "catalog.json")))!.AsArray();
        if (catalog.Count != Allowed.Count)
            throw new InvalidOperationException("IMPORT_CATALOG_MISMATCH");

        var seen = new HashSet<(string Code, string Role)>();
        var validator = new QuestionnaireService(new EfQuestionnaireStore(db), TimeProvider.System);
        var now = DateTime.UtcNow;
        var created = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        foreach (var item in catalog)
        {
            var code = item?["code"]?.GetValue<string>() ?? "";
            var role = item?["role"]?.GetValue<string>() ?? "";
            if (!Allowed.TryGetValue((code, role), out var file) || !seen.Add((code, role)) ||
                item?["file"]?.GetValue<string>() != file)
                throw new InvalidOperationException("IMPORT_CATALOG_MISMATCH");

            var title = item["title"]?.GetValue<string>();
            var sourceVersion = item["version"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(title) || title.Length > 150 ||
                string.IsNullOrWhiteSpace(sourceVersion) || sourceVersion.Length > 26 ||
                sourceVersion.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
                throw new InvalidOperationException("IMPORT_VERSION_METADATA");

            var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(directory, file)))!.AsObject();
            if (snapshot["schemaVersion"]?.GetValue<string>() != "forms-v2" ||
                snapshot["questionnaireCode"]?.GetValue<string>() != code ||
                snapshot["respondentRole"]?.GetValue<string>() != role ||
                snapshot["versionNumber"]?.GetValue<string>() != sourceVersion ||
                snapshot["title"]?.GetValue<string>() != title ||
                snapshot["questions"]?.AsArray().Count != item["questionCount"]?.GetValue<int>() ||
                snapshot.ContainsKey("syntheticAcceptanceOnly"))
                throw new InvalidOperationException("IMPORT_SNAPSHOT_MISMATCH");

            snapshot["syntheticAcceptanceOnly"] = true;
            var questionnaire = db.Questionnaires.Local.SingleOrDefault(row => row.QuestionnaireCode == code)
                ?? await db.Questionnaires.SingleOrDefaultAsync(row => row.QuestionnaireCode == code);
            if (questionnaire is not null && questionnaire.QuestionnaireCode != code)
                throw new InvalidOperationException("IMPORT_QUESTIONNAIRE_CODE_CONFLICT");
            var version = new QuestionnaireVersion
            {
                QuestionnaireVersionId = Guid.NewGuid(), QuestionnaireId = questionnaire?.QuestionnaireId ?? Guid.NewGuid(),
                RespondentRole = role, VersionNumber = "synth-" + sourceVersion, VersionStatus = "PUBLISHED",
                DefinitionSnapshot = snapshot.ToJsonString(), CreatedAtUtc = now, PublishedAtUtc = now
            };
            if (!validator.IsFormalVersion(version))
                throw new InvalidOperationException("IMPORT_VERSION_NOT_ASSIGNABLE");

            var existing = await db.QuestionnaireVersions.SingleOrDefaultAsync(row =>
                row.QuestionnaireId == version.QuestionnaireId && row.RespondentRole == version.RespondentRole &&
                row.VersionNumber == version.VersionNumber);
            if (existing is not null)
            {
                if (existing.VersionStatus != "PUBLISHED" || existing.PublishedAtUtc is null ||
                    existing.ScoringDefinition is not null ||
                    !JsonNode.DeepEquals(JsonNode.Parse(existing.DefinitionSnapshot), snapshot))
                    throw new InvalidOperationException("IMPORT_EXISTING_VERSION_CONFLICT");
                continue;
            }

            if (questionnaire is null)
                db.Questionnaires.Add(new Questionnaire
                {
                    QuestionnaireId = version.QuestionnaireId, QuestionnaireCode = code, Title = title, CreatedAtUtc = now
                });
            db.QuestionnaireVersions.Add(version);
            created++;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (created, catalog.Count - created);
    }
}
