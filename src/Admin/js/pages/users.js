// js/pages/users.js
//
// Users: a grid of all Outback users (identity + its 1:1 local account) with
// a toolbar above it. Grid (Name, Email, Phone, Login ID, Admin, 2FA, Status),
// loading/error states, a Refresh button, and selection-driven
// Update / Delete enablement.
// Double-click a row to open the user (the Update modal).
// "New user" create modal (no Login ID — it is set to the email server-side)
// and a Delete confirmation (soft delete).
// The Update modal is tabbed (General / Sessions / Grants / Password / 2FA):
// General edits the user; Sessions and Grants list the user's active sessions
// and grants with per-row Revoke and Revoke-all (confirmed) actions; Password
// resets the user's password; 2FA enables (showing the one-time TOTP secret +
// QR code) or disables the user's TOTP.

import {
  getUser,
  postUser,
  putUserId,
  deleteUserId,
  postUserIdPassword,
  postUserIdTotpEnable,
  postUserIdTotpDisable,
  getUserIdSessions,
  postUserIdSessionsSessionIdRevoke,
  postUserIdSessionsRevokeAll,
  getUserIdGrants,
  postUserIdGrantsKindGrantIdRevoke,
  postUserIdGrantsRevokeAll,
} from "../api/outback.js";
import { Grid } from "../core/grid.js";
import { Modal } from "../core/modal.js";
import { Toolbar } from "../core/toolbar.js";
import { escapeHtml, toast } from "../core/ui.js";
import { QRCode } from "../../assets/js/qr.mjs";

/** Renders "Given Surname" (or "—" when both are empty). */
function fullName(row) {
  const name = `${row.givenName ?? ""} ${row.surname ?? ""}`.trim();
  return name || "—";
}

/** Renders an Admin/User badge. */
function adminBadge(value) {
  return value
    ? '<span class="badge text-bg-primary">Admin</span>'
    : '<span class="badge text-bg-secondary">User</span>';
}

/** Renders a 2FA on/off badge. */
function totpBadge(value) {
  return value
    ? '<span class="badge text-bg-success">2FA on</span>'
    : '<span class="badge text-bg-secondary">2FA off</span>';
}

/** Renders an Active/Disabled badge (isDisabled is inverted). */
function statusBadge(isDisabled) {
  return isDisabled
    ? '<span class="badge text-bg-danger">Disabled</span>'
    : '<span class="badge text-bg-success">Active</span>';
}

/** Grid columns: the user's identity at a glance. Everything else is
 *  shown and edited in the Update modal. */
const COLUMNS = [
  {
    key: "name",
    label: "Name",
    render: (_v, row) => fullName(row),
    sortValue: (row) => fullName(row).toLowerCase(),
  },
  { key: "email", label: "Email", render: (v) => v ?? "—" },
  { key: "phoneNumber", label: "Phone", render: (v) => v ?? "—" },
  {
    key: "loginId",
    label: "Login ID",
    render: (v) => (v ? `<code>${escapeHtml(v)}</code>` : "—"),
    rawHtml: true,
  },
  { key: "isAdministrator", label: "Admin", render: (v) => adminBadge(v), rawHtml: true, width: "100px" },
  { key: "twoFactorTotpEnabled", label: "2FA", render: (v) => totpBadge(v), rawHtml: true, width: "110px" },
  { key: "isDisabled", label: "Status", render: (v) => statusBadge(v), rawHtml: true, width: "110px" },
];

const EMPTY_MESSAGE = "No users yet.";
const EMPTY_MESSAGE_ERROR = "Could not load users.";

const gridEl = document.getElementById("users-grid");
const toolbarEl = document.getElementById("users-toolbar");
const errorEl = document.getElementById("users-error");
const errorMessageEl = document.getElementById("users-error-message");
const errorRetryEl = document.getElementById("users-error-retry");

const toolbar = new Toolbar(toolbarEl);

const grid = new Grid(gridEl, {
  columns: COLUMNS,
  selectable: true,
  rowKey: (row) => row.identityId,
  pageSize: 10,
  pageSizes: [10, 25, 50],
  sortKey: "name",
  sortDir: "asc",
  emptyMessage: EMPTY_MESSAGE,
  onSelectionChange: updateSelectionButtons,
});

// Double-click a row to open the user (the Update modal shows every field).
// The checkbox cell is excluded so selection clicks never open a modal.
grid.tbodyEl.addEventListener("dblclick", (event) => {
  const tr = event.target.closest("tr");
  if (!tr || event.target.closest(".grid-check-cell")) return;
  for (const [row, rowEl] of grid.rowEls) {
    if (rowEl === tr) {
      openUpdateModal(row);
      return;
    }
  }
});

// --- Selection-driven button enablement -------------------------------------

/**
 * Enables Update when exactly one row is selected, and Delete when one or more
 * are selected. (Password reset and 2FA live in the Update modal's tabs.)
 */
function updateSelectionButtons(selected) {
  const one = selected.length === 1 ? selected[0] : null;
  toolbar.setButtonDisabled("update", !one);
  toolbar.setButtonDisabled("delete", selected.length < 1);
  toolbar.setButtonLabel(
    "delete",
    selected.length ? `Delete (${selected.length})` : "Delete",
  );
}

