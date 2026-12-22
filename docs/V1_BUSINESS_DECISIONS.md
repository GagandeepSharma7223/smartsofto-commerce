# FreshMooz V1 decisions | Phase 6

Approved scope for local review, 22 December 2026. Supersedes the ambiguity notes for these six cases. The imported fieldbook and its original acceptance text remain historical source material.

| Rule and linked case | Acceptance |
| --- | --- |
| D1 / QA-07-003 | Compare rounded merchandise net after all applicable discounts to the zone threshold, inclusively. Exclude delivery and its GST. Preserve minimums and zones without thresholds. Use the server's remaining amount. |
| D2 / QA-13-009 / FM-PRICE-001 | Reject manually entered selling prices with more than two decimals on create or edit. Preserve historical prices and internal allocation precision. Variants are stocked products. Coupons adjust discounts separately. |
| D3 / QA-15-020 | Self requires no name. Staff requires a responsible name. Third party requires a provider. Record authenticated actor and UTC time. Booking, HTTPS tracking, driver and phone details are optional where applicable. Cost is private, optional and distinct from zero. Reassign before delivery against the latest assignment. Preserve initial dispatch and complete separately. |
| D4 / QA-17-020 | Before picking, allow confirmed whole-product removals. Preparation or a booking requires approval with stopped-fulfilment confirmation. Only inspected saleable prepared stock may return. Block after dispatch. Require separate full cancellation for the last product. |
| D5 / QA-19-016 | Staff handle complaints and actual replacements manually. Record affected, authorized and issued quantities, reason, customer reply and private notes. No photographs or automated replacements. QA-19-015 draft cancellation is deferred. Lot-specific assignment in QA-19-018/019 remains unverified. |
| D6 / QA-13-006 / FM-SKU-001 | Generate FM- plus 16 random hex digits on blank creation. Keep trimmed manual identifiers stable. Compare trimmed ASCII keys case-insensitively within a tenant, including archived products. A collision must never create a second stock identity. |

## Item cancellation and launch gates

New Razorpay checkout pricing JSON includes the zone schedule, GST settings and applicable coupon terms with eligible products. The original invoice, payments, item snapshots and prices remain unchanged. The item panel shows adjustments separately. The packing sheet excludes removed products and held orders. The customer sees gross value, discount and delivery deltas, included GST change, remaining value and exact refund. Included tax is informational and must not be deducted again.

* Customer removal uses original coupon minimum, qualifying lines, cap and allocation. Loss of applicability withdraws the benefit. Recompute delivery on the remaining net. Below minimum, keep products or separately confirm full cancellation. The platform absorbs gateway fees.
* For fictional INR 220 + 440, threshold 500 and fee 40, removing 440 leaves 260 and refunds 400. With a 50 coupon requiring 500, paid 610 becomes 260 and refund 350. Seller shortage preserves remaining allocation and free delivery, leaving 203.33 and refund 406.67 for that discounted example.
* Recompute under the order lock. Changed amounts, stage, booking or intervening decisions need fresh consent. An approved adjustment links immutable quantity and quote history, invoice and an exact refund intent. Release stock independently of settlement. Keep fulfilment and competing refunds on hold. Reconcile only an exact, processed, matching provider refund through existing checks. A pending, mismatched, disputed or unresolved amount is never proof of settlement.
* Financial review via support is required for missing original terms, prior unrelated refunds or adjustments, ambiguous balances, non-positive refunds, and customer repricing following a seller concession. Never debit the customer. The original full cancellation path handles a confirmed final product and only the outstanding eligible balance.
* **Launch blocked.** Operational reconciliation does not complete statutory accounting. Obtain accountant approval for GST credit notes, tax treatment, journal postings, reporting and document numbering. Verify provider matching and the review process before any live release. Line intents remain review-only even on recheck. No live submission path for these intents is authorized. Retain existing refund and SMS switches.

## Migration and recovery

Use the same reviewed revision for API, Admin and storefront. Before QA, run the read-only [SKU report](../scripts/sku-preflight.sql) against the intended environment through an authorized operator. Resolve null, blank, unsupported or normalized conflicts with the business owner by tenant, including archived variants and historical links. Do not mass rename. No hosted inventory was inspected here.

After verified backup and key recovery, pause writers. Review the incremental idempotent SQL through 20261222192311_PhaseSix. The migration checks the report conditions, adds a stored normalized key and unique tenant index, OrderHandovers and LineCancellations. Plan for the Products rewrite and index lock. No historical financial rewrite or synthetic handover. Verify key rotation with the new assignment ciphertext. Activate QA API, Admin and storefront together using the existing operator workflow, then test authenticated roles, customer consent, browser reassignment, stock, financial review and hosted defects. Keep production isolated.

On migration failure stop, inspect migration history and the report, and retry only after approved resolution. Preserve all backups. For application rollback pause writers and preserve the additive data. Older writers do not enforce the new holds. Do not resume incompatible writers or drop populated tables. Reconcile outstanding operations before recovery, or use the approved coordinated restore procedure.
