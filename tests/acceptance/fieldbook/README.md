# FreshMooz fieldbook

Double-click [Open-FreshMooz-QA.vbs](Open-FreshMooz-QA.vbs). It opens the fieldbook at `http://127.0.0.1:47831/FreshMooz-QA.html` in the default browser. Reopening the launcher reuses the running local server. The fieldbook still works as a standalone HTML file for manual tests. In served mode it loads its cases from `FreshMooz-QA.cases.json`; the standalone copy retains the original offline definitions.

Use **All Results**, **Automated** or **Manual** to switch statistics, case lists, issues and history. Manual changes are saved separately. A failure from either source takes precedence in All Results. A stale pass from a different verified QA release requires a fresh run. Priority failures are distinct from business approvals, provider checks and ambiguous requirements.

Use **Modules** or select an individual case. Full Regression runs 150 registered checks in journey order, finishing with six linked shopping flows. Smoke covers QA-01-001, 003, 004, 005 and 013. Retest uses failed automation results. Stop cancels the current dashboard run and preserves evidence.

## Customer Journey

The local launcher's second tab maps 37 steps into eight stages. Select a step or resume at the first unaccepted step. Dynamic details and private documents start at their parent list. Repeat purchase is a scope question, with no invented route. Page runs include shared IDs. Regression runs each ID once. The original dashboard, modules and manual progress still use the 610 original records. The 39 FM-JY checks have their own records under mapped cases, including history and retest. In the journey, the result selector filters case records while readiness always considers both sources.

Failures and blocks take precedence. A relevant stale result or **Require retest** invalidates a review. Next come missing scope, active runs, absent results, missing eligible automation, outstanding manual work and incomplete automation. Hosted, visual and business checks are separate human decisions. Save those first, then explicitly accept. The dashboard never auto-accepts. Use the retest action on affected pages after fixture, API or local implementation changes. A changed attested storefront revision flags pages with hosted results. An expired attestation cannot prove the active revision. Reviewer decisions and notes use the separate browser key `freshmooz-journey-v1` and are outside the original manual backup. Keep the browser profile and origin intact.

The visual queue links local evidence. Check primary actions, prices, pack labels, focus and comfortable mobile navigation. A passing layout probe cannot certify accessibility, physical keyboards, assistive technology or business acceptance. Review individual screenshots for context. A shared test may finish on a different page.

### Phase 4 scope

The new original checks cover QA-04-001–019, QA-05-003–009 and 011, QA-06-001–025, QA-23-004–008, 012 and 019, and QA-24-014 and 017. Supplementary checks cover Home and shared navigation (001–006), categories (007–009), listing, sorting and search (010–019), product detail (020–025), hosted information pages (026–031), quantity and cart navigation (032–033) and linked shopping flows (034–039). The registry in `shopping.cjs` and page links in `journey.cjs` are the executable mapping. The original audit files remain historical.

The disposable Next storefront uses synthetic data from `basket-data.cjs`. Inactive records are excluded by the fixture. These checks cannot verify backend publication, actual stock reservations, tax calculations or authoritative pricing. The gallery uses local stand-ins. The price endpoint returns a synthetic subtotal, with no checkout or payment. For richer hosted testing, request separate approval for two fictional populated categories, one empty category and the eight fixture packs including one unpublished item. Capture their new IDs and prior catalogue state. Remove only those new records after checking for dependencies. Never touch existing QA products, order O0001 or evidence. No hosted seed is part of this suite.

## Execution boundaries

