using System;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Migrations
{
    /// <inheritdoc />
    public partial class TenantPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "platform");

            migrationBuilder.CreateTable(
                name: "tenant_plans",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    modules = table.Column<string[]>(type: "text[]", nullable: false),
                    max_users = table.Column<int>(type: "integer", nullable: true),
                    max_storage_bytes = table.Column<long>(type: "bigint", nullable: true),
                    state = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retention_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    licence_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    licence_holder = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    licence_valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    licence_grace_days = table.Column<int>(type: "integer", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_plans", x => x.id);
                    table.UniqueConstraint("ak_tenant_plans_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_tenant_plans_closing", "(state = 'closing') = (retention_until IS NOT NULL)");
                    table.CheckConstraint("ck_tenant_plans_max_storage", "max_storage_bytes IS NULL OR max_storage_bytes >= 0");
                    table.CheckConstraint("ck_tenant_plans_max_users", "max_users IS NULL OR max_users >= 0");
                    table.CheckConstraint("ck_tenant_plans_source", "source IN ('operator', 'licence')");
                    table.CheckConstraint("ck_tenant_plans_state", "state IN ('active', 'suspended', 'closing')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_plans_tenant_id",
                schema: "platform",
                table: "tenant_plans",
                column: "tenant_id",
                unique: true);

            // Row-level security (forced, for the owner too), the application role's grants and the audit trigger.
            migrationBuilder.GrantSchemaUsage("platform");
            migrationBuilder.ProtectTenantTable("platform", "tenant_plans");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UnprotectTenantTable("platform", "tenant_plans");
            migrationBuilder.DropTable(
                name: "tenant_plans",
                schema: "platform");
        }
    }
}
