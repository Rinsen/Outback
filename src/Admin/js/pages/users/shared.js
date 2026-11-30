// js/pages/users/shared.js
//
// Helpers shared by the users page modules (users.js, create.js, update.js,
// password.js, totp.js). They live in their own module so the feature modules
// can import them without importing each other — which is what keeps the
// import graph acyclic (update.js imports password.js and totp.js; none of
// them may import back into users.js or update.js).

/** Renders "Given Surname" (or "—" when both are empty). */
export function fullName(row) {
  const name = `${row.givenName ?? ""} ${row.surname ?? ""}`.trim();
  return name || "—";
}

/** Shows an inline error alert, or hides it when message is null/empty. */
export function setFormError(alertEl, message) {
  if (message) {
    alertEl.textContent = message;
    alertEl.classList.remove("d-none");
  } else {
    alertEl.textContent = "";
    alertEl.classList.add("d-none");
  }
}
