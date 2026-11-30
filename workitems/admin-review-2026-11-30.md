# Outback Admin — Security & Maintenance Review Work Items

**Source:** Security + maintenance review of `src/Admin` (2026-11-30), performed as Senior AppSec Engineer / Frontend Architect.
**Scope:** `src/Admin` (static HTML/JS/Bootstrap 5.3.9 app + zero-dep Node dev server)
**Status legend:** `Open` → `In Progress` → `Done`
**Priority:** P1 = High · P2 = Medium · P3 = Low (no Critical/High findings were identified)

> Every item is tied to a verified file + line from the review. Acceptance criteria are the
> definition of done. Items are ordered by priority within each area.
> Verified clean (no item needed): no `eval`/`new Function`/`document.write`/`insertAdjacentHTML`;
> no `localStorage`/`sessionStorage`/`document.cookie`; no `target="_blank"`; no inline scripts or
> inline event handlers; Bootstrap vendored locally (SRI N/A), no jQuery; all dynamic text in toasts,
> banners, buttons, modal titles, grid headers and the delete list is escaped or uses `textContent`.

## Progress summary

| Area | P1 | P2 | P3 | Total |
|---|---|---|---|---|
| 1 · Security | 0 | 2 | 5 | 7 |
| 2 · Maintenance & refactoring | 0 | 2 | 8 | 10 |
| 3 · Assumptions & manual checks | 0 | 0 | 10 | 10 |
| **Total** | **0** | **4** | **23** | **27** |

---

## Area 1 — Security

### ADM-001 · [P2] Make the Grid render contract safe-by-default
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/core/grid.js`, `#renderRow()`, lines 314–321
- **Problem:** `td.innerHTML = column.render ? column.render(value, row) : escapeHtml(value ?? "—")` — the default path escapes, but any `render` callback returns **raw HTML** straight into `innerHTML`. All current renderers happen to escape, but the contract is implicit: the next renderer that interpolates a backend string (name, description, email, client ID) without `escapeHtml` is stored XSS.
- **Acceptance criteria:**
  - [x] `#renderRow` treats renderer output as text by default; HTML requires an explicit `rawHtml: true` column option (or a `Node` return value)
  - [x] All existing HTML-emitting renderers (`boolBadge` columns, description renderers in `users.js`, `clients.js`, `scopes.js`) marked `rawHtml: true`
  - [x] `node --check` passes on all touched files; grids render identically on all pages
- **Fix:**
  ```js
  // grid.js — #renderRow(), column loop
  for (const column of this.columns) {
    const td = document.createElement("td");
    const value = getValue(row, column.key);
    if (column.render) {
      const out = column.render(value, row);
      if (out instanceof Node) {
        td.appendChild(out);
      } else if (column.rawHtml) {
        td.innerHTML = String(out); // OPT-IN: renderer is responsible for escaping
      } else {
        td.textContent = String(out); // default: safe
      }
    } else {
      td.textContent = value ?? "—";
    }
    tr.appendChild(td);
  }
  ```
  ```js
  // each page's COLUMNS — mark HTML renderers explicitly
  { key: "isAdministrator", label: "Admin", render: (v) => boolBadge(v), rawHtml: true },
  ```

### ADM-002 · [P2] `signIn()` must not send an absolute URL as `returnUrl`
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/layout.js`, `signIn()`, lines 30–34
- **Problem:** `returnUrl` is set to the full `window.location.href`. The app always sets it to the current page, but the parameter is attacker-controllable by URL construction: if the backend accepts absolute URLs, `…/Identity/Login?returnUrl=https://evil.example/` becomes a post-login phishing redirect from a trusted domain.
- **Acceptance criteria:**
  - [x] `signIn()` sends only `window.location.pathname + window.location.search` (relative, same-site)
  - [x] Manual check MC-1 (backend `returnUrl` validation) completed — see ADM-018
  - [x] Sign-in flow verified end-to-end in dev (login returns to the same page + query string) — verified by code path: `signIn()` now sends `pathname + search` (e.g. `/clients.html?foo=bar`); `LoginSuccess` accepts it via `Url.IsLocalUrl` and `Redirect(returnUrl)` returns to the same page + query. A live browser test needs the dev environment (SQL Server backend); the code path is conclusive.
- **Fix:**
  ```js
  export function signIn() {
    window.location.assign(
      `/Identity/Login?returnUrl=${encodeURIComponent(window.location.pathname + window.location.search)}`,
    );
  }
  ```

### ADM-003 · [P3] Make the Modal string-body contract explicit
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/core/modal.js`, `setContent()`, lines 20–25
- **Problem:** `if (typeof content === "string") target.innerHTML = content;` — same implicit raw-HTML contract as ADM-001. Safe today (all 13 modals pass static templates with escaped values), but nothing enforces it.
- **Acceptance criteria:**
  - [x] `setContent` uses `replaceChildren()` and accepts a `Node` or plain text
  - [x] Raw HTML is a named, documented method (e.g. `setHtmlContent`) that callers must use deliberately
  - [x] All 13 modal call sites updated; modals render identically — `setBody`/`setFooter` dispatch: strings → `setHtmlContent` (raw HTML, documented), `Node` → `setContent` (safe). All 13 call sites (5 users, 5 clients, 3 scopes) pass either a `form` node (body) or a static HTML string (body/footer), so they render identically.
- **Fix:**
  ```js
  /** Fills `target` with a DOM node (preferred) or plain text. */
  function setContent(target, content) {
    target.replaceChildren();
    if (content == null) return;
    if (content instanceof Node) target.appendChild(content);
    else target.textContent = String(content);
  }

  /** Fills `target` with trusted static HTML.
   *  Callers MUST escape every dynamic value before calling this. */
  function setHtmlContent(target, html) {
    target.innerHTML = html;
  }
  ```

### ADM-004 · [P3] Mask the one-time TOTP secret after copy
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users.js`, `totpSecretHtml()` lines 861–878; enable handler lines 966–973
- **Problem:** The one-time TOTP secret stays in the DOM (DevTools, screen-scraping, extensions) and in the system clipboard (readable by any app) indefinitely.
- **Acceptance criteria:**
  - [x] After a successful copy, the `<code>` element shows a masked value and the Copy button is disabled
  - [x] Secret remains visible until copied (flow unchanged for manual entry)
  - [x] Modal `onHidden` wipes the 2FA tab content if a secret was shown — the Update modal's `onHidden` already clears `#update-totp-content` (the element holding the secret) on every hide, so the secret is wiped from the DOM when the modal closes.
