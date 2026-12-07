using EarlyInterventionCare.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

internal static class V2SchemaChecks
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static async Task VerifyAsync(ApplicationDbContext db)
    {
        var migrations = db.GetService<IMigrationsAssembly>();
        var provider = db.Database.ProviderName ?? throw new InvalidOperationException("V2_SCHEMA_PROVIDER_MISSING");
        var operations = migrations.Migrations.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => migrations.CreateMigration(pair.Value, provider).UpOperations).ToArray();
        var tables = operations.OfType<CreateTableOperation>().ToArray();
        var columns = tables.SelectMany(table => table.Columns.Select(column => (Table: table.Name, column.Name)))
            .Concat(operations.OfType<AddColumnOperation>().Select(column => (column.Table, column.Name))).ToArray();
        var indexes = operations.OfType<CreateIndexOperation>()
            .Select(index => (index.Table, index.Name, index.Columns, Unique: index.IsUnique))
            .Concat(tables.Where(table => table.PrimaryKey is not null)
                .Select(table => (table.Name, "PRIMARY", table.PrimaryKey!.Columns, true))
                .Select(key => (Table: key.Name, Name: key.Item2, key.Columns, Unique: key.Item4))).ToArray();
        if (tables.Length == 0 || columns.Length == 0 || indexes.Length == 0)
            throw new InvalidOperationException("V2_SCHEMA_EXPECTATIONS_MISSING");

        await db.Database.OpenConnectionAsync();
        try
        {
            var actualTables = await ReadAsync(db, "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = @schema AND TABLE_TYPE = 'BASE TABLE'", 1);
            var actualColumns = await ReadAsync(db, "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @schema", 2);
            var actualIndexes = await ReadAsync(db, """
                SELECT TABLE_NAME, INDEX_NAME, COLUMN_NAME, NON_UNIQUE
                FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = @schema
                ORDER BY TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX
                """, 4);

            foreach (var table in tables)
                if (!actualTables.Any(row => Names.Equals(row[0], table.Name)))
                    throw new InvalidOperationException($"V2_SCHEMA_TABLE_MISMATCH: {table.Name}");
            foreach (var column in columns)
                if (!actualColumns.Any(row => Names.Equals(row[0], column.Table) && Names.Equals(row[1], column.Name)))
                    throw new InvalidOperationException($"V2_SCHEMA_COLUMN_MISMATCH: {column.Table}.{column.Name}");
            foreach (var index in indexes)
            {
                var rows = actualIndexes.Where(row => Names.Equals(row[0], index.Table) && Names.Equals(row[1], index.Name)).ToArray();
                if (!rows.Select(row => row[2]).SequenceEqual(index.Columns, Names) ||
                    rows.Any(row => row[3] != (index.Unique ? "0" : "1")))
                    throw new InvalidOperationException($"V2_SCHEMA_INDEX_MISMATCH: {index.Table}.{index.Name}");
            }
            Console.WriteLine($"SCHEMA ONLY PASS: 11 migrations; {tables.Length} tables, {columns.Length} columns, {indexes.Length} indexes checked.");
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static async Task<List<string[]>> ReadAsync(ApplicationDbContext db, string sql, int width)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        var schema = command.CreateParameter();
        schema.ParameterName = "@schema";
        schema.Value = V2DatabaseGuard.Database;
        command.Parameters.Add(schema);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string[]>();
        while (await reader.ReadAsync())
            rows.Add(Enumerable.Range(0, width).Select(i => Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? "").ToArray());
        return rows;
    }
}
