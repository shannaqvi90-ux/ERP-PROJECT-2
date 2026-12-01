# p15 — API tokens are sessions that carry a ceiling of permissions

Date: 2026-12-01. Piece: p15-api-docs. Status: accepted.

## Decision

- An API token is an ordinary identity session of its maker (a row of `identity.sessions` with a long end date), made
  through the identity contract `IApiSessions` (the caller's own sessions only), plus a row in `integrations.api_tokens`
  that names it, lists the permissions it holds, says when it ends and when it was revoked.
- A request that carries the secret is resolved by the same reviewed `identity.resolve_session` lookup as any session.
  The integrations module then narrows the request's permissions to the token's list (`ApiTokenScope`, an
  `ISessionPermissionScope` that runs after identity's own): the token holds the **intersection** of what it lists and what
  its maker holds in the working company now, so a permission the maker loses later is lost by the token too. The
  maker's tokens are read in the same round trip that binds the workspace (`ISessionPrefetch`): an ordinary session pays
  no extra trip.
- A token is made only with permissions its maker holds; the secret is shown once (43 characters, only the SHA-256 is
  stored by identity; `token_hint` keeps the last four characters). A token cannot make a token (403
  `integrations.tokenCannotMakeTokens`, whatever permissions it holds): a token that could would outlive its own
  revocation. Revoking sets `revoked_at` and ends the session at once.
- Tokens end with their maker's sessions: a password change or reset, "sign out everywhere", or deactivation ends the
  token; the list shows such a token as `ended` (read through `IApiSessions.LiveAsync`). This is deliberate: an integration
  that outlives its person's password reset would be a way round the reset.
- Tokens are audited (`integrations.api_tokens` carries the audit trigger; the secret is never in the table).

## Why not a table and a SECURITY DEFINER lookup of our own

A second reviewed cross-tenant lookup would be a second place that reads across workspaces before a tenant is known
(G1's reviewed lookups). Reusing the one session lookup keeps that surface unchanged: a token cannot reach another
workspace for the reason a session cannot.

## Seeded demo

The demo and gate workspaces get three past tokens (revoked or past their end date) so the list is not empty; they have no
session and so can never authenticate.
