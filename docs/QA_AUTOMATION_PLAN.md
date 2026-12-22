# FreshMooz V1 QA automation plan

## Customer Journey milestone

The [local fieldbook](../tests/acceptance/fieldbook/README.md) now runs 111 original cases plus 39 separately identified supplementary checks. The original audit remains a point-in-time assessment. Of its 511 automation candidates, 400 remain outside the registry. A registration indicates executable assertions, not a passing result or acceptance. Page sets overlap and must never be added to estimate overall coverage.

The first nine journey steps cover discovery through cart management. Later steps provide original records and earlier account checks. They have not undergone the same page-by-page review. Outstanding work includes approved pack and allergen data, hosted stock and price changes, real devices, keyboard focus, physical screen readers, customer support form validation and a populated hosted order and address review. The next new area is registration and sign-in, followed by account and delivery. Require verified real-world acceptance separately.

### Phase 4.5 impact and review

The fieldbook uses [reviewed dependencies](../tests/acceptance/fieldbook/impact.cjs) with a reason per selected ID. Of 150 registered cases, 110 earlier passes were outside the change. The original failure was QA-06-017. Its isolated correction passed before cutover. Consequently the dashboard counted 111 prior passes by the time of the affected run. That run selected 21 catalogue and merchandising checks, 14 cart and keyboard checks, two isolated price or availability exceptions and two previously inconclusive hosted account checks. No full suite was repeated.

- The hosted run used a separate browser context per case and the signed-in account checks retained no screenshots. The approved panel customer owns neither O0001 nor any saved address. Empty states, access isolation and sign-out passed. Populated history and addresses still require appropriate authorized fixtures. Keep O0001 unchanged.
- P2 thumbnail finding across FM-JY-001, FM-JY-003 and QA-04-016. Tester Chrome decoded all 43 uploaded WebPs directly. Product detail and placeholder checks passed. The QA Next optimizer returned HTTP 400 for the protected media URL. The QA runtime lacked the media base and the server-side media request returned HTTP 403. Keep the tester restriction. A separate QA-only browser-loading correction and focused image checks need approval.
- Human visual and business reviews remain open. Confirm mobile photos and cropping after the thumbnail correction. Missing source photography covers White Butter, Sugar and Rock Salt. Verify photo suitability and attribution before further use. All data is fictional and QA-only.

### Cart finding resolved on QA

QA-06-017, proposed P2. On the local storefront with the fixture API at 1440 px in Chrome, open Cart with one available 100 g Alpha pack and double-click the increment control at its centre. Expect three units. During repricing the control moved up about 23 px. The second pointer event landed below the button and the cart showed two. Retaining the price line footprint during quotes stabilized the stepper. Both clicks hit the same control at 1440, 390 and 360 px on hosted QA. Rapid decrements, stock limits, persistence and separate line totals passed. The isolated case also exercises failed repricing and recovery.

## Coverage and target

The 610 original case IDs and their numeric browser-progress keys are preserved in [the coverage matrix](QA_COVERAGE_MATRIX.csv) and [the machine-readable mapping](QA_AUTOMATION_COVERAGE.json). An evidence reference resolves to an existing source file, test or guard, and the assertion it contributes. A case can have several references, and a reference can serve several cases. The catalogue digest identifies the definition revision. The coverage review was static and records no new test execution results. An empty evidence list means the audit did not confirm an assertion for that exact scenario. Related service or UI tests may still serve as implementation building blocks.

| Primary disposition | Cases |
| --- | ---: |
| Already fully automated | 0 |
| Partially automated | 75 |
| Eligible for full automation | 436 |
| Hybrid automation and human review | 21 |
| Exclusively manual | 8 |
| Business sign-off | 61 |
| External provider approval | 4 |
| Blocked or ambiguous | 5 |
| **Total** | **610** |

Target **511 fully automated cases (83.8%)**, combining 75 partial cases to complete and 436 additional cases to implement. The 21 hybrid cases can collect automated evidence, bringing the automation-assisted target to **532 (87.2%)**. Reserve **99 cases** for human action, approval or clarification, including those 21 hybrid cases. These counts estimate case disposition. Elapsed tester time depends on fixture availability, approval lead time and how investigations are batched.

Coverage is assigned to the assertion boundary. The mapping records 49 evidence anchors linked to 81 cases. Six of those cases retain a primary human or approval disposition because machine evidence supplies only part of their acceptance. The browser smoke checks response status, hostname and some cart behavior, while the cart unit test simulates storage writes. Neither proves a second real tab updates its UI. Staff retry concurrency and a later webhook are distinct from simultaneous duplicate webhook deliveries. The read-only SQL script checks O0001, while QA-22-001 requires evidence for a new sandbox order and its document references. Historical sandbox evidence, a passing mock and live provider approval remain separate outcomes.

## First batch — the 15 homepage and navigation cases