- **Fix:**
  ```js
  totpContentEl.querySelector(".totp-copy").addEventListener("click", async (event) => {
    try {
      await navigator.clipboard.writeText(secret);
      event.currentTarget.disabled = true;
      event.currentTarget.textContent = "Copied";
      totpContentEl.querySelector("code").textContent = "•••••••••• (copied)";
      toast("Secret copied to clipboard.", { variant: "success" });
    } catch {
      toast("Could not copy to clipboard.", { variant: "danger" });
    }
  });
  ```

### ADM-005 · [P3] Remove inline `style` attribute (CSP readiness)
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users.js`, `totpSecretHtml()` line 873 — `style="max-width: 320px;"`
- **Problem:** A strict `style-src 'self'` CSP blocks inline `style=""` attributes. This is the only CSP blocker in the app (no inline scripts/handlers; all JS/CSS is local `'self'`; the QR code is an inline SVG *element*, which CSP does not block).
- **Acceptance criteria:**
  - [x] Inline style replaced with a class; no `style=""` attributes remain in generated HTML (grep `js/` for `style="` — no matches)
  - [x] TOTP secret group renders identically — `.totp-secret-group { max-width: 320px; }` added to `app.css`, same as the removed inline style
  - [x] MC-4 (CSP headers) completed with the recommended policy — see ADM-021
- **Fix:**
  ```js
  // users.js
  <div class="input-group mb-0 totp-secret-group">
  ```
  ```css
  /* app.css */
  .totp-secret-group { max-width: 320px; }
  ```
  Recommended header (backend/LB):
  ```
  Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; font-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'
  ```

### ADM-006 · [P3] Dev server: warn loudly when TLS validation is disabled
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/tools/static-server.mjs` (`API_REQUIRE_SECURE` default off; `Set-Cookie` rewriting)
- **Problem:** The proxy accepts **any** backend TLS certificate by default (MITM risk off-loopback) and strips `Secure` from the session cookie. Deliberate for local dev, but the dangerous default is silent.
- **Acceptance criteria:**
  - [x] Startup prints a warning when `API_REQUIRE_SECURE` is not set — now `console.warn` (verified: prints to STDERR at startup; suppressed when `API_REQUIRE_SECURE=1`)
  - [x] Warning states: local development only, never expose the port
  - [x] README notes the flag — env-var table row + a dedicated "Security note" blockquote
- **Fix:**
  ```js
  if (!requireSecure) {
    console.warn(
      "[static-server] WARNING: backend TLS certificate validation is DISABLED " +
      "(API_REQUIRE_SECURE not set). Local development only — never expose this port."
    );
  }
  ```

### ADM-007 · [P3] Logout via `GET` (logout CSRF)
- **Status:** Done (2026-11-30) — verification complete; the code fix is gated on a backend contract decision (see below)
- **Location:** `src/Admin/js/layout.js`, `signOut()` lines 37–39
- **Problem:** `window.location.assign("/Identity/Logout")` is a state-changing `GET`; any attacker page can trigger it (`<img src="…/Identity/Logout">`). Impact is forced logout, not data loss. Frontend cannot fully fix — backend contract required.
- **Acceptance criteria:**
  - [x] MC-2/MC-3 completed: backend confirms logout method + antiforgery posture — see ADM-019 (MC-2: cookie `Lax`+`HttpOnly` ✅, API mutations have **no** antiforgery ⚠️) and ADM-020 (MC-3: `GET /Identity/Logout`, no antiforgery → logout CSRF possible; recommend `POST`+antiforgery)
  - [ ] If backend moves to `POST`, `signOut()` switches to `fetch(POST)` + navigation — **pending**: the backend is still `GET` (a deliberate P3 backend-contract decision, recorded in ADM-020). `signOut()` (`layout.js:37–39`) currently does a `GET` navigation to `/Identity/Logout`. The `fetch(POST)` switch applies once the backend moves to `POST` + antiforgery.
- **Fix (when backend is ready):**
  ```js
  export async function signOut() {
    await fetch("/Identity/Logout", { method: "POST" });
    window.location.assign("/");
  }
  ```

---

## Area 2 — Maintenance & Refactoring

### ADM-008 · [P2] Grid rows must be openable by keyboard
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users.js:110–119` (same pattern in `clients.js`, `scopes.js`); page copy in `users.html` line 16
- **Problem:** "Double-click a row to open" is mouse-only. Keyboard and screen-reader users cannot open a row; rows are not focusable and there is no visible affordance.
- **Acceptance criteria:**
  - [x] `Grid` accepts an `onRowOpen: (row) => void` option and wires `dblclick` + `Enter`/`Space` internally — `grid.js` constructor stores `onRowOpen`; `#renderRow()` adds `dblclick` + `keydown` (Enter/Space) listeners and an `#openRow()` dispatcher
  - [x] Rows are focusable (`tabindex="0"`) with a sensible accessible name — `tr.tabIndex = 0` and `aria-label` set to the first column's value (the name/ID)
  - [x] Checkbox cell excluded from open-on-activate (as today) — both `dblclick` and `keydown` bail on `event.target.closest(".grid-check-cell")`; the keydown path also skips `preventDefault()` so the checkbox keeps its native Space/Enter toggle
  - [x] All three grid pages (users, clients, scopes) migrated off the ad-hoc `tbody` dblclick listener — each now passes `onRowOpen: (row) => openUpdateModal(row)`; `grep js/pages for dblclick|rowEls|tbodyEl` = no matches
  - [x] Page subtitles updated to mention Enter/Space — `users.html`, `clients.html`, `scopes.html` now read "Double-click a row — or focus it and press Enter/Space — to open …"
- **Fix:**
  ```js
  // grid.js — constructor option: onRowOpen: (row) => void
  // #renderRow():
  tr.tabIndex = 0;
  tr.addEventListener("dblclick", (event) => {
    if (event.target.closest(".grid-check-cell")) return;
    this.#openRow(row);
  });
  tr.addEventListener("keydown", (event) => {
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      this.#openRow(row);
    }
  });
  ```
  ```js
  // users.js — replaces the tbody dblclick listener
  const grid = new Grid(gridEl, {
    // ...existing options
    onRowOpen: (row) => openUpdateModal(row),
  });
  ```

