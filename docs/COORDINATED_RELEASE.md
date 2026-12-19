# Coordinated Commerce release

## One revision, two separate hosts

Use the Windows checkout on `main` and the existing Ubuntu WSL2 builder. The API archive is shared. Next.js embeds public endpoints during compilation, so the two targets have separate frontend builds from the same Git revision. Each handoff binds the environment, full revision, migration history, SQL, manifests, archives, runtime and operator scripts by checksum. The Windows output root is `.artifacts/commerce/<commit>/<target>/`. The deployment command is printed and saved as `DEPLOY-COMMAND.txt`.

The following commands are for the authorized operator **after review and approval**. Never commit ignored local artifacts, site configuration, keys, credentials or database files. Review the staged diff and stop if any filename or content differs from the reviewed candidate.

```powershell
git add -- .gitattributes Deploy-Commerce.ps1 scripts backend docs frontend/freshmooz-admin frontend/freshmooz-web
if ($LASTEXITCODE) { throw 'Staging failed' }
git diff --cached --check
if ($LASTEXITCODE) { throw 'Review staged changes' }
git diff --cached --stat
```

```powershell
git commit -m "Complete FreshMooz checkout recovery, retail finance and dairy operations with coordinated QA and production releases"
if ($LASTEXITCODE) { throw 'Commit failed' }
$release = git rev-parse HEAD
git push origin main
if ($LASTEXITCODE) { throw 'Push failed' }
$release
```

Keep this exact approved SHA for both commands. In a new PowerShell session set `$release` to that full value. The coordinator requires a clean local checkout, local main and live origin/main at the same revision. If main advances, stop and review a new release.

1. **Prepare and upload** once per target. The QA example assumes an empty database. On later QA releases replace 0 with the verified last QA migration. Production prompts for the verified last migration. Never assume that production matches local history.

```powershell
./Deploy-Commerce.ps1 -Target qa -Commit $release -Baseline 0 -Upload
```

