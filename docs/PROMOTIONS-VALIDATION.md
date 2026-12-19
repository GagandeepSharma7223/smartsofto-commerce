# Promotions validation

## V1 welcome and abandoned payments

The signed-in cart and checkout can preview the first applicable configured first-order offer for an eligible delivery address. Checkout supports both saved and manually entered shipping addresses. Applying the code requests a new server quote before enabling payment. Preview does not reserve or issue anything. Eligibility uses verified account contacts, campaign settings, order history and household checks. A delivery phone never establishes eligibility. Keep introductory campaigns off pending Task 9 and explicit activation approval.

Reservation and eligibility checks share the tenant lock. Capture records the purchase even if fulfillment is interrupted. An unsent reservation can be released under the same lock only before gateway creation starts. A failed payment or elapsed time cannot prove the gateway order is closed. Recheck the original checkout through My Orders or Admin payment exceptions. Keep an uncertain receipt for review, never create another gateway order to resolve it. Full verified refunds close orderless cases without automatically restoring an offer.

## Earlier validation

58 focused infrastructure tests passed, including PostgreSQL reservation contention, tenant isolation, GST and invoice reconciliation, and captured-payment recovery. The migration applied twice on disposable PostgreSQL with the accepted checkout snapshots preserved. Both frontends passed TypeScript and targeted lint.

## Pre-existing inventory failures

The API compatibility run passed 17 tests. These four tests in `OrderInventoryIntegrationTests` failed with the same assertions on baseline commit `6ce52e2`.

- `Admin_Can_Create_Backdated_Order_Within7Days`
- `CancelOrder_Twice_DoesNotDoubleRestock`
- `CancelOrder_Restores_ProductQuantity`
- `CreateOrder_Reduces_ProductQuantity`

The coordinated release reran all four tests after adding the required seller GST profile, approved storefront product group and serviceable PIN to the fixture. All four passed in 3 seconds. The tests now assert that order creation succeeds before checking inventory changes.

See the [deployment runbook](DEPLOYMENT.md#storefront-promotions-rollout) for reservation reconciliation and activation requirements.
