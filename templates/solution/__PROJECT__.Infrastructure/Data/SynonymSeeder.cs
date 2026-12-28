using System.Text;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace __PROJECT__.Infrastructure.Data;

public static class SynonymSeeder
{
    public static async Task EnsureAsync(
        __PROJECT__DbContext context,
        string auditConnectionString,
        CancellationToken cancellationToken = default)
    {
        var auditBuilder = new SqlConnectionStringBuilder(auditConnectionString);
        var auditDatabase = auditBuilder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(auditDatabase))
        {
            return;
        }

        var safeDatabase = auditDatabase.Replace("]", "]]", StringComparison.Ordinal);
        var safeDatabaseSql = safeDatabase.Replace("'", "''", StringComparison.Ordinal);
        var expectedDatabase = auditDatabase.Replace("'", "''", StringComparison.Ordinal);

        var sql = new StringBuilder()
            .AppendLine($"DECLARE @expectedAuditDb sysname = N'{expectedDatabase}';")
            .AppendLine("""
                DECLARE @synonymName sysname;
                DECLARE @expectedTarget nvarchar(400);
                DECLARE @dropSql nvarchar(max);
                DECLARE @createSql nvarchar(max);
                DECLARE synonymCursor CURSOR LOCAL FAST_FORWARD FOR
                    SELECT N'tb_audit_trail'
                    UNION ALL SELECT N'tb_audit_trail_detail'
                    UNION ALL SELECT N'tb_log';
                OPEN synonymCursor;
                FETCH NEXT FROM synonymCursor INTO @synonymName;
                WHILE @@FETCH_STATUS = 0
                BEGIN
                    SET @expectedTarget = LOWER(CONCAT(@expectedAuditDb, N'.dbo.', @synonymName));
                    IF EXISTS (
                        SELECT 1
                        FROM sys.synonyms s
                        WHERE s.schema_id = SCHEMA_ID(N'dbo')
                          AND s.name = @synonymName
                          AND LOWER(REPLACE(REPLACE(s.base_object_name, N'[', N''), N']', N'')) <> @expectedTarget
                    )
                    BEGIN
                        SET @dropSql = N'DROP SYNONYM [dbo].' + QUOTENAME(@synonymName);
                        EXEC(@dropSql);
                    END;

                    IF NOT EXISTS (
                        SELECT 1
                        FROM sys.synonyms s
                        WHERE s.schema_id = SCHEMA_ID(N'dbo')
                          AND s.name = @synonymName
                    )
                    BEGIN
                        SET @createSql = N'CREATE SYNONYM [dbo].' + QUOTENAME(@synonymName)
                            + N' FOR [' + N'__SAFE_DATABASE__' + N'].[dbo].' + QUOTENAME(@synonymName);
                        EXEC(@createSql);
                    END;

                    FETCH NEXT FROM synonymCursor INTO @synonymName;
                END;
                CLOSE synonymCursor;
                DEALLOCATE synonymCursor;
                """.Replace("__SAFE_DATABASE__", safeDatabaseSql))
            .ToString();

        await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }
}
