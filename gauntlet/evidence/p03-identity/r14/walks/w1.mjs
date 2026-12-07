// W1 (EN, keyboard): admin creates a user with the read-only role; the user signs in with the set-up code,
// sees only what the role grants, and the API refuses a write. Then the admin opens "What they can do".
import { browser, fresh, signIn, shot, log, saveLog, focused, BASE } from './lib.mjs';
const b = await browser();
const { page } = await fresh(b, 'en');
await signIn(page, 'admin@alnoor.example');
await page.getByRole('button', { name: 'Sign out' }).waitFor();
await page.locator('main').click({ position: { x: 5, y: 5 } }).catch(() => {});
await page.keyboard.press('Escape');
await page.locator('body').focus();
await page.keyboard.press('g'); await page.keyboard.press('u');
await page.locator('table tbody tr').first().waitFor();
log('url after G U:', page.url(), 'focus:', await focused(page));
const total = await page.locator('main').innerText();
log('users screen count text:', (total.match(/[\d,]+\s+users?/i) || [''])[0], '|', (total.match(/of\s+[\d,]+/i) || [''])[0]);
const local = `crit.clerk.${Date.now().toString(36)}`;
await page.keyboard.press('Alt+n');
log('after Alt+N focus:', await focused(page));
await page.keyboard.type(local); await page.keyboard.press('Tab');
log('email:', await page.locator('input[name="email"]').inputValue(), 'name:', await page.locator('input[name="displayName"]').inputValue());
await page.keyboard.press('Alt+o');
log('after Alt+O focus:', await focused(page));
await page.keyboard.type('read-only'); await page.keyboard.press('Enter');
log('read-only checked:', await page.getByRole('checkbox', { name: /Read-only/ }).isChecked());
await shot(page, '01-new-user-restricted-role-before-save-en.jpg');
await page.keyboard.press('Control+Enter');
const code = (await page.getByTestId('setup-code').textContent()).trim();
log('set-up code shown:', code.replace(/[A-Z2-9]/g, 'X'));
await shot(page, '02-set-up-code-shown-en.jpg');
// The clerk signs in
const c2 = await b.newContext({ viewport: { width: 1440, height: 900 }, locale: 'en-US' });
const clerk = await c2.newPage();
await clerk.goto(`${BASE}/?email=${encodeURIComponent(local + '@alnoor.example')}`);
await clerk.locator('input[name="password"]').waitFor();
await clerk.keyboard.type(code); await clerk.keyboard.press('Enter');
await clerk.locator('input[name="newPassword"]').waitFor();
await clerk.keyboard.type('Clerk-Own-Pass-2026'); await clerk.keyboard.press('Tab'); await clerk.keyboard.type('Clerk-Own-Pass-2026'); await clerk.keyboard.press('Enter');
await clerk.getByRole('button', { name: 'Sign out' }).waitFor();
const nav = await clerk.locator('nav').first().innerText();
log('clerk nav:', nav.replace(/\s+/g, ' ').slice(0, 300));
await clerk.locator('nav a[href="/identity/users"]').first().click();
await clerk.locator('table tbody tr').first().waitFor();
log('clerk New user buttons:', await clerk.getByRole('button', { name: 'New user' }).count());
await clerk.locator('table tbody tr').first().click();
await clerk.locator('aside h2').waitFor();
log('clerk Save buttons:', await clerk.getByRole('button', { name: 'Save' }).count(), 'Reset:', await clerk.getByRole('button', { name: /Reset password/ }).count(), 'history tab:', await clerk.getByRole('tab', { name: 'Sign-in history' }).count());
await shot(clerk, '03-read-only-user-sees-no-actions-en.jpg');
for (const [m, p, body] of [['POST', '/api/identity/users', { email: `x.${Date.now()}@alnoor.example`, displayName: 'X', language: 'en', roleIds: [] }], ['POST', '/api/identity/roles', { nameEn: 'X' + Date.now(), nameAr: 'س', permissions: [] }]]) {
  const r = await clerk.request.fetch(BASE + p, { method: m, headers: { 'X-Erp-Request': '1' }, data: body });
  log(`clerk ${m} ${p} -> ${r.status()}`);
}
const r2 = await clerk.request.get(BASE + '/api/identity/users?take=1', { headers: { 'X-Erp-Request': '1' } });
const anyId = (await r2.json()).items[0].id;
const r3 = await clerk.request.get(`${BASE}/api/identity/users/${anyId}/sign-ins`, { headers: { 'X-Erp-Request': '1' } });
log('clerk GET sign-ins of another user ->', r3.status());
// Admin: What they can do
await page.reload();
const sb = page.getByRole('searchbox', { name: 'Search by name, initials or e-mail' });
await sb.waitFor(); await sb.fill(local); await page.waitForTimeout(600);
log('rows for new user:', await page.locator('table tbody tr').count());
await sb.press('Enter');
await page.getByRole('tab', { name: 'What they can do' }).click();
await page.waitForTimeout(500);
log('what they can do:', (await page.locator('aside').innerText()).replace(/\s+/g, ' ').slice(0, 600));
await shot(page, '04-what-they-can-do-en.jpg');
saveLog('w1-restricted-user-en.txt');
await b.close();
