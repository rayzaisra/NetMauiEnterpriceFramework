using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace __PROJECT__.Infrastructure.Migrations.Audit
{
    /// <inheritdoc />
    public partial class SecurityHardeningRateLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tb_rate_limit_counter",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    counter_key = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    period = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    count = table.Column<long>(type: "bigint", nullable: false),
                    expires_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_rate_limit_counter", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tb_rate_limit_counter_counter_key_period",
                table: "tb_rate_limit_counter",
                columns: new[] { "counter_key", "period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_rate_limit_counter_expires_at",
                table: "tb_rate_limit_counter",
                column: "expires_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tb_rate_limit_counter");
        }
    }
}