2. **Deploy and verify** by pasting only the exact command printed by that invocation in the matching root console. The command verifies the upload, checks database history and prerequisites, backs up, migrates in one transaction, activates API → admin → storefront and verifies local TLS health, processes and release receipts. After the [acceptance checks](PRODUCTION_READINESS.md#end-to-end-acceptance), record the QA SHA and outcome. A successful upload alone does not establish acceptance.
3. **After QA acceptance and separate production approval**, repeat steps 1 and 2 with the production command. Use the same release workspace. Production checks the local QA upload receipt for the same commit and API hash. The operator remains responsible for confirming actual QA success and sign-off.

```powershell
./Deploy-Commerce.ps1 -Target production -Commit $release -Upload
```

After each environment is accepted, use the printed cleanup command and review the preview before approving. First QA installation has no previous release to preserve, so skip cleanup. The cleanup tool retains backups and runtime files. Budget separately for the coordinated handoff directories and upload tar files, which the legacy per-app duplicate cleanup does not remove.

### Approvals and recovery

- Omit `-Upload` for local-only packaging. Review the generated migration and digest. Type the exact displayed strings, including the actual lowercase target, full SHA and hashes. The formats are `upload <target> <commit> <manifest-digest>`, `deploy <target> <commit> <manifest-digest>`, `prepare <target> api <commit>` when creating a backup, and `activate <target> <app> <commit> <archive-sha256>` for each pending activation. Cleanup uses `cleanup <target> <commit>`.
- Confirm maintenance, block external writers, support access and checkout before approval. Verify the separate encrypted key backup and restore rehearsal. Keep `Razorpay__RefundSubmissionEnabled=false` in both environments. Review [deployment and recovery requirements](DEPLOYMENT.md#task-15-dairy-operations).
- Stop on any failure. Keep backups and stage. The same command can revalidate a completed step. Partial activations, inconsistent histories, missing backups or a changed handoff require operator investigation. Initial QA has no rollback binary. Keep failed initial services stopped. Never revert to readers or writers incompatible with migrated data. Any rollback needs separate approval.
- Use a trusted read-only database session on the intended host to verify the baseline. The coordinator checks the entire ordered history before writes. Empty bootstrap is QA only.

```sql
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1 DESC LIMIT 1;
```

## Hosting decision and prerequisites

Proposed small-team QA starting size is a dedicated Linux x64 host with 2 vCPUs, 4 GiB RAM and 40 GiB SSD. This is a planning estimate for low concurrency with off-host builds. The local Linux admin and web workspaces measured 631 and 683 MiB, plus about 152 MiB for the published API. Allow for active and prior releases, uploads, extraction, retained backups, PostgreSQL, logs and media. Check memory, inodes and free space on every relevant filesystem before selecting the host. Reassess after the first representative run. No host or tariff selected. Production capacity was not probed.

- Use separate machines, SSH identities, networks, signing material, PostgreSQL instances and storage. Never restore production data, environment files or backups to QA. Restrict QA to authorized testers and withhold public indexing. Approve DNS and HTTPS before use. Proposed names used by this candidate are `qa-api.freshmooz.com`, `qa-admin.freshmooz.com` and `qa.freshmooz.com`. QA upload uses `charn@qa-api.freshmooz.com` and `~/.ssh/freshmooz_qa`. Pin the SSH host key independently. Production retains its existing SSH destination and key.
- A one-time operator prerequisite on each host is a root-owned, regular, mode 0644 file `/etc/smartsofto/commerce-environment` containing exactly `qa` or `production`. Confirm the machine independently before installing it. The upload, coordinator and operator scripts check the marker. Direct QA operator and cleanup invocations require `COMMERCE_TARGET=qa`. No marker or host configuration was created by local validation.
- Mirror the service layout on the QA host only after approval. Provide PostgreSQL 15 or compatible, Python 3, systemd, Nginx, native API libraries, `/home/charn`, `/var/www`, `/opt/smartsofto/{releases,api-backups,api}` and private writable `/var/lib/freshmooz/product-media`. Install the three service units with non-root service users. On the first QA release leave them inactive with no commerce overrides. Provide an empty JSON object in `/opt/smartsofto/api/appsettings.json` and no previous binary. The API unit runs `/opt/smartsofto/api/SmartSofto.Commerce.Api` there using only the protected QA environment file. Configure the reverse proxy to match the API loopback listener and admin and storefront ports 3001 and 3000. Allow local TLS health probes at `/api/products`, `/health/ready`, `/login` and `/`. Configure media serving independently. Use the approved business timezone.
- Create the empty QA database `freshmooz_qa` owned by an isolated login of the same name with no superuser or other database access. Allow loopback password authentication. No production instance or role may be reachable from QA. Provide a separate API-service-owned 0600 phone ring per the [key procedure](DEPLOYMENT.md#provision-and-recover-keys) with active ID beginning `qa-`. Back up and test recovery separately.
- Install these QA settings in the root-owned 0600 `/etc/smartsofto/commerce-api.env`. Replace placeholders securely on the QA host. Use independent random credentials for each purpose. The database password format here is random hex. Supply only dedicated Razorpay test account credentials with a separate QA webhook secret. Leave live credentials off this machine. The QA API refuses incompatible settings. SMTP and the customer outbox stay disabled. Exercise email via the existing mocked tests. No external test email delivery is configured.

```dotenv
CommerceTarget=qa
DOTNET_ENVIRONMENT=QA
ASPNETCORE_ENVIRONMENT=QA
ASPNETCORE_URLS=http://127.0.0.1:5079
ConnectionStrings__DefaultConnection=Host=127.0.0.1;Database=freshmooz_qa;Username=freshmooz_qa;Password=<random-hex>
JwtSettings__Issuer=freshmooz-qa
JwtSettings__Audience=freshmooz-qa
JwtSettings__SecretKey=<unique-random-base64>
BootstrapAdmin__Password=<one-time-strong-admin-password>
DeliveryPhones__KeyRingPath=/etc/smartsofto/commerce-phone-keys.json
ContactVerification__HashKeyBase64=<unique-random-base64>
ContactVerification__RequireEmail=false
ContactVerification__RequireMobile=false
Promotions__EnableIntroductoryCampaigns=false
Razorpay__KeyId=<dedicated-test-key-id>
Razorpay__KeySecret=<dedicated-test-secret>
Razorpay__WebhookSecret=<dedicated-test-webhook-secret>
Razorpay__RefundSubmissionEnabled=false
Smtp__Enabled=false
CustomerEmails__Enabled=false
StorefrontBaseUrl=https://qa.freshmooz.com
StaffRecoveryBaseUrl=https://qa-admin.freshmooz.com
Support__AdminOrigin=https://qa-admin.freshmooz.com
ProductMedia__RootPath=/var/lib/freshmooz/product-media
ProductMedia__PublicBaseUrl=https://qa-api.freshmooz.com/product-media
```

After successful first activation remove the bootstrap setting in a separately approved maintenance step and rotate the initial QA password. Verify the fictional `admin@example.invalid` account, Example QA Dairy and inactive QA-SAMPLE product. Populate only synthetic checkout fixtures using the existing admin and registration flows. The sample is intentionally unavailable for sale until QA fixture pricing, stock, product information and zones are configured. Never bypass verification or activate introductory campaigns. Hosted payment integration, webhook delivery, key recovery and customer journey acceptance remain untested until separately authorized.
