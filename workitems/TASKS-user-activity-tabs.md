# Tasks — Per-user Sessions & Grants in the Admin Users section

## Objective
Add per-user activity (active **sessions** and **grants**) to the Admin **Users** section as new tabs in the user detail (Update) modal, styled after the Clients tabbed modal. Admins must be able to **view** and **revoke** each item for that user.

## Scope
- **In scope:** backend service + endpoints + API models + unit tests; Admin tabbed modal (General / Sessions / Grants) with per-row and bulk revoke; API client functions.
- **Out of scope:** the global `sessions.js` placeholder page (separate feature).

## Key references
| Concern | File |
|---|---|
| Target page (Update modal to convert) | `src/Admin/js/pages/users.js` |
| Tabbed-modal + event-delegation pattern | `src/Admin/js/pages/clients.js` |
| Generated API client (extend/regenerate) | `src/Admin/js/api/outback.js` |
| Client generator (naming + format) | `src/Admin/tools/generate-clients.mjs` |
| Backend endpoints (add here) | `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs` |
| Exception → HTTP mapping | `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserExceptionFilter.cs` |
| Service pattern (self-protection, `UserNotFoundException`) | `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs` |
| Session data + revoke API | `src/OutbackApp/Rinsen.IdentityProvider/ISessionStorage.cs`, `SessionStorage.cs`, `Session.cs` |
| Grant revocation pattern (`Resolved`) | `src/OutbackApp/Rinsen.IdentityProvider/Outback/GrantAccessor.cs` |
| Grant entities | `src/OutbackApp/Rinsen.IdentityProvider/Outback/Entities/Outback*Grant.cs` |
| DI registration site | `src/OutbackApp/Rinsen.IdentityProvider/ExtensionMethods.cs` |
| API model location | `src/OutbackApp/Rinsen.Outback.App/Models/` |
| Test pattern (InMemory EF) | `tests/Rinsen.IdentityProvider.Tests/GrantAccessorTests.cs` |
| Host DI (registers `OutbackDbContext`, `AdminsOnly`) | `src/OutbackApp/Rinsen.Outback.App/Startup.cs` |

## Security invariants (must hold for every task)
- **Never** serialize `Session.SerializedTicket` (raw auth ticket) to the API.
- **Never** expose raw `Code`, `RefreshToken`, or `DeviceCode` values.
- Every revoke must verify the item belongs to the target `identityId` before acting.
- All endpoints remain under `[Authorize(Policy = "AdminsOnly")]`.

---

## Task 1 — Backend service: `IUserActivityService` + `UserActivityService`
**Goal:** A service in `Rinsen.IdentityProvider` that lists and revokes one user's active sessions and grants, returning safe domain entities.

**Steps**
- [x] Create `IUserActivityService.cs` in `src/OutbackApp/Rinsen.IdentityProvider/`.
- [x] Create `UserActivityService.cs` in the same folder.
- [x] Inject `ISessionStorage` and `OutbackDbContext`.
- [x] Implement:
  - [x] `Task<List<Session>> GetActiveSessionsAsync(Guid identityId)` — active only (`Deleted == null`).
  - [x] `Task RevokeSessionAsync(Guid identityId, string sessionId)` — verify `session.IdentityId == identityId` via `GetAsync(sessionId)`, then `ISessionStorage.DeleteAsync(sessionId)`.
  - [x] `Task RevokeAllSessionsAsync(Guid identityId)` — revoke each active session for the user.
  - [x] `Task<List<...>> GetActiveGrantsAsync(Guid identityId)` — unified list across the 4 kinds, active only, with a `kind` discriminator; include `Client` for the client name.
  - [x] `Task RevokeGrantAsync(Guid identityId, string kind, int grantId)` — code/refresh/device: set `Resolved = DateTimeOffset.Now`; persisted: delete the row. Verify `SubjectId == identityId` first.
  - [x] `Task RevokeAllGrantsAsync(Guid identityId)` — revoke all active grants for the user.
- [x] Verify the user exists (`IIdentityStorage`) and throw `UserNotFoundException` when missing.
- [x] Add XML doc comments; log revocations (no secrets in log messages).

**Acceptance:** compiles; no secret fields reachable from returned data.

---

## Task 2 — Register the service in DI
**Goal:** `IUserActivityService` is resolvable in the host.

