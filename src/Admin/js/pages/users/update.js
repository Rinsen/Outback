// js/pages/users/update.js
//
// The tabbed "Update user" modal. Owns the modal, the form, the General tab
// (edit), the Sessions and Grants tabs (list + per-row / revoke-all), and the
// orchestrator openUpdateModal(row).
//
// Seam / ownership (the split the review asked for):
//   - update.js owns the modal, the form, the current `updateRow`, and the
//     General / Sessions / Grants tabs. It is the single place that knows the
//     shape of the form.
//   - password.js owns the Password tab's behavior; totp.js owns the 2FA tab's
//     behavior. They receive a context (getRow, form/contentEl, loadUsers) and
//     expose setTarget/reset and render/reset. Neither imports users.js or
//     update.js, so the import graph stays acyclic.
//   - users.js owns the grid and passes loadUsers down; it does not import
//     back into these modules.
//
// `updateRow` is owned here: openUpdateModal(row) sets it, and the tabs read it
// through the getRow() they are given.

import {
  putUserId,
  getUserIdSessions,
  getUserIdGrants,
  postUserIdSessionsSessionIdRevoke,
  postUserIdSessionsRevokeAll,
  postUserIdGrantsKindGrantIdRevoke,
  postUserIdGrantsRevokeAll,
} from "../../api/outback.js";
import { Modal } from "../../core/modal.js";
import { escapeHtml, setButtonBusy, toast } from "../../core/ui.js";
import { fullName, setFormError } from "./shared.js";
import { initPasswordTab } from "./password.js";
import { initTotpTab } from "./totp.js";

export function initUpdatePage({ loadUsers }) {
  // --- Form -------------------------------------------------------------------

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

  // --- Elements (owned by update.js) ------------------------------------------

  const updateErrorEl = updateForm.querySelector(".alert");
  const sessionsBodyEl = updateForm.querySelector("#update-sessions-body");
  const grantsBodyEl = updateForm.querySelector("#update-grants-body");
  const sessionsEmptyEl = updateForm.querySelector("#update-sessions-empty");
  const grantsEmptyEl = updateForm.querySelector("#update-grants-empty");
  const sessionsErrorEl = updateForm.querySelector("#update-sessions-error");
  const grantsErrorEl = updateForm.querySelector("#update-grants-error");
  const revokeAllSessionsBtn = updateForm.querySelector("#update-revoke-all-sessions");
  const revokeAllGrantsBtn = updateForm.querySelector("#update-revoke-all-grants");
  const generalTabTrigger = updateForm.querySelector('[data-bs-target="#update-tab-general"]');
  // The 2FA tab's content element (owned here, handed to totp.js to paint).
  const totpContentEl = updateForm.querySelector("#update-totp-content");

  // --- State ------------------------------------------------------------------

  /** The row currently open in the modal (owned by update.js). */
  let updateRow = null;
  let updateBusy = false;
  /** Guards all session/grant revoke operations in the Update modal. */
  let activityBusy = false;

  // --- General tab ------------------------------------------------------------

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

  // --- Password & 2FA tabs (behavior owned by their modules) -------------------

  // Declared before the modal so onHidden can reference them; assigned after.
  let passwordTab;
  let totpTab;

  // --- Modal ------------------------------------------------------------------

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
      setFormError(updateErrorEl, null);
      sessionsBodyEl.innerHTML = "";
      grantsBodyEl.innerHTML = "";
      passwordTab.reset();
      totpTab.reset();
    },
  });

  const updateSubmitEl = updateModal.footerEl.querySelector('button[type="submit"]');

  passwordTab = initPasswordTab({
    form: updateForm,
    getRow: () => updateRow,
    loadUsers,
  });
  totpTab = initTotpTab({
    getRow: () => updateRow,
    contentEl: totpContentEl,
    loadUsers,
  });

  // --- Open -------------------------------------------------------------------

  function openUpdateModal(row) {
    if (updateBusy) return;
    // Store a copy, not the grid's live row object: the modal's tabs (2FA
    // enable/disable) update this state after API calls, and they must not
    // write into the grid's data (which loadUsers() replaces anyway).
    updateRow = { ...row };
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
    passwordTab.reset();
    passwordTab.setTarget(row);
    totpTab.render(updateRow);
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

  // --- Submit (General tab save) ------------------------------------------------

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

  return { openUpdateModal };
}
