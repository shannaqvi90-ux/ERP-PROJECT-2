namespace Erp.Modules.Tenancy;

/// <summary>Database-side bookkeeping of the tenancy module.</summary>
internal static class TenancySql
{
    /// <summary>
    /// Counts kept by triggers, so a request can compare what it sees with the whole without
    /// reading rows outside its company scope: how many companies the workspace has
    /// (<c>tenants.company_count</c>; companies are never deleted) and how many companies each
    /// user may work in (<c>user_company_totals</c>). Both functions run with the caller's rights
    /// (no SECURITY DEFINER): the row being inserted or deleted is already one the caller may
    /// write, and the counters are tenant rows of the caller's own tenant. Existing rows are
    /// counted once here (the owner reads past row-level security only inside this migration's
    /// transaction; FORCE is restored before it commits).
    /// </summary>
    public const string AccessCounts = """
        CREATE FUNCTION tenancy.count_company() RETURNS trigger
            LANGUAGE plpgsql
            SET search_path = pg_catalog, pg_temp
        AS $$
        BEGIN
            UPDATE tenancy.tenants SET company_count = company_count + 1 WHERE id = NEW.tenant_id;
            RETURN NULL;
        END;
        $$;
        REVOKE ALL ON FUNCTION tenancy.count_company() FROM PUBLIC;
        CREATE TRIGGER count_company AFTER INSERT ON tenancy.companies
            FOR EACH ROW EXECUTE FUNCTION tenancy.count_company();

        CREATE FUNCTION tenancy.count_user_companies() RETURNS trigger
            LANGUAGE plpgsql
            SET search_path = pg_catalog, pg_temp
        AS $$
        BEGIN
            IF TG_OP IN ('DELETE', 'UPDATE') THEN
                UPDATE tenancy.user_company_totals SET company_count = company_count - 1, updated_at = now()
                 WHERE tenant_id = OLD.tenant_id AND user_id = OLD.user_id;
            END IF;
            IF TG_OP IN ('INSERT', 'UPDATE') THEN
                INSERT INTO tenancy.user_company_totals (id, tenant_id, user_id, company_count, created_at, updated_at)
                VALUES (gen_random_uuid(), NEW.tenant_id, NEW.user_id, 1, now(), now())
                ON CONFLICT (tenant_id, user_id) DO UPDATE SET company_count = tenancy.user_company_totals.company_count + 1, updated_at = now();
            END IF;
            RETURN NULL;
        END;
        $$;
        REVOKE ALL ON FUNCTION tenancy.count_user_companies() FROM PUBLIC;
        CREATE TRIGGER count_user_companies AFTER INSERT OR DELETE OR UPDATE OF tenant_id, user_id ON tenancy.user_company_access
            FOR EACH ROW EXECUTE FUNCTION tenancy.count_user_companies();

        SELECT set_config('app.actor_kind', 'migration', true);
        ALTER TABLE tenancy.tenants NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.companies NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.user_company_access NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.user_company_totals NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries NO FORCE ROW LEVEL SECURITY;
        UPDATE tenancy.tenants t SET company_count = (SELECT count(*) FROM tenancy.companies c WHERE c.tenant_id = t.id);
        INSERT INTO tenancy.user_company_totals (id, tenant_id, user_id, company_count, created_at, updated_at)
            SELECT gen_random_uuid(), tenant_id, user_id, count(*), now(), now() FROM tenancy.user_company_access GROUP BY tenant_id, user_id;
        ALTER TABLE tenancy.tenants FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.companies FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.user_company_access FORCE ROW LEVEL SECURITY;
        ALTER TABLE tenancy.user_company_totals FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries FORCE ROW LEVEL SECURITY;
        """;

    public const string AccessCountsDown = """
        DROP TRIGGER IF EXISTS count_user_companies ON tenancy.user_company_access;
        DROP FUNCTION IF EXISTS tenancy.count_user_companies();
        DROP TRIGGER IF EXISTS count_company ON tenancy.companies;
        DROP FUNCTION IF EXISTS tenancy.count_company();
        """;