// --- Toolbar ------------------------------------------------------------------

toolbar.addButton({
  id: "create",
  label: "New user",
  variant: "primary",
  onClick: () => openCreateModal(),
});
toolbar.addButton({
  id: "update",
  label: "Update",
  disabled: true,
  onClick: () => {
    const selected = grid.getSelected();
    if (selected.length !== 1) return;
    openUpdateModal(selected[0]);
  },
});
toolbar.addButton({
  id: "delete",
  label: "Delete",
  variant: "outline-danger",
  disabled: true,
  onClick: () => openDeleteModal(),
});
toolbar.addButton({
  id: "refresh",
  label: "Refresh",
  className: "btn btn-sm btn-outline-secondary ms-auto",
  onClick: () => loadUsers(),
});

let loading = false;

/** Fetches all users and renders them into the grid. */
async function loadUsers() {
  if (loading) return;
  loading = true;
  grid.setLoading(true);
  hideError();
  try {
    const users = await getUser();
    grid.setEmptyMessage(EMPTY_MESSAGE);
    grid.setData(Array.isArray(users) ? users : []);
  } catch (error) {
    grid.setLoading(false);
    if (!grid.rows.length) grid.setEmptyMessage(EMPTY_MESSAGE_ERROR);
    showError(error);
  } finally {
    loading = false;
  }
}

function showError(error) {
  errorMessageEl.textContent =
    error?.status === 401
      ? "You are not signed in. Use the Sign in button in the top bar, then try again."
      : error?.message || "Could not load users.";
  errorEl.classList.remove("d-none");
}

function hideError() {
  errorEl.classList.add("d-none");
}

errorRetryEl.addEventListener("click", () => loadUsers());

// --- Shared form helpers ------------------------------------------------------

/** Toggles a button's busy state (spinner + disabled). */
function setButtonBusy(button, busy, idleLabel, busyLabel) {
  button.disabled = busy;
  button.innerHTML = busy
    ? `<span class="spinner-border spinner-border-sm me-2" role="status"></span>${escapeHtml(busyLabel)}`
    : escapeHtml(idleLabel);
}

/** Shows an inline error alert, or hides it when message is null/empty. */
function setFormError(alertEl, message) {
  if (message) {
    alertEl.textContent = message;
    alertEl.classList.remove("d-none");
  } else {
    alertEl.textContent = "";
    alertEl.classList.add("d-none");
  }
}

// --- New user -----------------------------------------------------------------

const createForm = document.createElement("form");
createForm.id = "create-user-form";
createForm.className = "needs-validation";
createForm.noValidate = true;
createForm.innerHTML = `
  <div class="alert alert-danger d-none" role="alert"></div>
  <div class="row g-3">
    <div class="col-md-6">
      <label class="form-label" for="create-given-name">Given name</label>
      <input class="form-control" id="create-given-name" name="givenName" required>
      <div class="invalid-feedback">A given name is required.</div>
    </div>
    <div class="col-md-6">
      <label class="form-label" for="create-surname">Surname</label>
      <input class="form-control" id="create-surname" name="surname" required>
      <div class="invalid-feedback">A surname is required.</div>
    </div>
    <div class="col-md-6">
      <label class="form-label" for="create-email">Email</label>
      <input type="email" class="form-control" id="create-email" name="email" required>
      <div class="invalid-feedback">A valid email is required.</div>
    </div>
    <div class="col-md-6">
      <label class="form-label" for="create-phone">Phone</label>
      <input class="form-control" id="create-phone" name="phoneNumber">
    </div>
    <div class="col-12">
      <label class="form-label" for="create-password">Password</label>
      <input type="password" class="form-control" id="create-password" name="password" required>
      <div class="invalid-feedback">A password is required.</div>
      <div class="form-text">
        The login ID is set to the email automatically.
      </div>
    </div>
  </div>`;

const createModal = new Modal({
  title: "New user",
  body: createForm,
  footer: `
    <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
    <button type="submit" form="create-user-form" class="btn btn-primary">Create</button>`,
  onHidden: () => {
    createForm.reset();
    createForm.classList.remove("was-validated");
    setFormError(createForm.querySelector(".alert"), null);
  },
});

const createErrorEl = createForm.querySelector(".alert");
const createSubmitEl = createModal.footerEl.querySelector('button[type="submit"]');

let createBusy = false;

function openCreateModal() {
  createModal.show();
}

createForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  event.stopPropagation();
  if (createBusy) return;
  if (!createForm.checkValidity()) {
    createForm.classList.add("was-validated");
    return;
  }
  setFormError(createErrorEl, null);
  createBusy = true;
  setButtonBusy(createSubmitEl, true, "Create", "Creating…");
  try {
    const created = await postUser({
      givenName: createForm.elements["givenName"].value.trim(),
      surname: createForm.elements["surname"].value.trim(),
      email: createForm.elements["email"].value.trim(),
      phoneNumber: createForm.elements["phoneNumber"].value.trim(),
      password: createForm.elements["password"].value,
    });
    createModal.hide();
    toast(created?.email || "user", { variant: "success", title: "User created." });
    loadUsers();
  } catch (error) {
    setFormError(createErrorEl, error?.message || "Could not create the user.");
  } finally {
    createBusy = false;
    setButtonBusy(createSubmitEl, false, "Create", "Creating…");
  }
});

