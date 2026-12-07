using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EarlyInterventionCare.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueFollowUpSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "uq_follow_up_tasks_source",
                table: "follow_up_tasks",
                column: "source_contact_record_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_follow_up_tasks_source",
                table: "follow_up_tasks");
        }
    }
}
