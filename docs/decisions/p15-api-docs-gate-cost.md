# p15-api-docs: what the integrations surface costs the gates, and the cuts of round 2

Round 1 passed every test in its integrator's alone verify (serial-28, merge 08f90dcd on d1d1a861) but used
44,377 processor-seconds against a limit of 32,900 (maximum 29,400 plus the 3,500 of a first integration).
This record gives the measured share of the piece and what round 2 cut. Nothing here attacks any endpoint
less: every endpoint, phase, value class and judgement of the gates is unchanged.

## Measured share (from the kept folders of the alone verifies)

Processor seconds per dotnet test group. Base: the integration branch's last full dotnet stage before p15
(kept folder 20261204T010917Z-636832, same tree as d1d1a861 apart from verdict files). r1 and r1c: the two
alone runs of the p15 merge (20261203T085125Z-3251797 and 20261203T214137Z-4178985; same request counts,
r1c on a machine where 58 % of the processor time was other work).

| Group | Base | p15 r1 | p15 r1c |
|---|---|---|---|
| G1 HTTP shares (http-0..3) | 14,447 | 19,192 | 24,693 |
| G1 non-interference shares (ni-0..2) | 1,959 | 2,463 | 3,393 |
| gates-rest | 4,323 | 4,965 | 5,346 |
| self-http | 3,186 | 3,144 | 3,430 |
| listvolume, self-company, self-ni, judges | 1,324 | 1,331 | 1,422 |
| dotnet stage | 26,029 | 31,921 | 39,299 |

The HTTP shares are the share that matters. Their counters (tenant A requests; tenant B's reader runs as long
as the attack and grows with it):

| Counter | Base | p15 |
|---|---|---|
| endpoints attacked | 307 | 352 |
| tenant A requests | 2,460,938 | 3,132,490 |
| tenant B requests | 2,655,392 | 3,283,372 |
| tenant B ids (all / sampled per parameter) | 4,801 / 146 | 5,656 / 162 |
| tenant B text values / undocumented-name probe values | 454 / 120 | 478 / 127 |

Processor time per request (A and B together): base 2.82 ms, r1 2.98 ms, r1c 3.83 ms (the same requests
on a loaded machine). The request cost ceiling test (RequestCostTests) shows no new statement per request: an
ordinary session sends no extra statement for the token ceiling (`ApiTokenScope` sends none unless the secret
starts with `erpt_`).

Where the 671,552 extra tenant A requests came from (estimates from the cost-by-endpoint and cost-by-parameter
lines of the shard reports):

- About 400,000: the 45 new endpoints. 33 of them are the generic list endpoints every registered list gets
  (definition, views, shared views, their writes, the report print), 11 for each of the three lists
  (tokens, webhooks, deliveries); the rest are the piece's own 16 (a no-route GET such as
  `/api/integrations/webhooks/events` costs about 12,000; a GET with an `{id}` route about 8,300).
- About 136,000: the integrations isolation probe. It tried every one of tenant B's ids (5,656) twelve ways,
  with and without tenant headers.
- About 130,000: the corpus every endpoint is attacked with grew. Each tenant table that holds tenant B rows
  adds one undocumented-name probe value (13 names x attack and control x English and Arabic on every
  endpoint, about 15,000 requests) and up to five sampled ids (about 3,300 requests each); each column of
  B-only text adds a probe value and up to three class representatives. The four integrations tables and
  three such columns added 16 sampled ids, 9 representatives and 7 probe values.
- The piece's 99 seeded gate rows also brought about 750 audit-entry ids, which the other probes that try
  every id of tenant B (jobs 14 requests per id, import/export 14, company logo 3) also send.

## Cuts in round 2

