# Phase 5 fieldbook checkpoint

## 22 December rehearsal checkpoint

See [two-person acceptance checklist](QA_OWNER_REHEARSAL.md). Validated the working tree based on 6bcc6f803d7a03d13420ad6e4ae81a7253a95dda. No hosted writes or external transactions. 372/511 complete originals, up 29 from 343. Remaining targets are 113 partial and 26 blocked. 39 supplementary unchanged. Of 411 complete cases, 406 passed and five failed. Another 138 partial checks succeeded and one failed. The same six failed IDs map to four open issues. The private review export covers the other 238 original cases. No stale passes or missing bindings after restart.

New complete IDs, with QA- prefix omitted: 03-003, 07-001/002, 10-025/028, 11-008/015, 12-014, 15-001/003/011/016, 16-007/008, 17-007/008/022, 18-001/002/008/010, 19-001/007/012/013, 20-002/009/010, 24-005.

One browser journey covers five complete and two partial IDs. The isolated fieldbook test starts the existing controller host, a disposable PostgreSQL database and both real Next applications. It passes synthetic signed sessions via stdin and forwards browser API requests to loopback Kestrel. It begins with a paid staff-created cash fixture. It does not certify interactive login, consumer checkout, provider integration or production startup. Customer browser status and Admin actions share the same order. The other checks use real services or controllers with independent disposable records and a fake payment provider. Earlier compatible registration and authentication evidence was reused. No human review or launch sign-off inferred.

Focused executions from tests/acceptance/fieldbook, seconds from local reports. Each line uses `node checks.cjs` followed by the indicated arguments.

* `Api FieldbookBrowserFulfillment` 60.496 startup failed with missing Chrome search path, then 103.736 passed four linked checks. Expanded packing run 82.499 hit an extra seeded pending order and a missing test-host gallery dependency. Isolated the packing date and registered the existing services. Final 91.421 passed seven linked checks including empty-day refresh, audit timestamp and no duplicate stock or payment.
* `Infrastructure 'FieldbookPartialBalance|FieldbookFinalBalance|FieldbookCancelledBalance'` 36.400, both split settlements passed. The cancellation fixture first stopped at webhook delivery before intent reconciliation. `Infrastructure FieldbookCancelledBalance` 24.968 passed five linked checks after processing the existing intent twice with submission off.
* `Api FieldbookDocumentAccess` 17.493 and `Api FieldbookSupportPrivacy` 12.577 stopped at compilation due to conflicting local variable names. Corrected those names. `Api 'FieldbookDocumentAccess|FieldbookSupportPrivacy'` 31.937 passed 13 linked checks.
* `Infrastructure 'FieldbookAddressToHandover|FieldbookPinAtLaunch'` 23.170 passed eight linked checks. No active payment was submitted externally.
* `node --check` on fulfillment.cjs, checks.cjs, pilot-runner.cjs, fieldbook-server.cjs and coverage.cjs and PowerShell parsing of isolated-checks.ps1 passed. `node --test status.test.cjs journey.test.cjs dashboard.test.cjs` 6.8069042, 4/4 passed. Verified rendered totals, both private exports, preserved prior successes and original ID partition. No remaining browser handoff workspaces.

Next priorities are interactive registration through checkout with one disposable browser identity, the next checkout after address editing, rendered PDF and mobile review, staff reassignment and visibly distinct cancellation and refund timelines. Keep approved tax examples, actual device judgements and provider approvals separate. Defer unavailable lot and expiry mechanisms, proof attachments and unsupported rule variants until scope decisions.

## Reconciled discovery handoff

Validated on the working tree based on bfec307451e8ab326a48266baddcc78d344ca06b. All 610 original IDs across 26 modules and 37 journey pages have a disposition. In tests/acceptance/fieldbook, coverage.cjs is the live overlay on the original audit and matrix. Filter by complete for the 343 implemented IDs and by eligible && !complete for the remaining 168 of 511 (142 partial and 26 blocked without checks). Outside this target, 26 have partial evidence and 73 have no automated execution. The private review export and complete set were checked for an exact partition of the 610 IDs. Nothing here grants human or launch approval.

