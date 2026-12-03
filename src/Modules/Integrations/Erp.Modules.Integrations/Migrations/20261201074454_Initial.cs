using System;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Integrations.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "integrations");

            migrationBuilder.CreateTable(
                name: "api_tokens",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    token_hint = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_tokens", x => x.id);
                    table.UniqueConstraint("ak_api_tokens_tenant_id_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "webhook_subscriptions",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    events = table.Column<string[]>(type: "text[]", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    secret_version = table.Column<int>(type: "integer", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_subscriptions", x => x.id);
                    table.UniqueConstraint("ak_webhook_subscriptions_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_webhook_subscriptions_events", "cardinality(events) BETWEEN 1 AND 100");
                    table.CheckConstraint("ck_webhook_subscriptions_url", "url ~ '^https?://'");
                });

            migrationBuilder.CreateTable(
                name: "webhook_delivery_log",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscription_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    record_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_status_code = table.Column<int>(type: "integer", nullable: true),
                    last_error = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    replay_of = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_delivery_log", x => x.id);
                    table.UniqueConstraint("ak_webhook_delivery_log_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_webhook_delivery_log_attempts", "attempts BETWEEN 0 AND 20");
                    table.CheckConstraint("ck_webhook_delivery_log_status", "status IN ('pending', 'retrying', 'delivered', 'failed')");
                    table.ForeignKey(
                        name: "fk_webhook_delivery_log_webhook_subscriptions_tenant_id_subscrip",
                        columns: x => new { x.tenant_id, x.subscription_id },
                        principalSchema: "integrations",
                        principalTable: "webhook_subscriptions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "webhook_attempts",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: true),
                    error = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    response_excerpt = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_attempts", x => x.id);
                    table.UniqueConstraint("ak_webhook_attempts_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_webhook_attempts_webhook_delivery_log_tenant_id_delivery_id",
                        columns: x => new { x.tenant_id, x.delivery_id },
                        principalSchema: "integrations",
                        principalTable: "webhook_delivery_log",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_name",
                schema: "integrations",
                table: "api_tokens",
                column: "name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_created_at_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_expires_at_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "expires_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_name",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_name_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_revoked_at_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "revoked_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_session_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "session_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_tenant_id_user_id_id",
                schema: "integrations",
                table: "api_tokens",
                columns: new[] { "tenant_id", "user_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_attempts_tenant_id_delivery_id_number",
                schema: "integrations",
                table: "webhook_attempts",
                columns: new[] { "tenant_id", "delivery_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_event_type_record_type",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "event_type", "record_type" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_attempts_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "attempts", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_created_at_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_delivered_at_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "delivered_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_event_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_event_type_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "event_type", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_last_status_code_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "last_status_code", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_status_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_delivery_log_tenant_id_subscription_id_id",
                schema: "integrations",
                table: "webhook_delivery_log",
                columns: new[] { "tenant_id", "subscription_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_name_url",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "name", "url" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_tenant_id_created_at_id",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_tenant_id_is_active_id",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "tenant_id", "is_active", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_tenant_id_name",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_tenant_id_name_id",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_subscriptions_tenant_id_url_id",
                schema: "integrations",
                table: "webhook_subscriptions",
                columns: new[] { "tenant_id", "url", "id" });
        
            // Row-level security on every table (forced, for the owner too), the application role's grants and the audit
            // trigger. A webhook attempt is written once by the delivery job and never changed (the application role may
            // only insert and read it).
            migrationBuilder.GrantSchemaUsage("integrations");
            // The last four characters of a secret and the number of the signing secret in use are recorded as changed, never with their values.
            migrationBuilder.ProtectTenantTable("integrations", "api_tokens", redact: ["token_hint"]);
            migrationBuilder.ProtectTenantTable("integrations", "webhook_subscriptions", redact: ["secret_version"]);
            migrationBuilder.ProtectTenantTable("integrations", "webhook_delivery_log");
            migrationBuilder.ProtectTenantTable("integrations", "webhook_attempts");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON integrations.webhook_attempts FROM erp_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "api_tokens",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "webhook_attempts",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "webhook_delivery_log",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "webhook_subscriptions",
                schema: "integrations");
        }
    }
}
