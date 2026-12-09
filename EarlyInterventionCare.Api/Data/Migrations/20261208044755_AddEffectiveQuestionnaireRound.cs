using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEffectiveQuestionnaireRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "assignments_confirmed_at_utc",
                table: "cases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "current_assignment_round",
                table: "cases",
                type: "int unsigned",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cancellation_reason",
                table: "case_questionnaires",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_by_user_id",
                table: "case_questionnaires",
                type: "char(36)",
                nullable: true,
                collation: "ascii_bin")
                .Annotation("MySql:CharSet", "ascii");

            // Only the default first round is unambiguous. Leave every later-round case unconfirmed.
            migrationBuilder.Sql("""
                UPDATE cases AS c SET current_assignment_round = 1
                WHERE NOT EXISTS (
                    SELECT 1 FROM case_questionnaires AS t
                    WHERE t.case_id = c.case_id AND t.assignment_round <> 1
                );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_case_questionnaires_cancelled_by_user_id",
                table: "case_questionnaires",
                column: "cancelled_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_case_questionnaires_users_cancelled_by_user_id",
                table: "case_questionnaires",
                column: "cancelled_by_user_id",
                principalTable: "users",
                principalColumn: "user_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_case_questionnaires_users_cancelled_by_user_id",
                table: "case_questionnaires");

            migrationBuilder.DropIndex(
                name: "IX_case_questionnaires_cancelled_by_user_id",
                table: "case_questionnaires");

            migrationBuilder.DropColumn(
                name: "assignments_confirmed_at_utc",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "current_assignment_round",
                table: "cases");

            migrationBuilder.DropColumn(
                name: "cancellation_reason",
                table: "case_questionnaires");

            migrationBuilder.DropColumn(
                name: "cancelled_by_user_id",
                table: "case_questionnaires");
        }
    }
}