// --- Update -------------------------------------------------------------------

const updateForm = document.createElement("form");
updateForm.id = "update-user-form";
updateForm.className = "needs-validation";
updateForm.noValidate = true;
updateForm.innerHTML = `
  <div class="alert alert-danger d-none" role="alert"></div>
  <ul class="nav nav-tabs" role="tablist">
    <li class="nav-item" role="presentation">
      <button class="nav-link active" data-bs-toggle="tab" data-bs-target="#update-tab-general" type="button" role="tab">General</button>
    </li>
    <li class="nav-item" role="presentation">
      <button class="nav-link" data-bs-toggle="tab" data-bs-target="#update-tab-sessions" type="button" role="tab">Sessions</button>
    </li>
    <li class="nav-item" role="presentation">
      <button class="nav-link" data-bs-toggle="tab" data-bs-target="#update-tab-grants" type="button" role="tab">Grants</button>
    </li>
    <li class="nav-item" role="presentation">
      <button class="nav-link" data-bs-toggle="tab" data-bs-target="#update-tab-password" type="button" role="tab">Password</button>
    </li>
    <li class="nav-item" role="presentation">
      <button class="nav-link" data-bs-toggle="tab" data-bs-target="#update-tab-totp" type="button" role="tab">2FA</button>
    </li>
  </ul>
  <div class="tab-content pt-3">
    <div class="tab-pane fade show active" id="update-tab-general" role="tabpanel">
      <div class="row g-3">
        <div class="col-md-6">
          <label class="form-label" for="update-given-name">Given name</label>
          <input class="form-control" id="update-given-name" name="givenName" required>
          <div class="invalid-feedback">A given name is required.</div>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="update-surname">Surname</label>
          <input class="form-control" id="update-surname" name="surname" required>
          <div class="invalid-feedback">A surname is required.</div>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="update-email">Email</label>
          <input type="email" class="form-control" id="update-email" name="email" required>
          <div class="invalid-feedback">A valid email is required.</div>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="update-phone">Phone</label>
          <input class="form-control" id="update-phone" name="phoneNumber">
        </div>
        <div class="col-12">
          <div class="form-check form-switch">
            <input class="form-check-input" type="checkbox" id="update-admin" name="isAdministrator">
            <label class="form-check-label" for="update-admin">Administrator</label>
          </div>
        </div>
        <div class="col-12">
          <div class="form-check form-switch">
            <input class="form-check-input" type="checkbox" id="update-disabled" name="isDisabled">
            <label class="form-check-label" for="update-disabled">Disabled</label>
          </div>
        </div>
      </div>
    </div>
    <div class="tab-pane fade" id="update-tab-sessions" role="tabpanel">
      <div class="d-flex justify-content-between align-items-center mb-2 gap-2">
        <span class="text-secondary small">
          Revoking a session signs that device out immediately.
        </span>
        <button type="button" class="btn btn-outline-danger btn-sm" id="update-revoke-all-sessions">Revoke all</button>
      </div>
      <div class="table-responsive">
        <table class="table table-sm align-middle mb-0">
          <thead>
            <tr>
              <th scope="col">IP address</th>
              <th scope="col">User agent</th>
              <th scope="col">Created</th>
              <th scope="col">Expires</th>
              <th scope="col" class="text-end">Action</th>
            </tr>
          </thead>
          <tbody id="update-sessions-body"></tbody>
        </table>
      </div>
      <p class="text-secondary small mt-2 mb-0 d-none" id="update-sessions-empty">No active sessions.</p>
      <div class="alert alert-danger d-none mt-2 mb-0" id="update-sessions-error" role="alert"></div>
    </div>
    <div class="tab-pane fade" id="update-tab-grants" role="tabpanel">
      <div class="d-flex justify-content-between align-items-center mb-2 gap-2">
        <span class="text-secondary small">
          Revoking a grant stops the client from using it.
        </span>
        <button type="button" class="btn btn-outline-danger btn-sm" id="update-revoke-all-grants">Revoke all</button>
      </div>
      <div class="table-responsive">
        <table class="table table-sm align-middle mb-0">
          <thead>
            <tr>
              <th scope="col">Kind</th>
              <th scope="col">Client</th>
              <th scope="col">Scope</th>
              <th scope="col">Created</th>
              <th scope="col">Expires</th>
              <th scope="col" class="text-end">Action</th>
            </tr>
          </thead>
          <tbody id="update-grants-body"></tbody>
        </table>
      </div>
      <p class="text-secondary small mt-2 mb-0 d-none" id="update-grants-empty">No active grants.</p>
      <div class="alert alert-danger d-none mt-2 mb-0" id="update-grants-error" role="alert"></div>
    </div>
    <div class="tab-pane fade" id="update-tab-password" role="tabpanel">
      <p class="text-secondary small" id="update-password-target"></p>
      <div class="alert alert-danger d-none" id="update-password-error" role="alert"></div>
      <div class="alert alert-success d-none" id="update-password-success" role="alert"></div>
      <div class="mb-2">
        <label class="form-label" for="update-password">New password</label>
        <input type="password" class="form-control" id="update-password" name="password">
        <div class="invalid-feedback">A password is required.</div>
      </div>
      <button type="button" class="btn btn-primary" id="update-password-submit">Reset password</button>
    </div>
    <div class="tab-pane fade" id="update-tab-totp" role="tabpanel">
      <div id="update-totp-content"></div>
    </div>
  </div>`;

