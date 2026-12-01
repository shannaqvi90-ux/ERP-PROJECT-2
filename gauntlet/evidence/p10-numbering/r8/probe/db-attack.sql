SET ROLE erp_app;
\echo -- no tenant bound
SELECT count(*) FROM numbering.sequences;
SELECT count(*) FROM numbering.counters;
SELECT count(*) FROM numbering.issued_numbers;
\echo -- tenant A bound in a transaction, try to read/write tenant B rows
BEGIN;
SELECT set_config('app.tenant_id','0190a000-0000-7000-8000-000000000001',true), set_config('app.tenant_tx', extract(epoch from now())::text, true), set_config('app.company_scope','all',true), set_config('app.company_tx', extract(epoch from now())::text, true);
SELECT tenant_id, count(*) FROM numbering.sequences GROUP BY 1;
SELECT count(*) FROM numbering.sequences WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
UPDATE numbering.sequences SET prefix='HACK-' WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
UPDATE numbering.counters SET next_value=1 WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
SELECT count(*) AS a_issued FROM numbering.issued_numbers;
INSERT INTO numbering.issued_numbers(id, tenant_id, company_id, sequence_id, document_type, period_year, period_month, value, number, document_date, gapless) SELECT gen_random_uuid(), '0190a000-0000-7000-8000-000000000002', company_id, sequence_id, document_type, 2026, 0, 999999, 'X-1', current_date, false FROM numbering.issued_numbers LIMIT 1;
UPDATE numbering.issued_numbers SET number='CHANGED' WHERE true;
DELETE FROM numbering.issued_numbers WHERE true;
ROLLBACK;
\echo -- tenant tx stamp forged with a stale epoch
BEGIN;
SELECT set_config('app.tenant_id','0190a000-0000-7000-8000-000000000002',true), set_config('app.tenant_tx','1',true);
SELECT count(*) FROM numbering.sequences;
ROLLBACK;
\echo -- erp_app trying to turn RLS off
ALTER TABLE numbering.sequences DISABLE ROW LEVEL SECURITY;
