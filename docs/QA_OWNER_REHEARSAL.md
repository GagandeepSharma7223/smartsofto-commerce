# FreshMooz customer and owner rehearsal

## Phase 9 focused rehearsal (50 minutes)

Use the read-only rules below. Start on approved devices and record each review against the original ID. Reserve separate time for financial sign-off and any approved test transaction.

1. **10 minutes** — On a phone, compare Shop and the pack label. Try search, category, stock, sorting, Back, quantity and the cart subtotal. Read the allergen warning before adding.
2. **10 minutes** — Compare supported and unsupported delivery PINs, thresholds and discounts. Check saved versus order-only phone in the isolated evidence. Review the recovery action without paying.
3. **10 minutes** — Compare customer order status, private invoice and support routes with the isolated journey. Explain who handles a pending payment, an unavailable item and a complaint.
4. **15 minutes** — In Admin, inspect group, SKU, inventory, pack photos, zone settings, picking, dispatch, reassignment, cost visibility and delivery confirmation. Review partial cancellation consent and settlement separately. Do not edit O0001.
5. **5 minutes** — Agree on release blockers, owner, escalation contact and next review. Check off only what was witnessed.

### Maintaining a product

Create or choose the category and storefront group first. Keep shared description, ingredients, allergen statement, nutrition and storage accurate for every pack. If labels differ, separate the groups or hold publication until the differences can be shown. Use one SKU per variant and leave a new SKU blank for automatic assignment. Enter distinct pack labels such as 250 g or 1 L, selling price, cost, stock, unit, GST and HSN. Check photo order and primary image. Approval is per SKU. Verify public details against the physical pack before sale.

Selling price and cost are distinct from MRP. Verify MRP, shelf life, applicable FSSAI details and the actual manufacturer, packer, distributor and marketer against source labels. The shared form has no dedicated fields for all these declarations. Use accurate approved description and legible pack images only where sufficient. Keep missing declarations in the owner's queue. Do not copy the operator into these roles.

## Review routes

Open the [fieldbook](http://127.0.0.1:47831/FreshMooz-QA.html) on the dashboard computer. Use Customer Journey in step order. Keep separate customer and owner browser sessions. Use the existing private fictional credentials on an approved network. Check QA access on each device first. A blocked network is an access prerequisite, not a failed login.

Use QA for observation only. Stop before saving, placing an order, paying, messaging, booking, adjusting stock or acting on an order. The tester does not own O0001 and has no saved address. Do not reuse that order. The local browser test closes its disposable environment. Its evidence is available for review, not an interactive shared store.

| Priority and step | Customer | Store owner / Administrator |
|---|---|---|
| 1. Discover and choose (1–7) | On a phone [shop](https://qa.freshmooz.com/products), use the native keyboard, compare packs and check whether missing pictures prevent selection. | Cross-check [products](https://qa-admin.freshmooz.com/products) against an approved physical pack. Review seller, allergens, storage, expiry, claims and legibility. |
| 2. Account and delivery (8–14) | [Sign in](https://qa.freshmooz.com/login), inspect [profile](https://qa.freshmooz.com/profile) and assess address and delivery phone instructions. Inspect [checkout](https://qa.freshmooz.com/checkout) only if already populated. | [Sign in](https://qa-admin.freshmooz.com/login), compare [zone settings](https://qa-admin.freshmooz.com/delivery-settings) to the intended threshold and minimum. Decide whether the fee explanation is clear. |
| 3. Payment and documents (15–19) | Review [order history](https://qa.freshmooz.com/orders). Discuss whether a pending payment clearly signals when to wait. Open only an owned fictional PDF if available. | Review QA-10-025/028 and QA-11-002/015 evidence. Check readability on a physical phone. Reserve amounts, tax allocation, numbering and reversals for the accountant. |
| 4. Morning operations (32–33) | Review how Preparing, Out for Delivery and Delivered communicate actual progress. | Inspect [orders](https://qa-admin.freshmooz.com/orders). Walk through picking by pack, handover timing and delivery confirmation using QA-15-001/002/003 and QA-16-001. Decide what handoff evidence is required. |
| 5. Exceptions (20–23, 34–35) | Compare the wording for cancellation approval versus refund completion. Review [support](https://qa.freshmooz.com/account-support) without submitting. | Review QA-17-007/008/022 and QA-18-001/002/008/010. Inspect [support](https://qa-admin.freshmooz.com/support). Agree who handles failed delivery, private notes, rejected dairy and partial replacements. |
| 6. Close (36–37) | Record confusing steps or inaccessible controls, including device and viewport. | Review [reports](https://qa-admin.freshmooz.com/analytics) and Issues. Record launch blockers separately from accounting and provider approvals. |

## Phase 7 two-person pass

Use the dashboard screenshots as references. Confirm the site shows QA. The two local fixture screenshots show a simulated dispatch and preview. They do not represent an order on the server.

1. **Customer** on a phone and **owner** on desktop, try search by keyboard, both dismissals and a category shortcut. Cross-check the same pack, missing-photo fallback and basket. Review the generated and manual SKU examples and rejection of excess price precision.
2. Compare the displayed total against net merchandise after discounts. The hosted zone has no threshold. Use isolated examples for the exact boundary, minimum and coupon withdrawal. Have the owner explain the discount retained on a seller removal.
3. Only in a separately authorized disposable rehearsal, preview one item, decline, preview again and request approval. Check the last item needs full confirmation. Owner verifies stock condition, hold, reassignment, handover and cost privacy. Customer checks the remaining total and unchanged invoice. Use no payment provider.
4. Review a complaint without a photo, private notes and manual replacement history. Record business and usability observations separately from automated results. Keep live item refunds disabled pending accountant approval.

## Rehearsal prerequisites

* Use the [approved decisions](V1_BUSINESS_DECISIONS.md) as the expected behaviour. Record usability and business sign-off separately.
* For interactive state changes arrange a separate disposable session with an owned saved address, supported and unsupported PINs, two pack sizes, a pending payment, paid pending and dispatched orders, a delivered order with invoice and receipt, a cancellation and a complaint. The test identities used by the automated browser have pre-issued local sessions. Real login and registration remain independent checks.
* Bring a physical phone, approved package labels, a multi-line sample invoice and accountant-approved mixed-tax examples. No supplier or SMS approval can be inferred from simulated delivery.
* Use the existing Issues and review exports. Record only observations and decisions. Avoid personal details, tokens and unmasked documents. Do not repeat ledger arithmetic or duplicate-event tests by hand.
