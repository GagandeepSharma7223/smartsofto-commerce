# FreshMooz seed scripts

After applying migrations through `20261203142834_AddStorefrontCategories` and provisioning the tenant with code `freshmooz`, set `DATABASE_URL` to the target PostgreSQL connection string. From the repository root in PowerShell, run the category seed first. Run the product-group seed after the category seed succeeds.

```powershell
psql --dbname "$env:DATABASE_URL" --set ON_ERROR_STOP=1 --file database/seeds/freshmooz/001_storefront_categories.sql
psql --dbname "$env:DATABASE_URL" --set ON_ERROR_STOP=1 --file database/seeds/freshmooz/002_storefront_product_groups.sql
```

Each seed runs in its own transaction and requires exactly one tenant with code `freshmooz`. Category matches use the tenant and slug. Product-group matches use the tenant and exact display name, even if an admin has moved the group to another category. Existing matching rows keep all their values. If an admin changes a seeded slug or display name, a rerun can insert a separate row with the original value.

Place future FreshMooz seeds in `database/seeds/freshmooz/` and use the next numeric prefix, such as `003_`.
