# STD-006 · [P3] Request objects / JARM (JAR)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/WellKnown/OpenIdConfiguration.cs:67–68` (`request_parameter_supported` never set) · `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs`
- **Problem:** `request_parameter_supported` is in the discovery model but never set `true`. No support for `request` (signed JWT) or `request_uri` (JAR) to carry authorize parameters in a signed, tamper-evident object.
- **Acceptance criteria:**
  - [ ] Authorize accepts `request` (JWT) and/or `request_uri`; parameters are read from the validated object
  - [ ] `request` JWT is validated (signature, `iss`/`aud`, `exp`, `jti`); `request_uri` is fetched over TLS and single-use
  - [ ] Discovery sets `request_parameter_supported` / `request_uri_parameter_supported` accurately
  - [ ] Tests: signed `request` accepted; tampered/replayed rejected
- **References:** OpenID JAR, RFC 7517/7519
