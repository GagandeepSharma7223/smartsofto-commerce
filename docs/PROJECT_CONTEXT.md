# SmartSofto Commerce checkpoint

## Batch 1B and 2

The verified QA baseline is `f1746ba7bae4db814770ab973cfd594e923b31a7` for API and storefront, with database migration `20261223181803_ArchiveStorefrontCampaigns`. QA uses Razorpay Test Mode. Automatic refunds, SMTP, customer emails, contact enforcement and introductory campaigns were disabled at the baseline. WELCOME15 is an active 15% general campaign with a ₹200 minimum and one redemption per customer. The protected promotion fingerprint key was absent. Its recorded redemption has a retained encrypted checkout phone.

The scoped release allows explicit QA Test Mode refund submission after cutover, excludes committed refunds from the Admin available balance, checks accepted quantities at payment start, and adds an optional per-campaign delivery phone restriction. The new fields are additive. Older checkout and payment snapshots remain readable. A late capture after a verified retirement still uses the existing financial review path. Confirm the two approved refunds and WELCOME15 restriction independently on QA before recording hosted acceptance.

Razorpay Test Mode confirmed the ₹219 and ₹635 captures with no refund records. Both dispute queries returned a collection without the documented count or item list. Refund submission remains disabled pending verifiable dispute data. In disposable PostgreSQL, the eight selected checkout, concurrency, refund, promotion and migration cases passed in 47 seconds of test execution. `node --test src/lib/checkout.test.cjs` passed 17 cases in 2.226 seconds. Both frontend TypeScript checks passed. WSL lint found no new diagnostics against the QA baseline. The Admin Promotions page retains two existing React purity errors.

QA API, Admin and storefront are deployed at `ce52e40837b8a45080f43058e3ebdebcd8707ec2`. The coordinated cutover verified the protected phone-key recovery copy and the QA database, media and configuration backups before applying `20261223223415_RestrictPromotionDeliveryPhone`. All three QA health routes returned HTTP 200. The approved read-only production checks found unchanged health and PIDs. Keep the previous QA release and backups through manual acceptance.

Enabled the WELCOME15 delivery-phone restriction through the authenticated QA Admin API with a protected QA promotion identity key. All other campaign settings and its historical redemption count matched. O0003 and O0006 each retained two invoice documents and show a queued refund with ₹0 available for additional refunds. Neither intent was submitted, no cancellation restock was recorded, and QA O0001 remains present. Real email, SMS enforcement and introductory campaigns stay disabled. Manual QA acceptance is pending.

## Batch 1 transparent checkout recovery

Based on QA API and storefront revision `4a26de2671f68cffd72b6b42efc6384402833484`. A customer who closes Razorpay returns to the normal Pay flow. A new Pay click verifies the previous provider order has no payment attempts or paid amount, then compares the current order contents, resolved delivery address, method, product and tax pricing, and coupon terms. Matching terms reuse the gateway order. Changed terms replace the previous attempt and release its reservation in the same database transaction as the new checkout. Cart pricing continues independently and previews the owner's own held coupon without consuming it twice. An old gateway order remains in financial history. A late capture against it enters financial review. Pending, authorized or uncertain payments still block another payment.

QA retest uses fictional data and Razorpay Test Mode. Verify both unchanged reuse and the ₹173 Salted Butter to ₹435 replacement case using the regular Pay button. Check one order, one payment allocation and one inventory deduction after a completed purchase. Existing saved checkout records require no migration or manual clearing.

Focused Infrastructure validation used `tests/acceptance/fieldbook/isolated-checks.ps1 -Project Infrastructure` for checkout, promotions and concurrency. The first run passed 21 of 23 in 67.420 s including cluster setup and shutdown. Corrected the fake gateway amount and used a fresh webhook request context. Both affected regressions then passed in 32.876 s. `node --test src/lib/checkout.test.cjs` passed 17 in 2.851 s, TypeScript passed in 15.344 s and scoped WSL lint passed in 6.271 s. Dashboard scripts and case definitions were unchanged. A read-only QA check found one ₹173 reserved attempt with a gateway order and no locally recorded payment. No QA attempt was modified during validation.

## Batch 1 checkout and payment recovery

Based on QA revision `893265617def40c155dc665d698b2393e0cb41a2`. Checkout prices the current basket independently of previous payments. Reopening checkout checks owned attempts automatically. A verified Razorpay order with zero payment attempts can resume at its accepted amount and delivery terms. Pending and authorized payments block new payment, and a provider-confirmed failure can release its reservation and allow a fresh quote. Closing Razorpay leaves the cart intact. Only completed orders consume purchased quantities, and late capture after retirement still goes to financial review.

Every new storefront attempt requires the reviewed amount. The retail price route and new checkout default to Flexible when the delivery method is omitted. Valid PINs, minimums, selected Priority pricing and historical checkout terms are preserved. No migration. A locked attempt whose accepted delivery or tax terms no longer validate remains with recovery/support. Do not manually release it on the strength of a closed browser modal. Human QA retest is pending.

Validation on disposable fixtures: the Razorpay regression class initially passed 110 of 136 cases in 249.590 s including setup and shutdown. Updated fixtures for reviewed amounts, new delivery defaults and historical snapshots. Reran the affected failures plus recovery, financial and concurrency checks, 40 passed in 146.421 s including setup and shutdown. Focused DeliveryController API tests passed 5 in 21.481 s. Storefront Node checks passed 17 in 3.014 s, TypeScript passed in 20.633 s and scoped WSL lint passed in 6.502 s. Dashboard scripts and case definitions are unchanged. No browser testing.

## Checkout retry and Admin consistency

A fresh checkout follows a failed attempt only after Razorpay confirms the original order has no accepted or pending payment and all its attempts failed. The coupon reservation is released once. Inventory remains untouched until verified fulfillment. A late capture on the retired attempt is held for financial review using the existing payment exception history. Pending and uncertain payments still block a fresh charge. The storefront keeps the normal checkout visible with inline retry or status actions.

PIN serviceability returns the current Flexible delivery option for announcement copy. Saved delivery numbers remain masked in checkout. Admin shows the verified instrument when Razorpay supplied it, retains the gateway fallback for older payments, and scopes legacy marketing CSS away from operational headings and grids. No schema change. Human acceptance is pending.

## Admin order presentation and cancellation states

Hosted QA O0003 has an approved delivery-delay cancellation, an internally queued refund with no provider reference, and historical Out for Delivery fulfillment. The Admin order list and details use cancellation and refund states alongside the audit timeline. The order records were verified read-only. Release scope is Admin and the supporting API. Visual acceptance remains pending.

## Order detail and returning checkout corrections

QA O0002 reconciles to ₹374 captured after ₹66 WELCOME15 savings on ₹440 merchandise, with free delivery. QA O0003 reconciles to ₹219 captured for ₹180 merchandise and ₹39 GST-inclusive delivery. Both use Razorpay. The earlier refund label treated an available refundable balance as an outstanding obligation. These checks were read-only and require no historical edits.

The API exposes order snapshots, recorded payment data, permitted staff display names and masked customer delivery numbers. Checkout resolves an omitted phone from the owned address or the customer's profile. An explicit override changes only the order unless the customer opts to save it to the selected address. The encrypted checkout snapshot and existing reconciliation are preserved. No database migration. The fieldbook retains earlier results and lists the outstanding human retests.

## QA acceptance corrections

Manual QA findings now have scoped fixes for Orders layouts, campaign lifecycle, coupon fallback and Priority delivery presentation. The campaign migration adds a nullable archive timestamp. Campaign and purchase history is retained. New Priority windows use minutes and existing windows remain readable until edited. Payment creation still checks the amount last reviewed. Visual and manual acceptance remain pending.

Targeted validation used `tests/acceptance/fieldbook/isolated-checks.ps1 -Project Infrastructure` with the selected coupon fallback, tier pricing, accepted payment, cancellation, introductory eligibility and concurrency methods. All 19 passed in 15 seconds of test execution and 44.245 seconds including disposable PostgreSQL setup and shutdown. The same runner with `-Project Api -Methods CampaignLifecyclePreservesPendingAndHistoricalPurchases` passed in 8 seconds of test execution and 29.123 seconds overall. Storefront `node --test --test-name-pattern 'rejected coupons|cart and checkout reject stale|Razorpay' src/lib/checkout.test.cjs` passed three selected cases in 1.069 seconds. Both applications passed `node node_modules/typescript/bin/tsc --noEmit --incremental false` (16.197 and 21.964 seconds). No browser testing.

## QA delivery options and design corrections

The release restores the storefront Manrope font using the existing production font files, retains Admin Inter and adds compact Orders and Products layouts. New storefront quotes default to free Flexible delivery within 24 hours. Priority uses the discounted merchandise subtotal with initial tiers of ₹49 below ₹199, ₹39 below ₹399, ₹19 below ₹599 and free from ₹599. Each zone needs an approved Priority window in Delivery Settings before that option is available. The migration adds one nullable configuration column and does not change existing zone records. Older quote requests and historical order snapshots retain their existing behavior. Payment and cancellation use accepted delivery terms. Manual visual acceptance remains pending.

Validation used `./tests/acceptance/fieldbook/isolated-checks.ps1 -Project Infrastructure -Run <private-run-id> -Methods 'PriorityFeesUseDiscountedMerchandiseSubtotal,PriorityCheckoutRejectsStaleFeeAndKeepsAcceptedWindowAfterCapture,PriorityCancellationUsesAcceptedTierAndRetainsSellerWaiver,PaidDeliveryReconcilesFromCartThroughInvoiceAfterSettingsChange,FieldbookLineCoupon,FieldbookLineCancellation'`. All 14 passed on disposable data in 37 seconds, 83.511 seconds including PostgreSQL setup and teardown. Scoped `node node_modules/typescript/bin/tsc --noEmit --incremental false` checks passed for the storefront in 30.868 seconds and Admin in 23.079 seconds. Dashboard JavaScript syntax and Git whitespace checks passed. No browser checks.