**Steps**
- [x] In `ExtensionMethods.cs` `AddRinsenIdentity`, add `services.AddScoped<IUserActivityService, UserActivityService>();` (mirror how `GrantAccessor`/`UserService` are registered).

**Acceptance:** app builds and the service resolves at runtime.

---

## Task 3 — API models
**Goal:** Safe, serializable API models for sessions and grants.

**Steps**
- [x] Create `Models/UserSessionModel.cs` — `sessionId`, `ipAddress`, `userAgent`, `created`, `updated`, `expires`.
- [x] Create `Models/UserGrantModel.cs` — `kind`, `grantId`, `clientId`, `clientName`, `scope`, `created`, `expires`.
- [x] Confirm **no** `SerializedTicket` / raw token properties exist.

**Acceptance:** models contain only display-safe fields.

---

## Task 4 — `UserController` endpoints
**Goal:** Six admin endpoints exposing the service, mapped to the safe models.

**Steps**
- [x] Inject `IUserActivityService` into `UserController`.
- [x] Add endpoints (all inherit `[Authorize(Policy = "AdminsOnly")]`):
  - [x] `GET    /Outback/api/User/{id}/Sessions`
  - [x] `POST   /Outback/api/User/{id}/Sessions/{sessionId}/Revoke`
  - [x] `POST   /Outback/api/User/{id}/Sessions/RevokeAll`
  - [x] `GET    /Outback/api/User/{id}/Grants`
  - [x] `POST   /Outback/api/User/{id}/Grants/{kind}/{grantId}/Revoke`
  - [x] `POST   /Outback/api/User/{id}/Grants/RevokeAll`
- [x] Map domain entities → `UserSessionModel` / `UserGrantModel` (drop secrets).
- [x] Add `[EndpointDescription]` + `[ProducesResponseType]` attributes (used by the client generator).
- [x] Confirm no route ambiguity (literal `RevokeAll` vs `{sessionId}`/`{kind}` differ in segment count).

**Acceptance:** all six appear in the live OpenAPI document with correct verbs/paths.

---

## Task 5 — Exception → HTTP mapping
**Goal:** New endpoints return clean `{ detail }` errors the Admin UI surfaces.

**Steps**
- [x] Ensure `UserNotFoundException` → **404** with `{ detail }` for the new endpoints (extend `UserExceptionFilter` if it is not already applied/covering it).
- [x] Ensure unknown `kind` → **400** with a clear `detail`.

**Acceptance:** a non-existent user yields 404; an invalid kind yields 400, both with a `detail` string.

---

## Task 6 — Unit tests
**Goal:** `UserActivityService` behavior is covered by xunit + InMemory EF tests.

**Steps**
- [x] Create `tests/Rinsen.IdentityProvider.Tests/UserActivityServiceTests.cs`.
- [x] Cover:
  - [x] Session listing returns only the target user's active sessions (excludes deleted + other users).
  - [x] `RevokeSessionAsync` deletes only when ownership matches; throws otherwise.
  - [x] `RevokeAllSessionsAsync` revokes all of the user's active sessions.
  - [x] Grant listing returns active grants across all 4 kinds with correct `kind`.
  - [x] `RevokeGrantAsync` sets `Resolved` for code/refresh/device and deletes persisted; ownership checked.
  - [x] `RevokeAllGrantsAsync` revokes all active grants for the user.
  - [x] Missing user → `UserNotFoundException`.

**Acceptance:** `dotnet test` passes with the new tests green.

---

## Task 7 — Build + test gate
**Goal:** The backend change is green end-to-end.

**Steps**
- [x] `dotnet build` — no errors.
- [x] `dotnet test` — all tests pass (including Task 6).

**Acceptance:** clean build + passing test run (capture output as evidence).

---

## Task 8 — API client functions
**Goal:** `js/api/outback.js` exposes the six new operations.

**Steps (preferred)**
- [x] Start the backend (Aspire AppHost / `Rinsen.Outback.App` on `https://localhost:56399`).
- [x] Run `npm run generate` in `src/Admin` to regenerate `js/api/outback.js`.

  Evidence (2026-11-30): `npm run generate` succeeded against the live backend; the regenerated `outback.js`
  contains all six functions (`getUserIdSessions`, `postUserIdSessionsSessionIdRevoke`,
  `postUserIdSessionsRevokeAll`, `getUserIdGrants`, `postUserIdGrantsKindGrantIdRevoke`,
  `postUserIdGrantsRevokeAll`) plus the `UserSessionModel`/`UserGrantModel` typedefs — identical to the
  hand-added fallback (only the `Generated:` timestamp differs). `node --check` passes.

