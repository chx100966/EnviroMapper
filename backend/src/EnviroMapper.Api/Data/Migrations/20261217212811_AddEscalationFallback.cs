using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnviroMapper.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEscalationFallback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "escalation_fallback",
                table: "ai_settings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "ml");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "escalation_fallback",
                table: "ai_settings");
        }
    }
}
