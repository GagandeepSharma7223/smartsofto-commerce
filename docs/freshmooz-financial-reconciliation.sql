-- Run with psql -X -v ON_ERROR_STOP=1 -v tenant_id=<approved tenant ID> -f <this file>
-- Use an authorized read-only database or an approved copy. The output is for review.
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;

-- Invoice numbers that need comparison with the actually issued documents.
SELECT "InvoiceNumber", array_agg("Id" ORDER BY "Id") AS invoice_ids
FROM "Invoices"
WHERE "TenantId" = :'tenant_id'::integer AND "IsBillingDocument"
GROUP BY "InvoiceNumber"
HAVING count(*) > 1
ORDER BY "InvoiceNumber";

-- Payments that exist on an order but lack complete source receipt evidence for collections reporting.
WITH receipts AS (
    SELECT i."OrderId", sum(i."Amount") AS total
    FROM "Invoices" i
    WHERE i."TenantId" = :'tenant_id'::integer AND i."Status" = 2
      AND EXISTS (
          SELECT 1 FROM "InvoicePaymentAllocations" a
          JOIN "Invoices" target ON target."Id" = a."TargetInvoiceId" AND target."TenantId" = i."TenantId"
          WHERE a."TenantId" = i."TenantId" AND a."SourcePaymentInvoiceId" = i."Id"
      )
    GROUP BY i."OrderId"
)
SELECT o."Id" AS order_id, o."OrderNumber", o."AmountPaid", coalesce(r.total, 0) AS recorded_receipts
FROM "Orders" o
LEFT JOIN receipts r ON r."OrderId" = o."Id"
WHERE o."TenantId" = :'tenant_id'::integer AND o."AmountPaid" <> coalesce(r.total, 0)
ORDER BY o."Id";

-- Reconcile overlapping adjustments and refunds, and processed refunds without an attributable receipt.
SELECT c."OrderId" AS order_id, r."ObservedUtc", r."AmountPaise", r."PaymentInvoiceId",
       EXISTS (SELECT 1 FROM "OrderAdjustments" a
               WHERE a."TenantId" = c."TenantId" AND a."OrderId" = c."OrderId") AS has_commercial_adjustment
FROM "RazorpayRefunds" r
JOIN "RazorpayCheckouts" c ON c."Id" = r."CheckoutId"
LEFT JOIN "Invoices" receipt ON receipt."Id" = r."PaymentInvoiceId" AND receipt."TenantId" = c."TenantId"
WHERE c."TenantId" = :'tenant_id'::integer AND r."Status" = 2
  AND (receipt."Id" IS NULL OR receipt."OrderId" IS DISTINCT FROM c."OrderId"
      OR receipt."ReferenceNumber" IS DISTINCT FROM r."PaymentId" OR EXISTS (
      SELECT 1 FROM "OrderAdjustments" a
      WHERE a."TenantId" = c."TenantId" AND a."OrderId" = c."OrderId"
  ))
ORDER BY r."ObservedUtc", r."Id";

-- Each processed partial payment refund requires an accountant's tax-allocation review.
SELECT c."OrderId" AS order_id, c."InvoiceId" AS original_invoice_id, r."ObservedUtc",
       c."AmountPaise" AS captured_paise, r."AmountPaise" AS refunded_paise
FROM "RazorpayRefunds" r
JOIN "RazorpayCheckouts" c ON c."Id" = r."CheckoutId"
WHERE c."TenantId" = :'tenant_id'::integer AND r."Status" = 2 AND r."AmountPaise" < c."AmountPaise"
ORDER BY r."ObservedUtc", r."Id";

-- Look for fractional-price differences without attempting to recreate tax for pre-snapshot orders.
SELECT o."Id" AS order_id, o."OrderNumber", o."TotalAmount", sum(i."LineTotal") AS recorded_merchandise,
       coalesce((o."DeliveryPricingJson"::jsonb ->> 'DeliveryCharge')::numeric, 0) AS recorded_delivery
FROM "Orders" o
JOIN "OrderItems" i ON i."OrderId" = o."Id" AND i."TenantId" = o."TenantId"
WHERE o."TenantId" = :'tenant_id'::integer
GROUP BY o."Id"
HAVING bool_and(i."ProductName" IS NOT NULL)
   AND o."TotalAmount" <> sum(i."LineTotal") + coalesce((o."DeliveryPricingJson"::jsonb ->> 'DeliveryCharge')::numeric, 0)
ORDER BY o."Id";

COMMIT;
