# Launch Checklist

Status labels used in this checklist: **Confirmed**, **Partial**, **Missing**, **Planned**, **Unverified**.

## Task 15 operating procedure for approval

Local V1 candidate only. The owner must approve the product specifications, controls, trained staff and records and witness a rehearsal before launch. Stop affected sales or dispatch if identification, expiry, safe handling or traceability cannot be demonstrated. Escalate to the designated lead. The application does not certify product safety.

1. **Receive and store.** In an access-controlled register record date and time, supplier or production reference, SKU, pack, lot, quantity, marked dates, condition, storage location, required checks and receiver. Keep lot labels through picking. Check the approved specification and dates at receipt, storage checks, picking and handover. Segregate doubtful goods. Enter accepted available quantities once in Inventory → Adjust → StockIn with a lot reference. Keep the register and signed corrections available to authorized staff under the approved retention procedure.
2. **Plan and pack.** Use Orders → packing for the business order date. Check earlier dates for carryover. Refresh before picking. Match each order and item to its original pack and the approved label, especially if catalogue pack labels changed. Resolve discrepancies first. Accept before preparation, record lot and quantity per order line and packer in the register. Stock was deducted on order creation. Do not deduct it again. Cancel only through the approved order workflow. Only pre-preparation cancellations automatically restore reserved stock.
3. **Hand over.** Verify package integrity, dates, required chilled packaging, transport conditions and actual readings against the approved SKU procedure. Record checks, time, responsible staff, booking reference, carrier handover and delivery evidence. Hold and escalate deviations. Book manually, dispatch only after handover and mark delivered only on confirmation. Protect printed sheets and dispose of them securely.
4. **Handle exceptions.** On the dispatched order record the attempt time, reason, contact result, next action, notes and any rearranged date. Leave it open while unresolved. Record the agreed resolution and any new booking in the history before resuming. Recheck the physical goods and approved transport controls before retrying. If unsuccessful, follow cancellation and financial review. Keep returned goods labelled and segregated for documented inspection of seal, condition, dates, time and transport evidence by the authorized lead. Never assume suitability for resale.
5. **Reconcile losses.** Record the lot, quantity, reason, disposition, time, staff and sign-off. For cancelled prepared or dispatched goods use the order disposition once per affected quantity. This only documents previously deducted stock. For damaged, expired or wasted stock still counted as available, enter a negative Damage, Expired or Wastage adjustment once with lot and reason. For already-issued goods use the register and order or ticket reference. Do not use an adjustment to bypass a hold. Reconcile available stock, held quantities, replacements, losses and disposal evidence with transaction history daily. Investigate discrepancies before further release.
6. **Resolve complaints.** Use the authenticated order-linked support ticket. For unlinked contacts verify ownership through the account and obtain a linked ticket before item action. Record each affected line, quantity and evidence. Escalate quality concerns, isolate the lot, trace other recipients and follow the approved incident procedure. Check prior decisions across tickets. Record clarification or manual resolution, authorize a replacement for a delivered order and separately issue only what physically leaves, or refer a refund for review. Log replacement lot and handover against order and ticket. Refund review moves no money. Use the existing authorized financial workflow, reconcile partial or full amounts and record the outcome. Escalate conflicting decisions. Send a separate customer-facing reply and close only when resolved.
7. **Handle bulk leads.** Monitor the Bulk queue even if alerts are unavailable. Assign to Bhupinder or the approved delegate, follow up directly, record the outcome privately and close. Do not put personal contact data in public replies or stock notes.

### Launch gates

- [ ] Owner signs off product-by-product pack sizes, ingredients, allergens, storage, handling, date markings and all other applicable label, nutrition and origin disclosures. Missing data or a contact prompt is not approval.
- [ ] Name responsible staff and approve receipt, chilled storage and transport limits, logs, inspection, release or disposal, escalation, recall, record retention and access rules. Rehearse a failed delivery, a quality hold and forward and reverse lot tracing including replacement stock. Block launch if operators cannot trace and reconcile every affected unit.
- [ ] Verify the existing seller attribution, legal identity, address, registration, licensing and invoice details with the owner and advisers. Approve the four policy drafts, active Gurugram PINs, charges, delivery commitments, cancellation rules, refund timing, grievance escalation, data use and retention. Resolve Task 14 financial approvals separately.
- [ ] Approve support and grievance contacts, availability, deadlines and Bhupinder's private routing. Check the [deployment prerequisites](DEPLOYMENT.md#task-15-dairy-operations). Verify contact, order, complaint, B2B, packing and inventory flows with staff in acceptance. Task 9 and campaign activation remain separate.

