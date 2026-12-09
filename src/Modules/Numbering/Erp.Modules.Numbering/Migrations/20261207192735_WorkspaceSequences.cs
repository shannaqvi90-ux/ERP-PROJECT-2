using System;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Numbering.Migrations
{
    /// <summary>
    /// Sequences every company of the workspace shares (one per workspace and document type registered
    /// with the workspace scope, such as contacts), their counters and the numbers they gave. Tenant
    /// tables (row-level security forced, the standard tenant policy, audited) with no company: every
    /// company's users take numbers from them. The kernel lets only someone who holds the whole workspace
    /// change a sequence (IWorkspaceWide). Numbers given are never changed or removed (owner rule 2 kept
    /// for them as for a company's): the application role inserts and reads only.
    /// </summary>
    public partial class WorkspaceSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "workspace_sequences",
                schema: "numbering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    prefix = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    suffix = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    padding = table.Column<int>(type: "integer", nullable: false),
                    reset = table.Column<short>(type: "smallint", nullable: false),
                    gapless = table.Column<bool>(type: "boolean", nullable: false),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    code = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: true),
                    next_set_from = table.Column<long>(type: "bigint", nullable: true),
                    next_set_to = table.Column<long>(type: "bigint", nullable: true),
                    next_set_period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_sequences", x => x.id);
                    table.UniqueConstraint("ak_workspace_sequences_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_workspace_sequences_document_type", "document_type ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
                    table.CheckConstraint("ck_workspace_sequences_no_branch", "position('{BRANCH}' in prefix || suffix) = 0");
                    table.CheckConstraint("ck_workspace_sequences_padding", "padding BETWEEN 1 AND 12");
                    table.CheckConstraint("ck_workspace_sequences_reset", "reset BETWEEN 0 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "workspace_counters",
                schema: "numbering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_year = table.Column<int>(type: "integer", nullable: false),
                    period_month = table.Column<int>(type: "integer", nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false),
                    last_issued = table.Column<long>(type: "bigint", nullable: true),
                    last_issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    code = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_counters", x => x.id);
                    table.UniqueConstraint("ak_workspace_counters_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_workspace_counters_last_issued", "last_issued IS NULL OR last_issued < next_value");
                    table.CheckConstraint("ck_workspace_counters_next_value", "next_value BETWEEN 1 AND 999999999999999999");
                    table.CheckConstraint("ck_workspace_counters_period", "(period_year = 0 AND period_month = 0) OR (period_year BETWEEN 1990 AND 2199 AND period_month BETWEEN 0 AND 12)");
                    table.ForeignKey(
                        name: "fk_workspace_counters_workspace_sequences_tenant_id_sequence_id",
                        columns: x => new { x.tenant_id, x.sequence_id },
                        principalSchema: "numbering",
                        principalTable: "workspace_sequences",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workspace_issued_numbers",
                schema: "numbering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    period_year = table.Column<int>(type: "integer", nullable: false),
                    period_month = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<long>(type: "bigint", nullable: false),
                    number = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    gapless = table.Column<bool>(type: "boolean", nullable: false),
                    code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_issued_numbers", x => x.id);
                    table.UniqueConstraint("ak_workspace_issued_numbers_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_workspace_issued_numbers_workspace_sequences_tenant_id_sequ",
                        columns: x => new { x.tenant_id, x.sequence_id },
                        principalSchema: "numbering",
                        principalTable: "workspace_sequences",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_counters_tenant_id_sequence_id_period_year_period",
                schema: "numbering",
                table: "workspace_counters",
                columns: new[] { "tenant_id", "sequence_id", "period_year", "period_month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_issued_numbers_tenant_id_document_type_number",
                schema: "numbering",
                table: "workspace_issued_numbers",
                columns: new[] { "tenant_id", "document_type", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_issued_numbers_tenant_id_sequence_id_created_at",
                schema: "numbering",
                table: "workspace_issued_numbers",
                columns: new[] { "tenant_id", "sequence_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_sequences_tenant_id_document_type",
                schema: "numbering",
                table: "workspace_sequences",
                columns: new[] { "tenant_id", "document_type" },
                unique: true);

            foreach (var table in new[] { "workspace_sequences", "workspace_counters", "workspace_issued_numbers" })
            {
                // Audited; the name columns are names, not business data: left out of the change set.
                migrationBuilder.ProtectTenantTable("numbering", table, ignore: ["name_en", "name_ar", "code"]);
            }
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON numbering.workspace_issued_numbers FROM erp_app;");
            // A given number is its own record's name; a counter is named as its sequence (as for a company's).
            migrationBuilder.Sql("""
                CREATE FUNCTION numbering.name_workspace_counter() RETURNS trigger
                    LANGUAGE plpgsql
                    SET search_path = pg_catalog, pg_temp
                AS $$
                BEGIN
                    SELECT s.name_en, s.name_ar, s.code INTO NEW.name_en, NEW.name_ar, NEW.code
                      FROM numbering.workspace_sequences s WHERE s.id = NEW.sequence_id AND s.tenant_id = NEW.tenant_id;
                    RETURN NEW;
                END
                $$;
                """);
            migrationBuilder.Sql("CREATE TRIGGER name_before_write BEFORE INSERT ON numbering.workspace_issued_numbers FOR EACH ROW EXECUTE FUNCTION numbering.name_issued_number();");
            migrationBuilder.Sql("CREATE TRIGGER name_before_write BEFORE INSERT OR UPDATE ON numbering.workspace_counters FOR EACH ROW EXECUTE FUNCTION numbering.name_workspace_counter();");
            migrationBuilder.Sql("GRANT EXECUTE ON FUNCTION numbering.name_workspace_counter() TO erp_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS name_before_write ON numbering.workspace_issued_numbers;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS name_before_write ON numbering.workspace_counters;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS numbering.name_workspace_counter();");
            foreach (var table in new[] { "workspace_issued_numbers", "workspace_counters", "workspace_sequences" })
            {
                migrationBuilder.UnprotectTenantTable("numbering", table);
            }
            migrationBuilder.DropTable(
                name: "workspace_counters",
                schema: "numbering");

            migrationBuilder.DropTable(
                name: "workspace_issued_numbers",
                schema: "numbering");

            migrationBuilder.DropTable(
                name: "workspace_sequences",
                schema: "numbering");
        }
    }
}
