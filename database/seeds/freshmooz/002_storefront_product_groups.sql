BEGIN ISOLATION LEVEL READ COMMITTED;

-- Serialize the name check and insert with other product-group writes.
LOCK TABLE "StorefrontProductGroups" IN SHARE ROW EXCLUSIVE MODE;

DO $seed$
DECLARE
    freshmooz_tenant_id integer;
    category_id integer;
    product_group record;
BEGIN
    SELECT "Id" INTO STRICT freshmooz_tenant_id
    FROM "Tenants"
    WHERE "Code" = 'freshmooz';

    FOR product_group IN
        SELECT display_name, category_slug
        FROM (VALUES
            ('Fresh Malai Paneer', 'paneer'),
            ('Fresh Khoya', 'khoya'),
            ('Pure Cow Ghee - Glass Jar', 'ghee-butter'),
            ('Pure Buffalo Ghee - Glass Jar', 'ghee-butter'),
            ('A2 Vedic Ghee - Glass Jar', 'ghee-butter'),
            ('Pure Cow Ghee - Plastic Jar', 'ghee-butter'),
            ('Pure Buffalo Ghee - Plastic Jar', 'ghee-butter'),
            ('White Butter (Makkhan)', 'ghee-butter'),
            ('Veg Soya Chaap - Tin', 'soya-chaap'),
            ('Soya Chaap - Frozen Pack', 'soya-chaap'),
            ('Organic Jaggery Powder', 'jaggery'),
            ('Organic Jaggery Cubes', 'jaggery'),
            ('Paan Jaggery', 'jaggery')
        ) AS seed(display_name, category_slug)
    LOOP
        SELECT "Id" INTO STRICT category_id
        FROM "StorefrontCategories"
        WHERE "TenantId" = freshmooz_tenant_id
          AND "Slug" = product_group.category_slug;

        INSERT INTO "StorefrontProductGroups" ("TenantId", "DisplayName", "StorefrontCategoryId")
        SELECT freshmooz_tenant_id, product_group.display_name, category_id
        WHERE NOT EXISTS (
            SELECT 1
            FROM "StorefrontProductGroups" AS existing
            WHERE existing."TenantId" = freshmooz_tenant_id
              AND existing."DisplayName" = product_group.display_name
        );
    END LOOP;
END;
$seed$;

COMMIT;