- QA-01-001 through 014 use hosted QA as anonymous guests. QA-01-015 uses the local Next.js storefront with an empty product catalogue.
- QA-02-001 through 018 use isolated browser contexts with fictional account and order responses. Identity checks also run against the real controllers and in-memory SQLite for registration uniqueness and sign-in. QA-02-019 through 022 exercise password recovery with the existing fake sender and Identity token tests. These require the pinned .NET SDK and restored backend test dependencies.
- QA-03-002, 004 through 013, 016 and 017 cover profile and address forms with an in-memory API per context. These checks verify browser validation, payloads and reloads. Hosted persistence and cross-tenant authorization require separate checks.
- Deferred cases cover reset expiry with the recovery route, session expiry during save, verification replay with welcome dispatch, multi-address checkout, order fulfilment snapshots, checkout deletion and saved phone propagation. These need additional clock, checkout, notification and order fixtures.


## Bring over manual progress once

1. Open the original downloaded HTML in the browser where it already has your progress. Select **Backup** and keep the JSON somewhere private outside Git.
2. In the launched dashboard, choose **Restore backup** and select that file. Review the confirmation. The current local dashboard progress downloads as a separate backup before replacement. Invalid or incompatible files leave the destination progress intact.
3. Check the manual results, notes and history after restoring. Keep the original download and backup until the comparison passes. The browser storage key remains the same on the original file, and the served dashboard uses a different origin. Automated reports load automatically and are separate from both manual stores.

## Local runner and evidence

The launcher uses an existing Node installation, installed Chrome and the existing local Playwright Core tooling. A portable installation may point `FRESHMOOZ_QA_PLAYWRIGHT` at a local `playwright-core` module and `FRESHMOOZ_QA_CHROME` at a browser executable. The empty-catalogue test uses the storefront lockfile's Next.js version. This workstation has its fixture dependencies provisioned in `.artifacts/fieldbook/fixture-tools`. If that local directory is absent, the fixture accepts an existing storefront installation with the lockfile version. The case runs a disposable copy of the actual storefront source with a local read-only API fixture. It does not change QA catalogue settings. If a dependency or hosted fixture is missing, the run records the block rather than assuming a pass.

Runs and screenshots are stored under the ignored `.artifacts/fieldbook/runs` directory. The loopback server publishes only known dashboard routes and validated evidence files. Each run captures per-case status, timestamp, duration, fixture and revision, retries and assertion evidence. It records manual acceptance separately. Regressions compare failed results to an earlier pass at the same target and compatible test version with verified revisions. A short-lived local operator attestation in `.artifacts/fieldbook/qa-revision.json` identifies the deployed storefront when checked. Reports explicitly display an unverified revision when this attestation is missing or stale.

To back up execution history, copy completed run folders to private storage in File Explorer. Restore by copying the original folders back into `runs`, leaving existing folders in place. Results are indexed automatically; an automated results archive is separate from the manual Backup and Restore buttons.

Hosted runs are anonymous and read-only. Hosted browser requests use the QA storefront and allowed read-only QA catalogue requests. A denied hosted response blocks the case. Testers use their existing authorized QA network or access arrangement. The local fixture uses a fixed loopback fixture port. Chrome profiles are temporary and all test contexts are closed. The runner lease prevents two runs from sharing the fixture.

## CLI entry points and future release gates

The same registered tests are available from the repository root for future CI or release automation:

```powershell
node tests/acceptance/fieldbook/pilot-runner.cjs case QA-01-004
node tests/acceptance/fieldbook/pilot-runner.cjs module 1
node tests/acceptance/fieldbook/pilot-runner.cjs page 4
node tests/acceptance/fieldbook/pilot-runner.cjs page-failed 4
node tests/acceptance/fieldbook/pilot-runner.cjs smoke
node tests/acceptance/fieldbook/pilot-runner.cjs regression
node tests/acceptance/fieldbook/pilot-runner.cjs failed
```

CLI exit codes are `0` for a completed all-pass run, `1` for a completed run with non-pass results or a stopped run, and `2` for an invalid selection or unavailable runner. Use local build and unit checks before deployment. Run hosted QA smoke only after the operator has recorded QA activation and verified the active revision. Run full implemented regression on demand. Require matching QA artifact identity, completed acceptance, and explicit production approval before cutover. The runner cannot target production. The current deployment scripts are independent of these entry points.
