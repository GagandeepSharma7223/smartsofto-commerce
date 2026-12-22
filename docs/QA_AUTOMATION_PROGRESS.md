# Phase 5 fieldbook checkpoint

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
