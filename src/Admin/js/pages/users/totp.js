// js/pages/users/totp.js
//
// The 2FA tab of the Update modal. Owns the tab's content rendering, the
// one-time-secret view (QR code + secret + copy), and the enable/disable
// handlers.
//
// Seam / ownership: update.js owns the Update modal, the `#update-totp-content`
// element, and the current `updateRow`. It hands this module a context:
//   getRow()    -> the row being edited (may be null when the modal is closed)
//   contentEl   -> the #update-totp-content element to paint into
//   loadUsers   -> refresh the grid after a state change
// This module does not import users.js or update.js (no cycle). It exposes
// render(row) and reset() so update.js can drive the tab from openUpdateModal
// and the modal's onHidden.

import {
  postUserIdTotpEnable,
  postUserIdTotpDisable,
} from "../../api/outback.js";
import { escapeHtml, setButtonBusy, toast } from "../../core/ui.js";
import { fullName } from "./shared.js";
import { QRCode } from "../../../assets/js/qr.mjs";

export function initTotpTab({ getRow, contentEl, loadUsers }) {
  let totpBusy = false;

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
      <div class="input-group mb-0 totp-secret-group">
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
    const row = getRow();
    const name = row ? row.email || fullName(row) : "user";
    if (view === "on") {
      contentEl.innerHTML = `
      <div class="d-flex align-items-center gap-2 mb-3">
        <span class="badge text-bg-success">2FA on</span>
        <span class="text-secondary small">TOTP is enabled for this user.</span>
      </div>
      <div class="d-flex align-items-center gap-2">
        <button type="button" class="btn btn-outline-danger" id="update-totp-disable">Disable 2FA</button>
      </div>`;
    } else if (view === "confirm") {
      contentEl.innerHTML = `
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
      contentEl.innerHTML = `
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
  function render(row) {
    if (!row) return;
    paintTotpView(row.twoFactorTotpEnabled ? "on" : "off");
  }

  /** Clears the tab (called when the modal hides). */
  function reset() {
    contentEl.innerHTML = "";
  }

  contentEl.addEventListener("click", async (event) => {
    // Enable 2FA: generate the one-time secret and show it (QR + text).
    const enableBtn = event.target.closest("#update-totp-enable");
    if (enableBtn && getRow() && !totpBusy) {
      const row = getRow();
      totpBusy = true;
      setButtonBusy(enableBtn, true, "Enable 2FA", "Enabling…");
      try {
        const result = await postUserIdTotpEnable(row.identityId);
        const secret = result?.secret || "";
        // `row` is the modal's copy (see update.js openUpdateModal), so this
        // updates the modal's state — not the grid's live row object.
        row.twoFactorTotpEnabled = true;
        contentEl.innerHTML = `
        <div class="d-flex align-items-center gap-2 mb-3">
          <span class="badge text-bg-success">2FA on</span>
        </div>` + totpSecretHtml(secret);
        renderTotpQr(contentEl, secret, result?.issuer, row);
        contentEl.querySelector(".totp-copy").addEventListener("click", async (copyEvent) => {
          try {
            await navigator.clipboard.writeText(secret);
            copyEvent.currentTarget.disabled = true;
            copyEvent.currentTarget.textContent = "Copied";
            contentEl.querySelector("code").textContent = "•••••••••• (copied)";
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
    if (confirmBtn && getRow() && !totpBusy) {
      const row = getRow();
      totpBusy = true;
      setButtonBusy(confirmBtn, true, "Disable 2FA", "Disabling…");
      try {
        await postUserIdTotpDisable(row.identityId);
        // Updates the modal's copy (not the grid's live row object).
        row.twoFactorTotpEnabled = false;
        paintTotpView("off");
        toast(row.email || "user", { variant: "success", title: "2FA disabled." });
        loadUsers();
      } catch (error) {
        toast(error?.message || "Could not disable 2FA.", { variant: "danger" });
      } finally {
        totpBusy = false;
        setButtonBusy(confirmBtn, false, "Disable 2FA", "Disabling…");
      }
    }
  });

  return { render, reset };
}
