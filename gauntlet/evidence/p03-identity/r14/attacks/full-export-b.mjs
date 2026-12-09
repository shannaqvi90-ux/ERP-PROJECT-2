import { session } from '../walks/api.mjs';
const B = await session('admin@gulfsteel.example');
for (const [m,p] of [['GET','/api/importexport/tenant-exports/01a2505d-eecf-7f29-a590-bbe8cac75ffe'],['POST','/api/importexport/tenant-exports/01a2505d-eecf-7f29-a590-bbe8cac75ffe/download'],['GET','/api/jobs/jobs/01a2505d-eedf-7401-8ffc-8ff66d993984'],['GET','/api/jobs/jobs/01a2505d-eedf-7401-8ffc-8ff66d993984/output']]) { const r = await B.call(m,p); console.log(`B ${m} ${p} -> ${r.s}`); }
