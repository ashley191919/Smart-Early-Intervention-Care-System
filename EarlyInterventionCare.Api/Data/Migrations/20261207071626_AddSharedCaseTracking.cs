using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSharedCaseTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "appointments",
                columns: table => new
                {
                    appointment_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    assessment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    assessment_time = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    assessment_type = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revision = table.Column<uint>(type: "int unsigned", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointments", x => x.appointment_id);
                    table.CheckConstraint("ck_appointments_revision", "revision >= 1");
                    table.CheckConstraint("ck_appointments_status", "status IN ('SCHEDULED', 'CANCELLED')");
                    table.CheckConstraint("ck_appointments_time", "assessment_time >= '00:00:00' AND assessment_time < '24:00:00'");
                    table.CheckConstraint("ck_appointments_type", "assessment_type IN ('INITIAL', 'FOLLOW_UP', 'OTHER', 'EARLY_INTERVENTION')");
                    table.ForeignKey(
                        name: "fk_appointments_case",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_created_by_user",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_updated_by_user",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "contact_records",
                columns: table => new
                {
                    contact_record_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    contact_date = table.Column<DateOnly>(type: "date", nullable: false),
                    contact_time = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    contact_method = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    contact_target = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    contact_result = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contact_records", x => x.contact_record_id);
                    table.UniqueConstraint("uq_contact_records_case", x => new { x.contact_record_id, x.case_id });
                    table.CheckConstraint("ck_contact_records_method", "contact_method IN ('PHONE', 'SMS', 'OTHER')");
                    table.CheckConstraint("ck_contact_records_result", "contact_result IN ('CONTACTED', 'NO_ANSWER', 'NEEDS_FOLLOW_UP')");
                    table.CheckConstraint("ck_contact_records_target", "contact_target IN ('PRIMARY_CONTACT', 'OTHER_FAMILY')");
                    table.CheckConstraint("ck_contact_records_time", "contact_time >= '00:00:00' AND contact_time < '24:00:00'");
                    table.ForeignKey(
                        name: "fk_contact_records_case",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contact_records_created_by_user",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contact_records_updated_by_user",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "appointment_changes",
                columns: table => new
                {
                    change_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    appointment_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    change_type = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    before_snapshot_json = table.Column<string>(type: "json", nullable: true, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    after_snapshot_json = table.Column<string>(type: "json", nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    changed_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    changed_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    revision = table.Column<uint>(type: "int unsigned", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointment_changes", x => x.change_id);
                    table.CheckConstraint("ck_appointment_changes_before", "(change_type = 'CREATED' AND before_snapshot_json IS NULL) OR (change_type <> 'CREATED' AND before_snapshot_json IS NOT NULL)");
                    table.CheckConstraint("ck_appointment_changes_revision", "revision >= 1");
                    table.CheckConstraint("ck_appointment_changes_type", "change_type IN ('CREATED', 'UPDATED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "fk_appointment_changes_appointment",
                        column: x => x.appointment_id,
                        principalTable: "appointments",
                        principalColumn: "appointment_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_changes_user",
                        column: x => x.changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "follow_up_tasks",
                columns: table => new
                {
                    follow_up_task_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    task_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    task_type = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    priority = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    source_contact_record_id = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revision = table.Column<uint>(type: "int unsigned", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    updated_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_follow_up_tasks", x => x.follow_up_task_id);
                    table.CheckConstraint("ck_follow_up_tasks_priority", "priority IN ('NORMAL', 'HIGH')");
                    table.CheckConstraint("ck_follow_up_tasks_revision", "revision >= 1");
                    table.CheckConstraint("ck_follow_up_tasks_source_type", "source_contact_record_id IS NULL OR task_type = 'CONTACT'");
                    table.CheckConstraint("ck_follow_up_tasks_status", "status IN ('PENDING', 'COMPLETED', 'CANCELLED')");
                    table.CheckConstraint("ck_follow_up_tasks_type", "task_type IN ('CONTACT', 'APPOINTMENT', 'FORM')");
                    table.ForeignKey(
                        name: "fk_follow_up_tasks_case",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_tasks_created_by_user",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_tasks_source_case",
                        columns: x => new { x.source_contact_record_id, x.case_id },
                        principalTable: "contact_records",
                        principalColumns: new[] { "contact_record_id", "case_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_tasks_updated_by_user",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_changes_changed_by_user_id",
                table: "appointment_changes",
                column: "changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "uq_appointment_changes_revision",
                table: "appointment_changes",
                columns: new[] { "appointment_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_appointments_case_time",
                table: "appointments",
                columns: new[] { "case_id", "assessment_date", "assessment_time", "appointment_id" });

            migrationBuilder.CreateIndex(
                name: "IX_appointments_created_by_user_id",
                table: "appointments",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointments_updated_by_user_id",
                table: "appointments",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_contact_records_case_time",
                table: "contact_records",
                columns: new[] { "case_id", "contact_date", "contact_time", "contact_record_id" });

            migrationBuilder.CreateIndex(
                name: "IX_contact_records_created_by_user_id",
                table: "contact_records",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_contact_records_updated_by_user_id",
                table: "contact_records",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_tasks_case_due",
                table: "follow_up_tasks",
                columns: new[] { "case_id", "status", "due_date", "follow_up_task_id" });

            migrationBuilder.CreateIndex(
                name: "IX_follow_up_tasks_created_by_user_id",
                table: "follow_up_tasks",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_tasks_source_case",
                table: "follow_up_tasks",
                columns: new[] { "source_contact_record_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "IX_follow_up_tasks_updated_by_user_id",
                table: "follow_up_tasks",
                column: "updated_by_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointment_changes");

            migrationBuilder.DropTable(
                name: "follow_up_tasks");

            migrationBuilder.DropTable(
                name: "appointments");

            migrationBuilder.DropTable(
                name: "contact_records");
        }
    }
}