**Steps (fallback — backend unavailable)**
- [x] Hand-add the six functions in the exact generator format (JSDoc typedef + `request(...)` call):
  - [x] `getUserIdSessions(id)`
  - [x] `postUserIdSessionsSessionIdRevoke(id, sessionId)`
  - [x] `postUserIdSessionsRevokeAll(id)`
  - [x] `getUserIdGrants(id)`
  - [x] `postUserIdGrantsKindGrantIdRevoke(id, kind, grantId)`
  - [x] `postUserIdGrantsRevokeAll(id)`

**Acceptance:** the six functions exist and match the generator's naming/format.

---

## Task 9 — Frontend: tabbed user modal
**Goal:** The Users Update modal becomes a tabbed modal (General / Sessions / Grants) following the Clients pattern.

**Steps**
- [x] Convert the Update modal in `users.js` to `nav-tabs` + `data-bs-toggle="tab"` inside the form (see `clients.js` tab pattern).
- [x] **General** tab: keep the existing form unchanged.
- [x] **Sessions** tab: table (IP, User-Agent, Created, Expires) + per-row **Revoke** + **Revoke all**.
- [x] **Grants** tab: table (Kind, Client, Scope, Created, Expires) + per-row **Revoke** + **Revoke all**.
- [x] Load sessions + grants on modal open; graceful per-tab error handling (one tab failing must not block the other).
- [x] Per-row revoke: immediate call + toast on success/failure.
- [x] Revoke all: confirmation modal (mirror the disable-2FA confirm pattern).
- [x] Use simple table + event delegation (like the Clients secrets editor), not Grid/ListEditor.

  Also: `wide: true` modal, reset to the General tab on open, empty states ("No active sessions." /
  "No active grants."), Revoke-all disabled when the list is empty, ISO dates formatted via
  `new Date(...).toLocaleString()`. `node --check` passes.

**Acceptance:** in the browser, both tabs render, revoke a single row, and revoke-all (with confirm) all work with toasts.

---

## Task 10 — Manual end-to-end verification
**Goal:** Confirm the full flow works against a live backend.

**Status:** In progress — manual check by the maintainer (2026-11-30). Backend is running;
the six endpoints are confirmed live and `AdminsOnly`-protected (unauthenticated probe returns 401, not 404).

**Steps**
- [ ] Run backend + `npm start` in `src/Admin`.
- [ ] Sign in as an admin; open any user (double-click the row or select + **Update**).
- [ ] Verify the modal is wider and shows three tabs: **General**, **Sessions**, **Grants**.
- [ ] **Sessions** tab: rows show IP address, User agent, Created, Expires; each row has a **Revoke** button; **Revoke all** top-right (disabled when empty).
- [ ] **Grants** tab: rows show Kind (badge), Client, Scope, Created, Expires; same Revoke / Revoke-all layout.
- [ ] Revoke one session and one grant → success toast, row disappears immediately; reopen the modal → still gone.
- [ ] Revoke all (with confirmation modal) → confirm, success toast, empty state ("No active sessions." / "No active grants.").
- [ ] General tab still saves the user as before (Save in the footer).
- [ ] Verify no secrets appear in network responses (DevTools → Network: `SerializedTicket`, raw code/refresh/device tokens must be absent) or in the UI.
- [ ] (Optional) With the backend down, open a user → each tab shows its own inline error; the other tab still loads.

**Acceptance:** all manual checks pass; no secret leakage observed.

---

## Execution order & dependencies
1. **Task 1 → 2 → 3 → 4 → 5** (backend, in order).
2. **Task 6 → 7** (tests, then build/test gate).
3. **Task 8** (API client — needs endpoints from Task 4, or hand-add fallback).
4. **Task 9 → 10** (frontend, then manual verification).

> Notes: Tasks 1–7 are backend and independent of the frontend. Task 8 can use the hand-add fallback if the backend can't be started. Task 9 depends on Task 8. Task 10 depends on everything.