const updateModal = new Modal({
  title: "Update user",
  body: updateForm,
  footer: `
    <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
    <button type="submit" form="update-user-form" class="btn btn-primary">Save</button>`,
  wide: true,
  onHidden: () => {
    updateForm.reset();
    updateForm.classList.remove("was-validated");
    setFormError(updateForm.querySelector(".alert"), null);
    updateForm.querySelector("#update-sessions-body").innerHTML = "";
    updateForm.querySelector("#update-grants-body").innerHTML = "";
    // Password tab: clear the field, its feedback and any result alerts.
    updateForm.querySelector("#update-password").classList.remove("is-invalid");
    setFormError(updateForm.querySelector("#update-password-error"), null);
    setFormError(updateForm.querySelector("#update-password-success"), null);
    // 2FA tab: cleared here; re-rendered from the user's state on open.
    updateForm.querySelector("#update-totp-content").innerHTML = "";
  },
});

const updateErrorEl = updateForm.querySelector(".alert");
const updateSubmitEl = updateModal.footerEl.querySelector('button[type="submit"]');
const sessionsBodyEl = updateForm.querySelector("#update-sessions-body");
const grantsBodyEl = updateForm.querySelector("#update-grants-body");
const sessionsEmptyEl = updateForm.querySelector("#update-sessions-empty");
const grantsEmptyEl = updateForm.querySelector("#update-grants-empty");
const sessionsErrorEl = updateForm.querySelector("#update-sessions-error");
const grantsErrorEl = updateForm.querySelector("#update-grants-error");
const revokeAllSessionsBtn = updateForm.querySelector("#update-revoke-all-sessions");
const revokeAllGrantsBtn = updateForm.querySelector("#update-revoke-all-grants");
const generalTabTrigger = updateForm.querySelector('[data-bs-target="#update-tab-general"]');
// Password tab elements.
const passwordInputEl = updateForm.querySelector("#update-password");
const passwordTargetEl = updateForm.querySelector("#update-password-target");
const passwordErrorEl = updateForm.querySelector("#update-password-error");
const passwordSuccessEl = updateForm.querySelector("#update-password-success");
const passwordSubmitEl = updateForm.querySelector("#update-password-submit");
// 2FA tab elements.
const totpContentEl = updateForm.querySelector("#update-totp-content");

let updateRow = null;
let updateBusy = false;
/** Guards all session/grant revoke operations in the Update modal. */
let activityBusy = false;
/** Guards the Password tab reset operation. */
let resetBusy = false;
/** Guards the 2FA tab enable/disable operations. */
let totpBusy = false;

function fillUpdateForm(row) {
  const el = (name) => updateForm.elements[name];
  el("givenName").value = row.givenName ?? "";
  el("surname").value = row.surname ?? "";
  el("email").value = row.email ?? "";
  el("phoneNumber").value = row.phoneNumber ?? "";
  el("isAdministrator").checked = !!row.isAdministrator;
  el("isDisabled").checked = !!row.isDisabled;
}

// --- Sessions & Grants tabs ---------------------------------------------------

/** Formats an ISO date string from the API ("—" when absent or invalid). */
function formatIso(value) {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "—" : date.toLocaleString();
}

/** Human labels for the grant kind discriminator. */
const GRANT_KIND_LABELS = {
  code: "Authorization code",
  refresh_token: "Refresh token",
  device: "Device",
  persisted: "Persisted",
};

/** Switches the Update modal back to the General tab (no-op if already there). */
function resetToGeneralTab() {
  bootstrap.Tab.getOrCreateInstance(generalTabTrigger).show();
}

/** Shows a spinner row while a tab's data is loading. */
function setPaneLoading(bodyEl, colspan) {
  bodyEl.innerHTML = `
    <tr>
      <td colspan="${colspan}" class="text-center text-secondary py-3">
        <span class="spinner-border spinner-border-sm me-2" role="status"></span>Loading…
      </td>
    </tr>`;
}

/** Renders the Sessions tab table (or the empty state). */
function renderSessions(sessions) {
  revokeAllSessionsBtn.disabled = !sessions.length;
  if (!sessions.length) {
    sessionsBodyEl.innerHTML = "";
    sessionsEmptyEl.classList.remove("d-none");
    return;
  }
  sessionsEmptyEl.classList.add("d-none");
  sessionsBodyEl.innerHTML = sessions
    .map((s) => `
      <tr>
        <td>${escapeHtml(s.ipAddress || "—")}</td>
        <td class="text-break">${escapeHtml(s.userAgent || "—")}</td>
        <td>${formatIso(s.created)}</td>
        <td>${formatIso(s.expires)}</td>
        <td class="text-end">
          <button type="button" class="btn btn-outline-danger btn-sm update-revoke-session"
            data-session-id="${escapeHtml(s.sessionId)}">Revoke</button>
        </td>
      </tr>`)
    .join("");
}