One shared Playwright fixture should provide a fresh guest browser context, populated and empty featured collections, a stable deep link and an intentionally absent product. Run at desktop and phone widths with assertions on rendered behavior. Use reliable condition waits, capture traces/screenshots on failure and record browser, viewport, route and commit. Keep production sanity checks limited to public reads.

| ID | Pilot assertion |
| --- | --- |
| QA-01-001 | From a fresh guest context verify header, footer and brand, then click Shop and inspect the public catalogue and the origins of shopping links. |
| QA-01-002 | Open a featured product, use browser Back and then the logo. Assert the actual page content and working navigation after each action. |
| QA-01-003 | Compare About and Contact text with approved business identity. Assert proprietor placement and the registered address, including the country. |
| QA-01-004 | Click Shop. Assert the rendered catalogue, Shop selected and Categories inactive. Check semantic active state where present and active styling in desktop and mobile navigation. Repeat after deep link and Back. |
| QA-01-005 | Click Our Quality from Shop and a product, and repeat navigation when the hash is already present. Assert the URL, then wait for settled scrolling. Compare heading and section bounds with viewport and sticky header bounds, and hit-test actionable visible content for obstruction. |
| QA-01-006 | Follow How Shopping Works and verify its visible heading and ordered steps. |
| QA-01-007 | Click the footer category link and assert the category choices and destination. |
| QA-01-008 | Follow My Orders as a guest and assert the sign-in gate appears before any history. |
| QA-01-009 | Open and dismiss the account menu. Verify menu visibility, focus recovery and unchanged route. |
| QA-01-010 | Navigate through Contact to general enquiries and verify the guest form is usable without submitting it. |
| QA-01-011 | Click a featured card and compare the displayed product and pack with the selected card. |
| QA-01-012 | Open the copied deep link in a fresh private context and verify the same public pack. |
| QA-01-013 | Open an empty cart and assert the message and working link back to shopping. |
| QA-01-014 | Reload a missing product route and confirm the recoverable customer view. |
| QA-01-015 | Use an empty featured fixture. Verify adjacent sections settle without an empty carousel, orphan controls or loading state. |

The pilot gives explicit regression IDs to the two reported defects without changing the current dashboard definitions. A URL, attached DOM node or screenshot alone cannot satisfy the two regression assertions.

## Runner and fixtures

- Run Playwright, the existing frontend Node tests, and the existing .NET projects from an operator workstation or independent CI. Retain fake provider adapters and frozen clocks for timeouts, retries, authorization, capture and refund outcomes. Keep separate tests for UI behavior and API/ledger contracts so one browser run cannot conceal a failed write or a missing audit event.
- Keep SQLite tests for quick isolated logic where appropriate. Use disposable PostgreSQL for locking, unique keys, rollback, migrations, idempotency and reporting parity. Simulate interruptions at explicit transaction boundaries. Use an independent expected-value worksheet for GST and paise rounding. Pull authoritative snapshots and verify order, document, stock and audit state rather than trusting a UI total.
- Hosted fixtures already support a small smoke set, including a fictional sample pack, known PIN behavior and the historical O0001 readback. They do not provide repeatable initial states for all variants, mutually exclusive transitions, financial races, inventory recovery, approved tax scenarios or device checks. Keep O0001 strictly read-only.
- Define versioned fixture recipes for separate tenants and roles, two saved addresses, variant groups and absent/hidden packs, enabled and out-of-zone PINs, fixed thresholds, inventory lots and conditions, synthetic orders at named states, held captures, and positive/negative support data. Create immutable reference data plus unique run- and case-scoped mutable rows. Reset a disposable DB from a known migrated baseline. Isolate schema/database names, media directories, secrets and ports. Tear down only resources bearing the run namespace, retain redacted diagnostics after a failure and verify no test resources or provider calls leaked. Hosted writes need a separately authorized fixture flow and should be serial and limited.
- Capture responsive metrics on representative mobile/tablet/desktop sizes. Add visual baseline comparisons only for stable fixtures with controlled fonts, clock, images and animations. Save baselines by browser/OS and viewport. Require review for baseline changes, physical-device input, assistive technology and subjective presentation. Screenshots support layout checks, while geometry, semantics and interaction establish behavior.
- Routine runs have outbound providers disabled or replaced by fakes. Razorpay Test Mode is an opt-in, operator-approved lane with a dedicated fresh fixture, verified test-mode identity and explicit reconciliation. Stop on ambiguity. Provider approval, communications, physical operations and business sign-off stay in their named human queues.

## Keep the fieldbook as the interface

Use a lightweight **loopback-only local server** to serve the existing fieldbook, the case JSON and read-only report indexes. Keep execution as separate CLI entry points. The dashboard can fetch the latest compatible report and history on load and refresh without imports. Start with simple static serving and atomic file publication. Hold execution endpoints outside the pilot. Browser runs stay off the shared droplet.