1. **The isolation probe** (`IntegrationsIsolationProbe`) now attacks every id of tenant B's own tokens,
   webhooks and deliveries (read from B's own lists right before the attack, up to 200 of each), tenant B
   itself, and 60 of B's other ids spread evenly over the whole set (`TargetIds`). Every route the probe
   attacks takes only integrations ids; the gate's HTTP attack already sends five ids of every one of B's
   tables to each of these routes. When B's own rows cannot be read, every id goes, as before. The
   attachments probe (120 ids) and the report probe (40) already cap the same way.
   About 136,000 requests become about 1,700 (B's 10 own rows, B, 60 others, times 24).
2. **The gate seed** (`IntegrationsSeeder`, gate profile only; demo is unchanged): 2 tokens (one revoked, one
   expired), 2 webhooks (one for the contact and rate events, so the gates' writes still make deliveries in
   each tenant's own log; one for test events), 6 deliveries (delivered at the first and the second try, one
   failed after every try): 25 rows with 15 tries instead of 99. Every kind of row and state the gates judge
   is still there. Tenant B's ids fall by about 600 (rows and their audit entries); sampled ids 16 to 13;
   B-only text values 24 to 6 (2 per column, so 2 representatives instead of 3).

Processor time this round adds: none; it removes some (above).

Expected effect on the HTTP shares: about 173,000 fewer tenant A requests (probe 134,000; other probes'
per-id work 19,000; sampled ids and representatives 20,000), a quarter of the piece's added requests, about
1,000 s at r1's cost per request, plus the probe's 134,000 answers no longer searched for markers and the
id-iterating attack classes (import/export, attachments) working through 600 fewer ids.

### A/B measurement (2026-12-05, builder, through the verify slot)

The G1 HTTP attack with only the 49 integrations endpoints in scope (`IsolationAttack.RunAsync(only: ...)`, every
phase and judgement as in the gate, the data probes running), from a scratch test that was not committed, on the
tree before the cuts (cb5a8c46) and after (445619d1), one after the other at loads 8 to 13:

| | Before | After |
|---|---|---|
| tenant A requests | 361,541 | 332,590 (-28,951, -8 %) |
| tenant B requests | 109,834 | 109,430 |
| tenant B ids (sampled) | 1,286 (135) | 1,148 (133) |
| attack processor seconds | 953 | 944 |
| wall seconds | 631 | 649 |
| leaks, server errors | 0, 0 | 0, 0 |

The scoped environment holds 1,286 tenant B ids against the 5,656 of a share's environment in the full verify, so
the probe's part of the cut is about four times larger there (24 requests per id). The probe's requests are cheap
refusals (404 in a few milliseconds), so the processor time of the scoped run moved by less than its noise; the
full verify's saving is expected in the hundreds of seconds, not thousands. What is left of the piece's cost is
its endpoints and tables (above), which is where p00 round 25's family-measured dealing and its route-probe cache
(p00-foundation-r25 decision record, sections 1 and 2) act; that round is integrated before this piece.

## What was not cut, and why

- The 33 generic list endpoints of the three lists. Every list of the product has them (saved and shared
  views, print and export); a token or webhook screen without them would be the one list that cannot keep a
  view or print. The lead's note for this run says p00 round 25 makes the G1 generators scale by endpoint
  family, which is where these endpoints' cost belongs (they share one handler per family).
- The two catalogue GETs (`/tokens/permissions`, `/webhooks/events`): they need different permissions
  (making tokens, reading webhooks), so one endpoint cannot serve both; identity's permission catalogue needs
  `identity.roles.read`, which a token maker may not have.
- Making the webhook addresses the same text in both tenants (one text class fewer): the address is the only
  B-only marker of the address column, and a leak of addresses alone would go unseen.
- Merging webhook tries into the delivery row (one table fewer): the tries are an append-only log the database
  enforces (the application role cannot change or remove one); a JSON array in the delivery row could be
  rewritten by any update of the delivery.

## Integration fix 1 of round 2 (serial-28): the gate webhook's events

The integrator's alone verify of the round 2 merge (on 76963da3, with p00 r25 and p11 r5; kept folder
`.verify-failed/20261205T175331Z-2325249`) passed every test and used 34,224 s against 32,900 s (dotnet 29,521,
web 3,560, e2e 1,027, timing 116; load up to 29.9, 57.8 % of the machine's processor time other work). Against
p00 r25's second alone run (`20261205T121928Z-1452570`, 31,815 s, before p11 r5 and p15): HTTP shares
16,367 -> 18,079 s, gates-rest 4,325 -> 5,172 s, self-http 2,763 -> 3,239 s; tenant A requests of the HTTP
shares 2,234,506 -> 2,800,010; tenant B ids 4,793 -> 5,506.

Where the 713 extra tenant B ids come from (a gate environment, counted after tenant B's own writes, where the
attack collects them; scratch test, not committed):

| Source | Ids |
|---|---|
| saved and shared views of the three integrations lists (53 + 35 + 27), with their audit entries | about 435 |
| webhook deliveries made by tenant B's own writes, their delivery jobs, tries and audit entries | about 250 |
| the seeded integrations rows and their audit entries | about 30 |

The views come from the gates' generic writes on every registered list (p00's machinery, one family per list);
the deliveries came from the gate seed's first webhook, which subscribed to the contact events as well as the
rate events. The gates write contacts about five times as often as rates (deliveries by event in that count:
contact created 25, contact changed 22, rate created 6, rate changed 2, rate removed 2, test 4), and every
delivery is also a job the worker runs, traced, during the attack, in both tenants.

Fix: the gate profile's record-event webhook ("Accounting export") subscribes to the three rate events only
(created, changed, removed). Every kind of record event still makes deliveries in each tenant's own log through
the same publishing code; contact events between workspaces stay covered by
`WebhookTests.A_workspaces_events_never_reach_another_workspaces_addresses`. The demo profile is unchanged.

Measured (same scratch count, before -> after): tenant B ids 5,498 -> 5,324; deliveries 61 -> 16; delivery jobs
55 -> 10; audit entries of jobs 86 -> 41 and of deliveries 61 -> 16. No full verify was run (owner decision #41:
the integrator's alone run is the first); expected saving: hundreds of seconds (fewer ids for the id-walking
probes, about 31 requests per id per share, and far fewer delivery jobs run and traced during the attacks), not
the whole 1,324 s. What is left of the piece's share is the 45 endpoints and the saved views of its three lists,
both the shared gate machinery's per-family cost (p00).

## Round 3 (serial-29): the write-set gate's webhook, and where the piece's processor time is

### The failing write-set lines

Integration fix 1 above made the gate seed's record-event webhook ask for the rate events only. The write-set gate
(`G2WriteSetTests`) runs in its own gate-profile workspace, so from then on no request of its run wrote the delivery
and the job of a contact event, and four reviewed lines of tests/Gates/permission-write-sets.txt
(contacts.contacts.create and .update with integrations.webhook_delivery_log and jobs.jobs) were unused.

Choice: the write-set gate's own fixture (`WriteSetFixture`) gives tenant A of its workspace one more webhook, asking for
every event key the product registers (read from GET /api/integrations/webhooks/events, so a module that adds an event is
reached without a change here; written as the seed writes webhooks, to a `.example` address that is never looked up).
Only that workspace has it: the attack workspaces keep the cheap gate seed. Deleting the lines was not an option (contacts
still publish events, so the writes happen in production), and putting contact events back into the gate seed would bring
back round 2's cost in every attack share.

What it found: contacts.contacts.archive (archive and restore) publishes contacts.contact.archived and .restored, whose
deliveries and jobs no gate had reached before (the round 1 seed's webhook asked only for created and changed). Both
writes are now reviewed lines. Ratchet: g2.writeSetLines 85 -> 90 (every line must be used by a request of the run),
g2.writeSetEndpointsExercised 150 -> 153. Cost: one webhook row and the deliveries of the run's own contact and rate
writes in one workspace that runs no worker; the write-set test took 38 to 48 s here, as before.

### Processor time: what is the piece's, measured from the kept folders

The lead asked for a cut of at least 1,500 s. Per test group (processor seconds), the round 2 integration run with p15
(`.verify-failed/20261205T210712Z-2834676`, total about 33,500 s) against four alone runs of the integration branch
without p15 (2026-12-05 12:19, 2026-12-06 02:23, 05:21, 13:40):

| Group | without p15 (range) | with p15 |
|---|---|---|
| HTTP shares | 14,083 to 16,367 | 17,595 |
| gates-rest | 4,175 to 4,842 | 5,178 |
| self-http | 2,716 to 3,254 | 3,142 |
| NI shares | 600 to 804 | 748 |
| dotnet stage | 23,648 to 27,626 | 28,927 |

The spread of the runs without p15 (about 4,000 s on the dotnet stage for near-identical trees) is larger than the
cut asked for, so the piece's share is read from the attack's own accounting instead: tenant A's request seconds by
endpoint family over the four HTTP shares of the p15 run total 25,235 s, of which the integrations families are
2,209 s (8.8 %; 257,525 of 1,960,984 requests). Of these 2,209 s, 1,263 s are the generic list families every
registered list gets (print 469, saved views 395, shared views 269, definition 130), 875 s the piece's own 14 endpoints
(webhooks 323, deliveries 284, tokens 267) and 71 s the two catalogues. The per-request cost of the piece's endpoints
(8.6 ms) is below the average of the attack (12.9 ms); nothing in them is slow. Applied to the HTTP shares' 17,595 s,
the piece's part is about 1,550 s; with its share of the G2 matrices in gates-rest (9 of 60 permissions, 45 of 352
endpoints; G2ClientOriginTests and G2PermissionTests grew most) and self-http, about 2,300 to 2,800 s in all.

Looked at and not a lever:
- The OpenAPI document (1.88 MB, attacked about 12,000 times in one share): measured in a scratch test, a GET of it plus
  a marker search over it costs about 10 ms of processor time more than a GET of /api/health, so about 120 s a run; the
  standard error answers are 830 KB of it, and moving them to shared components would save a few tens of seconds.
- The webhook sender's name lookups (.example names answer NXDOMAIN in about 45 ms here; no processor time).
- The piece's own test classes: about 30 s of wall time in all.
- Token secrets are not hashed with a slow function (identity's sessions), so token creation in the attacks is cheap.

So a cut of 1,500 s inside the piece would mean taking away product surface: one of the three registered lists
(each costs about 420 s of request time through its generic families, plus its list answers) or most of the 14
endpoints. Neither is done: every list of the product keeps views, sharing and print, and the screens use every
endpoint. The cost belongs to the per-family and per-permission scaling of the shared gates (p00), which is where a
saving of that size can come from without attacking any endpoint less. This round adds no processor time of its own
beyond the write-set webhook above (seconds).
