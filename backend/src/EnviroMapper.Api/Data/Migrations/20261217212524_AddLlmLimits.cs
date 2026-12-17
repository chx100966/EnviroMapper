using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnviroMapper.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLlmLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "cost_usd",
                table: "llm_usage",
                type: "numeric(12,6)",
                precision: 12,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "subject",
                table: "llm_usage",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "agent_max_calls_per_hour",
                table: "ai_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "agent_max_calls_per_user_per_day",
                table: "ai_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "escalation_cooldown_minutes",
                table: "ai_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "input_price_per_m_tok_usd",
                table: "ai_settings",
                type: "numeric(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "max_calls_per_minute",
                table: "ai_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "max_tokens_per_day",
                table: "ai_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "output_price_per_m_tok_usd",
                table: "ai_settings",
                type: "numeric(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "ix_llm_usage_purpose_subject_at",
                table: "llm_usage",
                columns: new[] { "purpose", "subject", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_llm_usage_purpose_subject_at",
                table: "llm_usage");

            migrationBuilder.DropColumn(
                name: "cost_usd",
                table: "llm_usage");

            migrationBuilder.DropColumn(
                name: "subject",
                table: "llm_usage");

            migrationBuilder.DropColumn(
                name: "agent_max_calls_per_hour",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "agent_max_calls_per_user_per_day",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "escalation_cooldown_minutes",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "input_price_per_m_tok_usd",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "max_calls_per_minute",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "max_tokens_per_day",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "output_price_per_m_tok_usd",
                table: "ai_settings");
        }
    }
}