Make `FreshMooz-QA.cases.json` the definitions source. In a future implementation, generate the standalone HTML's embedded catalogue from it and have served mode use the same schema. Preserve `id`, `n`, module ordering, existing filters and the manual `freshmooz-fieldbook-v1` records/history contract. Validate generated data against the source and never reassign a numeric key to a different ID. File-open mode keeps its manual workflow and backup/restore with embedded definitions. Serve the same UI for live reports.

| Layer | Record design |
| --- | --- |
| Definitions | Fieldbook ID, original text, numeric migration key and fixture expectations. Validate case/map digest and schema versions. |
| Coverage | Many-to-many test references, layer, demonstrated assertion scope and outstanding requirements. Keep separate from run status. |
| Execution | Immutable run ID, exact commit, artifact identity, environment, config/fixture version, UTC start/end, duration, browser/tool versions, assertion results with case IDs, status, retry attempt and relative evidence paths. |
| Manual history | Preserve results, notes, defects, approval decisions and audit history independently. Store private progress and exports outside Git. |

Generate results from Playwright JSON/reporters, .NET TRX and API/SQL wrappers. Normalize per-assertion `passed`, `failed`, `blocked`, `pending` and infrastructure failures. An unmapped or unscheduled case starts pending. A required test skipped or missing evidence is blocked. Partial coverage cannot become a full automated pass. Aggregate once per case per run, keeping retries and previous attempts visible. Flag regressions only against comparable earlier results with the same case, environment, scope and fixture version. Missing/incompatible reports display as such. Show separate status counts, a human verification queue, failed or blocked retest queue, and a launch-blocker view including unresolved manual defects and missing approvals. A machine pass never clears a manual failure or changes an acceptance decision.

Keep screenshots/traces local in ignored, run-scoped artifact directories, with short retention and redacted sensitive details. Store only relative evidence URLs and prevent traversal outside the artifact root. Render result text as text, never executable HTML. QA account credentials and application state stay out of dashboard files and reports.

**One-time migration:** Use the existing Backup button on the original local file and preserve an untouched private JSON backup. Validate schema, numeric keys against the stable ID table, record states and history references. Open the served dashboard on one stable loopback origin, back up any destination progress, then use Restore with explicit approval. Verify records, notes and history counts before adopting the served copy. File and loopback storage can be distinct. Keep the original file and backup available, and use the JSON backup to move progress later. Do not merge two runs silently. Existing Restore replaces the destination run.

## Release gates and rollout

The current coordinators already separate QA and production. `Deploy-Commerce.ps1` prepares and transfers commit-bound archives. `scripts/commerce-cutover.sh` protects cutover with the host lock, verified state, component health checks and explicit production acceptance for the matching QA archive. Integrate a local QA runner alongside these entry points, retaining those operator gates. Do not embed the browser suite in the remote cutover script.

| Stage | Gate and failure handling |
| --- | --- |
| Before prepare/upload | Compile, TypeScript, unit tests and relevant API/DB contract checks for changed code. Fail on reproducible regression or missing mandatory test dependencies. |
| After QA activation | Trigger from the local side only after the verified operator completion/health receipt. Run a short read-only smoke of QA readiness, public catalogue/navigation, selected PIN contract, anonymous role gates and protected fixture readback. Separate the existing hosted tests that create accounts, addresses or enquiries from the default smoke. Fail or block QA acceptance when required checks fail or are unavailable. |
| On demand / optional schedule | Run full eligible regression locally or on an independent CI worker with disposable systems and fake providers. Restrict shared QA smoke concurrency. A scheduled run never enables a provider lane or deploys. |
| Before production | Require healthy QA, matching commit and artifact digests, passing required assertions, closed launch blockers or recorded approved decisions, and existing human production authorization. Any mismatch or failed gate stops promotion. |
| After production | Read-only TLS, canonical redirects, public routes and readiness checks. Stop follow-on stages on failure and report the evidence for the existing operator-controlled recovery process. |

| Batch | Scope | Relative effort |
| --- | --- | --- |
| 1 | Implement the 15-case navigation pilot and demonstrate one automated result flowing into the existing dashboard without altering manual progress. | Small–medium |
| 2 | Add reusable isolated fixtures and report normalization; wire verified QA smoke. Expand accounts, catalogue, cart, delivery and role checks. | Medium |
| 3 | Add deterministic critical checkout, payment recovery, inventory, refunds, notification and concurrency coverage. Use existing backend suites and close mapped assertion gaps first. | High |
| 4 | Expand operations, device/accessibility, failure injection and read-only production smoke. Set ownership for sign-offs and run provider acceptance separately. | Medium–high |

Use existing Playwright, Node, .NET and PostgreSQL tooling. A local runner and loopback dashboard require no paid AI, hosting or test service subscription. Optional dedicated CI and retained artifacts consume compute and storage. Budget tester time for named approvals, device/assistive-technology checks, approved sandbox actions, private progress migration, visual baseline review and triage. This phase made no application, dashboard, hosted data or deployment changes.
