namespace Erp.Modules.Platform;

/// <summary>SQL of the platform operator's own tables (p17). They belong to the platform, not to any workspace, so they carry no
/// tenant_id: the application role (every workspace's requests) has no privilege on them at all; the operator console's
/// login role erp_operator reads them and writes only what signing in, signing out and the operator log need; accounts are
/// made and changed only by the operator's command line (administrator connection).</summary>
internal static class PlatformSql
{
    public const string OperatorTablesUp = """
        CREATE TABLE platform.operators (
            id uuid PRIMARY KEY,
            email text NOT NULL CHECK (length(email) BETWEEN 3 AND 254),
            email_normalized text NOT NULL UNIQUE CHECK (email_normalized = lower(email)),
            display_name text NOT NULL CHECK (length(display_name) BETWEEN 1 AND 200),
            language text NOT NULL DEFAULT 'en' CHECK (language IN ('en', 'ar')),
            password_hash text NOT NULL,
            permissions text[] NOT NULL CHECK (permissions <@ ARRAY['operator.console.read', 'operator.console.manage']::text[]),
            is_active boolean NOT NULL DEFAULT true,
            failed_count integer NOT NULL DEFAULT 0 CHECK (failed_count >= 0),
            locked_until timestamptz NULL,
            last_sign_in_at timestamptz NULL,
            created_at timestamptz NOT NULL DEFAULT now(),
            created_by text NOT NULL,
            updated_at timestamptz NOT NULL DEFAULT now(),
            updated_by text NOT NULL
        );
        CREATE TABLE platform.operator_sessions (
            token_hash bytea PRIMARY KEY CHECK (length(token_hash) = 32),
            operator_id uuid NOT NULL REFERENCES platform.operators (id),
            created_at timestamptz NOT NULL DEFAULT now(),
            expires_at timestamptz NOT NULL,
            revoked_at timestamptz NULL
        );
        CREATE INDEX ix_operator_sessions_operator ON platform.operator_sessions (operator_id);
        CREATE TABLE platform.operator_events (
            id uuid PRIMARY KEY,
            occurred_at timestamptz NOT NULL DEFAULT now(),
            operator_id uuid NULL REFERENCES platform.operators (id),
            operator_email text NOT NULL,
            action text NOT NULL CHECK (length(action) BETWEEN 1 AND 60),
            workspace_id uuid NULL,
            deletion_id uuid NULL,
            outcome text NOT NULL CHECK (outcome IN ('done', 'refused')),
            detail text NULL CHECK (length(detail) <= 400)
        );
        CREATE INDEX ix_operator_events_occurred ON platform.operator_events (occurred_at DESC, id DESC);
        CREATE INDEX ix_operator_events_workspace ON platform.operator_events (workspace_id) WHERE workspace_id IS NOT NULL;
        CREATE TABLE platform.tenant_deletions (
            id uuid PRIMARY KEY,
            deleted_at timestamptz NOT NULL DEFAULT now(),
            closed_at timestamptz NULL,
            retention_until timestamptz NOT NULL,
            workspace_sha256 text NOT NULL CHECK (workspace_sha256 ~ '^[0-9a-f]{64}$'),
            tables integer NOT NULL CHECK (tables >= 0),
            rows bigint NOT NULL CHECK (rows >= 0),
            files integer NOT NULL CHECK (files >= 0),
            file_bytes bigint NOT NULL CHECK (file_bytes >= 0),
            operator_name text NOT NULL
        );
        REVOKE ALL ON platform.operators, platform.operator_sessions, platform.operator_events, platform.tenant_deletions FROM PUBLIC;
        GRANT USAGE ON SCHEMA platform TO erp_operator;
        GRANT SELECT (id, email, email_normalized, display_name, language, password_hash, permissions, is_active, failed_count, locked_until, last_sign_in_at)
            ON platform.operators TO erp_operator;
        GRANT UPDATE (failed_count, locked_until, last_sign_in_at, password_hash) ON platform.operators TO erp_operator;
        GRANT SELECT, INSERT ON platform.operator_sessions TO erp_operator;
        GRANT UPDATE (revoked_at) ON platform.operator_sessions TO erp_operator;
        GRANT SELECT, INSERT ON platform.operator_events TO erp_operator;
        GRANT SELECT ON platform.tenant_deletions TO erp_operator;
        """;

    public const string OperatorTablesDown = """
        DROP TABLE IF EXISTS platform.tenant_deletions;
        DROP TABLE IF EXISTS platform.operator_events;
        DROP TABLE IF EXISTS platform.operator_sessions;
        DROP TABLE IF EXISTS platform.operators;
        REVOKE ALL ON SCHEMA platform FROM erp_operator;
        """;
}
