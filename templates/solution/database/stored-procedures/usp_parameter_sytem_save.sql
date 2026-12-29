USE [__DB_NAME__];
GO

SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER PROCEDURE dbo.usp_parameter_sytem_save
    @tableName nvarchar(100),
    @createdBy nvarchar(100),
    @type nvarchar(20),
    @detailsJson nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @tableName NOT IN (N'rf_default_value', N'rf_email_provider', N'rf_email_template',
                          N'rf_files_upload_type', N'rf_group_access_report_set',
                          N'rf_message', N'tb_parameter_system', N'tb_parameter_system_detail',
                          N'tb_report_set', N'tb_screen_menu')
        THROW 51000, N'Table is not registered as a parameter.', 1;

    IF @type NOT IN (N'A', N'M', N'D')
        THROW 51001, N'Invalid approval type.', 1;

    DECLARE @keyValue nvarchar(450), @keyHash nvarchar(64), @existingId uniqueidentifier;
    SELECT TOP (1) @keyValue = LEFT(value, 450)
    FROM OPENJSON(@detailsJson)
    WITH (
        column_name nvarchar(100) '$.column_name',
        value nvarchar(max) '$.value'
    )
    WHERE column_name = N'__key';

    IF @keyValue IS NOT NULL
        SET @keyHash = LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varbinary(max), CONCAT(@tableName, NCHAR(31), @keyValue))), 2));

    BEGIN TRANSACTION;

    IF @keyHash IS NOT NULL
    BEGIN
        SELECT TOP (1) @existingId = id
        FROM dbo.tb_parameter_sytem_temporary WITH (UPDLOCK, HOLDLOCK)
        WHERE table_name = @tableName AND key_hash = @keyHash;

        IF @existingId IS NOT NULL
        BEGIN
            COMMIT TRANSACTION;
            SELECT @existingId AS TemporaryId;
            RETURN;
        END;
    END;

    DECLARE @id uniqueidentifier = NEWID();

    INSERT INTO dbo.tb_parameter_sytem_temporary
        (id, table_name, type, created_date, created_by, key_value, key_hash)
    VALUES (@id, @tableName, @type, GETDATE(), @createdBy, @keyValue, @keyHash);

    INSERT INTO dbo.tb_parameter_sytem_temporary_detail
        (tb_parameter_sytem_temporary_id, column_name, value, value_before)
    SELECT @id, column_name, value, value_before
    FROM OPENJSON(@detailsJson)
    WITH (
        column_name nvarchar(100) '$.column_name',
        value nvarchar(max) '$.value',
        value_before nvarchar(max) '$.value_before'
    );

    COMMIT TRANSACTION;

    SELECT @id AS TemporaryId;
END;
GO