    /// <summary>
    /// Tax registration numbers stored before the 15-digit rule (docs/compliance/vat-trn-format.md):
    /// one that is 15 digits once its spaces and dashes are removed is kept in that form; any other
    /// is moved, exactly as it was, to <c>legacy_tax_registration_number</c> (the company form shows
    /// it until the company is saved with a valid number), so nothing stored is lost. The owner
    /// reads past row-level security only inside this migration's transaction (FORCE is restored
    /// before it commits), as in <see cref="AccessCounts"/>; the audit trail records each change
    /// as the migration's.
    /// </summary>
    public const string TaxNumbersToFifteenDigits = """
        SELECT set_config('app.actor_kind', 'migration', true);
        ALTER TABLE tenancy.companies NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries NO FORCE ROW LEVEL SECURITY;
        UPDATE tenancy.companies
           SET tax_registration_number = translate(tax_registration_number, ' -', '')
         WHERE tax_registration_number IS NOT NULL
           AND tax_registration_number !~ '^[0-9]{15}$'
           AND translate(tax_registration_number, ' -', '') ~ '^[0-9]{15}$';
        UPDATE tenancy.companies
           SET legacy_tax_registration_number = tax_registration_number, tax_registration_number = NULL
         WHERE tax_registration_number IS NOT NULL
           AND tax_registration_number !~ '^[0-9]{15}$';
        ALTER TABLE tenancy.companies FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries FORCE ROW LEVEL SECURITY;
        """;

    /// <summary>Back to one column: a kept legacy number returns to the number where none was entered since.</summary>
    public const string TaxNumbersToFifteenDigitsDown = """
        SELECT set_config('app.actor_kind', 'migration', true);
        ALTER TABLE tenancy.companies NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries NO FORCE ROW LEVEL SECURITY;
        UPDATE tenancy.companies
           SET tax_registration_number = legacy_tax_registration_number
         WHERE tax_registration_number IS NULL AND legacy_tax_registration_number IS NOT NULL;
        ALTER TABLE tenancy.companies FORCE ROW LEVEL SECURITY;
        ALTER TABLE audit.entries FORCE ROW LEVEL SECURITY;
        """;

    /// <summary>The operator console's directory read (p17): erp_operator sees five columns of every workspace row, SELECT
    /// only. It owns nothing, bypasses nothing and holds no other right on a tenant table.</summary>
    public const string OperatorDirectoryUp = """
        GRANT USAGE ON SCHEMA tenancy TO erp_operator;
        GRANT SELECT (id, code, name_en, name_ar, status) ON tenancy.tenants TO erp_operator;
        CREATE POLICY operator_directory_read ON tenancy.tenants AS PERMISSIVE FOR SELECT TO erp_operator USING (true);
        """;

    public const string OperatorDirectoryDown = """
        DROP POLICY IF EXISTS operator_directory_read ON tenancy.tenants;
        REVOKE ALL ON tenancy.tenants FROM erp_operator;
        REVOKE ALL ON SCHEMA tenancy FROM erp_operator;
        """;

    /// <summary>
    /// The code of the workspace the unit of work is bound to, for the sign-in function (owned by
    /// the NOLOGIN resolver role erp_auth): an attempt that names a workspace (the code chosen on the
    /// sign-in screen) is recorded only in that workspace's account (critic p03 rounds 15 and 16).
    /// Invoker rights, no SECURITY DEFINER: it reads the one row of tenancy.tenants that row-level
    /// security shows the bound tenant (its own), and nothing with no tenant bound. The resolver may
    /// read only the id and code columns, and nothing else of the module.
    /// </summary>
    public const string BoundWorkspaceCode = """
        CREATE FUNCTION tenancy.bound_workspace_code() RETURNS text
            LANGUAGE sql STABLE
            SET search_path = pg_catalog, pg_temp
        AS $$
            SELECT t.code FROM tenancy.tenants t WHERE t.id = erp.current_tenant_id()
        $$;
        REVOKE ALL ON FUNCTION tenancy.bound_workspace_code() FROM PUBLIC;
        GRANT USAGE ON SCHEMA tenancy TO erp_auth;
        GRANT SELECT (id, code) ON tenancy.tenants TO erp_auth;
        GRANT EXECUTE ON FUNCTION tenancy.bound_workspace_code() TO erp_auth;
        """;

    public const string BoundWorkspaceCodeDown = """
        DROP FUNCTION tenancy.bound_workspace_code();
        REVOKE SELECT (id, code) ON tenancy.tenants FROM erp_auth;
        REVOKE USAGE ON SCHEMA tenancy FROM erp_auth;
        """;
}
