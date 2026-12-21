\set ON_ERROR_STOP on
BEGIN READ ONLY;

DO $$
DECLARE
    checked record;
BEGIN
    IF current_database() <> 'freshmooz_qa' OR current_setting('port') <> '55432' THEN
        RAISE EXCEPTION 'Run this check only against the isolated FreshMooz QA database';
    END IF;

    SELECT o."Id", o."TenantId", o."TotalAmount", o."AmountPaid",
           o."InvoiceStatus", o."PaymentMethod", c."GatewayPaymentId"
    INTO STRICT checked
    FROM "Orders" o
    JOIN "RazorpayCheckouts" c ON c."OrderId" = o."Id" AND c."TenantId" = o."TenantId"
    WHERE o."TenantId" = 1 AND o."OrderNumber" = 'O0001';

    IF checked."TotalAmount" <> 10 OR checked."AmountPaid" <> 10
       OR checked."InvoiceStatus" <> 2 OR checked."PaymentMethod" <> 4
       OR checked."GatewayPaymentId" IS NULL THEN
        RAISE EXCEPTION 'The hosted QA payment fixture does not match its accepted quote';
    END IF;

    IF 1 <> (SELECT count(*) FROM "Invoices" WHERE "TenantId" = checked."TenantId"
             AND "OrderId" = checked."Id" AND "IsBillingDocument")
       OR NOT EXISTS (SELECT 1 FROM "Invoices" WHERE "TenantId" = checked."TenantId"
                      AND "OrderId" = checked."Id" AND "IsBillingDocument" AND "Amount" = checked."TotalAmount")
       OR 1 <> (SELECT count(*) FROM "Invoices" WHERE "TenantId" = checked."TenantId"
                AND "OrderId" = checked."Id" AND "ReferenceNumber" = checked."GatewayPaymentId")
       OR NOT EXISTS (SELECT 1 FROM "Invoices" WHERE "TenantId" = checked."TenantId"
                      AND "OrderId" = checked."Id" AND "ReferenceNumber" = checked."GatewayPaymentId"
                      AND "PaymentMethod" = checked."PaymentMethod" AND "Amount" = checked."AmountPaid")
       OR 1 <> (SELECT count(*) FROM "InventoryTransactions" WHERE "TenantId" = checked."TenantId"
                AND "ReferenceType" = 'Order' AND "ReferenceId" = checked."Id"::text AND "Reason" = 'OrderPlaced')
       OR -1 IS DISTINCT FROM (SELECT sum("QuantityDelta") FROM "InventoryTransactions" WHERE "TenantId" = checked."TenantId"
                 AND "ReferenceType" = 'Order' AND "ReferenceId" = checked."Id"::text AND "Reason" = 'OrderPlaced') THEN
        RAISE EXCEPTION 'The hosted QA fixture does not have one invoice, receipt and stock deduction';
    END IF;
END $$;

SELECT "Id" AS fixture_id, "OrderNumber" AS fixture_reference, "TotalAmount", "AmountPaid"
FROM "Orders" WHERE "TenantId" = 1 AND "OrderNumber" = 'O0001';

ROLLBACK;
