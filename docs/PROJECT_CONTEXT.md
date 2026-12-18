# SmartSofto Commerce checkpoint

Read this page before starting a task. Use the linked source or runbook for details relevant to the work. Update this page when a release, decision or blocker changes.

## Architecture and environments

- The ASP.NET Core API uses Identity, JWT, EF Core and PostgreSQL. The Next.js admin handles operator and wholesale workflows. The separate Next.js storefront handles FreshMooz customers. Local development uses disposable PostgreSQL for relational or concurrency checks. See [architecture](CURRENT_ARCHITECTURE.md) and [deployment](DEPLOYMENT.md).
- Production uses systemd and Nginx on DigitalOcean. The production API environment, database, product media and backups stay on the host. The operator controls production access. See [deployment automation](DEPLOYMENT.md#operator-automation).

## Last verified production revisions

| Application | Commit |
| --- | --- |
| API | `a7b4d3a9fbe2a121bc14df6206f92d41b711de6b` |
| Admin | `a7b4d3a9fbe2a121bc14df6206f92d41b711de6b` |
| Storefront | `455529af2f53f1c664c9e6efefe34fe72e487728` |

The frontends run Next.js 16.5.0 on Node.js 24.23.0. Confirm production revisions before updating this table.

## Approved decisions

- Scope resources by tenant and customer ownership. Staff authorization uses the existing `Admin` role. Direct customer orders remain unpaid. Staff manual payments and verified Razorpay captures retain separate paths.
- Resolve delivery by PIN using the discounted merchandise subtotal. Delivery charges are GST-inclusive. Paid delivery requires explicit per-zone configuration after accounting approval.
- Keep Razorpay in test mode, contact enforcement disabled and introductory promotions inactive at this checkpoint. Preserve accepted pricing, captured-payment recovery and historical invoice data.
- First name is required for new storefront registrations and last name is optional. This validation is live, and existing accounts are preserved.

## Prioritized backlog

1. **Security and accounting.** Complete the Phase 5 rollout and reconcile refunds that predate refund webhook delivery.
2. **Input and isolation follow-up.** Validate address and GST jurisdiction data, review legacy public registration, and standardize validation errors and request limits.
3. **Launch gates.** Verify delivered Brevo reset links and configure SMS before considering enforcement or introductory promotions. Resolve the release policy for unpaid payment reservations and confirm the approved treatment for each paid delivery zone. See [promotions validation](PROMOTIONS-VALIDATION.md) and [launch checklist](LAUNCH_CHECKLIST.md).

## Development handoff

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
