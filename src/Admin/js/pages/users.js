// js/pages/users.js
//
// Users: a grid of all Outback users (identity + its 1:1 local account) with
// a toolbar above it. Grid (Name, Email, Phone, Login ID, Admin, 2FA, Status),
// loading/error states, a Refresh button, and selection-driven
// Update / Delete enablement.
// Double-click a row to open the user (the Update modal).
//
// The modals live in their own modules under js/pages/users/:
//   create.js   — the "New user" create modal
//   update.js   — the tabbed Update modal (General / Sessions / Grants)
//   password.js — the Update modal's Password tab
//   totp.js     — the Update modal's 2FA tab
//   shared.js   — helpers (fullName, setFormError) shared by the modules
// This file owns the grid and the toolbar and passes loadUsers down to the
// modules; none of them import back into this file (acyclic import graph).

import { getUser, deleteUserId } from "../api/outback.js";
import { Grid } from "../core/grid.js";
import { Modal } from "../core/modal.js";
import { Toolbar } from "../core/toolbar.js";
import { escapeHtml, setButtonBusy, toast } from "../core/ui.js";
import { fullName } from "./users/shared.js";
import { initCreatePage } from "./users/create.js";
import { initUpdatePage } from "./users/update.js";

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
  // Double-click a row, or press Enter/Space with the row focused, to open
  // the user (the Update modal shows every field). The Grid wires the
  // activation up and excludes the checkbox cell so selection never opens a
  // modal.
  onRowOpen: (row) => openUpdateModal(row),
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

// --- Page modules (create + update modals) ------------------------------------
//
// Both receive loadUsers so they can refresh the grid after a change. They
// own their own modals and forms; this file only calls the returned open*
// functions from the toolbar and the grid's row-open handler.
const { openCreateModal } = initCreatePage({ loadUsers });
const { openUpdateModal } = initUpdatePage({ loadUsers });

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
