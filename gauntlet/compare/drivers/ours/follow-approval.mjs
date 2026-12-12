import { OursApi, oursAs } from '../../lib/ours-api.mjs';

// Written by the p13 builder (round 1). Odoo Community has no generic approvals app; its nearest
// feature is the purchase order that waits for a purchase manager (Odoo's driver approves one). Ours
// follows the same story with our own approval flow: a colleague (the other administrator) has just
// sent a demo purchase request of AED 7,500 for approval, above the rule's AED 5,000, and the approver
// signs in on the home screen.
//
// Shortest expert path: the home screen's approvals card lists what waits for the approver, each a
// link that opens the request in the inbox with its decision ready (round 1) > click the request >
// click Approve. No dialog, no typing: Approve needs no comment. Two clicks and no key, against the
// four clicks of Odoo's path (Apps menu, Purchase, the order, Approve Order).

const TITLE = 'Office chairs for the new floor';

export default {
  built: true,
  path: 'Home (the approvals card lists what waits for you) > click the request (opens in the inbox, decision ready) > click Approve.',
  async setup(ctx) {
    // The sender is the other administrator: nobody approves their own request.
    const sender = await oursAs(ctx.product, 'adminArabic');
    const title = `${TITLE} ${Date.now().toString(36)}`;
    const demo = await sender.post('/api/approvals/demo', { title, amount: 7500, currency: 'AED', note: 'Needed by the end of the month' });
    const request = await sender.post('/api/approvals/requests', { recordType: 'approvals.demo_requests', recordId: demo.id, comment: 'Above the approval limit' });
    if (request.status !== 'pending') throw new Error(`set-up request is ${request.status}, expected "pending" (check the approval rule of AED 5,000)`);
    ctx.state.title = title;
    ctx.state.demoId = demo.id;
    ctx.state.requestId = request.id;
  },
  async signIn(ctx) {
    const page = ctx.page;
    const { login, password } = ctx.product.users.admin;
    await page.goto(ctx.product.baseUrl + '/');
    await page.locator('input[name="email"]:focus').waitFor();
    await page.keyboard.type(login);
    await page.keyboard.press('Tab');
    await page.keyboard.type(password);
    await page.keyboard.press('Enter');
    await page.locator('nav[aria-label="Main navigation"]').waitFor();
    await page.locator('main h1').waitFor();
  },
  async run(op, ctx) {
    const page = op.page;
    const item = page.locator('.ap-home-items a', { hasText: ctx.state.title });
    await op.waitFor(item, { label: 'the request waiting for approval, listed on the home screen' });
    await op.shot('orders waiting for approval');
    await op.click(item, { label: 'open the request waiting for approval' });
    await op.waitFor(page.locator('[data-testid="approve"]'), { label: 'request open, Approve ready' });
    await op.click(page.locator('[data-testid="approve"]'), { label: 'Approve' });
    await op.waitFor(() => document.querySelector('[data-testid="request-status"]')?.textContent?.trim() === 'Approved' && !document.querySelector('[data-testid="decide"]'), { label: 'request approved' });
    return { listed_on_home: true };
  },
  async verify(ctx) {
    const api = new OursApi(ctx.product).withBrowserSession(await ctx.context.cookies());
    const request = await api.get(`/api/approvals/requests/${ctx.state.requestId}`);
    const demo = await api.get(`/api/approvals/demo/${ctx.state.demoId}`);
    const approval = request.events.find(e => e.kind === 'approved');
    return {
      verified: request.status === 'approved' && demo.status === 'approved' && !!approval && /admin|Mariam/i.test(`${approval.actorNameEn}`) && !!request.decidedAt,
      details: { request: request.recordTitleEn, status: request.status, record_status: demo.status, approved_by: approval?.actorNameEn ?? null, decided_at: request.decidedAt },
    };
  },
  async cleanup(ctx) {
    if (!ctx.state.requestId) return;
    // Left waiting (the run failed before approving): the sender calls it back so the approver's inbox stays as it was; the draft goes.
    const sender = await oursAs(ctx.product, 'adminArabic');
    await sender.post(`/api/approvals/requests/${ctx.state.requestId}/recall`, {}, { allow: [409, 403, 404] }).catch(() => { });
    await sender.request('DELETE', `/api/approvals/demo/${ctx.state.demoId}`, undefined, { allow: [409, 404] }).catch(() => { });
  },
};