Cumulative after restart: 343 originals (340 passed, 3 failed), 39 supplementary (37 passed, 2 failed), 168 additional partial checks (167 successful, 1 failed). No skips. Of 232 new complete cases, 230 passed. All 147 previously passing cases remain current. Environment evidence overlaps: 56 complete hosted passes including 2 authenticated, 181 complete local integration passes, 157 complete mocked passes and zero isolated full-stack passes. 171 IDs have disposable PostgreSQL evidence, including 99 complete. No 150-case rerun. The historical full run is separate from cumulative and latest incremental evidence.

Six failed IDs map to four open issues, in recommended review order:

1. P2 FM-PRICE-001, Admin product editing and API, QA-13-009 (partial). ProductService accepted 95.555 and a separate PostgreSQL read and single-unit quote yielded 95.56. Decide rejection or explicit rounding before fixing. No claim about hosted edits.
2. P2 FM-SKU-001, Admin product creation and API, QA-13-006. Confirm duplicate SKU policy.
3. P2 FM-IMG-001, discovery and browsing, QA-04-016, FM-JY-001, FM-JY-003. Preserve protected media access.
4. P3 FM-SEARCH-001, browsing, QA-23-017. Restore keyboard focus after dismissing search. Keep resolved FM-CART-001 history.

Next action: review the private Issues and review exports before a separate fix phase. Manual queues overlap partial evidence. Review 8 manual, 21 hybrid, 61 business and 4 provider decisions. Clarify QA-07-003 threshold, QA-13-009 precision, QA-15-020 handover, QA-17-020 line cancellation and QA-19-016 replacement limits. Remaining technical dependencies include device keyboard and PDF inspection, role and packaging fixtures, inventory lot controls, unsupported draft and expiry operations, accounting examples and operator capacity confirmation. Native tests exercise services or controllers with local synthetic records. They do not establish end-to-end browser or hosted acceptance. Manual observations remain browser-local. The exports checked in a disposable browser do not include private observations from a different browser profile.

Additional focused checks from tests/acceptance/fieldbook, seconds:

* `node checks.cjs Infrastructure 'FieldbookReviewStock|FieldbookHeldCapture|FieldbookInvoiceFailure|FieldbookRecoveryScope'` 42.644, five linked checks green. The deliberately failing invoice constraint existed only in the isolated fixture.
* `node checks.cjs Infrastructure 'FieldbookShortCapture|FieldbookRejectedEvent|FieldbookUnrelatedEvent|FieldbookConcurrentCapture'` 37.801, two passed, two fixture assumptions corrected. The held payment result is assistance and the staff history outcome is verifying. A PostgreSQL 40001 loser receives one simulated redelivery in a fresh context.
* `node checks.cjs Infrastructure 'FieldbookShortCapture|FieldbookConcurrentCapture|FieldbookConsumedOffer'` 27.950, all three passed. `node checks.cjs Api 'FieldbookStockRequests|FieldbookPackPublication'` 33.538, 12 linked checks green. QA-24-022 reuses the unchanged stale quantity conflict and ledger evidence.
* `node checks.cjs Api FieldbookReplacementTrace` 22.049, four green including partial quantity enforcement. `node checks.cjs Infrastructure FieldbookPricePrecision` 24.735, one failed, FM-PRICE-001. No application fixes or repeat of that failure.
* `node --check` on automation.js, coverage.cjs and fieldbook-server.cjs passed. `node --test status.test.cjs journey.test.cjs dashboard.test.cjs` 9.8832741, 4/4. Both JSON exports and displayed totals verified after restart. All failures in the latest results match the four open defect groups. Execution history, exports and screenshots stay outside Git.

## Third checkpoint

