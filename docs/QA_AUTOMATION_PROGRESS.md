# Phase 5 fieldbook checkpoint

## Second checkpoint

Validated working tree based on ae64bad84a4e0c5ab22a34cd9542caec5944cbac. The dashboard survived a restart. 288 complete original implementations, 162 partial, 160 without execution. Of 511 targets, 138 have partial evidence and 85 have none. Complete tests including 39 supplementary give 323 passes and 4 failures. Both open defects are P2. Triage FM-SKU-001 first (two same-tenant stock records accepted with the same SKU, disposable PostgreSQL), then FM-IMG-001. Confirm expected SKU uniqueness and historical duplicate handling before any remediation. Do not change applications in this phase.

Admin browser tests use a separate disposable Next instance on loopback port 47834. Local browser responses and mock identities test the UI only. The two verified hosted account cases are previously collected evidence. No browser write reached hosted QA. Remaining work includes packing, exception and cancellation checks and the open review export.

Focused commands in the fieldbook directory, times in seconds. Each browser line uses `node pilot-runner.cjs discovery` followed by the exact argument shown. Fixture failures are kept in history.

* `QA-03-014,QA-03-020,QA-09-001,QA-09-011,QA-09-012,QA-09-013,QA-11-004,QA-11-005,QA-11-006,QA-11-009,QA-11-010,QA-11-011,QA-11-012,QA-11-013` 137.424, 5 passed, 9 fixture failures.
* `QA-03-014,QA-11-004,QA-11-005,QA-11-006,QA-11-009,QA-11-010,QA-11-011,QA-11-012,QA-11-013,QA-12-002,QA-12-004,QA-12-005,QA-13-004,QA-13-005,QA-13-007` 177.906, 5 passed, 10 fixture failures.
* `QA-11-004,QA-11-005,QA-11-006,QA-11-009,QA-11-010,QA-11-011,QA-11-012,QA-11-013,QA-12-002,QA-12-004,QA-07-024,QA-09-002,QA-09-014,QA-09-015,QA-09-024,QA-23-016` 170.265, 15 passed, one guest redirect timing failure.
* `QA-02-024,QA-03-018,QA-24-004,QA-24-015,QA-20-017,QA-12-007` 107.929, 4 passed, 2 fixture failures.
* `QA-12-002` 26.589, passed. `QA-03-018,QA-24-015` 50.167, both passed after fixing contact status and save control.
* `node checks.cjs Infrastructure 'FieldbookStockWrite|FieldbookHandover|FieldbookCompeting'` 54.097, 7 passed, one incorrect pre-submission field. `node checks.cjs Infrastructure FieldbookCompetingRefunds` 27.255 passed.
* `node checks.cjs Api FieldbookSupportTransitions` 31.129 missing private test key. `node checks.cjs Api 'FieldbookStockRequests|FieldbookSupportTransitions'` 3.676 port unavailable, then 28.303 stock passed and support version conflict. Windows now assigns a free port. `node checks.cjs Api FieldbookSupportTransitions` 25.319 all 11 checks passed using actual ticket versions.
* `node checks.cjs Infrastructure 'FieldbookProductPriceHistory|FieldbookSkuUniqueness'` 28.124 price snapshots passed, SKU uniqueness failed. `node checks.cjs Api 'FieldbookTemporaryRejection|StorefrontRegistrationInitiatesOtp|StorefrontRecoveryUses'` 23.252 all passed.
* `node --test status.test.cjs journey.test.cjs` 1.500 passed. Verified review export with 322 entries and three defect records including resolved history.

Resume in tests/acceptance/fieldbook. The dashboard corrections were published at 669bfc69c1854c6d786208446be211079daae5a0. Discovery ran on the working tree based on that revision. No app release or hosted data changes.

## Queue and evidence

Use Open-FreshMooz-QA.vbs. The local dashboard reads private .artifacts/fieldbook/runs automatically. The Issues and review exports stay private. Retain the original observations and backups. No manual decision is inferred from a test result.

coverage.cjs joins the original catalogue, audit, journey and exact ID bindings in checks.json and the browser registry. Filter its exported rows by complete, partial or eligible && !complete to resume. The review export includes page, reviewer, remaining scenario, decision and evidence references. An incomplete scenario remains open even when the linked method passed. Browser run controls cover registered browser and pilot checks. Use node checks.cjs with project and optional method pattern for native groups. Requires local PostgreSQL 15, restored test projects and the existing .artifacts/task11a/sdk. Only a disposable loopback cluster is used.

First checkpoint across all 37 pages, 8 stages and 26 modules. 233/511 complete originals including 122 new. 157 partial including 134 target cases. 144 target cases still lack evidence. 39 supplementary remain separate. Cumulative complete outcomes 269 passed, 3 failed. Preserve FM-IMG-001 (P2, catalogue and product photographs) until the protected optimizer is fixed. Keep FM-CART-001 history. Do not rerun the baseline. Next focus is customer history, checkout transitions and Admin fixtures. Business, provider, device and accounting approval remain independent.

## Focused execution log

Commands below run in the fieldbook directory. Times are recorded durations in seconds. Existing browser and financial evidence is kept separately from the new fixture runs.

* `node pilot-runner.cjs discovery` 146.431, 21 passed, two fixture failures. `node pilot-runner.cjs discovery QA-09-003,QA-09-017` 30.066, both passed after correction.
* `node checks.cjs Infrastructure` 80.706. Initial method aliases corrected against actual TRX names. Original unmapped evidence retained privately.
* `node checks.cjs Infrastructure 'FieldbookZone|FieldbookQuote|FieldbookCoupon|Ciphertext|ManipulatedTotal|AnotherDevice|FinancialReview|ConcurrentStaff'` 20.787, three fixture groups failed. `node checks.cjs Infrastructure 'FieldbookZone|FieldbookQuote|FieldbookCoupon'` 18.211, corrected GST and promotion fixtures, malformed PIN assertion still failed.
* `node checks.cjs Api` 57.590, all mapped checks passed. `node checks.cjs Infrastructure 'FieldbookZone|FieldbookCancellation|FieldbookCatalogue|RejectsGatewayMismatches'` 24.742, all 32 linked checks passed after asserting PIN rejection. All 256 native bindings have green method evidence, including partial checks.
* `node --test status.test.cjs journey.test.cjs dashboard.test.cjs` 4.846, two browser checks passed and two outdated assumptions corrected. `node --test status.test.cjs journey.test.cjs` 1.666, both passed. Restarted the local server and verified rendered totals and both JSON downloads in a disposable browser.
