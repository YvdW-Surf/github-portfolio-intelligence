# Security review

Phase 9, on 2026-12-21, of the code at the end of phase 8. It checks the controls in [ARCHITECTURE.md](ARCHITECTURE.md#7-security) against the code and the tests. It is a review by the development team, not an independent penetration test.

## Result

| Control | Found | Evidence |
|---|---|---|
| Unknown users are refused | Correct | Every `/api` address needs a signed-in user on the user list, except the session check. Role tests in `ApiTests` |
| Roles checked on the server | Correct | Editor and administrator policies on each changing endpoint; one test per role |
| Private data only for those granted it | Correct | One central filter; tests for every list, figure, detail page and the work item history, including hidden boards |
| Exports follow access | Correct | Exports are made from the rows the page received, so they cannot hold more than the user may see. Test in `App.test.tsx` |
| CSV formulas | Correct | Text starting with `=`, `+`, `-`, `@`, tab or carriage return gets a leading apostrophe. Test in `App.test.tsx` |
| Forged requests | Correct | An anti-forgery token is required for every changing `/api` request; session cookie `SameSite=Lax`, token cookie `Strict` |
| Session cookie | Correct | HTTP-only; secure when the address is https |
| Host header | Correct | The configured address replaces the request's, so sign-in links cannot be redirected |
| Content security policy | Correct | Scripts only from the application itself; no frames; inline styles allowed for the component library |
| Secrets in logs | Correct | A test runs with full logging and checks that no token or client secret appears |
| Errors | Correct | A reference number, no technical details. Test in `ApiTests` |
| Saved views | Correct | A view's page must be an address inside the application, so a shared view cannot send someone elsewhere. Test in `DashboardTests` |
| Known vulnerable packages | None | `npm audit` and `dotnet list package --vulnerable --include-transitive`, both on 2026-12-21 |
| Container | Correct | The application runs read-only, without Linux capabilities and without privilege escalation, and listens on this computer only |

## Changed in this phase

- **API answers were not marked as private.** A browser could keep them in its cache, for example on a shared computer. They now carry `Cache-Control: no-store`. A test checks this.
- **Backups.** The daily backup files hold private data. On Linux they are created readable for their owner only; on Windows the permissions of the folder apply. [DOCKER.md](DOCKER.md#backup) says where to keep them.

## Left for later

- **https** depends on where the application will run (open decision 6 in the [implementation plan](IMPLEMENTATION_PLAN.md)). Until then it is reachable from this computer only.
- **Access follows a manual grant,** not GitHub's own permissions. Administrators must remove access when someone leaves. See [ARCHITECTURE.md](ARCHITECTURE.md#private-data).
- **The token is personal.** Before others depend on the application, replace it with a GitHub App or a separate read-only account.
