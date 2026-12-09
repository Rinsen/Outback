# OIDC-001 · [P1] Implement the consent flow (currently throws)

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Grants/AuthorizationCodeGrantTypeHandler.cs:132–135` · `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:90–103`
- **Problem:** `GetCodeForExistingConsentAsync` throws `NotImplementedException`. Any client with `ConsentRequired=true` reaches this path in `OAuthController.Authorize` and gets a 500. There is no consent view for the authorization-code flow (only the device-flow consent views under `src/OutbackApp/Rinsen.Outback.App/Views/Device/`). `Client.SaveConsent` / `SavedConsentLifetime` are dead data.
- **Acceptance criteria:**
  - [x] `GetCodeForExistingConsentAsync` returns a code when a valid, unexpired saved consent exists for (client, subject, scope)
  - [x] Returns an empty code when no consent exists, so the controller renders the consent view
  - [x] A consent view (Authorize + Deny) is added for the authorization-code flow; Deny redirects with `error=access_denied`
  - [x] On Authorize, the consent is persisted (client, subject, scope, expiry = `SavedConsentLifetime`) and a code is issued
  - [x] Re-auth with an existing valid consent skips the consent screen
  - [x] Tests: first authorize shows consent; second authorize within lifetime issues a code without consent; Deny → `access_denied`; expired consent re-prompts
- **References:** OIDC Core §3.2.5 (consent), RFC 6749 §3.1
- **Implementation:** `AuthorizationCodeGrantTypeHandler.GetCodeForExistingConsentAsync` / `SaveConsentAsync`; `OAuthController.Authorize` consent branch + `POST /oauth/consent` action; `ConsentModel` + `Views/OAuth/Consent.cshtml`; consent-aware `ICodeGrantAccessor` (`GetConsentAsync` / `SaveConsentAsync`, upsert); `Client.ScopeDetails` for friendly scope names. Tests: `AuthorizationCodeConsent` (5 unit) + `OAuthConsentTests` (6 controller-level, EF InMemory).