Validated the working tree based on e696e9b56be0c5cc257e7466bc2f242951e0bf1e across all 37 journey pages and 26 modules. The dashboard reopened and returned 330 complete original cases, 179 partial, 101 without execution. The 511 target includes 155 partial and 26 blocked with explicit reasons. The 39 supplementary cases remain independent. 364 complete passes, 5 failures, no skipped cases. All 147 previously passing cases remain current. All 179 partial checks succeeded without closing any original case. The 280 outstanding items are available via Export review. Use coverage.cjs for the precise ID queue and disposition, including prerequisites in remaining and linked methods in checks.json.

Fix order for later approval: P2 FM-SKU-001 (Admin product creation and stock identity), P2 FM-IMG-001 (protected catalogue photos), P3 FM-SEARCH-001 (desktop header search, focus on BODY after Escape in two checks including a 2.5 second bounded wait). The initial search hydration timeout is excluded from that defect. FM-CART-001 remains resolved. No application changes. Next, review any remaining unsupported inferences between native evidence and individual acceptance steps. Human, accounting, external provider, physical device and operator decisions are independent.

Focused commands from tests/acceptance/fieldbook, durations in seconds. Browser entries use `node pilot-runner.cjs discovery` with the indicated argument. Database cases used disposable local data. Synthetic provider responses only.

* `node checks.cjs Infrastructure 'FieldbookPickingList|FieldbookCancellationRace|FieldbookPartialCancellation'` 38.445, 11 green. `node checks.cjs Infrastructure 'FieldbookReviewChanged|FieldbookPaymentInterruption|FieldbookRefundedResume'` 27.262, 5 green.
* `QA-03-019,QA-07-021,QA-09-021` 69.080, one passed and two fixture failures. `node checks.cjs Infrastructure FieldbookUnpaidDecision` 24.630, 3 green. `node checks.cjs Api FieldbookDamagedLineReview` 29.131, 3 green. `QA-07-021,QA-09-021` 53.712, both green after correcting saved PIN and distinguishing a status check from a launch.
* `QA-15-015,QA-15-018,QA-23-023,QA-23-024,QA-16-024,QA-17-004` 96.674, six passed. `node checks.cjs Api FieldbookPdfRecovery` 22.724, green. `QA-12-012,QA-13-010,QA-13-024,QA-23-017` 90.343, two passed and two failed. `node checks.cjs Api FieldbookCustomerRoleAtStaffBoundary` 19.541, incorrect result wrapper in the fixture. `QA-12-012,QA-23-017` 53.223, clock passed and keyboard focus failed. `node checks.cjs Api 'FieldbookCustomerRoleAtStaffBoundary|FieldbookPackPublication'` 20.267, 8 green. `QA-23-017` 29.784, confirmed FM-SEARCH-001.
* `node checks.cjs Infrastructure 'FieldbookRescheduleBoundary|FieldbookMigrationRecovery'` 30.132, 5 green including an injected interruption before migration history commit, schema rollback and clean retry. `node checks.cjs Api FieldbookReplacementTrace` 26.860, 3 green. `node checks.cjs Infrastructure FieldbookWorkerRestart` 26.962, green after a simulated interruption at fake provider acceptance.
* `QA-16-016,QA-24-002` 79.161, abandoned reschedule passed and shared device fixture timed out. Runner lock refused overlapping decision and disposal starts. Sequential `node checks.cjs Api FieldbookReplacementDecision` 26.308 and `node checks.cjs Infrastructure FieldbookReturnedPack` 26.331 passed all four linked checks. `QA-24-002` 61.659, passed after supplying the correct cancellation response and observing a synthetic invoice request with browser file acceptance disabled.
* `node --check` on automation.js, coverage.cjs, discovery.cjs, pilot-runner.cjs, fieldbook-server.cjs, checks.cjs and status.test.cjs passed. `node --test status.test.cjs journey.test.cjs dashboard.test.cjs` 9.7878026, 4/4. Verified both JSON downloads and rendered totals after restarting the idle local dashboard.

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
