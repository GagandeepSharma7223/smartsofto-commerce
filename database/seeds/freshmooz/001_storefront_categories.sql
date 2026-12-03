BEGIN;

DO $seed$
DECLARE
    freshmooz_tenant_id integer;
BEGIN
    SELECT "Id" INTO STRICT freshmooz_tenant_id
    FROM "Tenants"
    WHERE "Code" = 'freshmooz';

    INSERT INTO "StorefrontCategories"
        ("TenantId", "Name", "Slug", "SortOrder", "IsActive", "ShowOnHomepage")
    VALUES
        (freshmooz_tenant_id, 'Paneer', 'paneer', 10, TRUE, TRUE),
        (freshmooz_tenant_id, 'Ghee & Butter', 'ghee-butter', 20, TRUE, TRUE),
        (freshmooz_tenant_id, 'Khoya', 'khoya', 30, TRUE, TRUE),
        (freshmooz_tenant_id, 'Soya Chaap', 'soya-chaap', 40, TRUE, TRUE),
        (freshmooz_tenant_id, 'Jaggery', 'jaggery', 50, TRUE, TRUE)
    ON CONFLICT ("TenantId", "Slug") DO NOTHING;
END;
$seed$;

COMMIT;
