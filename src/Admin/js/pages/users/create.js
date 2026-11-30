// js/pages/users/create.js
//
// The "New user" create modal. Owns the form, the modal, and the submit
// handler. `users.js` calls the returned openCreateModal() from the toolbar.
//
// Seam: this module receives { loadUsers } from users.js (the grid owner) so
// it can refresh the grid after a successful create — it does not import
// users.js, which would create a cycle.

import { postUser } from "../../api/outback.js";
import { Modal } from "../../core/modal.js";
import { setButtonBusy, toast } from "../../core/ui.js";
import { setFormError } from "./shared.js";

export function initCreatePage({ loadUsers }) {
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

  return { openCreateModal };
}