23 December 2026 UTC. [Phase 9 coordinated retry](PRODUCTION_READINESS.md) at `039b68b7eb655e7ebe266f802ce8c627da658165`. The authorized two SKU changes passed post-commit verification. No conflicts remain. All three QA apps were activated at this revision and verified at 07:06 UTC, with no schema change. QA fingerprints, order O0001 and tester restrictions are intact. The production upload was withheld because tester acceptance remains pending. No production migration or application deployment. Preserve all prepared packages. A technical installation also needs an enforced public ordering restriction and notification controls.

Phase 9 deployed QA storefront and Admin `53e49bdc9d7ba866779ddaf0ed6927a8605b41ad`. API remains `b016f5acbf7c44d1408f7190c458edfd00db0c11`. The QA-only HTTP/2 correction is unchanged. No production change or migration. See [customer and owner evidence](QA_AUTOMATION_PROGRESS.md), [50-minute rehearsal](QA_OWNER_REHEARSAL.md) and [production decision and proposed manifest](PRODUCTION_READINESS.md). Hosted retest passed 24/24. The fieldbook has 378 full original and 44 supplementary passes, plus 134 successful partial checks. Keep production on hold.

Phase 8 deployed only QA API and storefront at `b016f5acbf7c44d1408f7190c458edfd00db0c11`. Admin remains on Phase 7. No migration or production change. The [shopping acceptance checkpoint](QA_AUTOMATION_PROGRESS.md) records the rollout, exact focused commands, retests and preserved evidence. 421 current full passes including 44 supplementary cases. Human shopping review and accounting gates remain open.

Phase 7 deployed QA API, Admin and storefront at `9a93ebdb9ad9475960c6a6077914967cf10527fa` with 20261222192311_PhaseSix. Production unchanged. See the [deployment and evidence checkpoint](QA_AUTOMATION_PROGRESS.md), [V1 decisions](V1_BUSINESS_DECISIONS.md) and [two-person rehearsal](QA_OWNER_REHEARSAL.md). All four requested defects verified on QA. Keep live item refunds blocked pending accountant approval. Retain backups and previous application releases. Human sign-off remains open.

Read this page before starting a task. Use the linked source or runbook for details relevant to the work. Update this page when a release, decision or blocker changes.

## Architecture and environments

