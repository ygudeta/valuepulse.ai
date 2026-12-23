# Governance settings: a save never overwrites settings it could not read

## User need
A governance administrator changes one company setting (access default, sign-in tenants and domains, directory connection, MFA policy) and expects every other setting to stay exactly as it was. If the settings store cannot be read at that moment, the administrator wants a clear "nothing was changed, try again" and not a silent loss of the Certified sources only mode, trusted sign-in tenants, directory connections or the MFA policy.

## The problem
All company governance settings live in one document. Each save reads the document, changes one field and writes the whole document back. When the store cannot be read and nothing is cached (for example after a restart plus a store hiccup), the read returns an empty stand-in marked "not readable" (`DirectoryGuard.cs:167`). Only the Certified sources save checks that mark (`SaveCertifiedSourcesAsync`, `:192-197`, answered as a 503 by `CertifiedSourcesController.cs:62-66`). The access default (`SaveAsync`, `:173`), sign-in (`:208`), Entra directory (`:225`), Google directory (`:240`) and MFA (`:309`) saves write over the stand-in. Result: the company's Certified sources only mode silently returns to "off" (a compliance control that fails open), and trusted sign-in tenants/domains, directory connections and the MFA policy are erased. `GovernanceSettingsController.Put` has no catch, so the request would also end in a 500 after the loss.

## Journey
Reproduces the bug (store unreadable is shown by the integration test; the screen journey is run with the store reachable to prove nothing nearby broke):
1. Sign in as the owner on the app slot. Open Governance, Access. Note the access default, the Certified sources only default, and (Settings, Sign-in) the trusted tenants/domains and the MFA policy. Use demo data.
2. Change the access default (open to closed) and save. Reload the page.
3. Expected: the access default is the new value; the Certified sources only default, sign-in tenants/domains and MFA policy are exactly as noted in step 1.
4. Test (not UI): give the settings service a graph store that throws on read, with an empty cache, and call each save. Expected: the save throws `GovernanceSettingsUnavailableException` and the store receives no write. Through the REST endpoints the answer is 503 "Nothing was changed; please try again."

## The fix, in terms of behaviour
- One shared step for every save of the settings document: read the document with its readable status; if it is not readable, refuse (throw `GovernanceSettingsUnavailableException`) before anything is written; otherwise change the one field and write.
- Used by the access default, sign-in, Entra directory, Google directory, MFA and Certified sources saves.
- The Governance settings, sign-in settings, Entra directory, Google directory and MFA controllers answer 503 with "Nothing was changed; please try again." (same wording as Certified sources) instead of a 500.
- Background callers (`EntraDirectorySync`, `GoogleWorkspaceSync`, `MfaService`) must also not write over an unreadable document: a refused save is logged and skipped; the next run retries. The builder checks each call site and keeps the existing behaviour when the store is readable.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 to A5: with the store unreadable and the cache empty, each of the five saves refuses and writes nothing.
- A6: with the store readable, each save changes only its own fields.
- A7: the REST endpoints answer 503 with the plain message.
- A8: Certified sources save and controller behave as before.
- A9: UI journey on the Governance page.
- A10: background sync callers do not write over an unreadable document.

## Metric
Zero governance-settings documents written with empty Certified sources, tenants, directory or MFA fields as a side effect of an unrelated save. Count of "Governance settings unavailable" warnings followed by a 503 (a refused save), rather than a 500.

## Out of scope
- Changing how the settings are stored, cached or read, or the cache lifetime.
- Making reads of the access default fail closed when unreadable.
- Any new screen or wording change in the UI (the existing error toast shows the 503 message).
- Splitting the one document into several.

## Risk
Touches access policy, sign-in and MFA settings code (`Services/ResourceGrants/DirectoryGuard.cs`, governance, sign-in and MFA controllers): owner approval is required by the handbook risk rules. No migrations, no CI or settings files, no data deleted.