/** Renders the Grants tab table (or the empty state). */
function renderGrants(grants) {
  revokeAllGrantsBtn.disabled = !grants.length;
  if (!grants.length) {
    grantsBodyEl.innerHTML = "";
    grantsEmptyEl.classList.remove("d-none");
    return;
  }
  grantsEmptyEl.classList.add("d-none");
  grantsBodyEl.innerHTML = grants
    .map((g) => `
      <tr>
        <td><span class="badge text-bg-secondary">${escapeHtml(GRANT_KIND_LABELS[g.kind] || g.kind || "—")}</span></td>
        <td>${escapeHtml(g.clientName || "—")}</td>
        <td class="text-break"><code>${escapeHtml(g.scope || "—")}</code></td>
        <td>${formatIso(g.created)}</td>
        <td>${formatIso(g.expires)}</td>
        <td class="text-end">
          <button type="button" class="btn btn-outline-danger btn-sm update-revoke-grant"
            data-kind="${escapeHtml(g.kind)}" data-grant-id="${escapeHtml(g.grantId)}">Revoke</button>
        </td>
      </tr>`)
    .join("");
}

/**
 * Loads the user's sessions and grants for the two tabs. Each tab degrades
 * independently: a failure shows an inline error in that tab only.
 */
async function loadUserActivity(row) {
  setPaneLoading(sessionsBodyEl, 5);
  setPaneLoading(grantsBodyEl, 6);
  const [sessionsResult, grantsResult] = await Promise.allSettled([
    getUserIdSessions(row.identityId),
    getUserIdGrants(row.identityId),
  ]);
  if (sessionsResult.status === "fulfilled") {
    renderSessions(Array.isArray(sessionsResult.value) ? sessionsResult.value : []);
  } else {
    setFormError(sessionsErrorEl, sessionsResult.reason?.message || "Could not load sessions.");
  }
  if (grantsResult.status === "fulfilled") {
    renderGrants(Array.isArray(grantsResult.value) ? grantsResult.value : []);
  } else {
    setFormError(grantsErrorEl, grantsResult.reason?.message || "Could not load grants.");
  }
}

function openUpdateModal(row) {
  if (updateBusy) return;
  updateRow = row;
  updateModal.setTitle(`Update ${fullName(row)}`);
  updateForm.reset();
  updateForm.classList.remove("was-validated");
  setFormError(updateErrorEl, null);
  sessionsBodyEl.innerHTML = "";
  grantsBodyEl.innerHTML = "";
  setFormError(sessionsErrorEl, null);
  setFormError(grantsErrorEl, null);
  sessionsEmptyEl.classList.add("d-none");
  grantsEmptyEl.classList.add("d-none");
  // Password tab: fresh field, no result alerts.
  passwordInputEl.classList.remove("is-invalid");
  setFormError(passwordErrorEl, null);
  setFormError(passwordSuccessEl, null);
  passwordTargetEl.textContent = `Set a new password for ${row.email || fullName(row)}.`;
  // 2FA tab: render from the user's current state.
  renderTotpTab();
  updateModal.show();
  fillUpdateForm(row);
  resetToGeneralTab();
  loadUserActivity(row);
}

// --- Revoke actions -----------------------------------------------------------

/** Removes the revoked session's row (and shows the empty state if it was the last). */
function removeSessionRow(button) {
  button.closest("tr")?.remove();
  if (!sessionsBodyEl.querySelector("tr")) {
    sessionsBodyEl.innerHTML = "";
    sessionsEmptyEl.classList.remove("d-none");
    revokeAllSessionsBtn.disabled = true;
  }
}

/** Removes the revoked grant's row (and shows the empty state if it was the last). */
function removeGrantRow(button) {
  button.closest("tr")?.remove();
  if (!grantsBodyEl.querySelector("tr")) {
    grantsBodyEl.innerHTML = "";
    grantsEmptyEl.classList.remove("d-none");
    revokeAllGrantsBtn.disabled = true;
  }
}

/** Per-row session revoke (event delegation — rows are re-rendered). */
updateForm.addEventListener("click", async (event) => {
  const button = event.target.closest("button.update-revoke-session");
  if (!button || activityBusy || !updateRow) return;
  const sessionId = button.dataset.sessionId;
  if (!sessionId) return;
  const rowLabel = button.closest("tr")?.children[0]?.textContent?.trim() || "session";
  activityBusy = true;
  button.disabled = true;
  try {
    await postUserIdSessionsSessionIdRevoke(updateRow.identityId, sessionId);
    removeSessionRow(button);
    toast(rowLabel, { variant: "success", title: "Session revoked." });
  } catch (error) {
    button.disabled = false;
    toast(error?.message || "Could not revoke the session.", { variant: "danger" });
  } finally {
    activityBusy = false;
  }
});

