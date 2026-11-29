using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCasePrimaryContactDraft : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A database that already has this column must be reconciled before applying this migration.
            migrationBuilder.AddColumn<uint>(
                name: "revision",
                table: "cases",
                type: "int unsigned",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<string>(
                name: "national_id",
                table: "cases",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "cases",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "organization_id",
                table: "cases",
                type: "char(36)",
                nullable: true,
                collation: "ascii_bin")
                .Annotation("MySql:CharSet", "ascii");

            migrationBuilder.CreateTable(
                name: "guardians",
                columns: table => new
                {
                    guardian_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    organization_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    parent_user_id = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    display_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: true, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    phone = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    revision = table.Column<uint>(type: "int unsigned", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guardians", x => x.guardian_id);
                    table.ForeignKey(
                        name: "FK_guardians_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "organization_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_guardians_users_parent_user_id",
                        column: x => x.parent_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "case_guardians",
                columns: table => new
                {
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    guardian_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    relationship = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    is_primary_contact = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    link_status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    bound_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    active_case_id = table.Column<Guid>(type: "char(36)", nullable: true, computedColumnSql: "CASE WHEN link_status = 'ACTIVE' AND is_primary_contact = 1 THEN case_id ELSE NULL END", stored: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revoked_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_case_guardians", x => new { x.case_id, x.guardian_id });
                    table.ForeignKey(
                        name: "FK_case_guardians_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_case_guardians_guardians_guardian_id",
                        column: x => x.guardian_id,
                        principalTable: "guardians",
                        principalColumn: "guardian_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateIndex(
                name: "IX_cases_organization_id",
                table: "cases",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_guardians_guardian_id",
                table: "case_guardians",
                column: "guardian_id");

            migrationBuilder.CreateIndex(
                name: "uq_case_guardians_active_case",
                table: "case_guardians",
                column: "active_case_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_guardians_organization_id_parent_user_id",
                table: "guardians",
                columns: new[] { "organization_id", "parent_user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_guardians_parent_user_id",
                table: "guardians",
                column: "parent_user_id");

            migrationBuilder.CreateIndex(
                name: "uq_guardians_organization_phone",
                table: "guardians",
                columns: new[] { "organization_id", "phone" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_cases_organizations_organization_id",
                table: "cases",
                column: "organization_id",
                principalTable: "organizations",
                principalColumn: "organization_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_cases_organizations_organization_id",
                table: "cases");

            migrationBuilder.DropTable(
                name: "case_guardians");

            migrationBuilder.DropTable(
                name: "guardians");

            migrationBuilder.DropIndex(
                name: "IX_cases_organization_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "address",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "organization_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "national_id",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "cases");
        }
    }
}
