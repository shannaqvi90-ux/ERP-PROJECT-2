using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Approvals.Migrations
{
    /// <inheritdoc />
    public partial class KeptThreshold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_rules_threshold",
                schema: "approvals",
                table: "rules");

            migrationBuilder.AddColumn<decimal>(
                name: "kept_threshold_value",
                schema: "approvals",
                table: "rules",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_rules_threshold",
                schema: "approvals",
                table: "rules",
                sql: "(condition_kind = 'always' AND threshold_value IS NULL AND (kept_threshold_value IS NULL) = (threshold_currency IS NULL) AND (kept_threshold_value IS NULL OR kept_threshold_value >= 0)) OR (condition_kind <> 'always' AND threshold_value >= 0 AND threshold_currency IS NOT NULL AND kept_threshold_value IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_rules_threshold",
                schema: "approvals",
                table: "rules");

            migrationBuilder.DropColumn(
                name: "kept_threshold_value",
                schema: "approvals",
                table: "rules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rules_threshold",
                schema: "approvals",
                table: "rules",
                sql: "(condition_kind = 'always' AND threshold_value IS NULL AND threshold_currency IS NULL) OR (condition_kind <> 'always' AND threshold_value >= 0 AND threshold_currency IS NOT NULL)");
        }
    }
}
