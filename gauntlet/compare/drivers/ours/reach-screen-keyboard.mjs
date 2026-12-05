// Three expert keyboard paths: the go-to keys (G, then U for Users), the navigation pane (Alt+M
// focuses the current entry, Enter opens it) and the command palette (Ctrl+K, a few letters,
// Enter). The harness counts the best per metric.
async function signIn(ctx) {
  const page = ctx.page;
  await page.goto(ctx.product.baseUrl + '/');
  await page.locator('input[name="email"]:focus').waitFor();
  await page.keyboard.type(ctx.product.users.admin.login);
  await page.keyboard.press('Tab');
  await page.keyboard.type(ctx.product.users.admin.password);
  await page.keyboard.press('Enter');
  await page.locator('nav.navpane a').first().waitFor();
  await page.waitForTimeout(300);
}
const usersList = () => location.pathname === '/identity/users' && document.querySelectorAll('main table tbody tr').length > 0;
const nav = async (op) => {
  await op.press('Alt+m', { label: 'navigation pane' });
  // Contacts, Team notes (p17's demo module, on for the demo workspace) and Reports come before the
  // Settings entries, so Users is the fourth entry.
  await op.press('ArrowDown', { label: 'next entry' });
  await op.press('ArrowDown', { label: 'next entry' });
  await op.press('ArrowDown', { label: 'next entry' });
  await op.waitFor(() => document.activeElement?.closest('nav.navpane') && document.activeElement.getAttribute('href') === '/identity/users', { label: 'Users entry focused' });
  await op.press('Enter', { label: 'open' });
  await op.waitFor(usersList, { label: 'users list' });
  return {};
};
const goTo = async (op) => {
  await op.press('g', { label: 'go to' });
  await op.waitFor('[data-goto-hint]', { label: 'go-to keys shown' });
  await op.press('u', { label: 'Users' });
  await op.waitFor(usersList, { label: 'users list' });
  return {};
};
const palette = async (op) => {
  await op.press('Control+k', { label: 'command palette' });
  await op.waitFor('[role=dialog] input[role=combobox]', { label: 'palette open' });
  await op.type('us', { label: 'screen search' });
  await op.waitFor(() => (document.querySelector('[role=option][aria-selected=true]')?.textContent || '').startsWith('Users'), { label: 'Users first' });
  await op.press('Enter', { label: 'open' });
  await op.waitFor(usersList, { label: 'users list' });
  return {};
};
export default {
  built: true,
  path: 'G > U (go-to keys); or Alt+M (navigation pane) > Down > Down > Down (Users focused) > Enter; or Ctrl+K > "us" > Enter.',
  signIn,
  run: goTo,
  variants: {
    goTo: { path: 'G > U', run: goTo },
    navigation: { path: 'Alt+M > Down > Down > Down > Enter', run: nav },
    palette: { path: 'Ctrl+K > "us" > Enter', run: palette },
  },
  // Keyboard only: the task says so (keyboardOnly) and the harness fails a run with a pointer step.
  async verify(ctx) {
    const ui = await ctx.read(() => ({ url: location.pathname, heading: document.querySelector('main h1')?.textContent?.trim(), rows: document.querySelectorAll('main table tbody tr').length }));
    return { verified: ui.url === '/identity/users' && ui.rows > 0, details: ui };
  },
};