## Storefront

- [ ] **Confirmed:** Homepage loads correctly on desktop and mobile.
- [ ] **Confirmed:** Header navigation links work.
- [ ] **Confirmed:** Footer links use real routes only.
- [ ] **Unverified:** Production storefront URL is configured correctly.
- [ ] **Unverified:** Browser console has no launch-blocking errors.
- [ ] **Unverified:** Accessibility basics are checked for keyboard focus, contrast, and labels.

## Catalogue

- [ ] **Confirmed:** Product grid fetches products from `GET /api/Products`.
- [ ] **Confirmed:** Product cards show name, price, size/description where available, image, stock/action state.
- [ ] **Partial:** Categories are storefront/UI-level; backend category model is not confirmed.
- [ ] **Unverified:** Empty catalogue state is acceptable.
- [ ] **Unverified:** Out-of-stock product behavior is correct.

## Product details

- [ ] **Confirmed:** Product detail route exists.
- [ ] **Partial:** Product lookup is slug-derived from product list rather than a dedicated backend slug endpoint.
- [ ] **Unverified:** Product image fallback works for all production products.
- [ ] **Unverified:** Product details contain enough purchase information for launch.

## Cart

- [ ] **Confirmed:** Add to cart stores items in localStorage.
- [ ] **Confirmed:** Cart quantity increase/decrease works locally.
- [ ] **Confirmed:** Remove item works locally.
- [ ] **Partial:** Cart pricing can call server pricing manually/on checkout.
- [ ] **Missing:** Backend persistent cart.
- [ ] **Unverified:** Cart survives refresh on target browsers.

## Checkout

- [ ] **Confirmed:** Checkout page exists.
- [ ] Verify anonymous users cannot check out and customers cannot create orders directly. Verify authorized staff can still create manual and unpaid orders.
- [ ] Verify shipping is the sole retail billing address, the encrypted delivery phone is required and the tenant's active delivery PINs are all approved for Gurugram.
- [ ] Verify payment recovery on another device, including a webhook arriving during a retry. Check a single order, inventory deduction and coupon redemption.
- [ ] Confirm financial review prevents fulfillment, preserves the capture and leaves automatic refund submission disabled.
- [ ] **Required:** Public checkout must ignore or reject client-supplied `UnitPrice`.
- [ ] **Required:** Public checkout must ignore or reject client-supplied `DiscountAmount`.
- [ ] **Required:** Public checkout must ignore or reject client-supplied `PaymentAmount`.
- [ ] **Required:** Public checkout must not allow a client to mark an order paid.

## Payments

- [ ] **Partial:** Manual payment methods exist: Cash, UPI, Cheque.
- [ ] **Partial:** Admin can record payment/invoice records.
- [ ] **Confirmed:** FreshMooz launch requires verified online payments.
- [ ] **Confirmed:** Razorpay is the selected payment provider.
- [ ] **Confirmed:** Initial market is India.
- [ ] **Confirmed:** Primary currency is INR.
- [ ] **Confirmed:** Intended payment methods are UPI, cards, supported wallets, and international cards where enabled by Razorpay.
- [ ] **Required:** Razorpay account activation and KYC completed.
- [ ] **Required:** Razorpay test API keys configured securely.
- [ ] **Required:** Razorpay production API keys configured securely.
- [ ] **Required:** Razorpay secrets stored only in secure server-side configuration.
- [ ] **Required:** INR amount conversion to paise is implemented and tested server-side.
- [ ] **Required:** Backend Razorpay Order creation exists and uses server-calculated FreshMooz totals.
- [ ] **Required:** Razorpay Checkout integration exists in the storefront.
- [ ] **Required:** Checkout payment signature verification exists on the backend.
- [ ] **Required:** Razorpay webhook endpoint exists.
- [ ] **Required:** Webhook signature verification exists.
- [ ] **Required:** Webhook event idempotency exists.
- [ ] **Required:** Payment record persistence exists.
- [ ] **Required:** FreshMooz order-to-Razorpay-order mapping is persisted.
- [ ] **Required:** `payment.captured` and/or `order.paid` processing is implemented according to the selected Razorpay flow.
- [ ] **Required:** Failed payment handling is implemented.
- [ ] **Required:** Cancelled payment handling is implemented.
- [ ] **Required:** Checkout retry behavior is implemented.
- [ ] **Required:** Duplicate payment prevention is implemented.
- [ ] **Required:** Refund and reconciliation policy is defined.
- [ ] **Required:** Razorpay test-mode scenarios are completed.
- [ ] **Required:** Production payment-method verification is completed.
- [ ] **Required:** International card activation verification is completed if international cards are offered.
- [ ] **Required:** Customer payment receipt/order email is implemented or explicitly deferred with owner approval.
- [ ] **Required:** Monitoring and alerting for webhook failures is configured.
- [ ] **Required:** Manual client-supplied payment amounts or payment methods must not mark public orders as paid.
- [ ] Obtain separate approval and complete acceptance before live Razorpay processing. The current server guard permits test mode only.

