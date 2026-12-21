# FreshMooz V1 QA

## Test plan

Use hosted QA build `8023843732d67ce2eb32351ad86ef90374b7040f`, fictional data and serial browser sessions. The original audit checkout `14f4faf69ce01e2b4f13d8aa634730e2a2162204` differed from the deployed QA revision only in local deployment tooling and documentation. Preserve the earlier Razorpay acceptance order O0001. Use disposable PostgreSQL and mocked providers for financial failure modes, destructive fixture operations and concurrency. Test actual providers only under the approvals recorded for each environment.

| ID | Area | Cases and evidence to collect |
| --- | --- | --- |
| V1-01 | Customer navigation and layout | Desktop and mobile homepage, catalogue, cart, login, contact and policy routes. Check keyboard focus, zoom, viewport overflow, loading and empty states. Check rendered copy against approved policy. |
| V1-02 | Account and delivery addresses | Fictional signup and sign-in, invalid and expired credentials, logout and recovery, ownership of saved addresses, per-address phone and an order-only override. Verify the immutable phone snapshot through the authorized fulfillment view. Use mocked email for verification and reset. |
| V1-03 | Catalogue and disclosures | Categories, filters, search, product variants and pack labels. Check unavailable and hidden items, stock on add-to-cart, gallery fallback, allergens and storage text. Compare the storefront to approved catalogue data. |
| V1-04 | Cart and delivery | Add or remove items, quantity boundaries and cross-tab cart changes. Run recognized, unknown and malformed PINs, minimum-order and free-delivery thresholds, and out-of-stock changes during checkout. |
| V1-05 | Pricing, GST and coupons | Independently calculate merchandise and delivery totals in paise. Compare accepted quotes, snapshots, invoice taxes and seller/recipient state treatment. Use isolated eligible/ineligible households, reservation expiry and parallel redemption. Confirm campaign flags stay off on hosted QA. |
| V1-06 | Checkout and payment recovery | Reuse genuine captured-payment evidence, verify amount and currency, single order, invoice and payment receipt, and duplicate stock protection. Use mocked failure, delayed capture, abandoned checkout and second-device recovery. Verify authenticated exception access, financial holds and exactly-once outcomes. |
| V1-07 | Orders, fulfillment and reports | Customer order details, invoice download and account ownership. Exercise accept, preparing, packing report, booking, dispatch, delivery, failed delivery, reschedule and audit on a fictional order. Check stock ledger, historical labels and no automatic progression. |
| V1-08 | Cancellation, refunds and accounting | Check before/after preparation, after booking, conflicting requests, stock restoration and disposition, and cancellation audit. Test partial and full reconciliation, failed or ambiguous submissions, over-refund prevention and orderless captured-payment exceptions with mocks. Compare invoice/receipt/allocation totals. |
| V1-09 | Admin and inventory | Anonymous and customer denial of staff routes and isolated cross-tenant tests. Exercise product/category updates, price and stock edits, loss reason and lot notes, negative stock and duplicate stock actions. Review prevention of access to other customers' invoices and account details. |
| V1-10 | Support and bulk | Order-linked complaint, private notes and customer reply, replacement approval then issue, stock traceability, repeated decisions, refund referral, anonymous bulk request and authorized follow-up. |
| V1-11 | Communications | Render order, invoice, dispatch, delivery, cancellation and refund emails with mocked transport. Verify verification and ownership checks, duplicate protection, ambiguity rules and retry lifecycle. Keep contact enforcement and outbound SMS and email delivery disabled in QA. |
| V1-12 | Operational and end-to-end | Confirm TLS, QA database identity, safe flags, production readiness/PIDs and resource counters before and after. Run one customer-to-delivery rehearsal through checkout, packing, carrier handoff, delivery and an exception. Capture screenshots and authoritative ledger evidence. High-concurrency load is outside the shared-droplet run. |

### Reusable checks and evidence

