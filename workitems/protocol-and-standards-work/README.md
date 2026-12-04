# Outback — OAuth 2.1 / OIDC Protocol, Standards & Hardening Work Items

**Source:** Gap analysis of `E:\repos\Rinsen\Outback` against OAuth 2.1, OIDC Core, and the
modern OAuth 2.0 profile (2026-11-30).
**Scope:** `src/Outback/Rinsen.Outback` (protocol library), `src/OutbackApp/*` (identity
provider + app), `src/Admin` (admin UI).
**Status legend:** `Open` → `In Progress` → `Done`
**Priority:** P1 = High · P2 = Medium · P3 = Low

> Every item is tied to a verified file + line where applicable. Acceptance criteria are the
> definition of done. Items are ordered by priority within each area. This folder is the forward
> roadmap: it complements `security-work-items.md` (remediation of the 2026-11-24 audit) and
> `admin-review-2026-11-30.md` (admin UI review) rather than duplicating them.

## Progress summary

| Area | P1 | P2 | P3 | Total |
|---|---|---|---|---|
| 1 · OIDC Core protocol compliance | 7 | 4 | 1 | 12 |
| 2 · Modern standards | 0 | 2 | 5 | 7 |
| 3 · Security hardening | 0 | 5 | 4 | 9 |
| 4 · Defects | 1 | 0 | 0 | 1 |
| **Total** | **8** | **11** | **10** | **29** |

## Items

### Area 1 — OIDC Core Protocol Compliance

| Item | Title | Status |
|---|---|---|
| [OIDC-001](OIDC-001-consent-flow.md) | [P1] Implement the consent flow (currently throws) | Done |
| [OIDC-002](OIDC-002-rp-initiated-logout.md) | [P1] Implement RP-initiated logout (`end_session_endpoint`) | Done |
| [OIDC-003](OIDC-003-prompt-parameter.md) | [P1] Support the `prompt` parameter | Done |
| [OIDC-004](OIDC-004-max-age-and-auth-time.md) | [P1] Support `max_age` and issue `auth_time` | Done |
| [OIDC-005](OIDC-005-amr-claim.md) | [P1] Issue the `amr` claim (authentication methods) | Done |
| [OIDC-006](OIDC-006-at-hash-claim.md) | [P1] Issue the `at_hash` claim | Done |
| [OIDC-007](OIDC-007-sid-claim.md) | [P1] Issue the `sid` claim | Open |
| [OIDC-008](OIDC-008-acr-values.md) | [P2] Support `acr_values` | Open |
| [OIDC-009](OIDC-009-claims-parameter.md) | [P2] Support the `claims` parameter | Open |
| [OIDC-010](OIDC-010-token-revocation.md) | [P2] Implement the token revocation endpoint (RFC 7009) | Open |
| [OIDC-011](OIDC-011-back-channel-logout.md) | [P2] Implement back-channel logout | Open |
| [OIDC-012](OIDC-012-session-state.md) | [P3] Populate `session_state` | Open |

### Area 2 — Modern Standards

| Item | Title | Status |
|---|---|---|
| [STD-001](STD-001-par.md) | [P2] Pushed Authorization Requests (PAR, RFC 9126) | Open |
| [STD-002](STD-002-dpop.md) | [P3] DPoP (RFC 9449) | Open |
| [STD-003](STD-003-private-key-jwt.md) | [P2] `private_key_jwt` client authentication (RFC 7523) | Open |
| [STD-004](STD-004-ciba.md) | [P3] CIBA (RFC 9126) | Open |
| [STD-005](STD-005-resource-indicators.md) | [P3] Resource Indicators (RFC 8707) | Open |
| [STD-006](STD-006-jar.md) | [P3] Request objects / JARM (JAR) | Open |
| [STD-007](STD-007-webauthn-passkeys.md) | [P3] WebAuthn / FIDO2 passkeys | Open |

### Area 3 — Security Hardening

| Item | Title | Status |
|---|---|---|
| [HARD-001](HARD-001-security-headers.md) | [P2] Send security headers (CSP, HSTS, framing, referrer) | Open |
| [HARD-002](HARD-002-antiforgery-admin-api.md) | [P2] Antiforgery on the admin API mutating endpoints | Open |
| [HARD-003](HARD-003-logout-csrf.md) | [P3] Fix logout CSRF (state-changing GET) | Open |
| [HARD-004](HARD-004-admin-api-rate-limiting.md) | [P2] Rate-limit the admin API mutating endpoints | Open |
| [HARD-005](HARD-005-admin-audit-log.md) | [P2] Audit-log admin TOTP enable/disable and password resets | Open |
| [HARD-006](HARD-006-signing-key-rotation.md) | [P2] Signing-key rotation | Open |
| [HARD-007](HARD-007-password-strength.md) | [P3] Password strength / breach policy | Open |
| [HARD-008](HARD-008-self-service-password-reset.md) | [P3] Self-service password reset | Open |
| [HARD-009](HARD-009-email-confirmation.md) | [P3] Email confirmation flow | Open |

### Area 4 — Defects

| Item | Title | Status |
|---|---|---|
| [DEF-001](DEF-001-fredde-test-claim.md) | [P1] Remove the `fredde_test` debug claim | Open |

## Suggested sequencing

1. **P1 batch (correctness/protocol):** OIDC-001 (consent), OIDC-002 (end_session), OIDC-003 (prompt), OIDC-004 (max_age/auth_time), OIDC-005 (amr), OIDC-006 (at_hash), OIDC-007 (sid), DEF-001 (fredde_test). This unblocks real clients and fixes the two things that 500 today.
2. **P2 batch (usefulness + hardening):** OIDC-008/009/010/011, STD-001 (PAR), STD-003 (private_key_jwt), HARD-001/002/004/005/006.
3. **P3 batch (differentiation/maturity):** OIDC-012, STD-002/004/005/006/007, HARD-003/007/008/009.

> *Generated 2026-11-30 from a protocol/standards/security gap analysis. No source modifications made.*
