# SmartSofto Commerce checkpoint

Read this page before starting a task. Use the linked source or runbook for details relevant to the work. Update this page when a release, decision or blocker changes.

## Architecture and environments

- The ASP.NET Core API uses Identity, JWT, EF Core and PostgreSQL. The Next.js admin handles operator and wholesale workflows. The separate Next.js storefront handles FreshMooz customers. Local development uses disposable PostgreSQL for relational or concurrency checks. See [architecture](CURRENT_ARCHITECTURE.md) and [deployment](DEPLOYMENT.md).
- Production uses systemd and Nginx on DigitalOcean. The production API environment, database, product media and backups stay on the host. The operator controls production access. See [deployment automation](DEPLOYMENT.md#operator-automation).

## Last verified production revisions

| Application | Commit |
| --- | --- |
| API | `16259a88ca3200e3769ca34393eab77b1b9174d2` |
| Admin | `45de340e3ba6ca423df85b1bfcb936e578a6e9fa` |
| Storefront | `d8b8bfa4dea47c75603c3cc055347004d58e3a52` |

The frontends run Next.js 16.5.0 on Node.js 24.23.0. Confirm production revisions before updating this table.

## Approved decisions

- Scope resources by tenant and customer ownership. Staff authorization uses the existing `Admin` role. Direct customer orders remain unpaid. Staff manual payments and verified Razorpay captures retain separate paths.
- Resolve delivery by PIN and apply minimum order rules server-side. Positive delivery charges remain disabled pending GST treatment.
- Keep Razorpay in test mode, contact enforcement disabled and introductory promotions inactive at this checkpoint. Preserve accepted pricing, captured-payment recovery and historical invoice data.
- First name is required for new storefront registrations and last name is optional. The change is committed and pushed as `455529a` and remains pending production deployment. Existing accounts are preserved.

## Prioritized backlog

1. **Security and accounting.** Serialize competing stock and settlement writes. Address legacy sales payment and inventory consistency, paid cancellation and refund reconciliation, and legacy login and JWT session hardening.
2. **Input and isolation follow-up.** Validate address and GST jurisdiction data, review legacy public registration, and standardize validation errors and request limits.
3. **Launch gates.** Verify delivered Brevo reset links and configure SMS before considering enforcement or introductory promotions. Resolve the release policy for unpaid payment reservations and the accounting treatment of paid delivery. See [promotions validation](PROMOTIONS-VALIDATION.md) and [launch checklist](LAUNCH_CHECKLIST.md).

## Development handoff

Phase 1 critical fixes are live. The 19 focused API tests, including disposable PostgreSQL HTTP checks, and 33 focused Razorpay tests passed. The first-name registration checks also passed. The repository now has local release preparation and operator-only production scripts. Production execution of the new scripts awaits an approved release. The next security remediation phase remains pending authorization.

### First controlled release

- Candidate `455529af2f53f1c664c9e6efefe34fe72e487728` contains the first-name requirement and descends from the deployed Phase 1 patch. Release scope is API and storefront. Automation is committed separately at `79dc997`.
- The existing Linux API archive under `.artifacts/commerce/<full-commit>/api/` passed checksum and content verification. SHA-256 `f3e05fb42583134aa28986e275e1aee2ce09ba084a51d23b87a5b4c696416a58`.
- The storefront source bundle at `.artifacts/commerce/release-input-455529a/storefront-source.tar.gz` passed checksum and content verification. SHA-256 `f27a7a9001746ebd3842f73b870410725d34e30bba7251027f4db5fc860db2a3`. The storefront release archive and manifest remain pending a non-production Linux build with Node.js 24.23.0. Build from the committed checkout with `./scripts/commerce.ps1 -Action Prepare -App storefront -Base 16259a8 -Commit 455529af2f53f1c664c9e6efefe34fe72e487728`.
- Before API activation, verify the live API DLL matches the Phase 1 artifact SHA-256 `94bd4539c0475b4499f78de7096e666c0b20e6c3640efea89d3cece7ff65f335`. Verify the same checksum on the retained API before rollback. The storefront rollback target is `d8b8bfa`. Keep the API on Phase 1 or newer if rolling back the storefront.
- Hold activation until both manifests are verified and the operator approves each archive separately. Production was not contacted during preparation.
- This Windows workstation has no WSL or Ubuntu installation. An administrator must install WSL2 and Ubuntu before building the storefront artifact. The operator sequence now has a fail-closed cutover command. See [WSL setup and cutover commands](DEPLOYMENT.md#operator-automation).
