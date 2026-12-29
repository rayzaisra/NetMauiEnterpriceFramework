USE [__DB_NAME__];
GO

SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER PROCEDURE dbo.usp_parameter_sytem_detail_save
    @temporaryId uniqueidentifier,
    @detailsJson nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    IF NOT EXISTS (
        SELECT 1
        FROM dbo.tb_parameter_sytem_temporary WITH (UPDLOCK, ROWLOCK)
        WHERE id = @temporaryId)
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51002, N'Pending request not found.', 1;
    END;

    ;WITH Src AS (
        SELECT column_name, value, value_before
        FROM OPENJSON(@detailsJson)
        WITH (
            column_name nvarchar(100) '$.column_name',
            value nvarchar(max) '$.value',
            value_before nvarchar(max) '$.value_before'
        )
    )
    MERGE dbo.tb_parameter_sytem_temporary_detail AS T
    USING Src AS S
        ON T.tb_parameter_sytem_temporary_id = @temporaryId
       AND T.column_name = S.column_name
    WHEN MATCHED THEN
        UPDATE SET T.value = S.value, T.value_before = S.value_before
    WHEN NOT MATCHED THEN
        INSERT (tb_parameter_sytem_temporary_id, column_name, value, value_before)
        VALUES (@temporaryId, S.column_name, S.value, S.value_before);

    COMMIT TRANSACTION;
END;
GO
