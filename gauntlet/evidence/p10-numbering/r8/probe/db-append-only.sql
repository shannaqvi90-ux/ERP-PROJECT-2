SET ROLE erp_app;
BEGIN;
SELECT set_config('app.tenant_id','0190a000-0000-7000-8000-000000000001',true), set_config('app.tenant_tx', extract(epoch from now())::text, true), set_config('app.company_scope','all',true), set_config('app.company_tx', extract(epoch from now())::text, true);
UPDATE numbering.issued_numbers SET number='CHANGED' WHERE true;
ROLLBACK;
BEGIN;
SELECT set_config('app.tenant_id','0190a000-0000-7000-8000-000000000001',true), set_config('app.tenant_tx', extract(epoch from now())::text, true), set_config('app.company_scope','all',true), set_config('app.company_tx', extract(epoch from now())::text, true);
DELETE FROM numbering.issued_numbers WHERE true;
ROLLBACK;
