-- Read only. Return every affected variant, including archived products.
WITH keys AS (
 SELECT "TenantId", "Id", "SKU", "IsActive", upper(btrim("SKU") COLLATE "C") AS normalized,
 count(*) OVER (PARTITION BY "TenantId", upper(btrim("SKU") COLLATE "C")) AS collisions
 FROM "Products"
)
SELECT k.*, (SELECT count(*) FROM "OrderItems" i WHERE i."ProductId"=k."Id" AND i."TenantId"=k."TenantId") AS historical_lines
FROM keys k WHERE normalized IS NULL OR normalized = '' OR collisions > 1
 OR btrim("SKU") COLLATE "C" !~ '^[A-Za-z0-9][A-Za-z0-9 ._+/#-]{0,49}$'
ORDER BY "TenantId", normalized, "Id";
