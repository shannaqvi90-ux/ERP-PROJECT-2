# p17: signed licence files

Decision date: 2026-12-01. Piece p17 (needs-human #46).

## Decision

- A licence is a JSON file `{ "payload": base64, "signature": base64 }`. The payload is the exact UTF-8 bytes of a
  JSON object (id, holder = the tenant's code, modules, maxUsers, maxStorageBytes, issuedAt, validUntil, graceDays); the signature
  is ECDSA P-256 / SHA-256 over those bytes. Signing the bytes (not a canonical form) means nothing can be
  re-serialised into a different meaning. ECDSA P-256 is in the .NET base library: no dependency, no licence question.
  (Ed25519 would be shorter but .NET does not ship it.)
- The product carries only the public key: configuration `Erp:Licence:PublicKey` (base64 SubjectPublicKeyInfo). With no
  key configured every licence is refused (`licence.noKey`). The private key never enters the repository: tests make a
  throwaway pair per run (`LicenceSigner.NewTestKeyPair`), and `platform licence-test-key --out <folder>` makes one for a
  demo, outside the repository. The real publisher key and the signing tool's custody are a human gate (needs-human).
- Refused with a message in English and Arabic: not a licence (`malformed`), altered or signed by another key
  (`altered`), made for another workspace (`foreign`: holder differs from the tenant's code), already ended (`expired`),
  naming a module this product does not have (`unknownModule`), below present use (`limitBelowUse`). A refusal changes nothing.
- An accepted licence sets the plan record (source `licence`, modules, limits, dates); an operator cannot then switch its
  modules by hand (`planFromLicence`). After the end date plus the grace days, the kernel refuses every write
  (403 `plan.writesStopped`, English and Arabic, sign-out excepted); reads, printing and exports keep working.
  The check is made from the stored dates on every request, so no job has to notice that time has passed.

## Why

Offline verification with a public key is what a self-hosted install needs; keeping the signature over raw bytes keeps the
verifier twenty lines long. The grace period is the file's own, as the owner asked.