/** Per-row grant revoke (event delegation — rows are re-rendered). */
updateForm.addEventListener("click", async (event) => {
  const button = event.target.closest("button.update-revoke-grant");
  if (!button || activityBusy || !updateRow) return;
  const { kind, grantId } = button.dataset;
  if (!kind || grantId == null) return;
  const rowLabel = button.closest("tr")?.children[1]?.textContent?.trim() || "grant";
  activityBusy = true;
  button.disabled = true;
  try {
    await postUserIdGrantsKindGrantIdRevoke(updateRow.identityId, kind, grantId);
    removeGrantRow(button);
    toast(rowLabel, { variant: "success", title: "Grant revoked." });
  } catch (error) {
    button.disabled = false;
    toast(error?.message || "Could not revoke the grant.", { variant: "danger" });
  } finally {
    activityBusy = false;
  }
});

// --- Revoke all sessions ------------------------------------------------------

const revokeAllSessionsModal = new Modal({
  title: "Revoke all sessions",
  body: `<p class="text-secondary small mb-0" id="revoke-all-sessions-target"></p>`,
  footer: `
    <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
    <button type="button" class="btn btn-danger revoke-all-sessions-confirm">Revoke all</button>`,
});

const revokeAllSessionsTargetEl = revokeAllSessionsModal.bodyEl.querySelector("#revoke-all-sessions-target");
const revokeAllSessionsConfirmEl = revokeAllSessionsModal.footerEl.querySelector(".revoke-all-sessions-confirm");

revokeAllSessionsBtn.addEventListener("click", () => {
  if (!updateRow) return;
  revokeAllSessionsModal.setTitle(`Revoke all sessions — ${fullName(updateRow)}`);
  revokeAllSessionsTargetEl.textContent = `Revoke all active sessions for ${updateRow.email || fullName(updateRow)}? They will be signed out immediately.`;
  revokeAllSessionsModal.show();
});

revokeAllSessionsConfirmEl.addEventListener("click", async () => {
  if (!updateRow || activityBusy) return;
  activityBusy = true;
  setButtonBusy(revokeAllSessionsConfirmEl, true, "Revoke all", "Revoking…");
  try {
    await postUserIdSessionsRevokeAll(updateRow.identityId);
    revokeAllSessionsModal.hide();
    sessionsBodyEl.innerHTML = "";
    sessionsEmptyEl.classList.remove("d-none");
    setFormError(sessionsErrorEl, null);
    revokeAllSessionsBtn.disabled = true;
    toast(updateRow.email || "user", { variant: "success", title: "All sessions revoked." });
  } catch (error) {
    revokeAllSessionsModal.hide();
    toast(error?.message || "Could not revoke the sessions.", { variant: "danger" });
  } finally {
    activityBusy = false;
    setButtonBusy(revokeAllSessionsConfirmEl, false, "Revoke all", "Revoking…");
  }
});

// --- Revoke all grants --------------------------------------------------------

const revokeAllGrantsModal = new Modal({
  title: "Revoke all grants",
  body: `<p class="text-secondary small mb-0" id="revoke-all-grants-target"></p>`,
  footer: `
    <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
    <button type="button" class="btn btn-danger revoke-all-grants-confirm">Revoke all</button>`,
});

const revokeAllGrantsTargetEl = revokeAllGrantsModal.bodyEl.querySelector("#revoke-all-grants-target");
const revokeAllGrantsConfirmEl = revokeAllGrantsModal.footerEl.querySelector(".revoke-all-grants-confirm");

revokeAllGrantsBtn.addEventListener("click", () => {
  if (!updateRow) return;
  revokeAllGrantsModal.setTitle(`Revoke all grants — ${fullName(updateRow)}`);
  revokeAllGrantsTargetEl.textContent = `Revoke all active grants for ${updateRow.email || fullName(updateRow)}? Clients will no longer be able to use them.`;
  revokeAllGrantsModal.show();
});

revokeAllGrantsConfirmEl.addEventListener("click", async () => {
  if (!updateRow || activityBusy) return;
  activityBusy = true;
  setButtonBusy(revokeAllGrantsConfirmEl, true, "Revoke all", "Revoking…");
  try {
    await postUserIdGrantsRevokeAll(updateRow.identityId);
    revokeAllGrantsModal.hide();
    grantsBodyEl.innerHTML = "";
    grantsEmptyEl.classList.remove("d-none");
    setFormError(grantsErrorEl, null);
    revokeAllGrantsBtn.disabled = true;
    toast(updateRow.email || "user", { variant: "success", title: "All grants revoked." });
  } catch (error) {
    revokeAllGrantsModal.hide();
    toast(error?.message || "Could not revoke the grants.", { variant: "danger" });
  } finally {
    activityBusy = false;
    setButtonBusy(revokeAllGrantsConfirmEl, false, "Revoke all", "Revoking…");
  }
});

updateForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  event.stopPropagation();
  if (updateBusy) return;
  if (!updateForm.checkValidity()) {
    updateForm.classList.add("was-validated");
    return;
  }
  if (!updateRow) return;
  setFormError(updateErrorEl, null);
  updateBusy = true;
  setButtonBusy(updateSubmitEl, true, "Save", "Saving…");
  try {
    await putUserId(updateRow.identityId, {
      givenName: updateForm.elements["givenName"].value.trim(),
      surname: updateForm.elements["surname"].value.trim(),
      email: updateForm.elements["email"].value.trim(),
      phoneNumber: updateForm.elements["phoneNumber"].value.trim(),
      isAdministrator: updateForm.elements["isAdministrator"].checked,
      isDisabled: updateForm.elements["isDisabled"].checked,
    });
    updateModal.hide();
    toast(updateRow.email || "user", { variant: "success", title: "User updated." });
    loadUsers();
  } catch (error) {
    setFormError(updateErrorEl, error?.message || "Could not update the user.");
  } finally {
    updateBusy = false;
    setButtonBusy(updateSubmitEl, false, "Save", "Saving…");
  }
});

