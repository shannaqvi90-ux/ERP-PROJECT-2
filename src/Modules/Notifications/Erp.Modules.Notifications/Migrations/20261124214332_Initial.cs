using System;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Notifications.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.CreateTable(
                name: "mails",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_address = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    transport = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    error_text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mails", x => x.id);
                    table.UniqueConstraint("ak_mails_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_mails_language", "language IN ('en', 'ar')");
                    table.CheckConstraint("ck_mails_status", "status IN ('caught', 'sent', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    body_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    body_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    link = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    record_type = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: true),
                    record_id = table.Column<Guid>(type: "uuid", nullable: true),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.UniqueConstraint("ak_notifications_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_notifications_kind", "kind ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
                    table.CheckConstraint("ck_notifications_link", "link IS NULL OR link LIKE '/%'");
                });

            migrationBuilder.CreateTable(
                name: "preferences",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    in_app = table.Column<bool>(type: "boolean", nullable: false),
                    email = table.Column<bool>(type: "boolean", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_preferences", x => x.id);
                    table.UniqueConstraint("ak_preferences_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_preferences_kind", "kind ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
                });

            migrationBuilder.CreateIndex(
                name: "ix_mails_subject_to_address",
                schema: "notifications",
                table: "mails",
                columns: new[] { "subject", "to_address" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_mails_tenant_id_created_at_id",
                schema: "notifications",
                table: "mails",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_mails_tenant_id_kind_id",
                schema: "notifications",
                table: "mails",
                columns: new[] { "tenant_id", "kind", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_mails_tenant_id_status_id",
                schema: "notifications",
                table: "mails",
                columns: new[] { "tenant_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_mails_tenant_id_subject_id",
                schema: "notifications",
                table: "mails",
                columns: new[] { "tenant_id", "subject", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_mails_tenant_id_to_address_id",
                schema: "notifications",
                table: "mails",
                columns: new[] { "tenant_id", "to_address", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_created_at_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_kind_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "kind", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_record_type_record_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "record_type", "record_id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_title_en_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "title_en", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_user_id_created_at_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "user_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_user_id_kind_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "user_id", "kind", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_user_id_read_at_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "user_id", "read_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_user_id_title_en_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "user_id", "title_en", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_title_en_title_ar_body_en_body_ar",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "title_en", "title_ar", "body_en", "body_ar" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_preferences_tenant_id_user_id_kind",
                schema: "notifications",
                table: "preferences",
                columns: new[] { "tenant_id", "user_id", "kind" },
                unique: true);

            // Row-level security on every table (forced, for the owner too), the application role's grants and the audit trigger.
            migrationBuilder.GrantSchemaUsage("notifications");
            migrationBuilder.ProtectTenantTable("notifications", "notifications");
            migrationBuilder.ProtectTenantTable("notifications", "preferences");
            migrationBuilder.ProtectTenantTable("notifications", "mails");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UnprotectTenantTable("notifications", "mails");
            migrationBuilder.UnprotectTenantTable("notifications", "preferences");
            migrationBuilder.UnprotectTenantTable("notifications", "notifications");

            migrationBuilder.DropTable(
                name: "mails",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "notifications",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "preferences",
                schema: "notifications");
        }
    }
}