- The ASP.NET Core API uses Identity, JWT, EF Core and PostgreSQL. The Next.js admin handles operator and wholesale workflows. The separate Next.js storefront handles FreshMooz customers. Local development uses disposable PostgreSQL for relational or concurrency checks. See [architecture](CURRENT_ARCHITECTURE.md) and [deployment](DEPLOYMENT.md).
- Production uses systemd and Nginx on DigitalOcean. The production API environment, database, product media and backups stay on the host. The operator controls production access. See [deployment automation](DEPLOYMENT.md#operator-automation).

## Phase 4.5 hosted catalogue and incremental acceptance

QA storefront only at `99fe5822b6699f51d6b319cdfb7df628d7fcdc3d`. Admin and API unchanged. Production health and PIDs unchanged. Protected QA data fingerprint, existing sample stock, settings, financial history and O0001 matched before and after. The QA storefront backup and media archive were verified before seeding. No order, payment or notification was initiated.

[Impact and open findings](QA_AUTOMATION_PLAN.md) and [operator notes](../tests/acceptance/fieldbook/README.md). Fixture `fm45-v1` added six public categories plus empty and inactive edge categories, 24 families, 49 live variants and one archived variant. 43 WebPs from 18 distinct source photos across 21 groups. Current dashboard shows 147 passes and three failures for one QA thumbnail issue. Hosted current passes rose from 26 to 54 including two authenticated cases. Retained the 610 originals, 39 supplementary checks, 150 implementations and 37 journey pages. The last full run remains 149/150. Stop for customer experience review.

Focused validation record

- `node tests/acceptance/fieldbook/pilot-runner.cjs case QA-06-017` passed in 33.947 s. WSL `bash scripts/commerce-stpl-prepare.sh /home/gagan/freshmooz-cart.jZ8kLeV1 qa 99fe5822b6699f51d6b319cdfb7df628d7fcdc3d /mnt/d/SmartSofto/Commerce/code/.artifacts/node-v24.24.0-linux-x64.tar.xz` passed in 95.343 s after correcting checkout and line endings. Includes `node --test src/lib/*.test.cjs` and `npm run build`. Rechecked permissions-only repack and QA-only operator health.
- `node --test tests/acceptance/fieldbook/catalogue-seed.test.cjs` passed after correcting nullable group handling and initial list snapshot (final TAP 1.278 s). `.artifacts/readiness-audits/node-v24.24.0-win-x64/node.exe --use-system-ca tests/acceptance/fieldbook/catalogue-seed.cjs preview` then the same entry with `apply` including validation. Zero remaining operations and zero inventory differences. Default Node trust failed, so verification used the system trust store and Chrome.
- Dashboard Run Affected Tests completed 39/39 in 229.615 s with 34 passes and five failures. Corrected the hosted card ID and menu synchronization. Two focused retests passed in 15.139 s. Three thumbnail failures remain. No account screenshots. Anonymous captures are private under `.artifacts/fieldbook/phase45`. The first mobile capture stalled decoding hidden images. Bounded visible-image capture succeeded.
- `node --test tests/acceptance/fieldbook/status.test.cjs tests/acceptance/fieldbook/journey.test.cjs tests/acceptance/fieldbook/dashboard.test.cjs` passed 4/4 (TAP 4.202 s). Verified cumulative and incremental totals after restart and original failure evidence. QA Admin initially returned 403 when navigating from another host in the same browser context. Direct requests and a fresh browser login page returned 200. QA web and ready endpoint returned 200. No access controls changed.

## Customer Journey automation milestone

The [fieldbook](../tests/acceptance/fieldbook/README.md) retains 610 originals and 26 modules. Its 37 journey steps share 111 registered originals and 39 supplementary cases. See the [scope, gaps and P2 finding](QA_AUTOMATION_PLAN.md). No hosted deployment, data seeding or application changes. Hosted storefront revision remained `7adb7c6b853ef6d24a902a1e1b5ba50e93ecfaef`. Local storefront source was `2391d5dcec14da7df3b75cb9eeff99694e029742`.

The original `node tests/acceptance/fieldbook/pilot-runner.cjs regression` passed 50/50 in 315.838 s. With the same CLI prefix, `page 1` through `page 9` took 49.211, 85.602, 70.394, 188.952, 151.069, 236.630, 53.998, 113.563 and 168.271 s respectively. The last stopped unexpectedly at 28/34. The cause was unconfirmed. Added bounded retries for transient Windows report sharing errors. Corrected readiness, collapsed disclosure checks, mobile menu selection, fixture outage and search expectations. Dashboard module stop took 2.859 s, single-case run 6.258 s and two product retests 44.681 s (both passed). CLI `failed` took 47.622 s (3/4 passed), `case FM-JY-033` passed in 46.486 s.

Dashboard **Run Full Regression (150)** completed uninterrupted in 826.053 s with 149 passed, QA-06-017 failed, no blocked cases and no retries. Latest individual results agree. The 26 anonymous hosted checks passed. The remaining 124 used the local storefront with mocked services or local Identity integration. Separate private QA sign-in survived reload and the order list API returned 200. Displayed orders, saved addresses and logout were not conclusively verified. No authenticated case counted. Post-run profile and staff mapping refinements preserved all IDs and execution order. `node --test tests/acceptance/fieldbook/status.test.cjs tests/acceptance/fieldbook/journey.test.cjs tests/acceptance/fieldbook/dashboard.test.cjs` passed 4/4 in 4.051 s. Dashboard evidence and review persistence passed after correcting the encoding of the local classification note.

Human review remains open. Prioritize cart stability, mobile usability, hosted merchandising and approved product disclosures. The next automation area is registration and sign-in. Do not infer release approval from automated passes.

## QA fieldbook and navigation milestone

The QA storefront moved from `1eb230a83525dea79f3cf4f0c5cf2da7a7f29ec5` to `7adb7c6b853ef6d24a902a1e1b5ba50e93ecfaef`. The QA archive SHA-256 after the runtime permissions repack was `a1765a62b39d1548c21217899e7ae5315f3dd9cb1987fd9b48f908e8dacd87da`. The existing storefront operator verified the previous application and backup before activation. Retain the previous release and the QA rollback directory. All six health endpoints returned HTTP 200. QA API and Admin and all three production process IDs stayed unchanged. Production remains on the separate hotfix branch.

The [fieldbook guide](../tests/acceptance/fieldbook/README.md) covers the launcher, three result views and 50-case scope. The original 610 definitions and manual backup keys are preserved. The [audit](QA_AUTOMATION_PLAN.md) describes the pre-implementation baseline. The runner now covers 15 navigation, 22 account and 13 address cases. Hosted evidence covers 14 anonymous navigation cases. Another 36 run with disposable fixtures. Manual decisions, business approvals, provider checks and authenticated hosted acceptance remain separate.

Validation used `node --test src/lib/*.test.cjs` (17 passed, 1.540 s), `node_modules/.bin/tsc --noEmit` and `npm run build` in an isolated Ubuntu storefront. The production build succeeded. The trailing log display initially failed on a CR character and the build ID and log were checked separately. The published QA candidate was prepared with `scripts/commerce-stpl-prepare.sh` and activated with the existing storefront-only operator. The local dashboard checks used `node --test tests/acceptance/fieldbook/dashboard.test.cjs tests/acceptance/fieldbook/status.test.cjs` (3 passed, 7.219 s). The isolated account tests use the pinned SDK and fake sender. Initial SQLite unique-constraint translation and Next.js hydration issues were corrected in test infrastructure. The standalone module runs passed all 22 account checks in 283.462 s and all 13 profile checks in 150.363 s.

Dashboard **Run Full Regression (50)** completed in 383.928 s with 49 passes and one automation failure. The Quality check could start before product navigation or mobile hydration finished. **Run Selected Module (15)** completed in 137.086 s with 14 passes and one failed refresh assertion due to a missing expected HTTP status list. The runner now expects 200 by default and still honors explicit lists. **Retest Failed Cases (1)** passed in 53.407 s. All three viewport sizes passed the original geometry checks. Desktop direct URL, refresh and both history directions also passed. The four tightened account reload, invalid phone and address selection assertions passed separately in disposable browser contexts. Latest aggregate is 50 passed, 0 failed, 0 blocked and 0 skipped. Keep the individual runs and investigation notes private. Remaining full automation target is 461 cases. Next review should address the deferred identity and checkout fixtures before expanding catalogue coverage.

## Last verified production revisions

| Application | Commit |
| --- | --- |
| API | `bea15b529ccb6ece721c3f7ec1a2d530012e2c09` |
| Admin | `bea15b529ccb6ece721c3f7ec1a2d530012e2c09` |
| Storefront | `a1bcb545f4f63ff534104d5fab949d2f5f7be47f` |

The frontends run Next.js 16.5.0 on Node.js 24.23.0. Confirm production revisions before updating this table.

## Approved decisions

- Scope resources by tenant and customer ownership. Staff authorization uses the existing `Admin` role. V1 retail orders require sign-in and verified Razorpay capture. Only Admin can create manual or unpaid orders. Guest checkout and COD are out of scope.
- Resolve delivery by PIN using the discounted merchandise subtotal. Delivery charges are GST-inclusive. Paid delivery requires explicit per-zone configuration after accounting approval.
- Keep Razorpay in test mode, contact enforcement disabled and introductory promotions inactive at this checkpoint. Preserve accepted pricing, captured-payment recovery and historical invoice data.
- First name is required for new storefront registrations and last name is optional. This validation is live, and existing accounts are preserved.

## Prioritized backlog

1. **Security and accounting.** Complete the Phase 5 rollout and reconcile refunds that predate refund webhook delivery.
2. **Input and isolation follow-up.** Validate address and GST jurisdiction data, review legacy public registration, and standardize validation errors and request limits.
3. **Launch gates.** Verify delivered Brevo reset links and configure SMS before considering enforcement or introductory promotions. Release only reservations proven never submitted. Confirm the jurisdiction and approved treatment for each paid delivery zone. See [promotions validation](PROMOTIONS-VALIDATION.md) and [launch checklist](LAUNCH_CHECKLIST.md).

## Development handoff

### STPL storefront release

The operator wording was standardized on QA storefront `1eb230a83525dea79f3cf4f0c5cf2da7a7f29ec5` and then on isolated production storefront `a1bcb545f4f63ff534104d5fab949d2f5f7be47f`. Anonymous desktop and mobile checks passed for the homepage, About, Contact, footer, metadata and four policy pages. Contact retained the proprietor, GSTIN and full registered address including India. All six health endpoints returned HTTP 200, the API and Admin PIDs were unchanged, both migration histories matched their backups, and QA order O0001 was preserved. The previous production storefront `481c9c6317906903fb479412319bee21ed2b9626` is retained for rollback.

The About Us introduction was updated on QA storefront `0f12f61dd2496cc70d7f1ff80f71cf228d0b0507` and then production storefront `481c9c6317906903fb479412319bee21ed2b9626`. The production diff changes only the About paragraph. Contact source and public disclosures stayed intact. Anonymous desktop and mobile checks passed on apex HTTPS and the www redirect. All six endpoints returned HTTP 200, the four API and Admin processes retained their PIDs, migration histories matched backups, and QA order O0001 remained present. The immediately previous production storefront `030dfabe96d999c5882410b2167a3a1a06fb552b` is retained for rollback.

On 21 December 2026, QA storefront `8edde32e8a55049295d0d704afe2ad05874d015e` passed hosted acceptance before production storefront `030dfabe96d999c5882410b2167a3a1a06fb552b` was activated from the isolated hotfix branch. Both API and Admin pairs kept their existing processes and all six applications were healthy. Both migration histories matched their pre-cutover backups and QA order O0001 remained present. Anonymous desktop and mobile checks verified the approved business identity, valid HTTPS and canonical redirects from all four entry points. The dedicated www certificate passed a renewal dry run. Independent verification from India is pending. See the [STPL deployment evidence and rollback notes](STPL_STOREFRONT_HOTFIX.md).

### V1 automated QA

Hosted browser, API and read-only financial verification passed on `8023843732d67ce2eb32351ad86ef90374b7040f`. Production health and process identities stayed unchanged during acceptance. All 252 backend and 20 frontend regression cases passed on the completed runs. Finalization confirmed O0001 remains intact and all six hosted checks still pass. The isolated contact fixture passed all 23 cases on PostgreSQL and SQLite, with zero contact databases left behind. See the [V1 QA report and human acceptance checklist](FRESHMOOZ_V1_QA.md) for launch gates and hosted workflow gaps.

### Razorpay QA payment acceptance

On 21 December 2026 the operator confirmed saving the rotated secret on the existing Razorpay Test Mode webhook. A fresh fictional QA checkout used Razorpay's mock HDFC bank page and captured INR 10 in one attempt. QA logged successful provider webhook delivery over HTTPS. Browser-side payment verification recorded zero requests, and the webhook reconciled the payment to one paid order, O0001. QA recorded one matching billing invoice, one Razorpay payment receipt, INR 10 ordered and paid, and a single inventory deduction of one unit. Fixture stock moved from 20 to 19. Two concurrent controlled deliveries of the same captured payment returned HTTP 204 and left the order, invoices, payment and stock records unchanged.

Production API, Admin and Storefront were healthy at HTTP 200 before and after with PIDs 788, 773 and 776. Automatic QA refund submission stayed disabled. No real payment or refund occurred. This acceptance covers the QA Razorpay payment and duplicate-delivery paths.

The QA API, Admin and Storefront on `8023843732d67ce2eb32351ad86ef90374b7040f` returned HTTP 200 over verified HTTPS. The exact QA webhook route rejected an invalid signature with HTTP 401 and accepted an inert event signed with the configured QA secret with HTTP 204. After the operator re-saved the secret in Razorpay Test Mode, a fresh wallet payment was cancelled in the sandbox. Razorpay marked `pay_UEWGzHMfFMzFqc` failed, and QA logged HTTP 401 responses beginning at 01:43:46 UTC on 21 December 2026. An in-memory check matched the incoming `payment.failed` body to the fictional checkout and payment and confirmed that its signature did not validate with the active QA secret. The signed inert probe still returned HTTP 204. The checkout has no failed-payment reconciliation record. On 21 December 2026, the operator authorized a QA-only secret rotation. The QA API restarted and passed HTTPS readiness. An inert webhook probe returned 204 with the new secret and 401 with the previous secret. Production health and process identities remained unchanged. The new secret was prepared for private Windows handoff. The fresh checkout and delivery checks above followed the confirmed dashboard save.

A fictional customer created one ₹10 QA checkout for one QA fixture unit. The netbanking and documented test-card retries stalled during the sandbox handoff. Razorpay's Test Mode API reported no capture and ₹0 paid. PostgreSQL showed zero orders, invoices or refund intents from the exercise. Fixture stock remained 20 units. The captured-payment acceptance above used a separate fictional checkout. Production health remained HTTP 200 and the production API, Admin and Storefront PIDs stayed 788, 773 and 776. No production changes, real payments or refunds were made.

### Interrupted first QA activation recovery

The droplet journal for 13bc5fa shows the API still executing bootstrap database work at 17:09:21 UTC when the coordinator began stopping it. It had started at 17:08:59 UTC and had not opened its listener. No crash or OOM was observed. On a bounded diagnostic start, the same verified API reached HTTP 200 in 19 seconds with the existing fixtures. It was stopped after observation. The initial readiness window expired before first-time initialization could complete.

Verified the original handoff and pre-migration backup checksums, the installed API executable and DLL, and the actual 43 QA migration IDs ending at `20261219013005_AddDairyOperations` on the isolated PostgreSQL socket and port 55432. The API payload and its placeholder rollback directory survived. No QA history reset is needed. Production API, Admin and Storefront returned HTTP 200 before and after the diagnostic with PIDs 788, 773 and 776 respectively. Initial diagnostics showed 1,265 MiB available RAM, zero swap used, 34 GiB disk available and no QA OOM events. These are snapshots, not a capacity measurement for all three QA services running.

Use the checksum-bound [recovery handoff](COORDINATED_RELEASE.md#two-commands-per-target) with the actual applied migration baseline. The 150-second QA startup deadline is bounded and checks production during the wait. Existing application and webhook business behavior is preserved.

Focused validation passed `dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests -c Release --no-restore --filter 'FullyQualifiedName~RazorpayCheckoutTests'` with disposable PostgreSQL. All 69 tests passed in 1m 47s of test execution. Coverage includes bad signatures, signed unrelated provider events, out-of-order refunds and concurrent webhook recovery. Bash syntax, PowerShell AST and negative target switches passed. The local Bash recovery rehearsal passed in 5.23s and covered delayed readiness, bounded timeout, early failed-unit detection, interrupted directory moves, preserved failure evidence and repeatable QA-only webhook rendering. No real provider payment or refund was used.

### Automated first-time QA provisioning

First-time QA deploy now checks DNS and serves Let’s Encrypt HTTP-01 through a QA-only port 80 vhost. It reuses the installed Certbot binary with QA-specific account, work, certificate and renewal directories, and enables a QA-only timer after the staging renewal check. The QA applications use restricted TLS vhosts. Production HTTPS and process-identity checks still guard the Nginx reload and cutover. Secrets, credentials and fixtures are generated or entered on the host. See [the coordinated release procedure](COORDINATED_RELEASE.md).

Local verification used `nslookup -type=A <hostname> 1.1.1.1`, `dotnet build backend/SmartSofto.Commerce.Api/SmartSofto.Commerce.Api.csproj -c Release --no-restore -clp:ErrorsOnly` (27.52s, zero warnings or errors) and `dotnet publish backend/SmartSofto.Commerce.Api -c Release -r linux-x64 --self-contained true` from a fresh source copy with cached packages (36.12s). Applied the existing idempotent migration SQL to a disposable PostgreSQL 15 cluster with `psql -X -v ON_ERROR_STOP=1 --single-transaction`. Two QA startups passed readiness, customer login, QA CORS and single-row fixture checks for seller, client, product, stock and delivery PIN. The database was stopped afterward. Hostname-specific WSL2 frontend builds are recorded below and were reused.

WSL2 checks used `bash -n`, both target-specific `commerce-cutover.sh --plan` invocations, real local `nginx -t` and HTTP/TLS requests, and `systemd-analyze verify` with local fixtures. Mocked Certbot and service control exercised first issuance, dry-run, renewal registration and certificate reuse. A syntax error in the first webhook prompt edit was corrected before the final runs. Initial proxy fixtures hit a PID readiness race and a busy port. Retests waited for the local process and used distinct loopback ports. Final HTTP-01 rehearsal passed in 2.30s and TLS, allowlist, webhook routing and credential resume passed in 3.54s. The QA and production plan checks and isolated Certbot argument check passed in 3.76s. `git diff --check` passed. Live ACME issuance, staging renewal, real service activation and production health are first-install operator checks.

### Final QA hostnames

QA uses `qa.freshmooz.com`, `qa-admin.freshmooz.com` and `qa-api.smartsofto.com`. Public A lookups via `nslookup -type=A <hostname> 1.1.1.1` returned `178.128.235.178` for all three. No AAAA answer was returned. The QA CORS allowlist remains the two browser origins.

Validated with `npm run build` in isolated QA-configured WSL2 copies (Admin 41s, Storefront 42s). Both static bundles reference the finalized API hostname. The Storefront build retried once and passed. Bash syntax, PowerShell parsing, `COMMERCE_TARGET=<target> bash scripts/commerce-cutover.sh --plan <commit> api admin storefront`, generated QA environment and local Nginx TLS, virtual host conflict, tester access and webhook routing checks passed. Production health URLs are unchanged. Certificate issuance is now part of the approved hosted activation in [coordinated release](COORDINATED_RELEASE.md).

### Shared-droplet release automation — local review

The shared deployment instructions in [COORDINATED_RELEASE.md](COORDINATED_RELEASE.md) supersede the separate-host assumption in the earlier Tasks 13–15 report. The checkout started clean at `15d4b54cd8242d20429586d19619914482123eb9`. The shared-host changes are local and need review, commit and push before either release. No live inventory, production access, provisioning, service changes or deployment. No business or frontend changes. Reused the existing application regressions, build results and reviewed migration SQL.

- The operator must select a target. QA has its own systemd users, services, capped slice, private PostgreSQL instance using the installed binaries, socket, database, configuration, ports, storage and release tree. The shared reverse proxy gets a dedicated validated QA include. Production PIDs and HTTPS health are checked across QA operations. Only the approved test webhook can bypass the tester allowlist. QA email is disabled.
- PowerShell AST parsing, generated Bash command syntax for both targets, selected archive directories and dirty-tree guards passed in 1.23s for the PowerShell checks. The WSL2 syntax, plan, resource display and invalid-target checks passed in 7.75s. Both environments produced 15 planned actions each. Negative cases covered missing, unknown and mismatched targets, production reset, and initial QA mode on production. Mocked PID drift, low memory, invalid test-key input and lock inheritance checks passed in 3.21s.
- Verified generated Nginx routing on loopback with TLS, mocked upstreams and a separate non-allowlisted loopback source. All three hostnames selected the correct ports. Other clients got 403. Webhook GET was denied, POST without a signature was denied and POST with a fixture signature reached the mock only on the exact route. The disabled renderer omitted the exception. Application signature validation was unchanged. Generated units passed systemd syntax validation with local executable substitutes. Temporary private configuration used fake inputs and mocked ownership only. Combined final run 4.30s.
- Two isolated local PostgreSQL 18.3 instances tested the existing 43-migration SQL, database backup and actual restore, rollback of a deliberately failed reset and successful fresh QA reset. The second instance retained its sentinel value. Both instances were stopped. No total duration recorded for this check.
- Local setup issues included unavailable cached Nginx package version, a temporary WSL directory disappearing between invocations, absent default Nginx temp directories, and missing host executables during systemd verification. Recovered with locally extracted Ubuntu packages, temporary paths and executable stand-ins. Split the OpenSSL hostname and expiry checks after testing. Optional ShellCheck was unavailable from the configured WSL package index. Bash syntax validation passed.
- Tests ran under `wsl -d Ubuntu -u gagan --exec bash`. The local-only test drivers below are ignored evidence in `.artifacts/shared-check/`. They require the original temporary tool paths and fixtures. No privileged service activation, real keys, external webhooks or shared-server load test were attempted. Hosting acceptance, off-server QA key backup, physical server capacity and the existing production approval gates remain open.

```powershell
./scripts/commerce.ps1 -Action Plan
foreach ($target in 'qa','production') { ./scripts/commerce.ps1 -Action Prepare -App api,admin,storefront -Target $target -DryRun -Base HEAD }
git diff --check
```

```bash
for f in scripts/commerce*.sh .artifacts/shared-check/{qa,production}-check.sh; do bash -n "$f"; done
for target in qa production; do COMMERCE_TARGET="$target" bash scripts/commerce-cutover.sh --plan "$(git rev-parse HEAD)" api admin storefront; done
bash .artifacts/shared-check/qa-pg-check.sh
bash .artifacts/shared-check/qa-proxy-check.sh
bash .artifacts/shared-check/qa-plans-check.sh
bash .artifacts/shared-check/qa-guards-check.sh
```

### Tasks 13–15 coordinated release candidate

Local review only on base `bea15b529ccb6ece721c3f7ec1a2d530012e2c09`. No release SHA, remote synchronization check, signed-off acceptance, upload, infrastructure provisioning or deployment. Follow [coordinated release](COORDINATED_RELEASE.md) after approval. Reuse the same pushed commit and API archive with environment-specific Next builds. Earlier deployment revisions in this file are historical. Verify actual database and service state independently.

- Reviewed changed and untracked paths including earlier deployment edits, EF designer files and snapshot. No unrelated generated output, new credentials, private keys or conflict markers identified by the scoped path, pattern and diff checks. Reviewed matches were fixture values, configuration reads, input variables and the pinned Node digest. Build trees, logs, ephemeral test data and previews remain ignored. Avoid adding them.
- Local QA used a new loopback PostgreSQL cluster, dedicated password-authenticated role and database, temporary JWT and phone key material and fictional bootstrap records. Readiness and CORS checks passed. Invalid payment mode was rejected. No gateway credentials or external delivery were used. The disposable environment is stopped. No hosted QA server was selected. Test-mode integration, service installation and Nginx, backups, restore, cutover, live acceptance and cleanup remain operator checks.
- Migration baseline used for the release rehearsal was `20261218204513_AddInvoiceNumberSequence`. The increment includes AddCheckoutRecoveryEvents, AddRetailFinancialResolution and AddDairyOperations. If the target differs, generate from its confirmed baseline and review all intervening changes before proceeding.
- Keep automatic refunds disabled. Outstanding approvals include Task 14 financial documents, tax and adjustment treatment, payment exceptions and reconciliation, delivery GST by zone, [Task 15 owner procedures](LAUNCH_CHECKLIST.md#task-15-operating-procedure-for-approval), QA routing and hosted acceptance. SMS awaits DLT approval and separate Task 9 work. Leave enforcement and introductory promotions disabled. Audit outbox backlog and approved test mailbox before production mail enablement. Verify off-server ring recovery, determine outstanding plaintext scope, then use separately authorized [copy, verify, scrub and verify-clean](DEPLOYMENT.md#delivery-phone-encryption-cutover) on the compatible schema. Preserve historical keys and avoid any incompatible rollback.

#### Final local release validation

PowerShell in the repository with process-local Git safe.directory after the initial ownership rejection, pinned SDK 10.0.405, PostgreSQL 15 and mocked integrations. `$checks` is `.artifacts/review15/checks`. Test variables for critical writes, inventory, Razorpay, order email and promotion concurrency selected only the disposable cluster. Timings are wall time where measured.

| Check | Outcome |
| --- | --- |
| Infrastructure | 148/148, 79.03s |
| API | Initial 93/103 after incorrectly selecting a single-test PostgreSQL contact fixture for the full suite. Normal isolated run 103/103, 68.70s. Contact concurrency alone on PostgreSQL 1/1, 30.09s. This repeats one case. |
| Self-contained Linux x64 API | Release publish from a fresh local source copy with cached packages, 33.28s. ELF checked. |
| EF and PostgreSQL | No model drift. Both histories matched 43 IDs on fresh and upgrade, each idempotent script applied twice with a single outer transaction. 41.19s including generation, repeat SQL replay 4.34s. Existing billing sentinel warnings. |
| QA smoke | First API smoke reused the database port. First retry failed on PowerShell argument splatting. Corrected the harness to use a distinct port and array. Successful fresh replay, login role, fictional admin, product and seller, HTTP readiness, allowed QA and disallowed production origins, negative payment configuration test. |
| WSL2 admin | Locked offline install 31s, 3/3 tests 1s, TypeScript 8s, QA build 46s and production build 29s. |
| WSL2 storefront | Locked offline install 67s, 17/17 tests 2s, TypeScript 10s, QA build 45s and production build 28s. npm reported the existing unrs-resolver install-script notice. |
| Operator checks | PowerShell parser, Bash syntax, both plan targets and distinct output paths passed. Rejected dirty checkouts, production baseline zero, production initial-QA mode and an unknown server target. Verified QA API URL in both QA client bundles, production URL and absence of QA API URL in both production builds. No remote commands. |

```powershell
./scripts/commerce.ps1 -Action Plan
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests -c Release --no-restore --logger 'trx;LogFileName=Infrastructure.trx' --results-directory $checks
# Api.trx first run, ApiFinal.trx after unsetting FRESHMOOZ_CONTACT_TEST_PG_PORT
dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-restore --logger 'trx;LogFileName=ApiFinal.trx' --results-directory $checks
# Set FRESHMOOZ_CONTACT_TEST_PG_PORT only for this run
dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-restore --filter 'FullyQualifiedName~ConcurrentIssueAndConfirmEachHaveOnlyOneWinner' --logger 'trx;LogFileName=Contact.trx' --results-directory $checks
# From the isolated copy with $base pointing to .artifacts/review15
dotnet publish backend/SmartSofto.Commerce.Api -c Release -r linux-x64 --self-contained true -p:RestoreSources="$env:NUGET_PACKAGES" -o "$base/publish"
# From the repository using the Release API from dotnet test
$options=@('--project','backend/SmartSofto.Commerce.Infrastructure','--startup-project','backend/SmartSofto.Commerce.Api','--configuration','Release','--framework','net10.0','--no-build')
dotnet ef migrations has-pending-model-changes @options
dotnet ef migrations script --idempotent --no-transactions @options --output "$checks/full.sql"
dotnet ef migrations script 0 20261218204513_AddInvoiceNumberSequence @options --output "$checks/previous.sql"
dotnet ef migrations script 20261218204513_AddInvoiceNumberSequence --idempotent --no-transactions @options --output "$checks/upgrade.sql"
# $conn selects the disposable host, port and role. $single contains --single-transaction except for previous.sql.
& "$pg/psql.exe" @conn -X -v ON_ERROR_STOP=1 -q @single -d $db -f "$checks/$job.sql"
foreach ($target in 'qa','production') { ./scripts/commerce.ps1 -Action Prepare -App api,admin,storefront -Target $target -DryRun -Base HEAD }
git diff --check
```

In WSL2 with Node v24.24.0, isolated source copies and the same QA build variables as `commerce.ps1`. Production used the locked dependencies in a second clean source copy with those variables unset.

```bash
# Each frontend
npm ci --offline --include=dev --no-audit --no-fund
node --test src/lib/*.test.cjs
node node_modules/typescript/bin/tsc --noEmit
npm run build
# Each production-target copy
npm run build
# From repository root
for file in scripts/commerce*.sh; do bash -n "$file"; done
for target in qa production; do COMMERCE_TARGET="$target" bash scripts/commerce-cutover.sh --plan "$(git rev-parse HEAD)" api admin storefront; done
```

### Task 15 local checkpoint — dairy operations and storefront

Local changes on top of Tasks 13 and 14. No production activity. Finding IDs follow the Task 15 brief. The original Task 12 report was unavailable.

- FM-12 and FM-16. Staff use the original fulfillment stages and booking records. The misleading edit link is removed. Payment, cancellation and refund guards also apply to booking and packing eligibility. A failed delivery keeps its dispatch status with a dated staff history and a hold until documented resolution or cancellation.
- FM-13. Order-linked support actions record affected items and quantities, private decisions and refund referrals. Issuing authorized replacements uses the existing inventory transaction without another sale. Financial approval and reconciliation remain separate. Do not assume a support entry proves a refund.
- FM-14 and FM-15. Automatic restoration stops at preparation. Record prepared losses against cancelled orders without another deduction. Available-stock loss adjustments use the existing financial write guard. Physical traceability and cold-chain controls require the [owner rehearsal and sign-off](LAUNCH_CHECKLIST.md#task-15-operating-procedure-for-approval).
- FM-17. Admin daily packing totals follow the saved order date with server-local today, current pack labels and eligible Pending or Preparing orders. Check prior days for carryover. Printing excludes the order list.
- FM-18. Product groups have optional allergen content. Help and footer link to guest bulk enquiries with a ticket reference. The phone is encrypted using existing protection and key maintenance. The policy pages are review drafts. See [routing and recovery](DEPLOYMENT.md#task-15-dairy-operations) for the private inbox and approvals. Task 9 remains separate.

#### Task 15 validation log

Local .NET 10.0.405, Node 24.24.0, fictional fixtures, disposable PostgreSQL 15 and mocked integrations. Started with `./scripts/commerce.ps1 -Action Plan` using process-local Git safe.directory after an ownership error. No tracked configuration changes. Times below are observed durations where available.

| Check | Observed result |
| --- | --- |
| API Release | Initial CS0117 inaccessible lock helper at 2.53s. Reused the existing helper. Successful builds at 4.26s, 6.10s, 5.35s, 5.64s, 4.98s and final 4.75s with zero final build warnings or errors. |
| EF and PostgreSQL | Added `20261219013005_AddDairyOperations` with OrderOperations, nullable support phone ciphertext, item and quantity and product group allergens. No model drift. Fresh twice and Task 14 upgrade twice yielded the same 43 migration IDs in 33.29s including SQL generation. Existing BillingFrequency and BillingMode sentinel warnings remain. |
| Infrastructure | 147/148 in 89.10s. Corrected the obsolete post-preparation restoration expectation. Related checkout, inventory concurrency and admin rerun 104/104 in 105.33s. Additional pending-refund regression 1/1 in 16s. |
| API | Fixture compile error CS8852 at 9.19s, corrected init-only setup. 102/103 in 47.42s. Reused the guest request budget, retaining the ninth-request 429 check. Focused run at 49.57s exposed a test expecting a local phone instead of normalized +91. Corrected the assertion and checked refund referral. Passed 1/1 in 48.80s. Existing xUnit2031 promotion test warnings. |
| Admin and web | Admin 3/3 in 5.88s, TypeScript 17.04s, production build 49.18s. Web 17/17 in 2.06s, TypeScript 11.72s, production build 60.28s. |
| Browser | Local production pages at 390 and 1440 px, mock API. Admin 10.397s, web 6.457s, additional admin captures and policy pages (web extra 7.975s). Checked width, packing print isolation and guest duplicate-submit behavior. Local gallery in `.artifacts/task15/previews/index.html`. No physical device or live service acceptance. |

Backend results combine initial runs and affected reruns. Commands below record the local checks. EF generation was a one-time action. The SQL loop used only disposable test connection options. Frontend commands ran once per app from refreshed working-tree copies in `.artifacts/task13/ui/frontend` with pinned dependencies and loopback API URLs. The browser harness and TRX files are local ignored evidence.

```powershell
$checks = "$pwd/.artifacts/task15/checks"
dotnet build backend/SmartSofto.Commerce.Api -c Release --no-restore -clp:ErrorsOnly
$options=@('--project','backend/SmartSofto.Commerce.Infrastructure','--startup-project','backend/SmartSofto.Commerce.Api','--configuration','Release','--framework','net10.0','--no-build')
dotnet ef migrations add AddDairyOperations @options
# Rebuild the API before validating the generated migration.
dotnet ef migrations has-pending-model-changes @options
dotnet ef migrations script --idempotent @options --output "$checks/full.sql"
dotnet ef migrations script 0 20261219010743_AddRetailFinancialResolution @options --output "$checks/previous.sql"
dotnet ef migrations script 20261219010743_AddRetailFinancialResolution --idempotent @options --output "$checks/upgrade.sql"
foreach ($db in 'full_migration_chain','upgrade') {
  $jobs=if($db -eq 'upgrade'){@('previous','upgrade','upgrade')}else{@('full','full')}
  foreach ($job in $jobs) {
    & "$pg/psql.exe" @pgOptions -X -v ON_ERROR_STOP=1 -q -d $db -f "$checks/$job.sql"
    if ($LASTEXITCODE) { throw "SQL $job" }
  }
}
foreach ($suite in 'Infrastructure','Api') {
  dotnet test backend/SmartSofto.Commerce.$suite.Tests -c Release --no-restore --logger "trx;LogFileName=$suite.trx" --results-directory $checks
}
dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-restore --logger 'trx;LogFileName=Api2.trx' --results-directory $checks
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests --filter 'FullyQualifiedName~RazorpayCheckoutTests|FullyQualifiedName~InventoryConcurrency|FullyQualifiedName~AdminService' -c Release --no-restore --logger 'trx;LogFileName=Infrastructure2.trx' --results-directory $checks
foreach ($name in 'Api3','Api4') {
  dotnet test backend/SmartSofto.Commerce.Api.Tests --filter 'FullyQualifiedName~CriticalWriteEndpointTests' -c Release --no-restore --logger "trx;LogFileName=$name.trx" --results-directory $checks
}
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests --filter 'FullyQualifiedName~RefundsReconcileOnceOutOfOrder' -c Release --no-restore --logger 'trx;LogFileName=Infrastructure3.trx' --results-directory $checks
# From each staged application
node --test src/lib/*.test.cjs
./node_modules/.bin/tsc.cmd --noEmit
npm.cmd run build
# From repository root
node .artifacts/task15/preview.cjs admin
node .artifacts/task15/preview.cjs web
node .artifacts/task15/preview.cjs admin extra
node .artifacts/task15/preview.cjs web extra
```

Fictional register desk check. Initial PowerShell hashtables failed property measurement. Using objects, TEST-A traced to both orders with four remaining after one loss, three delivered and two returned on hold. TEST-B traced to the first order with five remaining after one replacement. Reverse lookup found both lots. This exercises the register arithmetic only.

```powershell
$lots = @([pscustomobject]@{Lot='TEST-A';Received=10;Loss=1},[pscustomobject]@{Lot='TEST-B';Received=6;Loss=0})
$allocations=@([pscustomobject]@{Lot='TEST-A';Order='TEST-1';Purpose='delivered';Qty=3},[pscustomobject]@{Lot='TEST-A';Order='TEST-2';Purpose='returned-held';Qty=2},[pscustomobject]@{Lot='TEST-B';Order='TEST-1';Purpose='replacement';Qty=1})
foreach($lot in $lots){
  $rows=$allocations | Where-Object Lot -eq $lot.Lot
  $remaining=$lot.Received-$lot.Loss-($rows|Measure-Object Qty -Sum).Sum
  $refs=($rows.Order -join ',')
  if(($lot.Lot -eq 'TEST-A' -and ($refs -ne 'TEST-1,TEST-2' -or $remaining -ne 4)) -or ($lot.Lot -eq 'TEST-B' -and ($refs -ne 'TEST-1' -or $remaining -ne 5))){throw 'trace mismatch'}
  Write-Output "$($lot.Lot) -> $refs remaining $remaining"
}
if((($allocations|Where-Object Order -eq TEST-1).Lot -join ',') -ne 'TEST-A,TEST-B'){throw 'reverse mismatch'}
Write-Output 'Reverse trace passed'
```

### Task 14 local checkpoint — retail financial resolution

- FM-19 and FM-11. Original invoice selection now excludes payment allocations and historical receipt rows. An authenticated owner can download individual receipts. New retail PDF data uses the issued seller and buyer details and stored charges. Later payments, commercial adjustments and returns appear separately. Existing documents were not renumbered, rewritten or backfilled. A historical profile or archived original is still needed when no snapshot exists.
- FM-04. A staff member can confirm a return against each allocated manual receipt during approved cancellation. Verify actual return, method, date, unique reference or voucher and reason. Finish cancellation separately once the full paid amount is resolved. Applied credit, unpaid debt and physical stock follow their existing rules. Unsupported evidence, including pooled advances and consolidated allocations, remains with staff for reconciliation.
- Task 13 orderless dependency. Admin payment exceptions supports one financial-resolution request per held capture, capped at the verified remaining amount. Fulfillment stays blocked. Actual money movement requires a separately authorized external operation. Pending or inconsistent evidence stays open. Rechecks and verified webhooks update the journal and a fully processed refund resolves the case without business documents or stock movements.
- FM-03 and FM-20. The admin consolidated invoice presentation uses the same allocations as the PDF and settlement updates, including payments before consolidation. Client balances, credits, advances, manual payments and invoice series have regression coverage. These corrections cover identified shared behavior only. The original Task 12 report was unavailable in this checkout, so broader closure by finding ID is unverified.
- FM-06 and FM-21 remain owner and accountant gates. Retain the original invoice, label commercial adjustments separately, and approve the document classification and the linked external register before use. See [rollout and recovery](DEPLOYMENT.md#task-14-retail-financial-resolution) and [routes](ROUTES.md). No statutory workflow, automatic refund submission, SMS or campaign activation was enabled.
- Local synthetic previews are in `.artifacts/task14/previews/` as `admin-preview.html`, `customer-preview.html`, `fictional-order-invoice.pdf` and `fictional-payment-receipt.pdf`. HTML previews render the actual components with fixture state and compiled CSS. They are static and do not exercise browser actions.

#### Task 14 validation record

The API used Release configuration and mocked external services. PostgreSQL 15 ran on disposable loopback clusters with isolated test databases. Both frontend applications used the verified Node 24.24.0 dependency stage under `.artifacts/task13/ui/frontend`, copied working-tree sources and loopback API URLs. No release packaging or production access.

| Check | Observed result |
| --- | --- |
| API build | Passed with zero errors and warnings in 18.91, 12.26, 4.50 and 4.10 s |
| EF model and migration replay | No pending changes. Both fresh and upgraded disposable databases matched all 42 migration IDs after two applications of each idempotent script, 23.15 s combined. Initial PowerShell argument expansion failed before replay. Existing client billing mode and frequency sentinel warnings remain. |
| Infrastructure and API | 147/147 in 77.30 s and 103/103 in 41.15 s. Separate contact race 1/1 in 5 s test duration. Existing promotion test analyzer warnings remain. |
| Invoice, settlement, recovery, cancellation and email reruns | 126/126 infrastructure in 78.12 s and 25/25 API in 36.43 s |
| Final refund and concurrency reruns | 82/82 infrastructure in 103.78 s and 1/1 API in 36.27 s |
| Node tests, admin and web | 2/2 and 15/15 in 1.58 and 2.35 s, final 2.34 and 3.18 s |
| TypeScript, admin and web | Admin passed in 4.67 s. Web initially failed TS1381 in 3.60 s and passed in 4.13 s after removing an extra brace. Final passes in 11.34 and 9.33 s. |
| Next production builds, admin and web | Passed in 38.42 and 35.83 s, final 59.99 and 47.78 s |

Commands below use PowerShell. `$checks` points to `.artifacts/task14/checks`. The EF migration generation was a one-time step. The PDF fixture used `FRESHMOOZ_INVOICE_PREVIEW_DIR` pointing to `.artifacts/task14/previews` on the invoice rerun. For the SQL checks, `$pgOptions` selected the disposable host, port and test user. The upgraded database first received `previous.sql`.

```powershell
./scripts/commerce.ps1 -Action Plan
dotnet build backend/SmartSofto.Commerce.Api -c Release --no-restore -clp:ErrorsOnly
$options = @('--project','backend/SmartSofto.Commerce.Infrastructure','--startup-project','backend/SmartSofto.Commerce.Api','--configuration','Release','--framework','net10.0','--no-build')
dotnet ef migrations add AddRetailFinancialResolution @options
dotnet ef migrations has-pending-model-changes @options
dotnet ef migrations script --idempotent @options --output "$checks/full.sql"
dotnet ef migrations script 0 20261219002726_AddCheckoutRecoveryEvents @options --output "$checks/previous.sql"
dotnet ef migrations script 20261219002726_AddCheckoutRecoveryEvents --idempotent @options --output "$checks/upgrade.sql"
# $db = full_migration_chain with $job = full twice, or upgrade with previous, upgrade, upgrade
& "$pg/psql.exe" @pgOptions -X -v ON_ERROR_STOP=1 -q -d $db -f "$checks/$job.sql"
foreach ($suite in 'Infrastructure','Api') {
  dotnet test backend/SmartSofto.Commerce.$suite.Tests -c Release --no-restore --logger "trx;LogFileName=$suite.trx" --results-directory $checks
}
dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-build --no-restore --filter 'FullyQualifiedName~ConcurrentIssueAndConfirmEachHaveOnlyOneWinner' --logger 'trx;LogFileName=Contact.trx' --results-directory $checks
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests --filter 'FullyQualifiedName~Invoice|FullyQualifiedName~RazorpayCheckoutTests|FullyQualifiedName~InventoryConcurrency|FullyQualifiedName~AdminService|FullyQualifiedName~OrderItemGst' -c Release --no-restore --logger 'trx;LogFileName=Infrastructure2.trx' --results-directory $checks
dotnet test backend/SmartSofto.Commerce.Api.Tests --filter 'FullyQualifiedName~CriticalWriteEndpointTests|FullyQualifiedName~Email' -c Release --no-restore --logger 'trx;LogFileName=Api2.trx' --results-directory $checks
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests --filter 'FullyQualifiedName~RazorpayCheckoutTests|FullyQualifiedName~InventoryConcurrency' -c Release --no-restore --logger 'trx;LogFileName=Infrastructure3.trx' --results-directory $checks
dotnet test backend/SmartSofto.Commerce.Api.Tests --filter 'FullyQualifiedName~CriticalWriteEndpointTests|FullyQualifiedName~Razorpay' -c Release --no-restore --logger 'trx;LogFileName=Api3.trx' --results-directory $checks
# In each staged application
node --test src/lib/*.test.cjs
./node_modules/.bin/tsc.cmd --noEmit
npm.cmd run build
```

### Task 13 local checkpoint — complete for review

- Signed-in customers can recover persisted attempts from My Orders. Admin → Orders → Payment exceptions supports recheck, retry, financial review and history. A financial review holds fulfillment, including later webhooks. Keep orderless captures visible until a verified outcome. Task 14 adds the staff refund request and reconciliation workflow. Keep automatic submission disabled.
- New retail orders use the encrypted delivery phone and accepted shipping address for billing. The tenant's active PINs must be verified Gurugram PINs in Haryana (06). Validate the seller's GST profile before acceptance. Existing captures retain their accepted snapshots. No inventory reservation was added. See [promotion eligibility and safe release](PROMOTIONS-VALIDATION.md).
- Checkout uses the same server payment recovery and welcome eligibility as My Orders and cart respectively. Keep SMS verification, introductory campaigns and automatic refund submission disabled pending separate approvals.
- Apply `20261219002726_AddCheckoutRecoveryEvents` before the API. It adds an indexed audit table referencing Razorpay checkouts with restricted deletion. Preserve the table, backups and encryption keys. A downgrade drops audit history. Older API versions ignore holds and permit direct customer orders, so pause writers and reconcile unresolved attempts before considering rollback. Prefer a forward fix.
- Local previews with synthetic data are in `.artifacts/task13/ui/{customer,admin}-preview.html`. Production acceptance still requires approved payment-mode testing, including a lost callback, verified late capture, browser change and stock failure.

#### Task 13 completion checks

- FM-01 and FM-07. Checkout and My Orders use the same authenticated recovery workflow. New payment is unavailable while the prior-payment lookup is incomplete, unsuccessful or returns unresolved attempts. A resume requires a fresh provider check of the original checkout, currency and amount. Optional per-user session data associates a cart with its receipt. Confirmation still requires a server order.
- FM-02, FM-05 and FM-09. The separate retail billing form was removed. The shipping snapshot supplies retail billing. Saved and one-order delivery mobiles remain separate from verification. Existing wholesale billing and historical invoice data are unchanged.
- FM-08. Only an unsent reservation can be released. Gateway-linked attempts stay recoverable until reconciled.
- FM-10. The cart and checkout show eligible welcome offers using server quotes. Applying an offer requotes the order before payment. Task 9 and explicit campaign activation remain production prerequisites.

The approved checkout follow-up changed the storefront only. No additional migration. The existing API and admin build results below still apply. The final storefront pass used the isolated web stage in `.artifacts/task13/ui/frontend/freshmooz-web` with loopback API URLs.

| Command | Result |
| --- | --- |
| `node --test src/lib/*.test.cjs` | 14/14 passed in 1.89 s |
| `./node_modules/.bin/tsc.cmd --noEmit` | Passed in 4.37 s |
| `./node_modules/.bin/eslint.cmd src/app/checkout/page.tsx src/components/PaymentRecovery.tsx src/components/StorefrontCoupon.tsx src/lib/payment-recovery.ts src/lib/checkout.test.cjs` | Clean in 10.91 s after resolving four initial effect warnings |
| `npm.cmd run build` | Passed in 35.11 s |
| `node .artifacts/task13/ui/checkout-browser.cjs` from the repository root | Local headless Chrome, simulated gateway and API, passed in 8.78 s at 390 and 1440 px. The initial Windows pipe and startup detection failed. The loopback harness also needed a browser shutdown correction. |

Browser coverage includes saved and manual addresses, offer application, a double submit, callback verification, payment-window dismissal, an offline recovery lookup, blocked repeat payment, recovery without session storage and an order completed by webhook. Screenshots are in `.artifacts/task13/ui/checkout-{390,1440}.png` and `recovery-{390,1440}.png`. A different device's cart is left alone when no matching receipt is available.

Focused regressions used a new disposable PostgreSQL cluster and mocked gateway. The infrastructure run passed 28/28 in 24 s and the API run passed 1/1 in 17 s.

```powershell
dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests -c Release --no-build --no-restore --filter 'FullyQualifiedName~AnotherDeviceChecks|FullyQualifiedName~ManipulatedTotal|FullyQualifiedName~PreGatewayInterruption|FullyQualifiedName~FinancialReviewHolds|FullyQualifiedName~ConcurrentStaffRetries|FullyQualifiedName~SavedDeliveryPhoneOverride|FullyQualifiedName~StorefrontPromotionsTests|FullyQualifiedName~CouponAmountReconciles|FullyQualifiedName~RejectsGatewayMismatches|FullyQualifiedName~RejectsForgedSignatures|FullyQualifiedName~AuthorizationFailureAndFailedPayment|FullyQualifiedName~InvalidRetailContact|FullyQualifiedName~CartAndCheckoutUse|FullyQualifiedName~ContactVerificationDoesNotInterrupt|FullyQualifiedName~CapturedPaymentSurvives'
dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-build --no-restore --filter 'FullyQualifiedName~CriticalWritesAreAuthorizedAndPaymentsReconcile'
```

#### Earlier Task 13 validation record

Isolated .NET 10.0.405 and Node 24.24.0, mocked gateway, disposable loopback PostgreSQL 15. No live services. Backend results used `$checks` under `.artifacts/task13/checks`. Commands below ran separately in the applicable project or workspace.

| Command | Observed result |
| --- | --- |
| `dotnet build backend/SmartSofto.Commerce.Api -c Release --no-restore -clp:ErrorsOnly` | Passed, final 4.08 s, zero warnings |
| `dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests -c Release --no-restore --logger "trx;LogFileName=Infrastructure.trx" --results-directory $checks` | 145/145, 83.21 s wall |
| `dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-restore --logger "trx;LogFileName=Api.trx" --results-directory $checks` | 103/103, 58.25 s wall |
| `dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~ConcurrentIssueAndConfirmEachHaveOnlyOneWinner --logger "trx;LogFileName=Contact.trx" --results-directory $checks` | Separate PostgreSQL run 1/1, 7 s |
| `node --test src/lib/*.test.cjs` | Admin 2/2 in 2.44 s, web 11/11 in 3.25 s |
| `./node_modules/.bin/tsc.cmd --noEmit` | Admin 9.68 s, web 5.82 s, passed |
| `npm.cmd run build` | Admin 85.78 s, web 55.01 s, passed with loopback API URLs |

After aligning retail seller aliases in quotes and checkout, 14/14 passed in 7 s with `dotnet test backend/SmartSofto.Commerce.Infrastructure.Tests -c Release --no-restore --filter 'FullyQualifiedName~PaidDeliveryReconciles|FullyQualifiedName~CartAndCheckoutUse|FullyQualifiedName~InvalidRetailContactOrArea|FullyQualifiedName~AnotherDeviceChecks|FullyQualifiedName~WelcomeRequiresVerification' --logger 'trx;LogFileName=RetailQuote.trx' --results-directory "$taskStage/checks"`.

EF used `--project backend/SmartSofto.Commerce.Infrastructure --startup-project backend/SmartSofto.Commerce.Api --configuration Release --framework net10.0 --no-build` with `dotnet ef migrations add AddCheckoutRecoveryEvents`, `dotnet ef migrations has-pending-model-changes`, `dotnet ef migrations script --idempotent` and `dotnet ef migrations script 20261218204513_AddInvoiceNumberSequence --idempotent`. No pending model changes. Fresh and prior-schema databases both matched 41 migration IDs after applying scripts twice (18.09 s validation).

Initial API and infrastructure runs passed 92/103 and 140/143. Corrections isolated the contact fixture, aligned staff order expectations, refreshed simulated webhook contexts and counted the new encrypted phone nonce. PostgreSQL startup used pg_ctl after direct startup failed. Two xUnit2031 test warnings and existing EF billing sentinel warnings remain.

### FreshMooz security and release readiness

- Task 11 hardens customer-session revocation, recovery links, authentication throttling, API response controls and readiness. It patches compatible NuGet/npm dependencies and updates the approved frontend Node runtime. Existing payment, contact verification, support and phone-encryption workflows retain their approval gates.
- Task 11A targets .NET 10 LTS across all backend and test projects. The local self-contained Linux artifact uses .NET and ASP.NET Core 10.0.16. The prior .NET 9 release remains unsupported. Task 11A needs no new migration. Commit-based release preparation, Linux host acceptance and the existing approval gates are still required. See the [readiness review](PRODUCTION_READINESS.md) and [.NET 10 host requirements](DEPLOYMENT.md#net-10-api-build-and-host-requirements).
- Task 11B validates Ubuntu WSL2 with .NET SDK 10.0.405, Node 24.24.0, npm 11.21.3, Next.js 16.5.2 and disposable PostgreSQL 18.3. API readiness, admin sign-in page and the storefront homepage returned HTTP 200. All ten frontend tests passed. The recorded API revision implies ten pending migrations. Confirm the production database history in the root console before applying SQL. Use the [coordinated release commands](COORDINATED_RELEASE.md).

### FreshMooz order fulfillment

- Paid Pending orders display as Confirmed. Staff explicitly accept, dispatch after handover, and mark delivered after delivery confirmation. Migration `20261218025007_AddOrderFulfillment` adds optional delivery booking fields and an audit table. Existing order and payment statuses are preserved.
- Customer cancellation is automatic only for a known, unbooked Pending order with an eligible payment state. Booked, Preparing, and historical orders go to staff review. Staff must confirm fulfillment stopped for a booked or advanced order. Delivered orders retain their history. Stock handed to a driver requires inspection and a separate inventory adjustment.
- Migration `20261218034542_AddOrderCancellation` adds the order provenance flag and a cancellation history table with one active request per order. Approved paid cancellations stay on hold until financial reconciliation confirms the full refund.
- Task 3 adds `20261218041857_AddRazorpayRefundIntents`. New eligible approvals queue a full remaining Razorpay refund. Staff can submit full or partial refunds from order details. The worker reconciles prior refunds and finishes eligible cancellations after verified full refunds. Existing approvals retain their manual workflow until staff request reconciliation or a new refund. Outbound submission defaults off. See [refund automation cutover](DEPLOYMENT.md#razorpay-refund-automation-cutover).

### FreshMooz delivery phones

- Task 4 reuses the saved address phone, the accepted Razorpay shipping snapshot and the order shipping phone. A checkout override applies to that order, and customers update the saved number by editing the address. Existing records require no schema change or backfill.
- Task 5 adds `20261218180359_ProtectDeliveryPhones`, versioned AES-256-GCM storage, and operator-authorized copy, verification, cleanup and rotation. Tasks 4 and 5 require a coordinated cutover with provisioned keys, verified backups and review of rollback compatibility. See [delivery phone cutover](DEPLOYMENT.md#delivery-phone-encryption-cutover).

### FreshMooz customer transactional email

- Registration initiates the existing email OTP and opens account verification. Welcome, paid Razorpay confirmation, invoice availability, delivery, cancellation and reconciled refund emails use the PostgreSQL outbox and existing Brevo SMTP sender.
- The API requires the two CustomerEmails migrations. The worker is opt-in and order or invoice email requires current account ownership and a verified email address. Keep the outbox during rollback and reconcile ambiguous SMTP submissions against Brevo before retrying. See the [transactional email rollout](DEPLOYMENT.md#customer-transactional-email).
- Task 6 restyles verification, welcome, password reset, order confirmation, invoice availability, delivered, cancelled and processed refund emails using shared HTML and plain-text rendering. Order totals and invoice attachments continue to use accepted records.
- Task 7 adds dispatched, cancellation requested, cancellation declined, cancellation approved with a refund outstanding, provider-confirmed refund processing, and actionable provider-confirmed refund failure. These use the existing outbox and commit with the fulfillment, cancellation, or refund journal update. Pending messages made obsolete by newer authoritative state are suppressed. Existing integer values are preserved and there is no backfill or schema migration.
- Before rollout, review the fictional previews and confirm FreshMooz SMTP sender display name, SPF, DKIM, DMARC alignment, any required seller disclosures, and link behavior with real mailbox acceptance in Gmail, Outlook and Apple Mail.

### FreshMooz support and grievances

- Task 8 adds the Help Centre at `/contact`, customer support history at `/account-support`, and an admin support queue at `/support`. Customers can report issues from an order, reply, and reopen resolved tickets. Staff can reply, request information, resolve, close, reopen, assign, or write private notes. Guest enquiries accept general and account topics and return a reference for manual follow-up.
- Apply `20261218190122_AddCustomerSupport` before activating the API. Ticket and audit records are separate from orders and financial workflows. Five branded notifications use the existing outbox. Review approved contact disclosures, queue and mailbox coverage, retention, and the January 2027 grievance obligations before launch. See [support rollout](DEPLOYMENT.md#freshmooz-support-and-grievances).

### FreshMooz support and grievances

- Task 8 adds the Help Centre at `/contact`, customer support history at `/account-support`, and an admin support queue at `/support`. Customers can report issues from an order, reply, and reopen resolved tickets. Staff can reply, request information, resolve, close, reopen, assign, or write private notes. Guest enquiries accept general and account topics and return a reference for manual follow-up.
- Apply `20261218190122_AddCustomerSupport` before activating the API. Ticket and audit records are separate from orders and financial workflows. Five branded notifications use the existing outbox. Review approved contact disclosures, queue and mailbox coverage, retention, and the January 2027 grievance obligations before launch. See [support rollout](DEPLOYMENT.md#freshmooz-support-and-grievances).

### FreshMooz GST, invoices and financial integrity

- Task 10 uses one PostgreSQL sequence for order invoices, payment receipts and consolidated invoices. It starts beyond the greatest valid historical `INV` suffix. Existing document numbers, balances and financial snapshots are retained.
- Net order collections now measure recorded order receipts less reconciled refunds linked to those receipts. Cancelled orders show no balance due. Refund and adjustment conflicts require staff reconciliation. See the [financial integrity review and rollout](DEPLOYMENT.md#freshmooz-financial-integrity-review).

### FreshMooz storefront fixes

- Cart and checkout use the server quote for delivery and minimum order eligibility. Amounts and thresholds come from the delivery zone. Cart and checkout report GST already included in merchandise totals using the existing order snapshot calculation.
- Local delivery GST implementation requires migration `20261217075855_AddDeliveryGstSettings` before the API update. It adds three nullable columns on DeliveryZones. Existing zones start with paid delivery disabled. Update admin and storefront before enabling any paid zone.
- In Admin → Delivery Settings select the approved treatment per zone. Proportional allocation uses discounted values grouped by GST rate, including exempt merchandise, with largest-remainder paise rounding and ascending rate for ties. Separate service requires an explicit percentage (including zero when applicable) and six-digit SAC starting with 99. Save the zones. Select Paid delivery disabled to stop new paid checkouts.
- Accepted checkout and order JSON preserve delivery tax lines. Invoice PDFs and consolidated billing use those snapshots. Refunds reconcile against gross captured paise including delivery. Partial refunds do not imply which goods or charges were returned. Preserve original GST invoices and handle any required credit notes separately. Keep a delivery-aware API available for recovery after accepting paid orders.
- The release review added a check for unpaid Razorpay retries when the delivery tax breakdown changes at the same gross price. Captured payment recovery keeps the original tax. If a customer already opened the payment window, reconcile the original attempt before asking them to start again. See the [delivery GST cutover](DEPLOYMENT.md#delivery-gst-cutover).
- Registration confirmation, customer and recipient name handling, saved-address confirmation, the product gallery and live cart quantities were updated. The API model check found no schema changes.

The operator deployed API and storefront `455529a`. Coordinated cutover, backup verification and HTTP health checks passed. No database migrations were required. Actual rollback execution remains untested. Engineering automation and WSL2 build setup are complete. Reuse the completed release and build evidence.

### Phase 2 authentication hardening

- The operator deployed API `d379ee352632b65fee232c61958b423896720d01`. Backup verification and production HTTP health checks passed. No migration was required. Admin and storefront remained on their previous revisions. Staff sessions require reauthentication on this release.
- `./scripts/commerce.ps1 -Action Validate -App api -ApiFilter 'FullyQualifiedName~AuthenticationHardeningTests|FullyQualifiedName~AuthControllerTests|FullyQualifiedName~CustomerContactVerificationTests'` passed 37 tests. The command took 56.5 seconds. The production script passed `bash -n` and its local preflight plan ran successfully.
- Verify the configured JWT signing key before activation. The new API refuses to start with missing or rejected configuration. No production access or secret inspection was used for Phase 2. See [JWT signing configuration](DEPLOYMENT.md#jwt-signing-configuration).

### First controlled release

- Release `455529a` contains the first-name requirement and the Phase 1 patch. The 19 focused Phase 1 API tests, 33 Razorpay tests and registration checks passed before release.
- The existing Linux API archive under `.artifacts/commerce/<full-commit>/api/` passed checksum and content verification. SHA-256 `f3e05fb42583134aa28986e275e1aee2ce09ba084a51d23b87a5b4c696416a58`.
- The storefront release archive and manifest were built on Ubuntu WSL2 with Node.js 24.23.0 and verified. SHA-256 `8085acff0964d5eec8e2ec77afa49e698021beb84d2d14ca618847c9930fb968`. See [WSL setup and cutover commands](DEPLOYMENT.md#operator-automation).
- The prior patched API is `16259a8` and the prior storefront is `d8b8bfa`. Verify retained applications and the applicable backup before any approved rollback.

### Phase 3 inventory and cancellation

- The operator completed the Phase 3 API and admin deployment at `98e0afe142ee47a582baa60e325e8b07d06a7a30`. Storefront remains at `455529a`.
- The API serializes stock writes per product and records opening quantities and accepted product quantity edits in the inventory ledger. Cancellations serialize on the order and restore recorded stock and applied credit in the same transaction.
- Release scope is API and admin, with no database migration. The admin editor sends the quantity it loaded so the API can reject stale absolute edits. The Inventory screen continues to accept stock adjustments. See the [Phase 3 cutover](DEPLOYMENT.md#phase-3-inventory-cutover).
- Focused `commerce.ps1 -Action Validate -App api` filters passed 8 API product tests and 47 infrastructure tests, including four disposable PostgreSQL concurrency cases and the existing Razorpay recovery suite. The test commands took 33.5 and 36.5 seconds respectively.

### Phase 4 financial integrity

- The operator deployed Phase 4 API and admin at `a7b4d3a9fbe2a121bc14df6206f92d41b711de6b`. The FinancialOperationReceipts migration was applied, backup verification and application health checks passed, and storefront stayed at `455529a`.

- Phase 4 covers client-scoped settlement and credit locks, keyed manual financial operations, consolidated invoice settlement and remaining legacy sales validation. Scope is API and admin only.
- Migration `20261214030107_AddFinancialOperationReceipts` adds the receipts table. The generated incremental SQL applied twice against a disposable PostgreSQL database migrated through the prior revision. Seeded orders, invoices, allocations, advances and adjustments retained identical contents.
- Focused validation covered 5 API tests and 79 infrastructure tests across the regression runs. The final direct HTTP check passed in 26.1 seconds. All 16 invoice PDF tests passed after the consolidated payment lookup correction in a 20.3-second run.
- Staff writes require a coordinated API and admin activation. Integrations must send a stable idempotency key and reconcile requests whose outcomes were uncertain before cutover. See the [Phase 4 cutover](DEPLOYMENT.md#phase-4-financial-integrity-cutover).

### Phase 5 Razorpay refund reconciliation

- Release scope is API and admin. Refunds are verified against Razorpay and recorded separately from gross receipts, GST invoices and spendable credit. A pending Razorpay order requires a fully processed refund before cancellation can restore inventory and credit.
- `20261214185144_AddRazorpayRefundReconciliation` applied twice on a disposable Phase 4 PostgreSQL copy. Order, invoice, allocation, credit ledger, inventory and checkout records stayed identical.
- Focused `commerce.ps1 -Action Validate -App api` passed 4 HTTP order integration tests and 63 infrastructure tests in 45.7 and 43.8 seconds respectively. The latter includes four PostgreSQL refund scenarios with mocked gateway responses. See [Phase 5 cutover](DEPLOYMENT.md#phase-5-razorpay-refund-cutover).
