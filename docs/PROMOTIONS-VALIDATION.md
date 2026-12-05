# Promotions validation

58 focused infrastructure tests passed, including PostgreSQL reservation contention, tenant isolation, GST and invoice reconciliation, and captured-payment recovery. The migration applied twice on disposable PostgreSQL with the accepted checkout snapshots preserved. Both frontends passed TypeScript and targeted lint.

## Pre-existing inventory failures

The API compatibility run passed 17 tests. These four tests in `OrderInventoryIntegrationTests` failed with the same assertions on baseline commit `6ce52e2`.

- `Admin_Can_Create_Backdated_Order_Within7Days`
- `CancelOrder_Twice_DoesNotDoubleRestock`
- `CancelOrder_Restores_ProductQuantity`
- `CreateOrder_Reduces_ProductQuantity`

The coordinated release reran all four tests after adding the required seller GST profile, approved storefront product group and serviceable PIN to the fixture. All four passed in 3 seconds. The tests now assert that order creation succeeds before checking inventory changes.

See the [deployment runbook](DEPLOYMENT.md#storefront-promotions-rollout) for reservation reconciliation and activation requirements.
