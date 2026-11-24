using System;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Approvals.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "approvals");

            migrationBuilder.CreateTable(
                name: "delegations",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delegations", x => x.id);
                    table.UniqueConstraint("ak_delegations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_delegations_dates", "ends_on >= starts_on AND ends_on - starts_on <= 366");
                    table.CheckConstraint("ck_delegations_people", "from_user_id <> to_user_id");
                });

            migrationBuilder.CreateTable(
                name: "demo_requests",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false),
                    total_base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total_base_currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    total_currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    total_exchange_rate = table.Column<decimal>(type: "numeric(19,8)", precision: 19, scale: 8, nullable: false),
                    total_stated = table.Column<bool>(type: "boolean", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demo_requests", x => x.id);
                    table.UniqueConstraint("ak_demo_requests_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_demo_requests_status", "status IN ('draft', 'pending', 'approved', 'rejected')");
                });

            migrationBuilder.CreateTable(
                name: "requests",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rule_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    record_type = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    record_title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    subject_amount = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
                    subject_currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: true),
                    subject_exchange_rate = table.Column<decimal>(type: "numeric(19,8)", precision: 19, scale: 8, nullable: true),
                    subject_base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    subject_base_currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by_name_en = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    submitted_by_name_ar = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    current_position = table.Column<int>(type: "integer", nullable: true),
                    submit_comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    decision_comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_requests", x => x.id);
                    table.UniqueConstraint("ak_requests_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_requests_finished", "(status = 'pending' AND decided_at IS NULL) OR (status <> 'pending' AND decided_at IS NOT NULL AND current_position IS NULL)");
                    table.CheckConstraint("ck_requests_status", "status IN ('pending', 'approved', 'rejected', 'recalled')");
                    table.CheckConstraint("ck_requests_subject", "(subject_amount IS NULL AND subject_currency IS NULL AND subject_exchange_rate IS NULL AND subject_base_amount IS NULL AND subject_base_currency IS NULL) OR (subject_amount IS NOT NULL AND subject_currency IS NOT NULL AND subject_exchange_rate > 0 AND subject_base_amount IS NOT NULL AND subject_base_currency IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    record_type = table.Column<string>(type: "character varying(72)", maxLength: 72, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    condition_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    threshold_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    threshold_currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                    table.UniqueConstraint("ak_rules_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rules_condition", "condition_kind IN ('always', 'amountAtLeast', 'amountAbove')");
                    table.CheckConstraint("ck_rules_priority", "priority BETWEEN 1 AND 9999");
                    table.CheckConstraint("ck_rules_threshold", "(condition_kind = 'always' AND threshold_value IS NULL AND threshold_currency IS NULL) OR (condition_kind <> 'always' AND threshold_value >= 0 AND threshold_currency IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "request_events",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    on_behalf_of = table.Column<Guid>(type: "uuid", nullable: true),
                    step_position = table.Column<int>(type: "integer", nullable: true),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_request_events", x => x.id);
                    table.UniqueConstraint("ak_request_events_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_request_events_kind", "kind IN ('submitted', 'autoApproved', 'stepStarted', 'approved', 'stepApproved', 'rejected', 'recalled', 'noApprover', 'completed')");
                    table.ForeignKey(
                        name: "fk_request_events_requests_tenant_id_request_id",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "approvals",
                        principalTable: "requests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "request_steps",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    step_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    mode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    approvers = table.Column<string>(type: "jsonb", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_request_steps", x => x.id);
                    table.UniqueConstraint("ak_request_steps_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_request_steps_mode", "mode IN ('any', 'all')");
                    table.CheckConstraint("ck_request_steps_status", "status IN ('waiting', 'active', 'approved', 'rejected', 'released')");
                    table.ForeignKey(
                        name: "fk_request_steps_requests_tenant_id_request_id",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "approvals",
                        principalTable: "requests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rule_steps",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    step_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    mode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_steps", x => x.id);
                    table.UniqueConstraint("ak_rule_steps_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rule_steps_mode", "mode IN ('any', 'all')");
                    table.CheckConstraint("ck_rule_steps_position", "position BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "fk_rule_steps_rules_tenant_id_rule_id",
                        columns: x => new { x.tenant_id, x.rule_id },
                        principalSchema: "approvals",
                        principalTable: "rules",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "request_tasks",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    via_role_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_request_tasks", x => x.id);
                    table.UniqueConstraint("ak_request_tasks_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_request_tasks_decided", "(status IN ('approved', 'rejected') AND decided_at IS NOT NULL AND decided_by IS NOT NULL) OR status IN ('open', 'released')");
                    table.CheckConstraint("ck_request_tasks_status", "status IN ('open', 'approved', 'rejected', 'released')");
                    table.ForeignKey(
                        name: "fk_request_tasks_request_steps_tenant_id_step_id",
                        columns: x => new { x.tenant_id, x.step_id },
                        principalSchema: "approvals",
                        principalTable: "request_steps",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_request_tasks_requests_tenant_id_request_id",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "approvals",
                        principalTable: "requests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rule_approvers",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approver_kind = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    approver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_approvers", x => x.id);
                    table.UniqueConstraint("ak_rule_approvers_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rule_approvers_kind", "approver_kind IN ('role', 'user')");
                    table.ForeignKey(
                        name: "fk_rule_approvers_rule_steps_tenant_id_step_id",
                        columns: x => new { x.tenant_id, x.step_id },
                        principalSchema: "approvals",
                        principalTable: "rule_steps",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_note",
                schema: "approvals",
                table: "delegations",
                column: "note")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_ends_on_id",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "ends_on", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_from_user_id_starts_on_id",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "from_user_id", "starts_on", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_is_enabled_id",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "is_enabled", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_starts_on_id",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "starts_on", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_to_user_id_id",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "to_user_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_delegations_tenant_id_to_user_id_is_enabled_starts_on_ends_",
                schema: "approvals",
                table: "delegations",
                columns: new[] { "tenant_id", "to_user_id", "is_enabled", "starts_on", "ends_on" });

            migrationBuilder.CreateIndex(
                name: "ix_demo_requests_tenant_id_created_at_id",
                schema: "approvals",
                table: "demo_requests",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_demo_requests_tenant_id_requested_by_id",
                schema: "approvals",
                table: "demo_requests",
                columns: new[] { "tenant_id", "requested_by", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_demo_requests_tenant_id_status_id",
                schema: "approvals",
                table: "demo_requests",
                columns: new[] { "tenant_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_demo_requests_tenant_id_title_id",
                schema: "approvals",
                table: "demo_requests",
                columns: new[] { "tenant_id", "title", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_demo_requests_title",
                schema: "approvals",
                table: "demo_requests",
                column: "title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_request_events_tenant_id_request_id_created_at_id",
                schema: "approvals",
                table: "request_events",
                columns: new[] { "tenant_id", "request_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_request_steps_tenant_id_request_id_position",
                schema: "approvals",
                table: "request_steps",
                columns: new[] { "tenant_id", "request_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_request_tasks_tenant_id_request_id_step_id_user_id",
                schema: "approvals",
                table: "request_tasks",
                columns: new[] { "tenant_id", "request_id", "step_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_request_tasks_tenant_id_step_id",
                schema: "approvals",
                table: "request_tasks",
                columns: new[] { "tenant_id", "step_id" });

            migrationBuilder.CreateIndex(
                name: "ix_request_tasks_tenant_id_user_id_status",
                schema: "approvals",
                table: "request_tasks",
                columns: new[] { "tenant_id", "user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_record_title_en_record_title_ar_submitted_by_name_",
                schema: "approvals",
                table: "requests",
                columns: new[] { "record_title_en", "record_title_ar", "submitted_by_name_en", "submitted_by_name_ar" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_decided_at_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "decided_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_record_title_en_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "record_title_en", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_record_type_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "record_type", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_record_type_record_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "record_type", "record_id" },
                unique: true,
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_record_type_record_id_submitted_at",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "record_type", "record_id", "submitted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_status_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_subject_base_amount_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "subject_base_amount", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_submitted_at_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "submitted_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_submitted_by_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "submitted_by", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_submitted_by_name_en_id",
                schema: "approvals",
                table: "requests",
                columns: new[] { "tenant_id", "submitted_by_name_en", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rule_approvers_tenant_id_approver_kind_approver_id",
                schema: "approvals",
                table: "rule_approvers",
                columns: new[] { "tenant_id", "approver_kind", "approver_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rule_approvers_tenant_id_step_id_approver_kind_approver_id",
                schema: "approvals",
                table: "rule_approvers",
                columns: new[] { "tenant_id", "step_id", "approver_kind", "approver_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rule_steps_tenant_id_rule_id_position",
                schema: "approvals",
                table: "rule_steps",
                columns: new[] { "tenant_id", "rule_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rules_name_record_type",
                schema: "approvals",
                table: "rules",
                columns: new[] { "name", "record_type" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_condition_kind_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "condition_kind", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_is_enabled_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "is_enabled", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_name",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_name_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_priority_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "priority", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_record_type_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "record_type", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_record_type_is_enabled_priority",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "record_type", "is_enabled", "priority" });

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_threshold_value_id",
                schema: "approvals",
                table: "rules",
                columns: new[] { "tenant_id", "threshold_value", "id" });

            // Row-level security on every table (forced, for the owner too), the application role's grants and the audit trigger.
            migrationBuilder.GrantSchemaUsage("approvals");
            migrationBuilder.ProtectTenantTable("approvals", "rules");
            migrationBuilder.ProtectTenantTable("approvals", "rule_steps");
            migrationBuilder.ProtectTenantTable("approvals", "rule_approvers");
            migrationBuilder.ProtectTenantTable("approvals", "requests");
            migrationBuilder.ProtectTenantTable("approvals", "request_steps");
            migrationBuilder.ProtectTenantTable("approvals", "request_tasks");
            migrationBuilder.ProtectTenantTable("approvals", "request_events");
            migrationBuilder.ProtectTenantTable("approvals", "delegations");
            migrationBuilder.ProtectTenantTable("approvals", "demo_requests");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UnprotectTenantTable("approvals", "demo_requests");
            migrationBuilder.UnprotectTenantTable("approvals", "delegations");
            migrationBuilder.UnprotectTenantTable("approvals", "request_events");
            migrationBuilder.UnprotectTenantTable("approvals", "request_tasks");
            migrationBuilder.UnprotectTenantTable("approvals", "request_steps");
            migrationBuilder.UnprotectTenantTable("approvals", "requests");
            migrationBuilder.UnprotectTenantTable("approvals", "rule_approvers");
            migrationBuilder.UnprotectTenantTable("approvals", "rule_steps");
            migrationBuilder.UnprotectTenantTable("approvals", "rules");

            migrationBuilder.DropTable(
                name: "delegations",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "demo_requests",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "request_events",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "request_tasks",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "rule_approvers",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "request_steps",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "rule_steps",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "requests",
                schema: "approvals");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "approvals");
        }
    }
}
