SELECT
    product."Id" AS product_id,
    product."Name" AS product_name,
    NULLIF(BTRIM(product."SKU"), '') AS sku,
    product."PackLabel" AS pack_size,
    product."IsActive" AS is_active,
    product."Price" AS selling_price,
    product."Description" AS description,
    product."StorefrontProductGroupId" AS storefront_group_id,
    product_group."DisplayName" AS storefront_group_name
FROM "Products" AS product
JOIN "Tenants" AS tenant
    ON tenant."Id" = product."TenantId"
LEFT JOIN "StorefrontProductGroups" AS product_group
    ON product_group."TenantId" = product."TenantId"
   AND product_group."Id" = product."StorefrontProductGroupId"
WHERE tenant."Code" = 'freshmooz'
ORDER BY product."Name", product."Id";