// --- Password tab -------------------------------------------------------------

passwordSubmitEl.addEventListener("click", async () => {
  if (!updateRow || resetBusy) return;
  const password = passwordInputEl.value;
  if (!password) {
    passwordInputEl.classList.add("is-invalid");
    passwordInputEl.focus();
    return;
  }
  passwordInputEl.classList.remove("is-invalid");
  setFormError(passwordErrorEl, null);
  setFormError(passwordSuccessEl, null);
  resetBusy = true;
  setButtonBusy(passwordSubmitEl, true, "Reset password", "Resetting…");
  try {
    await postUserIdPassword(updateRow.identityId, { password });
    passwordInputEl.value = "";
    setFormError(
      passwordSuccessEl,
      "Password reset. The user can sign in with the new password.",
    );
    toast(updateRow.email || "user", { variant: "success", title: "Password reset." });
    loadUsers();
  } catch (error) {
    setFormError(passwordErrorEl, error?.message || "Could not reset the password.");
  } finally {
    resetBusy = false;
    setButtonBusy(passwordSubmitEl, false, "Reset password", "Resetting…");
  }
});

// --- 2FA tab ------------------------------------------------------------------

/**
 * Builds the standard `otpauth://` URI an authenticator app scans. The raw
 * base32 secret stays available for manual entry. Parameters (SHA1 / 6 digits
 * / 30s period) match the backend's Otp.NET `new Totp(secret)` defaults.
 */
function totpOtpauthUri(secret, issuer, label) {
  const enc = encodeURIComponent;
  const params = [
    `secret=${secret}`,
    `issuer=${enc(issuer)}`,
    "algorithm=SHA1",
    "digits=6",
    "period=30",
  ].join("&");
  return `otpauth://totp/${enc(issuer)}:${enc(label)}?${params}`;
}

function totpSecretHtml(secret) {
  return `
    <p class="text-secondary small mb-2">
      2FA is now enabled. Scan the QR code with your authenticator app, or
      enter the secret manually — it will not be shown again.
    </p>
    <div class="d-flex align-items-start gap-3">
      <div
        class="totp-qr bg-white p-2 rounded border flex-shrink-0"
        role="img"
        aria-label="TOTP QR code"
      ></div>
      <div class="input-group mb-0" style="max-width: 320px;">
        <code class="form-control font-monospace text-break">${escapeHtml(secret)}</code>
        <button type="button" class="btn btn-outline-secondary totp-copy" title="Copy to clipboard">Copy</button>
      </div>
    </div>`;
}

/**
 * Renders the scannable `otpauth://` QR code into the `.totp-qr` container.
 * Best-effort: on any failure the container shows a note and the secret text
 * (already rendered) remains the way to add the account manually.
 */
function renderTotpQr(bodyEl, secret, issuer, row) {
  const qrEl = bodyEl.querySelector(".totp-qr");
  if (!qrEl) return;
  try {
    const name = issuer || "Outback";
    const label = row.email || row.loginId || fullName(row);
    const uri = totpOtpauthUri(secret, name, label);
    qrEl.appendChild(QRCode.toSVG(uri, { scale: 5, margin: 4 }));
  } catch (error) {
    console.warn("Could not render the TOTP QR code.", error);
    qrEl.innerHTML =
      '<span class="text-secondary small">QR unavailable — enter the secret manually.</span>';
  }
}

/**
 * Paints the 2FA tab for a given view: "off" (enable prompt), "on" (disable
 * prompt) or "confirm" (disable confirmation). The one-time secret view is
 * painted directly by the enable handler.
 */
function paintTotpView(view) {
  const name = updateRow ? updateRow.email || fullName(updateRow) : "user";
  if (view === "on") {
    totpContentEl.innerHTML = `
      <div class="d-flex align-items-center gap-2 mb-3">
        <span class="badge text-bg-success">2FA on</span>
        <span class="text-secondary small">TOTP is enabled for this user.</span>
      </div>
      <div class="d-flex align-items-center gap-2">
        <button type="button" class="btn btn-outline-danger" id="update-totp-disable">Disable 2FA</button>
      </div>`;
  } else if (view === "confirm") {
    totpContentEl.innerHTML = `
      <div class="d-flex align-items-center gap-2 mb-3">
        <span class="badge text-bg-success">2FA on</span>
      </div>
      <p class="text-secondary small">
        Remove TOTP from <strong>${escapeHtml(name)}</strong>? They will no longer
        need a one-time code to sign in.
      </p>
      <div class="d-flex align-items-center gap-2">
        <button type="button" class="btn btn-outline-secondary" id="update-totp-disable-cancel">Cancel</button>
        <button type="button" class="btn btn-danger" id="update-totp-disable-confirm">Disable 2FA</button>
      </div>`;
  } else {
    totpContentEl.innerHTML = `
      <div class="d-flex align-items-center gap-2 mb-3">
        <span class="badge text-bg-secondary">2FA off</span>
        <span class="text-secondary small">TOTP is not enabled for this user.</span>
      </div>
      <p class="text-secondary small">
        Enabling 2FA generates a new TOTP secret. The secret is shown only once —
        save it now (it is what your authenticator app needs).
      </p>
      <div class="d-flex align-items-center gap-2">
        <button type="button" class="btn btn-primary" id="update-totp-enable">Enable 2FA</button>
      </div>`;
  }
}

