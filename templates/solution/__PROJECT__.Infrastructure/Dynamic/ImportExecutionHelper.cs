using System.Data;

using Microsoft.Data.SqlClient;

namespace __PROJECT__.Infrastructure.Dynamic;

public static class ImportExecutionHelper
{
    public static async Task<HashSet<string>> GetTableColumnsAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string tableName,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = new SqlCommand(
            "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = @table",
            connection,
            transaction)
        {
            CommandTimeout = commandTimeoutSeconds,
        };
        command.Parameters.AddWithValue("@table", tableName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    public static async Task<List<string>> GetKeyColumnsAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string tableName,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        var columns = new List<string>();
        await using var command = new SqlCommand(
            "SELECT field_name FROM dbo.tb_parameter_system_detail " +
            "WHERE table_name = @table AND field_key = 1 ORDER BY order_seq",
            connection,
            transaction)
        {
            CommandTimeout = commandTimeoutSeconds,
        };
        command.Parameters.AddWithValue("@table", tableName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(0))
            {
                columns.Add(reader.GetString(0));
            }
        }

        return columns;
    }

    public static bool ShouldUseUpsert(
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> mappedColumns)
    {
        if (keyColumns.Count == 0)
        {
            return false;
        }

        var mapped = mappedColumns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return keyColumns.All(mapped.Contains);
    }

    public static async Task<int> ExecuteRowsAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<List<string?>> rows,
        IReadOnlyList<string> keyColumns,
        bool upsert,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        if (columns.Count == 0 || rows.Count == 0)
        {
            return 0;
        }

        var quotedTable = $"[dbo].{Quote(tableName)}";
        var columnList = string.Join(", ", columns.Select(Quote));
        var placeholders = string.Join(", ", columns.Select((_, index) => $"@c{index}"));
        var insertSql = $"INSERT INTO {quotedTable} ({columnList}) VALUES ({placeholders})";
        var keyColumnSet = upsert
            ? keyColumns.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mappedKeyColumns = columns
            .Select((column, index) => new { Column = column, Index = index })
            .Where(e => keyColumnSet.Contains(e.Column))
            .ToList();
        var nonKeyColumns = columns
            .Select((column, index) => new { Column = column, Index = index })
            .Where(e => !keyColumnSet.Contains(e.Column))
            .ToList();

        string? upsertSql = null;
        if (upsert && mappedKeyColumns.Count > 0)
        {
            var where = string.Join(" AND ", mappedKeyColumns.Select(e => $"{Quote(e.Column)} = @c{e.Index}"));
            if (nonKeyColumns.Count > 0)
            {
                var sets = string.Join(", ", nonKeyColumns.Select(e => $"{Quote(e.Column)} = @c{e.Index}"));
                upsertSql = $"UPDATE {quotedTable} SET {sets} WHERE {where}; " +
                            $"IF @@ROWCOUNT = 0 BEGIN {insertSql}; END";
            }
            else
            {
                upsertSql = $"IF NOT EXISTS (SELECT 1 FROM {quotedTable} WHERE {where}) " +
                            $"BEGIN {insertSql}; END";
            }
        }

        var commandText = upsertSql ?? insertSql;
        var imported = 0;
        await using var command = new SqlCommand(commandText, connection, transaction)
        {
            CommandTimeout = commandTimeoutSeconds,
        };
        for (var index = 0; index < columns.Count; index++)
        {
            command.Parameters.Add(new SqlParameter($"@c{index}", SqlDbType.NVarChar, -1));
        }

        foreach (var row in rows)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                command.Parameters[index].Value = index < row.Count
                    ? (object?)row[index] ?? DBNull.Value
                    : DBNull.Value;
            }

            await command.ExecuteNonQueryAsync(cancellationToken);
            imported++;
        }

        return imported;
    }

    private static string Quote(string identifier)
        => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";
}