- `tests/acceptance/freshmooz-qa.cjs` exercises hosted API contracts and Chrome. Set `FRESHMOOZ_QA_TUNNEL_PORT` to the authorized local SSH forward of HTTPS, `FRESHMOOZ_QA_EVIDENCE_ORDER_ID` to the checked fictional O0001 ID, `FRESHMOOZ_QA_PLAYWRIGHT` to the isolated installed `playwright-core` path, and `FRESHMOOZ_QA_CHROME` to Chrome. Run with the pinned Node runtime and `node --use-system-ca --test tests/acceptance/freshmooz-qa.cjs`. The run creates one fictional account with two saved addresses and one fictional bulk enquiry. It retains the test records. Screenshots go to `.artifacts/v1-qa/screenshots`.
- `tests/acceptance/qa-order-evidence.sql` is a read-only PostgreSQL assertion. Execute against the verified `freshmooz_qa` database on port 55432 with `psql -X -v ON_ERROR_STOP=1`. It rejects a different database name or port, verifies the existing fictional QA order, paid amount, one invoice, receipt and one deduction, then rolls back the read-only transaction.
- Backend regression uses `dotnet test backend/SmartSofto.Commerce.Api.Tests -c Release --no-restore` and the corresponding Infrastructure.Tests project on loopback PostgreSQL. Frontend suites use `node --test` with the existing `src/lib/*.test.cjs` tests from each application. Generated TRX, logs and browser screenshots stay in `.artifacts/v1-qa`.
- For PostgreSQL contact verification, set `FRESHMOOZ_CONTACT_TEST_PG_PORT` to the non-default port of a disposable loopback cluster with the `contact_test` role granted `CREATEDB`. Run the API suite with `--filter FullyQualifiedName~CustomerContactVerificationTests`. Each test owns and removes a uniquely named database. Unset the variable to test the default SQLite mode.

## Human acceptance checklist

| Priority | Navigation and action | Expected evidence |
| --- | --- | --- |
| 1 | QA Storefront → Products → choose the approved pack → Cart → Checkout. Repeat on an actual Android or iOS phone and desktop. | Record device and screenshots. Verify labels, choices, keyboard navigation, address editing, readable payment status and policies. Use Test Mode only. |
| 1 | QA Admin → Orders → Daily preparation & packing → select the fictional order date. Open the order and rehearse accept, pack, external booking, dispatch, failed attempt, reschedule and delivery. | Operator signs off workflow usability. Record the fictional order number, audit timestamps, report quantities and proof of handoff and delivery. Preserve existing O0001. |
| 1 | QA Storefront → My Orders → resume an unfinished fictional payment on a second device. QA Admin → Orders → Payment exceptions → review any held capture. | With approved Test Mode or mocked provider outcomes, confirm recovery preserves a single order and stock deduction. Reconcile cancellation, partial/full refunds and orderless captures against the signed accounting scenario. |
| 1 | QA Storefront → My Orders → open a paid fictional order → download invoice and receipt. In Admin open Invoices and Payment exceptions. | Accountant approves document numbering, seller details, tax treatment, totals, paid receipt, cancellation and refund evidence. Verify refund timing and provider activation separately. |
| 1 | QA Admin → Products → review every launch SKU and storefront variant. Storefront → terms, shipping, cancellation and privacy pages. | Owner approves pack, ingredient, allergen, storage and other applicable disclosures, seller attribution, Gurugram PINs, delivery charges and policies. |
| 1 | QA Admin → Inventory and Orders → rehearse lot identification, hold, failed delivery, return, disposal, replacement and stock reconciliation. | Signed physical records, traceability in both directions, disposition approval and delivery handling sign-off using the approved dairy procedure. |
| 2 | QA Storefront → Account support and Bulk orders → submit through designated fictional accounts. QA Admin → Support → open complaint and bulk queues. | Capture customer reply separately from private notes, age and assignment of the lead, item disposition history and approved escalation routing. |

## Deferred and approval-gated coverage

- **Task 9 and DLT:** Defer real sender/template approval, delivery and failure receipts, OTP delivery across carriers and real mobile enforcement. Local mocked verification checks do not establish operational readiness. Keep enforcement and campaign activation off.
- **Email:** Mocked notification lifecycle is separate from actual provider delivery, DNS alignment and mailbox rendering on an approved address. Outbound delivery remained disabled.
- **Finance and physical operations:** Final accounting/GST policy, live payment and refund approval, product and dairy procedure validation, and trained operator sign-off are launch gates. Physical, visual and business judgment cannot be satisfied by an API result.

## Execution evidence on 21 December 2026

