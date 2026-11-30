// js/pages/index.js
//
// Dashboard: four equal overview boxes — the signed-in user and the number
// of users, clients and scopes in this instance. The three count boxes are
// links to their pages; the user box is a status box (Sign in/out also lives
// in the top nav).
//
// The counts come from count-only endpoints
// (GET /Outback/api/{User,Client,Scope}/Count) that return just the number,
// so the backend never materializes the full item lists for the dashboard.
// They are AdminsOnly, so the boxes show a neutral "—" with a hint when
// signed out, when the user is not an admin, or when the backend is
// unreachable — one failing box never breaks the others.

import { loadSession, signIn } from "../layout.js";
import { getUserCount, getClientCount, getScopeCount } from "../api/outback.js";
import { Toolbar } from "../core/toolbar.js";
import { formatDateTime, escapeHtml, setButtonBusy } from "../core/ui.js";

const userBody = document.querySelector("#stat-user .card-body");
const usersBody = document.querySelector("#stat-users .card-body");
const clientsBody = document.querySelector("#stat-clients .card-body");
const scopesBody = document.querySelector("#stat-scopes .card-body");

/**
 * Renders one box: a small label, a large value and a small sub-line. All
 * four boxes share this structure so they stay the same size.
 *
 * @param {string} label
 * @param {string} value
 * @param {string} subHtml
 * @returns {string} HTML
 */
function box(label, value, subHtml) {
  return `
    <div class="text-secondary small">${label}</div>
    <div class="stat-value fw-semibold fs-3 lh-1 my-2 text-truncate">${value}</div>
    <div class="small d-flex align-items-center gap-2 flex-wrap">${subHtml}</div>`;
}

// --- User box -----------------------------------------------------------------

function renderUser(session, error) {
  if (session?.isAuthenticated) {
    userBody.innerHTML = box(
      "Signed in as",
      escapeHtml(session.name || "—"),
      `
      <span class="badge text-bg-success">Active</span>
      <span class="text-secondary">Expires ${formatDateTime(session.expiration)}</span>`,
    );
    userBody.querySelector(".stat-value").title = session.name || "";
  } else if (error) {
    userBody.innerHTML = box(
      "User",
      "—",
      '<span class="text-secondary">Backend unreachable</span>',
    );
  } else {
    userBody.innerHTML = box(
      "User",
      "Not signed in",
      '<button type="button" class="btn btn-sm btn-primary" data-action="signin">Sign in</button>',
    );
    userBody.querySelector("[data-action=signin]").addEventListener("click", signIn);
  }
}

// --- Count boxes (Users / Clients / Scopes) -----------------------------------

/**
 * Normalizes a settled count request to either a count or an error.
 * @param {PromiseSettledResult<any>} settled
 * @returns {{count: number} | {error: Error}}
 */
function summarize(settled) {
  if (settled.status !== "fulfilled") return { error: settled.reason };
  const value = settled.value;
  const count = typeof value === "string" ? Number(value) : value;
  if (Number.isInteger(count)) return { count };
  return { error: new Error("Unexpected response from the API") };
}

/** Small sub-line for a count box, based on the failure (if any). */
function countHint(error) {
  if (!error) return '<span class="text-secondary">View all →</span>';
  if (error?.status === 401) return '<span class="text-secondary">Sign in to view</span>';
  if (error?.status === 403) return '<span class="text-secondary">Requires admin rights</span>';
  return '<span class="text-secondary">Backend unreachable</span>';
}

function renderCount(body, label, result) {
  body.innerHTML = box(
    label,
    result.error ? "—" : String(result.count),
    countHint(result.error),
  );
}

// --- Loading + refresh ----------------------------------------------------------

const toolbar = new Toolbar(document.getElementById("dashboard-toolbar"));
toolbar.addButton({
  id: "refresh",
  label: "Refresh",
  className: "btn btn-sm btn-outline-secondary ms-auto",
  onClick: () => refresh(),
});

let loading = false;

async function loadAll() {
  const [sessionResult, settled] = await Promise.all([
    loadSession(),
    Promise.allSettled([getUserCount(), getClientCount(), getScopeCount()]),
  ]);
  const [usersResult, clientsResult, scopesResult] = settled.map(summarize);
  renderUser(sessionResult.session, sessionResult.error);
  renderCount(usersBody, "Users", usersResult);
  renderCount(clientsBody, "Clients", clientsResult);
  renderCount(scopesBody, "Scopes", scopesResult);
}

async function refresh() {
  if (loading) return;
  loading = true;
  const button = toolbar.getButton("refresh");
  setButtonBusy(button, true, "Refresh", "Refreshing…");
  try {
    await loadAll();
  } finally {
    setButtonBusy(button, false, "Refresh", "Refreshing…");
    loading = false;
  }
}

loadAll();