/** Renders the 2FA tab from the user's current 2FA state. */
function renderTotpTab() {
  if (!updateRow) return;
  paintTotpView(updateRow.twoFactorTotpEnabled ? "on" : "off");
}

updateForm.addEventListener("click", async (event) => {
  // Enable 2FA: generate the one-time secret and show it (QR + text).
  const enableBtn = event.target.closest("#update-totp-enable");
  if (enableBtn && updateRow && !totpBusy) {
    totpBusy = true;
    setButtonBusy(enableBtn, true, "Enable 2FA", "Enabling…");
    try {
      const result = await postUserIdTotpEnable(updateRow.identityId);
      const secret = result?.secret || "";
      updateRow.twoFactorTotpEnabled = true;
      totpContentEl.innerHTML = `
        <div class="d-flex align-items-center gap-2 mb-3">
          <span class="badge text-bg-success">2FA on</span>
        </div>` + totpSecretHtml(secret);
      renderTotpQr(totpContentEl, secret, result?.issuer, updateRow);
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
      loadUsers();
    } catch (error) {
      setButtonBusy(enableBtn, false, "Enable 2FA", "Enabling…");
      toast(error?.message || "Could not enable 2FA.", { variant: "danger" });
    } finally {
      totpBusy = false;
    }
    return;
  }

  // Disable 2FA: first click asks for confirmation.
  if (event.target.closest("#update-totp-disable")) {
    paintTotpView("confirm");
    return;
  }

  // Cancel the disable confirmation.
  if (event.target.closest("#update-totp-disable-cancel")) {
    paintTotpView("on");
    return;
  }

  // Confirm the disable.
  const confirmBtn = event.target.closest("#update-totp-disable-confirm");
  if (confirmBtn && updateRow && !totpBusy) {
    totpBusy = true;
    setButtonBusy(confirmBtn, true, "Disable 2FA", "Disabling…");
    try {
      await postUserIdTotpDisable(updateRow.identityId);
      updateRow.twoFactorTotpEnabled = false;
      paintTotpView("off");
      toast(updateRow.email || "user", { variant: "success", title: "2FA disabled." });
      loadUsers();
    } catch (error) {
      toast(error?.message || "Could not disable 2FA.", { variant: "danger" });
    } finally {
      totpBusy = false;
      setButtonBusy(confirmBtn, false, "Disable 2FA", "Disabling…");
    }
  }
});

// --- Delete -------------------------------------------------------------------

const deleteListEl = document.createElement("ul");
deleteListEl.className = "list-unstyled small mb-0";
deleteListEl.style.maxHeight = "160px";
deleteListEl.style.overflowY = "auto";

const deleteModal = new Modal({
  title: "Delete users",
  body: `
    <p class="text-secondary small mb-2">
      This removes the selected user(s). They will no longer be able to sign in.
    </p>`,
  footer: `
    <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
    <button type="button" class="btn btn-danger delete-confirm">Delete</button>`,
});
deleteModal.bodyEl.appendChild(deleteListEl);

const deleteConfirmEl = deleteModal.footerEl.querySelector(".delete-confirm");

let deleteBusy = false;

function openDeleteModal() {
  const selected = grid.getSelected();
  if (!selected.length) return;
  deleteModal.setTitle(
    `Delete ${selected.length} user${selected.length === 1 ? "" : "s"}?`,
  );
  deleteListEl.innerHTML = selected
    .map((row) => `<li>${escapeHtml(row.email || fullName(row))}</li>`)
    .join("");
  deleteModal.show();
}

deleteConfirmEl.addEventListener("click", async () => {
  const selected = grid.getSelected();
  if (!selected.length || deleteBusy) return;
  deleteBusy = true;
  setButtonBusy(deleteConfirmEl, true, "Delete", "Deleting…");
  try {
    // The API routes on the identityId (GUID).
    await Promise.all(selected.map((row) => deleteUserId(row.identityId)));
    deleteModal.hide();
    grid.clearSelection();
    toast(
      selected.length === 1
        ? selected[0].email || "user"
        : `${selected.length} users`,
      { variant: "success", title: "Deleted." },
    );
    loadUsers();
  } catch (error) {
    deleteModal.hide();
    // Re-fetch so the grid reflects whatever actually got deleted.
    toast(error?.message || "Could not delete the user(s).", { variant: "danger" });
    loadUsers();
  } finally {
    deleteBusy = false;
    setButtonBusy(deleteConfirmEl, false, "Delete", "Deleting…");
  }
});

loadUsers();