| Area | Result |
| --- | --- |
| Hosted API and browser | Five checks passed together in 30.30 seconds, followed by the separate bulk idempotency check in 1.96 seconds. Hosted evidence covers API readiness, catalogue, eligible/unknown/malformed PINs, CORS response, a fixture quote of ₹20 for two ₹10 units with no tax, discount or delivery charge, anonymous denial, account isolation for order/PDF, customer denial of staff routes, profile and distinct saved delivery phones. Playwright Core 1.66.1 and installed Chrome checked desktop 1440×900 and mobile 390×844, login with the fictional account, cart quantity persistence/removal, policy routes and public Admin login. |
| Hosted staff | Authenticated read-only Admin requests for Orders, packing, inventory, payment exceptions, support queue and delivery zones returned HTTP 200. Invoice PDF responses for fictional O0001 had valid PDF headers. Rendering and legal presentation still require owner/accountant review. |
| Database and payments | Read-only SQL verified O0001 remained paid ₹10 with one matching billing invoice, one receipt, and one stock deduction. Reused the earlier verified Razorpay capture, genuine webhook, and duplicate-delivery evidence from the checkpoint. No new payment or refund was initiated in this QA pass. |
| Frontend regressions | Existing Admin suite 3/3, 2.61 seconds wall time. Existing Storefront suite 17/17, 3.37 seconds wall time. |
| API regressions | 103/103, 3m 18.79s wall time, no skips. Isolated PostgreSQL backed the critical-write and order-email fixtures. Contact fixtures used their default isolated SQLite mode for the full run. Re-ran contact concurrency independently on a dedicated fresh PostgreSQL database, 1/1 in 18.20s wall time. |
| Infrastructure regressions | 149/149 in 3m 16.23s wall time, no skips. Includes 69 Razorpay checkout and refund tests, 15 inventory concurrency tests, 17 invoice PDF tests, six GST snapshot tests and five promotion tests. PostgreSQL-backed coverage ran against a disposable loopback cluster. The build emitted two existing xUnit analyzer warnings in the promotion tests. |
| Isolation and capacity | Production API, Admin and Storefront stayed HTTP 200 with PIDs 788, 773 and 776. QA used its separate database and Test Mode, with refunds, outgoing email, contact enforcement and campaigns off. Available memory was 969 MiB before and 894 MiB after the main browser pass, with 32 GiB disk available and no QA memory limit or OOM events. Three serial QA TLS samples each took 44–63 ms for API readiness, 55–64 ms for Admin login and 102–267 ms for Storefront home. These are operator-path smoke timings. |

Generated evidence is local in `.artifacts/v1-qa`. Representative browser screenshots are `desktop-home.png`, `mobile-cart-two-units.png` and `mobile-admin-sign-in.png` under `screenshots`. Use the TRX outcomes and scenario names to distinguish simulated provider and state-machine coverage from hosted execution.

The PostgreSQL critical-write integration test exercised staff authorization, booking, packing and delivery exceptions, complaint replacement and issue, and expired/damaged/wasted inventory adjustments. The hosted verification queried these staff surfaces without changing a paid order. Provider failure, partial/full refund and orderless capture resolution are covered by local tests with mocked provider responses. Those results are distinct from hosted provider acceptance.

## Defect register

| ID | Module and severity | Reproduction and expected behavior | Actual behavior and evidence | Correction and regression |
| --- | --- | --- | --- | --- |
| QA-001 | Contact verification test infrastructure, P2, fixed. | Set `FRESHMOOZ_CONTACT_TEST_PG_PORT` to a fresh disposable cluster with its required role. Run the entire contact verification class and expect independent test fixtures. | Cases previously shared `contact_verification_tests`. Once populated, subsequent setup failed at `EnsureCreatedAsync`. The initial TRX and `Api.log` record the failure. | Each case creates and drops its own database, including cleanup on failed setup after creation. The patched PostgreSQL class passed 23/23 and left zero contact fixture databases behind. |

The initial API run also used the wrong database name for the critical-write fixture. The corrected isolated run used `smartsofto_critical_writes_test` and passed. Two initial browser runs received a QA Admin 403 caused by connection behavior in the tunnel setup. Per-host browser TLS connections resolved it with certificate verification enabled. These setup problems are distinct from application failures.

Finalization reran all six hosted API and browser checks in 24.46 seconds, the QA-only read-only O0001 SQL check, and the complete contact class in both database modes. `Contact-Postgres.trx` shows 23/23 in 1m 13.29s wall time, and `Contact-Sqlite.trx` shows 23/23 in 21.48s wall time. Both runs had zero skips. The disposable PostgreSQL cluster had zero contact fixture databases after the tests. Final test logs are under `.artifacts/v1-qa/finalization`.

## Readiness and follow-up

**Launch readiness remains pending.** The executed application checks reproduced no launch-blocking product defect. QA-001 is resolved. The remaining launch gates require the hosted operations rehearsal and explicit human or provider approval.

1. Keep launch pending until owner/accountant sign-off on product disclosures, dairy operating controls, invoicing/GST treatment, refund and cancellation policies, and production operational prerequisites.
2. Close the hosted workflow gaps with staff and a new fictional order. Witness the full customer-to-delivery and return path, verify booking and packing/dispatch handoff, review complaint and replacement issuance, and observe the accounting records after cancellation or mock refunds. Existing local tests and read-only staff checks cover individual operations but do not establish a single end-to-end rehearsal.
3. Run the isolated PostgreSQL contact class in release validation. Reconcile the older checklist entries about missing checkout coverage, catalogue grouping and order confirmation email with current implementation and the evidence above.
4. Keep real email, automatic refund submission, campaign activation and SMS dependent on separate approvals. Track browser accessibility, low-end device usability, sustained performance and shared-droplet capacity as outstanding acceptance.