## Orders

- [ ] **Confirmed:** Orders are persisted.
- [ ] **Confirmed:** Order items are persisted.
- [ ] Verify that only cancellation before preparation restores inventory automatically.
- [ ] **Confirmed:** Authenticated `/orders` page exists.
- [ ] Verify order confirmation and recovery enforce tenant and account ownership.
- [ ] **Unverified:** Admin can manage all launch order statuses required by operations.

## Email

- [ ] **Partial:** Password reset/contact email support exists.
- [ ] **Missing:** Order confirmation email.
- [ ] **Unverified:** SMTP production configuration is safe and current.
- [ ] **Required:** Decide whether order confirmation email is required at launch.

## Admin

- [ ] **Confirmed:** Admin login exists.
- [ ] **Confirmed:** Product management exists.
- [ ] **Confirmed:** Order management exists.
- [ ] **Confirmed:** Invoice/payment recording exists.
- [ ] **Confirmed:** Inventory adjustment/history exists.
- [ ] **Confirmed:** Client management exists.
- [ ] **Partial:** Role model is Admin/User only.
- [ ] **Unverified:** Admin registration policy is production-safe.

## Security

- [ ] **Required:** Rotate/remove committed secrets from source configuration.
- [ ] **Required:** Verify production JWT secret is strong and not the placeholder.
- [ ] **Required:** Verify production database credentials are not committed.
- [ ] **Required:** Verify SMTP credentials are not committed and are rotated if exposed.
- [ ] **Required:** Lock public checkout to server-side prices only.
- [ ] **Required:** Block fake public payment completion.
- [ ] **Required:** Add duplicate submission protection.
- [ ] **Partial:** Tenant handling exists but anonymous tenant fallback uses tenant `1`.
- [ ] **Unverified:** Production CORS origins are exactly correct.
- [ ] **Unverified:** Rate limiting / abuse protection.

## Testing

- [ ] **Confirmed:** Backend tests cover selected inventory/order/client/contact/tenant behavior.
- [ ] Verify checkout requires sign-in even when called directly.
- [ ] **Missing:** Public checkout price tampering test.
- [ ] **Missing:** Public checkout payment tampering test.
- [ ] **Missing:** Duplicate submission/idempotency test.
- [ ] **Missing:** Concurrent stock checkout test.
- [ ] **Missing:** Checkout rollback test for order/invoice/inventory failure.
- [ ] **Missing:** Confirmation page order id test.
- [ ] **Missing:** Frontend automated checkout test.
- [ ] **Unverified:** Current test suite passes in CI/production-like environment.

## Staging

- [ ] **Unverified:** Staging API exists.
- [ ] **Unverified:** Staging storefront exists.
- [ ] **Unverified:** Staging admin exists.
- [ ] **Unverified:** Staging database seed data is safe and representative.
- [ ] **Unverified:** Production secrets are not used in staging unless intentionally configured.

## Deployment

- [ ] **Partial:** API deployment artifacts exist under `.deploy`.
- [ ] **Unverified:** Current production deployment process is the source of truth.
- [ ] **Unverified:** Frontend deployment process is documented/verified.
- [ ] **Unverified:** Database migration process is documented/verified.
- [ ] **Unverified:** Environment variables are set correctly in production.
- [ ] **Required:** Run production build/checks before launch.

## Monitoring

- [ ] **Missing:** Confirmed production error monitoring.
- [ ] **Missing:** Confirmed uptime monitoring.
- [ ] **Missing:** Confirmed checkout/order failure alerting.
- [ ] **Missing:** Confirmed payment failure alerting if online payment is added.
- [ ] **Unverified:** Server logs are retained and accessible.

## Backups

- [ ] **Unverified:** PostgreSQL backups exist.
- [ ] **Unverified:** Backup schedule exists.
- [ ] **Unverified:** Restore process has been tested.
- [ ] **Unverified:** Backup retention policy exists.

## Rollback

- [ ] **Unverified:** API rollback process exists.
- [ ] **Unverified:** Storefront rollback process exists.
- [ ] **Unverified:** Admin rollback process exists.
- [ ] **Unverified:** Database migration rollback plan exists.
- [ ] **Required:** Define launch rollback owner and trigger conditions.
