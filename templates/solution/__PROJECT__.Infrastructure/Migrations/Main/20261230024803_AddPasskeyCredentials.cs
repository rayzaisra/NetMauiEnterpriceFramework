using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace __PROJECT__.Infrastructure.Migrations.Main
{
    /// <inheritdoc />
    public partial class AddPasskeyCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "aa_guid",
                table: "um_user_webauthn_credential",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "attestation_format",
                table: "um_user_webauthn_credential",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "created_by_ip",
                table: "um_user_webauthn_credential",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cred_type",
                table: "um_user_webauthn_credential",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "friendly_name",
                table: "um_user_webauthn_credential",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "revoked_by",
                table: "um_user_webauthn_credential",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "revoked_date",
                table: "um_user_webauthn_credential",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "transports_json",
                table: "um_user_webauthn_credential",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "user_handle",
                table: "um_user_webauthn_credential",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "um_user_webauthn_challenge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    purpose = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    challenge = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    options_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    step_up_grant_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    expires_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    used_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_by_ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_um_user_webauthn_challenge", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_challenge_expires_at",
                table: "um_user_webauthn_challenge",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_challenge_step_up_grant_hash",
                table: "um_user_webauthn_challenge",
                column: "step_up_grant_hash");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_challenge_user_id",
                table: "um_user_webauthn_challenge",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_um_user_webauthn_challenge_user_id_purpose_used_at",
                table: "um_user_webauthn_challenge",
                columns: new[] { "user_id", "purpose", "used_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "um_user_webauthn_challenge");

            migrationBuilder.DropColumn(
                name: "aa_guid",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "attestation_format",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "created_by_ip",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "cred_type",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "friendly_name",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "revoked_by",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "revoked_date",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "transports_json",
                table: "um_user_webauthn_credential");

            migrationBuilder.DropColumn(
                name: "user_handle",
                table: "um_user_webauthn_credential");
        }
    }
}
