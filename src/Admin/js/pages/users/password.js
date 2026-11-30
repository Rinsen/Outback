// js/pages/users/password.js
//
// The Password tab of the Update modal. Owns the reset-password handler and
// the tab's field/alerts.
//
// Seam / ownership: update.js owns the Update modal, the form, and the current
// `updateRow`. It hands this module a context:
//   form       -> the update form (this module queries its own #update-* fields)
//   getRow()   -> the row being edited (may be null when the modal is closed)
//   loadUsers  -> refresh the grid after a reset
// This module does not import users.js or update.js (no cycle). It exposes
// setTarget(row) and reset() so update.js can drive the tab from
// openUpdateModal and the modal's onHidden.

import { postUserIdPassword } from "../../api/outback.js";
import { setButtonBusy, toast } from "../../core/ui.js";
import { fullName, setFormError } from "./shared.js";

export function initPasswordTab({ form, getRow, loadUsers }) {
  const passwordInputEl = form.querySelector("#update-password");
  const passwordTargetEl = form.querySelector("#update-password-target");
  const passwordErrorEl = form.querySelector("#update-password-error");
  const passwordSuccessEl = form.querySelector("#update-password-success");
  const passwordSubmitEl = form.querySelector("#update-password-submit");

  /** Guards the Password tab reset operation. */
  let resetBusy = false;

  /** Sets the "Set a new password for …" line for the row being edited. */
  function setTarget(row) {
    passwordTargetEl.textContent = `Set a new password for ${row.email || fullName(row)}.`;
  }

  /** Clears the field, its feedback and any result alerts. */
  function reset() {
    passwordInputEl.classList.remove("is-invalid");
    setFormError(passwordErrorEl, null);
    setFormError(passwordSuccessEl, null);
  }

  passwordSubmitEl.addEventListener("click", async () => {
    const row = getRow();
    if (!row || resetBusy) return;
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
      await postUserIdPassword(row.identityId, { password });
      passwordInputEl.value = "";
      setFormError(
        passwordSuccessEl,
        "Password reset. The user can sign in with the new password.",
      );
      toast(row.email || "user", { variant: "success", title: "Password reset." });
      loadUsers();
    } catch (error) {
      setFormError(passwordErrorEl, error?.message || "Could not reset the password.");
    } finally {
      resetBusy = false;
      setButtonBusy(passwordSubmitEl, false, "Reset password", "Resetting…");
    }
  });

  return { setTarget, reset };
}
