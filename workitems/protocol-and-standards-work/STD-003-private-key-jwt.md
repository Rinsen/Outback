# STD-003 · [P2] `private_key_jwt` client authentication (RFC 7523)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Clients/ClientIdentityHelper.cs` (only `client_secret_basic`/`post`) · `src/Outback/Rinsen.Outback/Controllers/WellKnownController.cs:61–69`
- **Problem:** Only `client_secret_basic` and `client_secret_post` are supported. Asymmetric client authentication (`private_key_jwt`) is the modern norm and removes the shared-secret from the client entirely.
- **Acceptance criteria:**
  - [ ] A client may authenticate with a signed JWT (`client_assertion_type=urn:ietf:params:oauth:client-assertion-type:jwt-bearer`)
  - [ ] The JWT is validated (signature against the client's registered key, `iss`/`sub`=client_id, `aud`=token endpoint, `exp`, `jti` replay check)
  - [ ] Discovery advertises `token_endpoint_auth_methods_supported` including `private_key_jwt`
  - [ ] Tests: valid assertion accepted; wrong signature / expired / replayed `jti` rejected
- **References:** RFC 7523, RFC 7521
