# Plan: the best UI and design for Bizora

Agreed with the owner on 2026-12-06 ("haan"). The owner is today the only user, so "real users" below
means the owner plus simulated walkthroughs until outside users are available. Design G (#52) stays the
direction. Owner decisions keep their numbers; nothing here weakens a test (rule 9).

## 1. The design system as the foundation
- Fix design G's rules as tokens: colour, typography (English and Arabic), spacing, radius, elevation,
  icons, motion. Document each component's rules: buttons, inputs, tables, forms, tabs, panels, toasts,
  dialogs, empty states.
- Storybook (MIT) catalogues every component in English and Arabic and in light, dark and high-contrast.
- New screens are composed from these components only.

## 2. An audit of today's screens (right after serial-28)
For every navigable screen and open record panel, in English and Arabic, in light, dark and high-contrast:
- a design critique (hierarchy, layout, readability, where a user would hesitate);
- a design system audit (colours, spacing, fonts, buttons and icons used consistently; anything off-system);
- accessibility: an axe-core scan (approved as test-only, #75) plus a manual review of keyboard order,
  focus and screen-reader labels;
- UX copy: button labels, errors and empty states, English and Arabic.

The report goes to the owner, and its fixes are routed to p18 (and to the owning pieces) in the next round.

## 3. Design first, then code, for every new module
Accounting, sales, purchase and later modules: their key screens and flows are designed first, as an
artifact or in Figma, and approved by the owner before builders start.

## 4. A benchmark wider than Odoo
Critics keep the Odoo comparison (steps, keys, seconds). Design review also learns from best-in-class
business software (Dynamics 365, our stated direction; Stripe's dashboard; Linear) for clarity, speed and
calm density. We learn from them and never copy their code, views or text (as rule 7 says for Odoo).

## 5. Users, while the owner is the only one
- **The owner as tester:** for each module, a short script of 5 or 6 real tasks ("create a customer and a
  tax invoice"). The owner tries them on the demo and says where it felt slow or unclear. About 30 min.
- **Simulated walkthroughs (supporting evidence only):** agents play set personas (a new clerk, an
  accountant, an Arabic-first owner), carry out the tasks in the real browser with Playwright, and report
  every hesitation, unclear label and extra step. The comparison harness's step and time counts back this up.
  These never replace real people.
- **When available:** the accountant who signs off golden scenarios also tries the screens. The first pilot
  customers test before go-live. A paid usability platform or a senior UI/UX designer review is optional
  and is the owner's decision.

## 6. Polish
- First-run experience: a setup wizard, and empty states that guide.
- Dashboards and charts that read at a glance.
- Arabic typography: an approved Arabic font, line height and spacing tuned for Arabic.
- Speed as design: immediate response to every action, and skeletons while loading.
- Tablet and narrow-screen layouts.

## 7. Guarding it permanently
Visual regression screenshots and axe-core run in every verify, so a change cannot quietly break the design
or accessibility.

## Order
| When | What |
| --- | --- |
| After serial-28 | 2: the audit report to the owner; fixes routed |
| After the foundation | 1 and 7: design system tokens, Storybook, visual regression, axe-core in verify |
| Before accounting | 3 and 4: accounting screens designed and approved |
| Every module | 5 and 6: the owner's task script, simulated walkthroughs, polish |
