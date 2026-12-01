using System.Diagnostics;
using MySqlConnector;

internal static class V2DatabaseGuard
{
    internal const uint Port = 33386;
    internal const string Database = "earlycare_three_way_v2_acceptance_synthetic";
    internal const string EnvironmentName = "ThreeWayV2Acceptance";
    private const string Image = @"C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqld.exe";

    internal static bool Requested(string[] args) => args.Contains("--v2-isolated") || args.Contains("--schema-only") || args.Contains("--medical-entry") || args.Contains("--three-party-flow") ||
        Environment.GetEnvironmentVariable("EARLYCARE_V2_ACCEPTANCE_ENV") is not null;

    internal static void ValidateTarget(MySqlConnectionStringBuilder connection)
    {
        if (connection.Server != "127.0.0.1" || connection.Port != Port || connection.Database != Database ||
            connection.UserID != "parent_acceptance_app" || connection.Password.Length != 0 || connection.Pooling)
            throw new InvalidOperationException("V2_DATABASE_TARGET_REJECTED");
    }

    internal static async Task<(MySqlConnectionStringBuilder Connection, string Manifest)> ConfirmAsync(string[] args)
    {
        var freshOnly = args.Contains("--schema-only") || args.Contains("--medical-entry") || args.Contains("--three-party-flow");
        var persistence = args.Contains("--verify-persistence") || args.Contains("--verify-forms-persistence");
        if (!args.Contains("--v2-isolated") ||
            (persistence && args.Length != 2) ||
            (freshOnly && args.Length != 2) ||
            args.Any(arg => arg is not ("--v2-isolated" or "--forms" or "--structured-checks" or "--verify-persistence" or "--verify-forms-persistence" or "--schema-only" or "--medical-entry" or "--three-party-flow")) ||
            Environment.GetEnvironmentVariable("EARLYCARE_V2_ACCEPTANCE_ENV") != EnvironmentName ||
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_SMTP_EMAIL")))
            throw new InvalidOperationException("V2_UNSAFE_TEST_MODE");

        var connection = new MySqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("EARLYCARE_PARENT_ACCEPTANCE_CONNECTION") ?? "");
        ValidateTarget(connection);
        if (!Guid.TryParseExact(Environment.GetEnvironmentVariable("EARLYCARE_V2_RUN_ID"), "N", out var id) ||
            !Guid.TryParseExact(Environment.GetEnvironmentVariable("EARLYCARE_V2_MYSQL_UUID"), "D", out var uuid) ||
            uuid == Guid.Empty || uuid == Guid.Parse("b2df38cb-e808-11f1-83eb-002b6705ca96") ||
            !int.TryParse(Environment.GetEnvironmentVariable("EARLYCARE_V2_MYSQL_PID"), out var pid) || pid <= 0 ||
            !long.TryParse(Environment.GetEnvironmentVariable("EARLYCARE_V2_MYSQL_START_TICKS"), out var ticks))
            throw new InvalidOperationException("V2_OWNERSHIP_EVIDENCE_MISSING");

        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), $"earlycare-three-way-v2-{id:N}"));
        var data = Path.Combine(root, "data");
        for (var directory = new DirectoryInfo(data); directory != null; directory = directory.Parent)
            if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("V2_DATADIR_REJECTED");

        var processStart = new DateTime(ticks, DateTimeKind.Utc);
        var created = Directory.GetCreationTimeUtc(root);
        if (created > processStart || DateTime.UtcNow - created > TimeSpan.FromHours(2))
            throw new InvalidOperationException("V2_DATADIR_NOT_FRESH");
        using var process = Process.GetProcessById(pid);

        void ConfirmProcess()
        {
            var pidPath = Path.Combine(data, "acceptance-instance.pid");
            var autoPath = Path.Combine(data, "auto.cnf");
            if (new[] { pidPath, autoPath }.Any(path => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) ||
                File.ReadAllText(pidPath).Trim() != pid.ToString() || File.GetLastWriteTimeUtc(pidPath) < processStart ||
                !File.ReadLines(autoPath).Where(line => line.StartsWith("server-uuid=", StringComparison.Ordinal))
                    .SequenceEqual(new[] { $"server-uuid={uuid:D}" }, StringComparer.OrdinalIgnoreCase) ||
                process.HasExited || process.StartTime.ToUniversalTime() != processStart ||
                !string.Equals(process.MainModule?.FileName, Image, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("V2_PROCESS_IDENTITY_MISMATCH");

            using var netstat = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netstat.exe"), "-ano -p tcp")
            {
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            }) ?? throw new InvalidOperationException("V2_LISTENER_CHECK_FAILED");
            var rows = netstat.StandardOutput.ReadToEnd().Split('\n').Select(line =>
                line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Where(fields => fields.Length == 5 && fields[0] == "TCP" &&
                    fields[1].EndsWith(":33386", StringComparison.Ordinal) && fields[3] == "LISTENING").ToArray();
            netstat.WaitForExit();
            if (netstat.ExitCode != 0 || rows.Length != 1 || rows[0][1] != "127.0.0.1:33386" ||
                rows[0][4] != pid.ToString() || process.HasExited)
                throw new InvalidOperationException("V2_LISTENER_IDENTITY_MISMATCH");
        }

        ConfirmProcess();
        // Use only whitelisted options, never pass through extra connection-string options.
        var password = Environment.GetEnvironmentVariable("EARLYCARE_V2_MYSQL_PASSWORD");
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("V2_CREDENTIAL_MISSING");
        Environment.SetEnvironmentVariable("EARLYCARE_V2_MYSQL_PASSWORD", null);
        connection = new MySqlConnectionStringBuilder
        {
            Server = "127.0.0.1", Port = Port, UserID = "parent_acceptance_app", Password = password, Pooling = false, ConnectionTimeout = 5
        };
        await using var identity = new MySqlConnection(connection.ConnectionString);
        await identity.OpenAsync();
        await using var command = identity.CreateCommand();
        command.CommandText = "SELECT @@server_uuid, @@port, @@datadir";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync() || !Guid.TryParse(reader.GetString(0), out var actualUuid) || actualUuid != uuid ||
                reader.GetInt32(1) != Port || !string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(reader.GetString(2))), data, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("V2_SERVER_IDENTITY_MISMATCH");
        }
        var manifest = Path.Combine(root, "fixture.json");
        command.CommandText = "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = @database";
        command.Parameters.AddWithValue("@database", Database);
        var databaseExists = Convert.ToInt64(await command.ExecuteScalarAsync()) != 0;
        if (persistence && (!databaseExists || !File.Exists(manifest)))
            throw new InvalidOperationException("V2_PERSISTENCE_REQUIRES_EXISTING_RUN");
        if (freshOnly && (databaseExists || Path.Exists(manifest)))
            throw new InvalidOperationException(args.Contains("--medical-entry") ? "V2_MEDICAL_TARGET_EXISTS" : "V2_SCHEMA_ONLY_TARGET_EXISTS");
        if (!freshOnly && databaseExists != File.Exists(manifest))
            throw new InvalidOperationException("V2_DATABASE_MANIFEST_MISMATCH");
        if (databaseExists && File.GetAttributes(manifest).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("V2_MANIFEST_REJECTED");

        ConfirmProcess();
        connection.Database = Database;
        return (connection, manifest);
    }
}
