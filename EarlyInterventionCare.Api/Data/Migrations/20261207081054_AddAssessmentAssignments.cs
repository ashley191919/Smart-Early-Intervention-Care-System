using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAssessmentAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assessment_assignment_sets",
                columns: table => new
                {
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    organization_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revision = table.Column<uint>(type: "int unsigned", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_assignment_sets", x => x.case_id);
                    table.CheckConstraint("ck_assessment_set_revision", "revision > 0");
                    table.ForeignKey(
                        name: "FK_assessment_assignment_sets_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignment_sets_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "organization_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "assessment_assignment_intervals",
                columns: table => new
                {
                    assignment_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    evaluator_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    assigned_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    assigned_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    assigned_revision = table.Column<uint>(type: "int unsigned", nullable: false),
                    revoked_by_user_id = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revoked_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    revoked_revision = table.Column<uint>(type: "int unsigned", nullable: true),
                    active_slot = table.Column<int>(type: "int", nullable: true, computedColumnSql: "CASE WHEN revoked_revision IS NULL THEN 1 ELSE NULL END", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_assignment_intervals", x => x.assignment_id);
                    table.CheckConstraint("ck_assessment_assigned_revision", "assigned_revision > 0");
                    table.CheckConstraint("ck_assessment_revoke", "(revoked_revision IS NULL AND revoked_at_utc IS NULL AND revoked_by_user_id IS NULL) OR (revoked_revision IS NOT NULL AND revoked_at_utc IS NOT NULL AND revoked_by_user_id IS NOT NULL AND revoked_revision > assigned_revision AND revoked_at_utc >= assigned_at_utc)");
                    table.ForeignKey(
                        name: "FK_assessment_assignment_intervals_assessment_assignment_sets_c~",
                        column: x => x.case_id,
                        principalTable: "assessment_assignment_sets",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignment_intervals_users_assigned_by_user_id",
                        column: x => x.assigned_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignment_intervals_users_evaluator_user_id",
                        column: x => x.evaluator_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignment_intervals_users_revoked_by_user_id",
                        column: x => x.revoked_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignment_intervals_assigned_by_user_id",
                table: "assessment_assignment_intervals",
                column: "assigned_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignment_intervals_revoked_by_user_id",
                table: "assessment_assignment_intervals",
                column: "revoked_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_assessment_evaluator_scope",
                table: "assessment_assignment_intervals",
                columns: new[] { "evaluator_user_id", "revoked_revision", "case_id" });

            migrationBuilder.CreateIndex(
                name: "uq_assessment_active_evaluator",
                table: "assessment_assignment_intervals",
                columns: new[] { "case_id", "evaluator_user_id", "active_slot" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignment_sets_organization_id",
                table: "assessment_assignment_sets",
                column: "organization_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assessment_assignment_intervals");

            migrationBuilder.DropTable(
                name: "assessment_assignment_sets");
        }
    }
}
