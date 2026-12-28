using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace __PROJECT__.Infrastructure.Migrations.Main
{
    /// <inheritdoc />
    public partial class SecurityHardeningFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "lockout_level",
                table: "um_user_app_flag",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "lockout_until",
                table: "um_user_app_flag",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "um_user_app_flag",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "um_user_app",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "um_menu",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "tb_screen_menu",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "purpose",
                table: "tb_password_reset_token",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "RESET");

            migrationBuilder.AddColumn<string>(
                name: "key_hash",
                table: "tb_parameter_sytem_temporary",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "key_value",
                table: "tb_parameter_sytem_temporary",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "tb_parameter_sytem_temporary",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "tb_parameter_system_detail",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "claimed_at",
                table: "tb_email_outbox",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claimed_by",
                table: "tb_email_outbox",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "locked_until",
                table: "tb_email_outbox",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_version",
                table: "rf_default_value",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.CreateTable(
                name: "tb_export_job",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    job_type = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    file_name = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    expires_date = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_export_job", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tb_idempotency_key",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    method = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    path = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    request_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    status_code = table.Column<int>(type: "int", nullable: false),
                    response_body = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    expires_date = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_idempotency_key", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tb_login_2fa_challenge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    challenge_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    otp_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    expires_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    used_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    attempt_count = table.Column<int>(type: "int", nullable: false),
                    created_by_ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_login_2fa_challenge", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "um_user_browser_session",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    browser_id = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    session_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    is_active = table.Column<bool>(type: "bit", nullable: true),
                    last_activity = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ended_date = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_um_user_browser_session", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "um_user_password_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    password_hash = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    created_by = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_um_user_password_history", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "um_user_webauthn_credential",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    credential_id = table.Column<byte[]>(type: "varbinary(1024)", maxLength: 1024, nullable: false),
                    public_key = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    sign_count = table.Column<long>(type: "bigint", nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    last_used_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    is_active = table.Column<bool>(type: "bit", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_um_user_webauthn_credential", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_temp_user_app_pending_user_id",
                table: "temp_user_app_pending",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_temp_group_app_pending_group_id",
                table: "temp_group_app_pending",
                column: "group_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_parameter_sytem_temporary_table_name_key_hash",
                table: "tb_parameter_sytem_temporary",
                columns: new[] { "table_name", "key_hash" },
                unique: true,
                filter: "[key_hash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_tb_email_outbox_status_locked_until",
                table: "tb_email_outbox",
                columns: new[] { "status", "locked_until" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_export_job_expires_date",
                table: "tb_export_job",
                column: "expires_date");

            migrationBuilder.CreateIndex(
                name: "IX_tb_export_job_user_id_status",
                table: "tb_export_job",
                columns: new[] { "user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_idempotency_key_expires_date",
                table: "tb_idempotency_key",
                column: "expires_date");

            migrationBuilder.CreateIndex(
                name: "IX_tb_idempotency_key_user_id_method_path_key",
                table: "tb_idempotency_key",
                columns: new[] { "user_id", "method", "path", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_login_2fa_challenge_challenge_hash",
                table: "tb_login_2fa_challenge",
                column: "challenge_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_login_2fa_challenge_expires_at",
                table: "tb_login_2fa_challenge",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_tb_login_2fa_challenge_user_id",
                table: "tb_login_2fa_challenge",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_browser_session_browser_id",
                table: "um_user_browser_session",
                column: "browser_id",
                unique: true,
                filter: "[is_active] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_browser_session_session_id",
                table: "um_user_browser_session",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_browser_session_user_id",
                table: "um_user_browser_session",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_password_history_user_id_created_date",
                table: "um_user_password_history",
                columns: new[] { "user_id", "created_date" });

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_credential_credential_id",
                table: "um_user_webauthn_credential",
                column: "credential_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_credential_user_id",
                table: "um_user_webauthn_credential",
                column: "user_id");

            migrationBuilder.Sql("""
                UPDATE [dbo].[tb_password_reset_token]
                SET [purpose] = N'RESET'
                WHERE [purpose] IS NULL OR LTRIM(RTRIM([purpose])) = N'';

                UPDATE [dbo].[rf_notification_type]
                SET [long_text] = N'A password reset was requested.'
                WHERE [id] = N'33333333-3333-3333-3333-333333333333'
                  AND [long_text] LIKE N'%Link:%';

                UPDATE [dbo].[rf_notification_type]
                SET [href] = NULL
                WHERE [id] = N'33333333-3333-3333-3333-333333333333'
                  AND [href] IS NOT NULL;

                UPDATE [dbo].[um_user_app]
                SET [last_password_change_date] = DATEADD(day, -7, GETDATE())
                WHERE [last_password_change_date] IS NULL;

                UPDATE [dbo].[um_user_app_flag]
                SET [last_password_changed_date] = DATEADD(day, -7, GETDATE())
                WHERE [last_password_changed_date] IS NULL;
                """);

            migrationBuilder.Sql("""
                DECLARE @expiryDays nvarchar(1000) =
                    (SELECT TOP (1) [def_value] FROM [dbo].[rf_default_value] WHERE [def_code] = N'V030');
                DECLARE @warningDays nvarchar(1000) =
                    (SELECT TOP (1) [def_value] FROM [dbo].[rf_default_value] WHERE [def_code] = N'V031');

                IF NOT EXISTS (SELECT 1 FROM [dbo].[rf_default_value] WHERE [def_code] = N'PWDEXDAY')
                BEGIN
                    INSERT INTO [dbo].[rf_default_value]
                        ([def_code], [def_name], [def_value], [is_active], [is_deleted], [status_approval], [created_by], [created_date])
                    VALUES
                        (N'PWDEXDAY', N'Password expiry days', ISNULL(NULLIF(@expiryDays, N''), N'30'), 1, 0, 4, N'system', GETDATE());
                END;

                IF NOT EXISTS (SELECT 1 FROM [dbo].[rf_default_value] WHERE [def_code] = N'PWDWARNDAY')
                BEGIN
                    INSERT INTO [dbo].[rf_default_value]
                        ([def_code], [def_name], [def_value], [is_active], [is_deleted], [status_approval], [created_by], [created_date])
                    VALUES
                        (N'PWDWARNDAY', N'Password warning days before expiry', ISNULL(NULLIF(@warningDays, N''), N'7'), 1, 0, 4, N'system', GETDATE());
                END;

                IF NOT EXISTS (SELECT 1 FROM [dbo].[rf_default_value] WHERE [def_code] = N'PWDHISTCNT')
                BEGIN
                    INSERT INTO [dbo].[rf_default_value]
                        ([def_code], [def_name], [def_value], [is_active], [is_deleted], [status_approval], [created_by], [created_date])
                    VALUES
                        (N'PWDHISTCNT', N'Password history count', N'5', 1, 0, 4, N'system', GETDATE());
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tb_export_job");

            migrationBuilder.DropTable(
                name: "tb_idempotency_key");

            migrationBuilder.DropTable(
                name: "tb_login_2fa_challenge");

            migrationBuilder.DropTable(
                name: "um_user_browser_session");

            migrationBuilder.DropTable(
                name: "um_user_password_history");

            migrationBuilder.DropTable(
                name: "um_user_webauthn_credential");

            migrationBuilder.DropIndex(
                name: "IX_temp_user_app_pending_user_id",
                table: "temp_user_app_pending");

            migrationBuilder.DropIndex(
                name: "IX_temp_group_app_pending_group_id",
                table: "temp_group_app_pending");

            migrationBuilder.DropIndex(
                name: "IX_tb_parameter_sytem_temporary_table_name_key_hash",
                table: "tb_parameter_sytem_temporary");

            migrationBuilder.DropIndex(
                name: "IX_tb_email_outbox_status_locked_until",
                table: "tb_email_outbox");

            migrationBuilder.DropColumn(
                name: "lockout_level",
                table: "um_user_app_flag");

            migrationBuilder.DropColumn(
                name: "lockout_until",
                table: "um_user_app_flag");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "um_user_app_flag");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "um_user_app");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "um_menu");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "tb_screen_menu");

            migrationBuilder.DropColumn(
                name: "purpose",
                table: "tb_password_reset_token");

            migrationBuilder.DropColumn(
                name: "key_hash",
                table: "tb_parameter_sytem_temporary");

            migrationBuilder.DropColumn(
                name: "key_value",
                table: "tb_parameter_sytem_temporary");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "tb_parameter_sytem_temporary");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "tb_parameter_system_detail");

            migrationBuilder.DropColumn(
                name: "claimed_at",
                table: "tb_email_outbox");

            migrationBuilder.DropColumn(
                name: "claimed_by",
                table: "tb_email_outbox");

            migrationBuilder.DropColumn(
                name: "locked_until",
                table: "tb_email_outbox");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "rf_default_value");
        }
    }
}
