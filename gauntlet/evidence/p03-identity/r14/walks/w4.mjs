// W4 (EN): on the W1 clerk: language Arabic + role in one company + default company, save by Ctrl+Enter;
// deactivate (sign-in refused), reactivate; 5 wrong passwords -> paused; history shows it; admin unblocks; reset password (new code).
import { browser, fresh, signIn, shot, log, saveLog, focused, BASE } from './lib.mjs';
const clerkLocal = process.argv[2];
const clerkEmail = `${clerkLocal}@alnoor.example`;
const b = await browser();
const { page } = await fresh(b, 'en');
await signIn(page, 'admin@alnoor.example');
await page.getByRole('button', { name: 'Sign out' }).waitFor();
const api = async (m, p, d) => { const r = await page.request.fetch(BASE + p, { method: m, headers: { 'X-Erp-Request': '1' }, data: d }); let j = null; try { j = await r.json(); } catch {} return { s: r.status(), j }; };
await page.keyboard.press('g'); await page.keyboard.press('u');
const sb = page.getByRole('searchbox', { name: 'Search by name, initials or e-mail' });
await sb.waitFor(); await page.keyboard.type(clerkLocal); await page.waitForTimeout(700);
await page.keyboard.press('Enter');
await page.locator('aside h2').waitFor();
const uid = (await api('GET', `/api/identity/users?search=${clerkLocal}&take=5`)).j.items[0].id;
log('clerk id', uid);
// language
await page.locator('aside select[name=language]').focus();
await page.keyboard.press('ArrowDown');
log('language now:', await page.locator('aside select[name=language]').inputValue());
// role in one company
await page.locator('aside select[name=companyRoleCompany]').selectOption({ index: 1 });
await page.locator('aside select[name=companyRoleRole]').selectOption({ label: 'Company manager' }).catch(async () => { await page.locator('aside select[name=companyRoleRole]').selectOption({ index: 2 }); });
await page.locator('aside').getByRole('button', { name: 'Add', exact: true }).click();
const dc = page.locator('aside select[name=defaultCompany]');
const dcOpts = await dc.evaluate((e) => [...e.options].map((o) => o.text));
log('default company options:', dcOpts.join(' / '));
if (dcOpts.length > 1) await dc.selectOption({ index: dcOpts.length - 1 });
await dc.focus();
await page.keyboard.press('Control+Enter');
await page.waitForTimeout(1500);
log('status:', (await page.locator('aside [role=status], aside [role=alert]').allInnerTexts()).join(' | '));
const u = (await api('GET', `/api/identity/users/${uid}`)).j;
log('server user:', JSON.stringify({ language: u.language, isActive: u.isActive, companyRoles: u.companyRoles, defaultCompanyId: u.defaultCompanyId, roleIds: u.roleIds }).slice(0, 400));
await shot(page, '08-user-language-company-role-default-company-en.jpg');
// deactivate
const active = page.getByRole('checkbox', { name: 'Active (can sign in)' });
await active.focus(); await page.keyboard.press('Space'); await page.keyboard.press('Control+Enter'); await page.waitForTimeout(1200);
log('after deactivate status:', (await page.locator('aside [role=status], aside [role=alert]').allInnerTexts()).join(' | '), 'server isActive:', (await api('GET', `/api/identity/users/${uid}`)).j.isActive);
const tryIn = async (pw) => { const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'content-type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email: clerkEmail, password: pw }) }); return `${r.status} ${(await r.text()).slice(0, 120)}`; };
log('deactivated clerk right password ->', await tryIn('Clerk-Own-Pass-2026'));
await active.focus(); await page.keyboard.press('Space'); await page.keyboard.press('Control+Enter'); await page.waitForTimeout(1200);
log('reactivated server isActive:', (await api('GET', `/api/identity/users/${uid}`)).j.isActive);
log('reactivated clerk right password ->', await tryIn('Clerk-Own-Pass-2026'));
// lockout from a fresh browser on the shared address
const { page: p2 } = await fresh(b, 'en');
for (let i = 1; i <= 6; i++) {
  await p2.locator('input[name="email"]').fill(clerkEmail); await p2.locator('input[name="password"]').fill('Wrong-Pass-' + i); await p2.keyboard.press('Enter');
  await p2.waitForTimeout(900);
  log(`wrong ${i}:`, (await p2.locator('[role=alert], [role=status]').allInnerTexts()).join(' | ').slice(0, 200));
}
await p2.locator('input[name="password"]').fill('Clerk-Own-Pass-2026'); await p2.keyboard.press('Enter'); await p2.waitForTimeout(1200);
log('right password after 6 wrong:', (await p2.locator('[role=alert], [role=status]').allInnerTexts()).join(' | ').slice(0, 300));
await shot(p2, '09-paused-after-wrong-passwords-en.jpg');
// admin: history tab
await page.getByRole('tab', { name: 'Sign-in history' }).click(); await page.waitForTimeout(1200);
log('history:', (await page.locator('aside').innerText()).replace(/\s+/g, ' ').slice(0, 700));
await shot(page, '10-sign-in-history-paused-en.jpg');
const unb = page.getByRole('button', { name: 'Allow sign-in again' });
log('unblock buttons:', await unb.count());
if (await unb.count()) { await unb.first().click(); await page.waitForTimeout(1200); log('after unblock:', (await page.locator('aside [role=status], aside [role=alert]').allInnerTexts()).join(' | ')); }
log('right password after unblock (API, same address) ->', await tryIn('Clerk-Own-Pass-2026'));
// reset password
await page.getByRole('tab', { name: 'Details' }).click();
const rp = page.getByRole('button', { name: 'Reset password…' });
log('reset buttons:', await rp.count());
await rp.click(); await page.waitForTimeout(500);
log('reset dialog focus:', await focused(page));
await page.getByRole('button', { name: 'Reset password', exact: true }).click(); await page.waitForTimeout(1200);
log('after reset:', (await page.locator('aside').innerText()).replace(/\s+/g, ' ').replace(/[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}/g, 'XXXX-XXXX-XXXX').slice(0, 300));
log('old password after reset ->', await tryIn('Clerk-Own-Pass-2026'));
saveLog('w4-user-lifecycle-en.txt');
await b.close();
