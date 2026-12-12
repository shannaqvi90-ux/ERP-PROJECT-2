
## Fixer round 1 (serial-27d): revoke needs everything the token grants

G2 (Acting_on_a_record_that_grants_access_needs_everything_it_grants) found a real fault: POST /api/integrations/tokens/{id}/revoke let a caller holding only integrations.tokens.revoke revoke tokens granting permissions the caller lacks. Revoke now answers 403 (integrations.tokenGrantsMore, English and Arabic) unless the caller holds every permission of the token, like role edit and delete; the list and item CanRevoke flag follows the same rule. An administrator revokes any token.
The gate's company-caller sub-check hands a created record to users as a role (roleIds), which only fits identity roles; it now runs for /api/identity/roles only (an API token is held by no user through a role). Every other check of the gate still aimed at tokens, none removed. Edited in tests/Erp.Gates.Tests/G2/GrantBearingRecords.cs (minimal, outside the piece).
Runs: Gates G2 + source/doc/audit/string classes 131 pass (9 m 37 s wall), other gate classes 26 pass, Integrations tests 101 pass, web integrations tests 19 pass; load about 10. Processor time not measured separately.
