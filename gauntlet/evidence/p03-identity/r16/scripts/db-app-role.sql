\set ON_ERROR_STOP 0
SET ROLE erp_app;
SELECT set_config('app.tenant_id','0190a000-0000-7000-8000-000000000001',false);
SELECT 'users B visible' k, count(*) FROM identity.users WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
SELECT 'roles B visible', count(*) FROM identity.roles WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
SELECT 'attempts B visible', count(*) FROM identity.sign_in_attempts WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
SELECT 'creds visible', count(*) FROM identity.user_credentials WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
SELECT 'users A visible', count(*) FROM identity.users;
UPDATE identity.users SET display_name='pwn' WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
DELETE FROM identity.roles WHERE tenant_id='0190a000-0000-7000-8000-000000000002';
INSERT INTO identity.roles (id, tenant_id, name_en, name_ar) VALUES (gen_random_uuid(),'0190a000-0000-7000-8000-000000000002','x','x');
SET row_security = off;
SELECT 'failures table readable', count(*) FROM identity.sign_in_failures;
SELECT 'verify_sign_in with tenant bound' k, count(*) FROM identity.verify_sign_in('admin@gulfsteel.example', NULL, 's', '1', 'ua', 5, 15, false, NULL, NULL);
SELECT set_config('app.tenant_id','',false);
SELECT 'challenges, unbound' k, * FROM identity.verify_sign_in('admin@gulfsteel.example', NULL, 's', '1', 'ua', 5, 15, false, NULL, NULL);
SELECT 'users visible unbound', count(*) FROM identity.users;
