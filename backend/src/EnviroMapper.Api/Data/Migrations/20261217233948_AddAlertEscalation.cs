using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnviroMapper.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertEscalation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "escalation",
                table: "alerts",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "escalation_model",
                table: "alerts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // Alerts from before the column: the LLM's note in the message says it decided.
            migrationBuilder.Sql("""
                UPDATE alerts
                SET escalation = 'llm', escalation_model = left(substring(message from 'decyzja LLM ([^ ]+) \('), 64)
                WHERE source = 'ai' AND message LIKE '%decyzja LLM %';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "escalation",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "escalation_model",
                table: "alerts");
        }
    }
}
