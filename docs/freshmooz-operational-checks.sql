-- Operator-only. Run against the authorized database with a read-only role.
-- Totals only. Do not attach dumps or detailed logs to a support request.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '10s';

SELECT "State", count(*) AS messages, min("NextAttemptUtc") AS oldest_scheduled_utc
FROM "CustomerEmails"
WHERE "State" IN (0, 1)
GROUP BY "State" ORDER BY "State"; -- Pending, Submitting

SELECT "State", count(*) AS refund_intents, min("CreatedUtc") AS oldest_created_utc
FROM "RazorpayRefundIntents"
WHERE "State" IN (0, 1, 2, 3, 4)
GROUP BY "State" ORDER BY "State"; -- Queued, Submitting, Pending, Ambiguous, Review

SELECT count(*) AS recorded_captures_without_orders, min("CreatedUtc") AS oldest_checkout_utc
FROM "RazorpayCheckouts"
WHERE "GatewayPaymentId" IS NOT NULL AND "OrderId" IS NULL;

SELECT "State", count(*) AS open_cancellations
FROM "OrderCancellations"
WHERE "State" IN (0, 1)
GROUP BY "State" ORDER BY "State"; -- Requested, Approved

SELECT count(*) FILTER (WHERE "StaffRespondedUtc" IS NULL AND "AcknowledgeByUtc" <= now()) AS staff_response_overdue,
       count(*) FILTER (WHERE "ResolveByUtc" <= now()) AS resolution_overdue
FROM "SupportTickets"
WHERE "Status" IN (0, 1, 2); -- Open, In progress, Awaiting customer

COMMIT;
