using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddParentMvpPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "email",
                table: "users",
                type: "varchar(254)",
                maxLength: 254,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "email_verified_at_utc",
                table: "users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "normalized_email",
                table: "users",
                type: "varchar(254)",
                maxLength: 254,
                nullable: true,
                collation: "utf8mb4_bin")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "hash_version",
                table: "questionnaire_responses",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_author_user_id",
                table: "questionnaire_responses",
                type: "char(36)",
                nullable: true,
                collation: "ascii_bin")
                .Annotation("MySql:CharSet", "ascii");

            migrationBuilder.AddColumn<string>(
                name: "respondent_relationship",
                table: "questionnaire_responses",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_author_user_id",
                table: "questionnaire_drafts",
                type: "char(36)",
                nullable: true,
                collation: "ascii_bin")
                .Annotation("MySql:CharSet", "ascii");

            migrationBuilder.AddColumn<string>(
                name: "respondent_relationship",
                table: "questionnaire_drafts",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "utf8mb4_unicode_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "consent_document_versions",
                columns: table => new
                {
                    document_version_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    document_code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    version = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    content = table.Column<string>(type: "longtext", nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    content_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    scope_code = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    approval_status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    approval_reference = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    approved_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    effective_from_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    retired_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consent_document_versions", x => x.document_version_id);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "parent_binding_invitations",
                columns: table => new
                {
                    invitation_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    guardian_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    code_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    target_phone = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    target_email_normalized = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: true, collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    issued_by_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    consumed_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    consumed_by_user_id = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    revoked_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parent_binding_invitations", x => x.invitation_id);
                    table.ForeignKey(
                        name: "FK_parent_binding_invitations_case_guardians_case_id_guardian_id",
                        columns: x => new { x.case_id, x.guardian_id },
                        principalTable: "case_guardians",
                        principalColumns: new[] { "case_id", "guardian_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parent_binding_invitations_users_consumed_by_user_id",
                        column: x => x.consumed_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parent_binding_invitations_users_issued_by_user_id",
                        column: x => x.issued_by_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "parent_email_otp_challenges",
                columns: table => new
                {
                    challenge_id = table.Column<string>(type: "char(64)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    normalized_email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: false, collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    code_hash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    sent_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    consumed_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    attempts = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parent_email_otp_challenges", x => x.challenge_id);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateTable(
                name: "parent_consents",
                columns: table => new
                {
                    consent_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    document_version_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    actor_user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    organization_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    case_id = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    scope_key = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    document_content_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    data_use_decision = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    teacher_participation = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, collation: "utf8mb4_unicode_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    request_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    recorded_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    revoked_at_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parent_consents", x => x.consent_id);
                    table.ForeignKey(
                        name: "FK_parent_consents_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "cases",
                        principalColumn: "case_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parent_consents_consent_document_versions_document_version_id",
                        column: x => x.document_version_id,
                        principalTable: "consent_document_versions",
                        principalColumn: "document_version_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parent_consents_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "organization_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parent_consents_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_unicode_ci");

            migrationBuilder.CreateIndex(
                name: "ix_users_normalized_email",
                table: "users",
                column: "normalized_email");

            migrationBuilder.CreateIndex(
                name: "ix_responses_parent_author",
                table: "questionnaire_responses",
                column: "parent_author_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_drafts_parent_author",
                table: "questionnaire_drafts",
                column: "parent_author_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_consent_document_versions_document_code_version",
                table: "consent_document_versions",
                columns: new[] { "document_code", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parent_binding_invitations_case_id_guardian_id",
                table: "parent_binding_invitations",
                columns: new[] { "case_id", "guardian_id" });

            migrationBuilder.CreateIndex(
                name: "IX_parent_binding_invitations_code_hash",
                table: "parent_binding_invitations",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parent_binding_invitations_consumed_by_user_id",
                table: "parent_binding_invitations",
                column: "consumed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_parent_binding_invitations_issued_by_user_id",
                table: "parent_binding_invitations",
                column: "issued_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_parent_consents_actor_user_id_organization_id_document_versi~",
                table: "parent_consents",
                columns: new[] { "actor_user_id", "organization_id", "document_version_id", "scope_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parent_consents_actor_user_id_request_id",
                table: "parent_consents",
                columns: new[] { "actor_user_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parent_consents_case_id",
                table: "parent_consents",
                column: "case_id");

            migrationBuilder.CreateIndex(
                name: "IX_parent_consents_document_version_id",
                table: "parent_consents",
                column: "document_version_id");

            migrationBuilder.CreateIndex(
                name: "IX_parent_consents_organization_id",
                table: "parent_consents",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_parent_otp_email_created",
                table: "parent_email_otp_challenges",
                columns: new[] { "normalized_email", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_parent_otp_expiry",
                table: "parent_email_otp_challenges",
                column: "expires_at_utc");

            migrationBuilder.AddForeignKey(
                name: "fk_drafts_parent_author",
                table: "questionnaire_drafts",
                column: "parent_author_user_id",
                principalTable: "users",
                principalColumn: "user_id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_responses_parent_author",
                table: "questionnaire_responses",
                column: "parent_author_user_id",
                principalTable: "users",
                principalColumn: "user_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_drafts_parent_author",
                table: "questionnaire_drafts");

            migrationBuilder.DropForeignKey(
                name: "fk_responses_parent_author",
                table: "questionnaire_responses");

            migrationBuilder.DropTable(
                name: "parent_binding_invitations");

            migrationBuilder.DropTable(
                name: "parent_consents");

            migrationBuilder.DropTable(
                name: "parent_email_otp_challenges");

            migrationBuilder.DropTable(
                name: "consent_document_versions");

            migrationBuilder.DropIndex(
                name: "ix_users_normalized_email",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_responses_parent_author",
                table: "questionnaire_responses");

            migrationBuilder.DropIndex(
                name: "ix_drafts_parent_author",
                table: "questionnaire_drafts");

            migrationBuilder.DropColumn(
                name: "email",
                table: "users");

            migrationBuilder.DropColumn(
                name: "email_verified_at_utc",
                table: "users");

            migrationBuilder.DropColumn(
                name: "normalized_email",
                table: "users");

            migrationBuilder.DropColumn(
                name: "hash_version",
                table: "questionnaire_responses");

            migrationBuilder.DropColumn(
                name: "parent_author_user_id",
                table: "questionnaire_responses");

            migrationBuilder.DropColumn(
                name: "respondent_relationship",
                table: "questionnaire_responses");

            migrationBuilder.DropColumn(
                name: "parent_author_user_id",
                table: "questionnaire_drafts");

            migrationBuilder.DropColumn(
                name: "respondent_relationship",
                table: "questionnaire_drafts");
        }
    }
}