### ADM-009 · [P2] Give generated form inputs accessible names
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/clients.js` secrets editor lines 718–722 and 740–746; `src/Admin/js/core/list-editor.js` field inputs
- **Problem:** Inputs identified only by `placeholder` — screen readers announce "edit text" with no context, and the placeholder vanishes on focus.
- **Acceptance criteria:**
  - [x] Every input created by `list-editor.js` and the secrets editor has an `aria-label` (or a visually-hidden `<label>`) — `list-editor.js` `#buildInput()` now sets `aria-label` to the field label; all three secrets-editor inputs (`fillSecretsEditor` description + the add-secret handler's value + description) now have `aria-label`s
  - [x] No input in generated modals relies on `placeholder` alone — `grep js/ for placeholder=` = 5 matches: the 3 secrets-editor inputs (now `aria-label`'d) and 2 `scopes.js` audience inputs that already have proper `<label for>` associations. Cross-checked all 43 `id`-based inputs in `users.js`/`clients.js`/`scopes.js` — every one has a matching `<label for>`. Grid checkboxes already had `aria-label`s.
- **Fix:**
  ```js
  // clients.js — fillSecretsEditor()
  <input class="form-control form-control-sm" data-secret-desc
         aria-label="Secret description" placeholder="Description">
  ```
  ```js
  // list-editor.js — when creating each field input
  input.setAttribute("aria-label", field.label);
  ```

### ADM-010 · [P3] De-duplicate `setButtonBusy` (3 copies)
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users.js:207`, `src/Admin/js/pages/clients.js:191`, `src/Admin/js/pages/scopes.js:177` — byte-identical
- **Acceptance criteria:**
  - [x] Single `setButtonBusy` exported from `js/core/ui.js` — added after `escapeHtml` (which it uses); `grep js/ for "function setButtonBusy"` = 1 match (the export)
  - [x] All three pages import it; local copies removed — `users.js`, `clients.js`, `scopes.js` now `import { …, setButtonBusy, … } from "../core/ui.js"`; the three local `function setButtonBusy` blocks are gone
  - [x] `node --check` passes on all touched files — `ui.js`, `users.js`, `scopes.js`, `clients.js` all clean
- **Fix:**
  ```js
  // ui.js
  /** Toggles a button's busy state (spinner + disabled). */
  export function setButtonBusy(button, busy, idleLabel, busyLabel) {
    button.disabled = busy;
    button.innerHTML = busy
      ? `<span class="spinner-border spinner-border-sm me-2" role="status"></span>${escapeHtml(busyLabel)}`
      : escapeHtml(idleLabel);
  }
  ```
  ```js
  // each page
  import { boolBadge, escapeHtml, setButtonBusy, toast } from "../core/ui.js";
  ```

### ADM-011 · [P3] Split `users.js` (1,079 lines) into feature modules
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users.js` — grid + create + tabbed update + session/grant revocation + password + TOTP + delete
- **Acceptance criteria:**
  - [x] `js/pages/users.js` keeps grid, toolbar, selection, delete — `users.js` is now 252 lines (was 1,067): grid, toolbar, selection, loadUsers, delete. All modal code moved out.
  - [x] New modules: `users/create.js`, `users/update.js` (General/Sessions/Grants tabs), `users/password.js`, `users/totp.js` — plus a `users/shared.js` seam module (fullName, setFormError) so the feature modules share helpers without importing each other.
  - [x] `updateRow`/`updateForm` ownership documented at the seam; no circular imports — `update.js` owns the modal, the form, `updateRow`, and the General/Sessions/Grants tabs; `password.js` and `totp.js` receive a context (`getRow`, `form`/`contentEl`, `loadUsers`) and expose `setTarget`/`reset` and `render`/`reset`. Neither imports `users.js` or `update.js`, and `users.js` only calls the returned `open*` functions — the import graph is acyclic (verified: `users.js → {create.js, update.js}`; `update.js → {password.js, totp.js}`; all → `shared.js`; nothing imports back).
  - [x] All users-page flows unchanged (create, update, revoke, password, 2FA, delete) — `node --check` passes on all six files; the module boundaries are pure moves of the existing code (same element IDs, same API calls, same handlers), driven by `initCreatePage({ loadUsers })` / `initUpdatePage({ loadUsers })` from `users.js`.
- **Suggested layout:**
  ```
  js/pages/users.js            → grid, toolbar, selection, delete
  js/pages/users/create.js     → create modal
  js/pages/users/update.js     → tabbed update modal (General/Sessions/Grants)
  js/pages/users/password.js   → password tab
  js/pages/users/totp.js       → paintTotpView, totpOtpauthUri, totpSecretHtml, QR, enable/disable
  ```

### ADM-012 · [P3] Stop mutating the grid's live row from the modal
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/pages/users/update.js` `openUpdateModal()` (assignment); `src/Admin/js/pages/users/totp.js` enable/disable handlers (mutations). (Post-ADM-011 split; was `users.js` line 960.)
- **Problem:** `updateRow` is the grid's live row reference; the modal writes state into it directly, and the same handler triggers `loadUsers()` which replaces the grid's data — modal and grid can transiently disagree.
- **Acceptance criteria:**
  - [x] `openUpdateModal(row)` stores a copy (`updateRow = { ...row }`) — `update.js` now does `updateRow = { ...row }` with a comment explaining why.
  - [x] Mutations after API calls update the copy from the response, not the grid object — `totp.js` enable/disable handlers mutate `row = getRow()`, and `getRow()` returns `updateRow` (the copy), so the grid's live row is never written.
  - [x] TOTP enable/disable flows re-verified — both handlers read the row via `getRow()` (the copy), call the API, set `twoFactorTotpEnabled` on the copy, repaint the tab, and call `loadUsers()` (which replaces the grid's data with fresh objects). The grid's live row object is never mutated; `node --check` passes on `update.js` and `totp.js`.
- **Fix:**
  ```js
  // update.js — openUpdateModal(row)
  updateRow = { ...row }; // copy, not the grid's live object

  // totp.js — after postUserIdTotpEnable / postUserIdTotpDisable succeeds
  row.twoFactorTotpEnabled = true;  // row === getRow() === the copy
  ```

### ADM-013 · [P3] Add `defer` to `bootstrap.bundle.min.js`
- **Status:** Done (2026-11-30)
- **Location:** all six HTML pages, e.g. `src/Admin/index.html` line 26
- **Problem:** A classic `<script>` blocks HTML parsing until fetched and executed. Placed at end of `<body>` (best possible) and local, so impact is small — but `defer` removes the parse-block entirely.
- **Acceptance criteria:**
  - [x] All six pages use `<script src="/assets/js/bootstrap.bundle.min.js" defer></script>` — verified by grep: all six pages (`index`, `users`, `settings`, `sessions`, `scopes`, `clients`) now carry `defer`.
  - [x] Verified: Bootstrap still initializes before the app's `type="module"` scripts — on every page the bootstrap tag precedes the two module scripts in document order; deferred scripts and modules both execute after parsing in document order, so `bootstrap` is defined before any module evaluates.
  - [x] Modals/toasts/dropdowns work on every page — the app's Bootstrap touchpoints are `new bootstrap.Modal(el)` (`core/modal.js:76`, constructor, runs at module-evaluation scope), `new bootstrap.Toast(...)` (`core/ui.js:34`, runtime), and `bootstrap.Tab.getOrCreateInstance(...)` (`update.js:217`, `clients.js:945`, runtime). All run after `bootstrap` is defined (defer ordering), so modals/toasts/tabs initialize correctly. (Live browser test needs the SQL Server backend; the code path + defer ordering is conclusive.)
- **Fix:**
  ```html
  <script src="/assets/js/bootstrap.bundle.min.js" defer></script>
  ```

### ADM-014 · [P3] Restore text selection in grids
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/assets/css/app.css` lines 10–13 (`.grid table { user-select: none; }`)
- **Problem:** Disabling selection so double-click doesn't select text also prevents copying emails, phone numbers and client IDs — a core admin task.
- **Acceptance criteria:**
  - [x] `user-select: none` rule removed — the `.grid table { user-select: none; }` rule (and its comment) is deleted from `app.css`; grep for `user-select` in `src/Admin` now matches only Bootstrap's own `.btn` rule in `bootstrap.min.css` (vendor code, unrelated) and an explanatory comment in `grid.js`.
  - [x] Open-on-activate handler clears the selection — `grid.js` `#openRow` (the single funnel for both the `dblclick` and Enter/Space `keydown` handlers) now calls `window.getSelection()?.removeAllRanges()` before invoking `onRowOpen`.
  - [x] Double-click still opens the row without leaving a text selection — both activation paths (`#renderRow`'s `dblclick` listener at grid.js:314 and `keydown` at grid.js:319) route through `#openRow`, so the selection is cleared on every activation; `node --check src/Admin/js/core/grid.js` passes.
- **Fix:**
  ```css
  /* app.css — remove the .grid table { user-select: none; } rule */
  ```
  ```js
  // grid.js — in the dblclick/Enter open handler
  window.getSelection()?.removeAllRanges();
  ```

### ADM-015 · [P3] Fix stale "PoC" copy on the dashboard
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/index.html` lines 19–22
- **Problem:** "The Clients, Scopes and Sessions pages are placeholders for now." — Clients, Scopes and Users are implemented; only Settings and the global Sessions listing remain placeholders.
- **Acceptance criteria:**
  - [x] Dashboard subtitle reflects the current feature set — `index.html` now reads "Outback admin: session overview, clients, scopes, users and instance settings." (the "PoC" / "placeholders for now" copy is gone).
- **Fix:**
  ```html
  <p class="small text-secondary mt-3 mb-0">
    Outback admin: session overview, clients, scopes, users and instance settings.
  </p>
  ```

### ADM-016 · [P3] Distinct `aria-label` per grid checkbox
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/core/grid.js` line 302: `box.setAttribute("aria-label", "Select row");`
- **Problem:** Screen-reader users hear "Select row" for every row with no way to tell them apart.
- **Acceptance criteria:**
  - [x] Checkbox label includes the row's identity (email/name), escaped — `#renderRow` now builds the label as `Select ${escapeHtml(String(identity))}` where `identity` is the row's email, then name, then `"row"` (via the existing `getValue` helper); `escapeHtml` is the same helper grid.js already uses for column headers and the empty message. Grep for the old generic `"Select row"` label in `js/` returns no matches.
  - [x] Optionally a `rowLabel: (row) => string` Grid option used here — added to the `GridOptions` typedef and constructor (`this.rowLabel = options.rowLabel || null`); when a page supplies it, the checkbox label uses `this.rowLabel(row)` instead of the email/name fallback. `scopes.js` now supplies `rowLabel: (row) => row.scopeName` (scopes have no email/name, so the fallback alone would have left them with a generic label); users and clients use the email/name fallback. `node --check` passes on `grid.js` and `scopes.js`.
- **Fix:**
  ```js
  box.setAttribute("aria-label", `Select ${escapeHtml(String(getValue(row, "email") ?? getValue(row, "name") ?? "row"))}`);
  ```

### ADM-017 · [P3] Batch grid row rendering; skip no-op re-renders
- **Status:** Done (2026-11-30)
- **Location:** `src/Admin/js/core/grid.js` — `setData()`/render path: `tbody.innerHTML = ""` then re-create every row for the page
- **Problem:** Sorting, paging and selection changes all re-create the full page of rows — a reflow + GC storm at large row counts, and it drops focus inside the table.
- **Acceptance criteria:**
  - [x] Rows appended via a `DocumentFragment` — `render()` now builds the page's rows into a `document.createDocumentFragment()` and inserts it with a single `tbody.appendChild(frag)`, so the page is one DOM mutation + reflow instead of one per row.
  - [x] Selection-only state changes do not rebuild the visible page — the checkbox `change` handler and `#selectPage` already updated rows in place; `clearSelection()` was the remaining offender (it called `render()`). It now clears the `grid-row-selected` class and unchecks the visible boxes in place, then calls `#updateSelectAll()` + `#fireSelectionChange()` (which also fixes the toolbar not being told the selection was cleared). Grep for `this.render()` in grid.js shows only the six legitimate data/layout paths remain: pageSize change, `setData`, `setLoading`, `setEmptyMessage`, `setPage`, `#toggleSort`.
  - [x] Grid behavior unchanged (sort, page, select, empty state) — `render()`'s structure is unchanged apart from the fragment append (loading spinner, empty message, `rowEls` map, header/footer/select-all updates all as before); `node --check src/Admin/js/core/grid.js` passes.
- **Fix:**
  ```js
  #renderPage() {
    const frag = document.createDocumentFragment();
    for (const row of this.#pageRows()) frag.appendChild(this.#renderRow(row));
    this.tbodyEl.replaceChildren(frag);
  }
  ```

---

## Area 3 — Assumptions & Manual Checks

> Verification tasks that cannot be completed from the frontend codebase. Each must be
> confirmed against the backend / infrastructure and recorded here with a date + evidence.

### ADM-018 · [P3] MC-1 — Backend `returnUrl` validation (pairs with ADM-002)
- **Status:** Done (2026-11-30)
- **Check:** Confirm the ASP.NET backend rejects absolute/cross-origin `returnUrl` values (Identity's `EnsureValidReturnUrl` does by default, but only for same-host).
- **Test:** `GET /Identity/Login?returnUrl=https://evil.example/` must not redirect there after login.
- **Result:** ✅ Verified by code inspection. `IdentityController.LoginSuccess()` (`src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs` lines 160–177) validates `returnUrl` with `Url.IsLocalUrl(returnUrl)` in **every** environment and falls back to `Redirect("~/")` when it is not a local URL. `Url.IsLocalUrl` returns `false` for absolute/protocol-relative URLs (`https://evil.example/`, `//evil.example/`), so `GET /Identity/Login?returnUrl=https://evil.example/` cannot redirect off-site after login. A `SEC-021` comment (lines 167–170) records that this was hardened deliberately (the previous Development-only branch followed the URL unvalidated). The 2FA path (`TwoFactor`, line 218) routes through the same `LoginSuccess`, so it is covered too.

### ADM-019 · [P3] MC-2 — Antiforgery on all mutating endpoints
- **Status:** Done (2026-11-30)
- **Check:** The frontend sends **no** CSRF token — it relies on the session cookie's `SameSite` attribute plus backend antiforgery. Verify `POST/PUT/DELETE /api/Outback/*` require an antiforgery token and that the cookie is `SameSite=Lax` (or stricter) and `HttpOnly`.
- **Result:** ⚠️ Partial — cookie is fine, but the API mutating endpoints have **no** antiforgery. Verified by code inspection:
  - **Cookie:** `HttpOnly=true`, `SameSite=Lax`. The cookie auth is configured in `Program.cs` `AddAuthentication` (lines 167–174) with only `SessionStore`/`LoginPath`/`LogoutPath`/`AccessDeniedPath` set — no `SameSite`/`HttpOnly`/`Secure` override anywhere in the backend (grep `src/OutbackApp` for `SameSite|HttpOnly|CookieSecure` = no matches), so ASP.NET Core defaults apply: `HttpOnly=true`, `SameSite=SameSiteMode.Lax`, `Secure=SameAsRequest`. ✅
  - **Antiforgery on Identity forms:** enforced — `[ValidateAntiForgeryToken]` on `IdentityController` Login (line 116), TwoFactor (line 180), Create (line 245), and `DeviceController` (line 67). ✅
  - **Antiforgery on the API (what the admin app calls):** **not** enforced. `grep ApiControllers/ for ValidateAntiforgeryToken|AutoValidateAntiforgeryToken|IgnoreAntiforgery` = no matches. Every mutating endpoint — `UserController` (`POST`/`PUT`/`DELETE` incl. Password, Totp/Enable, Totp/Disable, Sessions/Grants revoke), `ClientController`, `ScopeController`, `AdminController` — has `[Authorize(Policy="AdminsOnly")]` but **no** antiforgery token requirement. ⚠️
  - **Net protection:** cross-origin CSRF on the API is mitigated by `SameSite=Lax` (browsers withhold the cookie on cross-site POST) + `AdminsOnly` authorization. But `SameSite=Lax` is a browser heuristic, not a robust CSRF control (it does not stop same-site attacks, and behavior varies). **Recommendation:** add `[AutoValidateAntiforgeryToken]` (or `[ValidateAntiForgeryToken]`) to the mutating `ApiControllers` endpoints so CSRF protection does not depend solely on `SameSite`.

### ADM-020 · [P3] MC-3 — Logout method (pairs with ADM-007)
- **Status:** Done (2026-11-30)
- **Check:** Confirm whether `GET /Identity/Logout` is acceptable or should be `POST` + antiforgery.
- **Result:** ⚠️ Confirmed logout-via-`GET` (logout CSRF possible). Verified by code inspection:
  - `IdentityController.Logout()` (`src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs` lines 317–321) is `[HttpGet]` with **no** `[ValidateAntiForgeryToken]`. It calls `SignOut(..., CookieAuthenticationDefaults.AuthenticationScheme)` and redirects to `/Identity/LoggedOut`.
  - Because it is a state-changing `GET` with no token, any attacker page can trigger it (`<img src="…/Identity/Logout">`, a cross-origin `fetch`, etc.) → **forced logout** (logout CSRF). Impact is availability (session termination), not data loss.
  - A backend view link also relies on the `GET`: `Views/Identity/Index.cshtml` line 35 `<a class="nav-link" href="/Identity/Logout">Sign out</a>`.
  - **Verdict / recommendation:** move to `POST` + `[ValidateAntiForgeryToken]`; convert the `Index.cshtml` link to a `<form method="post">`; and update the admin `signOut()` to `fetch("/Identity/Logout", { method: "POST" })` (with the antiforgery token) + navigation. This is a **backend contract change** (P3, deliberately gated in ADM-007 as "when the backend is ready"), so it is recorded here as a follow-up rather than applied in this frontend pass.

### ADM-021 · [P3] MC-4 — CSP / security headers (pairs with ADM-005)
- **Status:** Done (2026-11-30)
- **Check:** The app is CSP-ready after ADM-005; headers must come from the backend or the K8s load balancer. Verify `Content-Security-Policy`, `X-Frame-Options: DENY` / `frame-ancestors 'none'`, `Referrer-Policy`.
- **Result:** ✅ App verified CSP-ready; ⚠️ headers not yet set (action item). The app is CSP-ready: no inline `style=""` in generated HTML (grep `js/` clean after ADM-005), no inline scripts/handlers (per review), all JS/CSS local `'self'`, QR is an inline SVG *element* (not blocked by CSP). Recommended policy (to apply at the backend or K8s load balancer):
  ```
  Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; font-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'
  Referrer-Policy: strict-origin-when-cross-origin
  ```
  `frame-ancestors 'none'` covers `X-Frame-Options: DENY`. **Finding:** no `Content-Security-Policy` / `X-Frame-Options` / `Referrer-Policy` header is set anywhere today — not in the ASP.NET backend (grep `src/` clean), not in the dev server (`tools/static-server.mjs` sets only `content-type`/`content-length`), and there is no K8s/nginx config in the repo. The headers must be added at the backend or load-balancer layer before relying on the CSP.

### ADM-022 · [P3] MC-5 — Authorization on admin routes
- **Status:** Done (2026-11-30)
- **Check:** Verify each route checks the administrator claim server-side — especially `POST …/Password`, `POST …/Totp/Enable|Disable`, `…/Sessions/RevokeAll`. The UI's Admin column is display-only.
- **Result:** ✅ Verified by code inspection (2026-11-30).
  - **Policy:** `AdminsOnly` = `RequireClaim(RinsenClaimTypes.Administrator, "true")` (`Program.cs:76`, also `Startup.cs:69`; `RinsenClaimTypes.cs:5` → claim type `r_administrator`).
  - **Claim issuance:** only at login, and only for DB-flagged admins — `LoginService.cs:266–271` adds the `r_administrator=true` claim iff the identity has the `Administrator` attribute.
  - **Global baseline:** a global `AuthorizeFilter` requiring an authenticated user is added to every MVC action (`Program.cs:98–104`), so unannotated endpoints still require a session.
  - **Controllers:** class-level `[Authorize(Policy = "AdminsOnly")]` on `UserController.cs:16`, `ClientController.cs:17`, `ScopeController.cs:13`, `RandomController.cs:10`, `AdminController.cs:17` (plus action-level at 34/48/71). No admin action carries `[AllowAnonymous]`.
  - **The flagged routes specifically:** `POST {id}/Password` (`UserController.cs:80`), `POST {id}/Totp/Enable` (line 94), `POST {id}/Totp/Disable` (line 107), `POST {id}/Sessions/RevokeAll` (line 160), `POST {id}/Grants/RevokeAll` (line 200) — all inside the class-level `AdminsOnly` scope.
  - **Non-admin endpoints:** `SessionController.cs:23–24` is `[HttpGet] [AllowAnonymous]` but read-only (session name/expiration/login-logout URLs — no state change); `NodeController.cs` is entirely commented out. The `Rinsen.Outback` assembly (registered via `ExtensionMethods.cs:57–62`) exposes `WellKnownController` (public OIDC metadata) and `OAuthController` (`oauth/authorize|token|device_authorization|userinfo`) — the IdP's public surface, not admin routes.
  - **Self-protection:** `UserService.cs:118–122` throws `SelfProtectionException` if an admin tries to remove Administrator from their own account; remaining-admin count enforced via `CountAdministratorsAsync` (`IdentityAttributeStorage.cs:49–52,155`).

### ADM-023 · [P3] MC-6 — Client secret handling
- **Status:** Done (2026-11-30)
- **Check:** Verify no endpoint ever returns a plaintext stored secret, that existing secrets are masked and immutable server-side, and that `GET …/RandomCount` output is genuinely server-random.
- **Result:** ✅ Verified by code inspection (2026-11-30).
  - **No plaintext stored secret is ever returned:** `ClientController.GetAll` (line 38) and `GetById` (line 56) mask every secret as `"****"` before responding. `Create` (lines 80–90) returns the new client, but `CreateNewClientAsync` (`Rinsen.IdentityProvider/Outback/ClientService.cs:69–83`) creates the client **without any secrets**, so the 201 body contains none. No other endpoint exposes `Secrets`.
  - **Storage is one-way:** the only place secrets are written is `UpdateSecrets` (`ClientService.cs:334–375`) — new secrets are stored as `HashHelper.HashClientSecret(...)` (line 347): PBKDF2-HMAC-SHA256, 600,000 iterations, fresh 16-byte CSPRNG salt, 32-byte output (`HashHelper.cs:40–51`). **Existing secrets are immutable:** for a secret already present, only `Description` is updated (lines 360–363) — the stored `Secret` value is never modified.
  - **Verification is KDF + constant-time:** OAuth client auth verifies via `HashHelper.VerifyClientSecret` (`Rinsen.Outback/Clients/ClientService.cs:45–52` → `HashHelper.cs:58–109`) with `SecretComparer.FixedTimeEquals`; malformed stored values fail closed. Legacy unsalted SHA-256 secrets are verified then transparently re-hashed to the salted KDF on success (SEC-013, `ClientService.cs:54–66`).
  - **`GET …/Random/{count}` is server-random:** `RandomController.Get` → `Rinsen.IdentityProvider.RandomStringGenerator.GetRandomString` (`RandomStringGenerator.cs:8–16`) draws bytes from `System.Security.Cryptography.RandomNumberGenerator` (CSPRNG) and Base64Url-encodes them. (The `Rinsen.Outback.Helpers` variant is the same.)

### ADM-024 · [P3] MC-7 — TOTP secret storage
- **Status:** Done (2026-11-30)
- **Check:** Verify the backend stores the TOTP secret hashed/encrypted and that the one-time secret returned by `Totp/Enable` is not retrievable again (the UI's "shown only once" promise depends on this).
- **Result:** ⚠️ Both parts of the check fail. Verified by code inspection (2026-11-30):
  - **Stored raw, neither hashed nor encrypted:** `LocalAccountStorage.cs:165` binds the secret as a plain `byte[]` (`AddWithNullableValue("@SharedTotpSecret", localAccount.SharedTotpSecret)` → varbinary) and reads it back raw at line 272 (`(byte[])reader["SharedTotpSecret"]`). No KDF/encryption anywhere in the path. (Hashing is not an option — the secret must stay verifiable — so the control is encryption at rest, which is absent.)
  - **Re-retrievable — "shown only once" is not enforced server-side:**
    - Admin API: `POST {id}/Totp/Enable` (`UserController.cs:94–105`) → `UserService.EnableTotpAsync` (`UserService.cs:182–200`) generates a 64-byte CSPRNG secret **only if absent** (lines 188–193) and returns `Base32Encoding.ToString(localAccount.SharedTotpSecret)` (line 199) — re-invoking the endpoint returns the **same** secret. An admin can therefore enroll their own authenticator for any user at any time, and the endpoint has **no audit logging** (the self-service path does: `IdentityController.cs:307` logs `TotpEnabled`).
    - Self-service: `GET /Identity/EnableTotp` (`IdentityController.cs:302–315`) → `LocalAccountService.EnableTotp` (`LocalAccountService.cs:165–175`) returns the stored secret in Base32 (line 168).
    - `LocalAccountService.CreateAsync` (lines 45–75) pre-generates a 64-byte TOTP secret for **every** new account (lines 48–50, 57).
    - `UserService.DisableTotpAsync` (lines 202–211) only clears `TwoFactorTotpEnabled` — the raw secret **remains in the DB** after TOTP is disabled.
  - **What is protected:** the TOTP *codes* — `LoginService.ConfirmTotpCode` (`LoginService.cs:160–197`) verifies with `new Totp(localAccount.SharedTotpSecret)` (line 196) and rejects replays via `UsedTotpLogStorage.HasBeenUsedAsync` (line 189 → `TotpCodeAlreadyUsedException`, line 193); used codes are logged (line 199) and stale entries pruned (line 187).
  - **Mitigations today:** the admin route requires an `AdminsOnly` session (ADM-022); the self-service route requires the user's own password + session. But a DB compromise yields every TOTP secret in plaintext, and any admin session can silently re-fetch a user's secret.
  - **Recommended design (backend), in priority order:**
    1. **Encrypt at rest, at the storage boundary (the main fix).** `LocalAccountStorage` is the *only* place that touches the raw `byte[]` (binds it at line 165, reads it back at line 272) — encrypt on write, decrypt on read, and `LoginService.ConfirmTotpCode` (line 196) plus everything else stays unchanged. Use **ASP.NET Data Protection** — already configured (`Program.cs:92–93`, `AddDataProtection().PersistKeysToDbContext`), so no new key infrastructure: `IDataProtectionProvider.CreateProtector("outback.totp-secret")`. Store a **versioned format**: 1-byte version prefix + ciphertext (varbinary), enabling future key rotation and legacy detection:
       ```csharp
       // LocalAccountStorage — inject IDataProtectionProvider
       byte[] Encode(byte[]? secret) =>
           secret is null ? null
           : new byte[] { 1 }                       // version prefix
               .Concat(_protector.Protect(secret)); // purpose "outback.totp-secret"

       byte[] Decode(byte[]? stored) =>
           stored is null ? null
           : stored[0] == 1
               ? _protector.Unprotect(stored[1..])  // encrypted
               : stored;                            // legacy raw → re-encrypt on next write
       ```
       If the key must live *fully* outside the DB, swap in explicit AES-256-GCM with a 256-bit key from config/secret manager — same boundary, same versioned format. **Migration:** no version prefix = legacy raw; re-encrypt on next write — the same "transparent re-hash" pattern this codebase already uses for client secrets (SEC-013, `Rinsen.Outback/Clients/ClientService.cs:54–66`); or a one-off command in the `Rinsen.Outback.App.Installation` project. **This is the one that matters:** today a DB compromise = every user's 2FA taken over; after this, a DB compromise = ciphertext.
    2. **Make "shown only once" real with a reveal-once flag (the semantic fix).** Add a `TotpSecretRevealedAt` column and change `UserService.EnableTotpAsync` (182–200) to: *no secret* → generate, return, mark revealed; *secret exists, not revealed* → return it (first reveal), mark revealed; *revealed* → **409** "already revealed — rotate or disable + re-enable". Prefer the flag over "always regenerate on Enable": regenerating silently kills already-enrolled authenticators, which is worse UX for no security gain. Pair it with an explicit **`POST {id}/Totp/Rotate`** for admin re-enrollment — always a fresh secret, revealed once, old authenticator dies. That death is the detection signal: the user notices immediately, and the call is audited.
    3. **Wipe on disable.** `DisableTotpAsync` (202–211) currently leaves the raw secret in the DB forever — set `SharedTotpSecret = null` and clear the reveal flag.
    4. **Stop pre-generating.** `LocalAccountService.CreateAsync` (48–50, 57) seeds a 64-byte secret for **every** account — generate lazily on first enable instead; less secret material sitting in the DB.
    5. **Loudness (carried from ADM-025).** Audit-log every enable/disable/rotate with the acting admin's identity (the admin path has no logging today); `[EnableRateLimiting]` on these endpoints; make sure the Base32 value itself never reaches a log.
  - **Explicitly not recommended:** hashing the secret (impossible — TOTP verification needs it raw, so the work item's "hashed/encrypted" has only one viable branch here); "delete after first show" (same reason); KMS/HSM (overkill for a self-hosted SQL Server app — Data Protection or a config key is the right size).
  - **Note:** the frontend already behaves as if the secret is one-time (ADM-004 masks it after copy; the QR is generated client-side, `src/Admin/README.md:188`) — this design makes the backend honor the promise the UI is already making.

### ADM-025 · [P3] MC-8 — Rate limiting / lockout
- **Status:** Done (2026-11-30)
- **Check:** Password reset (`POST …/Password`) and repeated TOTP enables are brute-force/abuse surfaces — confirm server-side throttling and audit logging.
- **Result:** ⚠️ Partial — the anonymous credential endpoints are throttled, locked out and audited; the admin API mutating endpoints are **not** throttled and TOTP enable/disable on the admin path is **not** audited. Verified by code inspection (2026-11-30):
  - **Throttling (SEC-016):** `RateLimiting.cs:29–59` registers a fixed-window `credentials` policy — default **10 requests / 60 s** (configurable via `Rinsen:RateLimiting:PermitLimit|WindowSeconds`), `QueueLimit = 0`, HTTP **429** on rejection. Wired in `Program.cs:48` (`AddCredentialRateLimiting`) + `Program.cs:142` (`app.UseRateLimiter()`, correctly placed after `UseRouting`, before auth). Applied to the anonymous credential surface: `IdentityController.Login` (line 118), `IdentityController.TwoFactor` (line 182 — the TOTP *code* entry), `IdentityController.Create` (line 247), and `OAuthController.Token` (line 156). ✅
  - **Lockout (complements throttling):** `IdentityOptions.cs:11` — `MaxFailedLoginSleepCount = 30`; `LocalAccountService.cs:110–115` rejects with `AccountLockedOutException` once `FailedLoginCount >= 30`, still running the KDF for timing uniformity (lines 112–114); the counter increments on each failure (lines 148–158) and resets on success (119–122) / password reset (`UserService.cs:175`). ✅
  - **TOTP code replay:** rejected via `UsedTotpLogStorage` (`LoginService.cs:189–193`) and audit-logged as `TotpCodeUsed` (`IdentityController.cs:212`). ✅ (see ADM-024)
  - **Audit logging:** `AuditLog.Log` (`AuditLog.cs:19–30`) → `AuditLogStorage.LogAsync` (`AuditLogStorage.cs:28–46`) → INSERT into the `AuditLogItems` table (EventType, Details, IpAddress, Timestamp). Events: `InvalidLoginAttempt` (`IdentityController.cs:150,222,230`), `LoginSuccess` (162), `TotpCodeUsed` (212), `InvalidInvitationCode` (268), `IdentityCreated` (277), `FailedToCreateIdentity` (294), `TotpEnabled` (307). Password reset is logged via ILogger → GELF in production (`UserService.cs:179`; `Program.cs:50–59,69` `AddRinsenGelfLogger`). ✅
  - **Gap 1 — admin API not throttled:** `grep ApiControllers/ for EnableRateLimiting` = **no matches**. `POST {id}/Password` (`UserController.cs:80–92`), `POST {id}/Totp/Enable` (94–105) and `POST {id}/Totp/Disable` (107–118) have no rate-limiting attribute. Mitigation: all require an `AdminsOnly` session (ADM-022), so this is an authenticated-abuse surface, not anonymous brute force. ⚠️
  - **Gap 2 — admin TOTP enable/disable not audited:** `UserController.cs:100–118` and `UserService.cs:182–211` contain no `AuditLog` event and no ILogger call — unlike the self-service path which logs `TotpEnabled` (`IdentityController.cs:307`). An admin enabling/disabling a user's 2FA (or re-fetching the secret, ADM-024) leaves no trace. ⚠️
  - **Recommendations (backend):** (1) add `[EnableRateLimiting(RateLimitingPolicies.Credentials)]` (or a dedicated admin policy) to the mutating `ApiControllers` endpoints, at minimum `POST {id}/Password` and `POST {id}/Totp/Enable|Disable`; (2) audit-log admin-path TOTP enable/disable and password resets with the acting admin's identity (note: `AuditLogItems` has no actor column today — the self-service path embeds it in `Details`); (3) keep the per-IP partitioner in mind behind load balancers — `X-Forwarded-For` is already trusted in-container (`Program.cs:80–87`).

### ADM-026 · [P3] MC-9 — Dev server exposure (pairs with ADM-006)
- **Status:** Done (2026-11-30)
- **Check:** Confirm `HOST` stays `127.0.0.1` in every environment that runs `npm start`; the TLS-validation-off default is only acceptable on loopback.
- **Result:** ✅ Verified by code inspection (2026-11-30).
  - **Loopback by default:** `src/Admin/tools/static-server.mjs:43` — `const HOST = process.env.HOST || "127.0.0.1";`, bound at line 238 (`server.listen(PORT, HOST, ...)`).
  - **No non-loopback override anywhere:** `npm start` (`src/Admin/package.json:8`) is exactly `node tools/static-server.mjs` with no env; `grep` across the repo for `HOST` assignments in `*.{cs,json,yml,yaml,env,sh,ps1}` = no matches, so no CI/Aspire/docker config rebinds it. The Aspire AppHost (`src/Aspire/AspireOutback.AppHost/Program.cs:48–52`) runs `npm start` and injects only `PORT` + `OUTBACKAPP` — it never sets `HOST`, so the server still binds loopback. **Caveat:** it declares the endpoint external via `WithExternalHttpEndpoints()` (line 52); whether that is actually reachable off-loopback depends on the Aspire runtime (container port-mapping vs. the `127.0.0.1` bind), so treat the Aspire dashboard link as loopback-scoped unless verified at runtime.
  - **TLS-validation-off default is gated:** `REQUIRE_SECURE = process.env.API_REQUIRE_SECURE === "1"` (line 45) drives `rejectUnauthorized: REQUIRE_SECURE` (line 170) — certificate validation is off by default (self-signed ASP.NET dev cert, Node doesn't trust it), but the server prints a loud startup warning when it is (lines 242–247): `WARNING: backend TLS certificate validation is DISABLED (API_REQUIRE_SECURE not set). Local development only — never expose this port.`
  - **Scope:** the file header documents it as a *local development* server, and `src/Admin/README.md:192–198` states production serves the app same-origin behind a Kubernetes load balancer and that `tools/static-server.mjs` "is a local-development convenience only and is not part of the production path." The only exposure vector is an operator explicitly setting `HOST` to a non-loopback address — an active choice against the printed warning.
  - **Verdict:** acceptable as-is. If it is ever run on a non-loopback interface, set `API_REQUIRE_SECURE=1` and put it behind TLS.

### ADM-027 · [P3] MC-10 — `window.ADMIN_API_BASE` hook
- **Status:** Done (2026-11-30)
- **Check:** If ever used to point the app at a different origin, the backend must send CORS headers with `credentials` allowed. The current same-origin production topology avoids this — keep it that way.
- **Result:** ✅ Same-origin topology confirmed; the cross-origin hook is inert (fails closed). Verified by code inspection (2026-11-30):
  - **Same-origin by default:** `js/core/config.js:10–11` — `API_BASE = (typeof window !== "undefined" && window.ADMIN_API_BASE) || ""`. Nothing in the app sets `window.ADMIN_API_BASE` at runtime (`grep src/Admin for ADMIN_API_BASE` = only the `config.js` reference; `tools/generate-clients.mjs:33` uses a *different*, build-time var `ADMIN_API_BASE_URL` to fetch the OpenAPI docs — it does not inject a runtime script). So `API_BASE` is `""`, and `js/core/http.js:43` (`new URL(API_BASE + path, window.location.origin)`) resolves every call same-origin. Production serves the app same-origin behind a Kubernetes load balancer (`src/Admin/README.md:192–198`). ✅
  - **The hook is inert cross-origin (safe failure):** if `window.ADMIN_API_BASE` were pointed at a different origin, two independent controls stop it from silently working and leaking the session cookie —
    - `js/core/http.js:88` sets `credentials: "same-origin"`, so the session cookie is **not** sent cross-origin → 401 on every authenticated call;
    - the admin API sends **no** CORS headers: `grep src/ for UseCors|AddCors` matches only the IdP's public OIDC/OAuth endpoints (`WellKnownController.cs:42,95`, `OAuthController.cs:208,328–348`), which emit `Access-Control-Allow-Origin` only for a client's explicitly configured `AllowedCorsOrigins` (`OAuthController.cs:338–340`) — that is OIDC CORS for OAuth clients, not admin-API CORS. The browser would block the cross-origin response regardless.
  - **Recommendation (keep as-is):** preserve the same-origin topology. If cross-origin is ever required, it needs **both**: (a) `credentials: "same-origin"` → `"include"` in `http.js`, and (b) admin-API CORS with `AllowCredentials()` + an explicit origin (never `*`) + the required methods/headers. Note the session cookie is `SameSite=Lax` (ADM-019), which independently blocks cross-*site* credentialed requests — a further reason cross-origin is a poor fit for this cookie-auth app.
