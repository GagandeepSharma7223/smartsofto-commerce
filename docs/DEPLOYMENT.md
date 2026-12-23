# FreshMooz production deployment

## Operator automation

For Tasks 13–15 use the [target-specific coordinated release](COORDINATED_RELEASE.md). Both environments share one droplet. They have separate root-owned markers, service identities, deployment trees and database instances. Initial QA setup generates its own marker. Production requires its existing environment and verified migration baseline. Direct operator actions must explicitly select the target.

Use [the project checkpoint](PROJECT_CONTEXT.md) for the last verified live revisions and release caveats. The release scripts reuse the existing Git archive, Linux API publish, locked npm install, PostgreSQL socket backup and systemd cutover procedures. Generated files go under `.artifacts/commerce`.

From the repository root in PowerShell, replace the sample scope and filter with the ones for the change.

```powershell
./scripts/commerce.ps1 -Action Plan -Base origin/main
./scripts/commerce.ps1 -Action Validate -App api -ApiFilter 'FullyQualifiedName~AuthControllerTests'
./scripts/commerce.ps1 -Action Validate -App storefront -Types
./scripts/commerce.ps1 -Action Build -App api
./scripts/commerce.ps1 -Action Prepare -App api -Commit HEAD -DryRun
```

`Validate` runs only named backend filters or lint on changed frontend files. Use `-InfrastructureFilter` for infrastructure tests and `-Types` when frontend types need checking. Use a disposable PostgreSQL connection for tests that explicitly require it. `-Install` installs locked frontend dependencies when needed. `Build` uses the current workspace. `Prepare` builds a committed snapshot into `MANIFEST` and `release.tar.gz`. Run frontend `Prepare` on Linux using the supported production Node LTS version and review the public build settings. The API artifact targets Linux x64 and omits appsettings files so activation can retain the live ones. Review the selected files and commit before transferring artifacts.

### .NET 10 API build and host requirements

Install SDK `10.0.405` or a newer supported `.NET 10.0` SDK selected by `global.json`. Use `dotnet --version` from the checkout and `dotnet tool restore` for the pinned `dotnet-ef` version. `Prepare` uses the selected commit's SDK configuration and publishes a self-contained `linux-x64` app. The validated runtime is .NET and ASP.NET Core `10.0.16`. Rebuild the artifact when a newer security patch is required to update its bundled runtime. [Microsoft downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) · [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)

The production host needs a supported Ubuntu x64 installation and its native dependencies for the self-contained .NET build. Verify OpenSSL, ICU, Kerberos/GSSAPI (`libgssapi_krb5.so.2`), and the native image and PDF libraries and fonts on the actual host. A system-installed .NET runtime or SDK is optional for the self-contained app. Npgsql 10 tries GSSAPI by default. Verify the existing PostgreSQL version, authentication and encryption on the approved host and preserve its connection security settings. [Ubuntu prerequisites](https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install) · [Npgsql release notes](https://www.npgsql.org/doc/release-notes/10.0.html)

Task 11A adds no migration. If the target already has the full history through `20261218204513_AddInvoiceNumberSequence`, the runtime upgrade can use the application-only cutover. Otherwise, use the existing ordered migration procedure below for the actual pending migrations. Reuse the previously verified rollback archive. Preserve the database, protected environment and key ring during application rollback. Older APIs must support the deployed phone ciphertext and invoice sequence. A rollback to .NET 9 is emergency recovery on an unsupported runtime and requires a supported forward release. [Encryption-aware recovery](#encryption-aware-recovery)

### Windows development with Ubuntu on WSL2

Run `wsl --install -d Ubuntu` in an administrator PowerShell if WSL is missing. Restart if prompted, launch Ubuntu to create the Linux account, then use `wsl -l -v` to confirm Ubuntu is on WSL2. [Microsoft WSL installation guide](https://learn.microsoft.com/en-us/windows/wsl/install)

Inside Ubuntu, check `git --version`, `pwsh --version`, `node --version`, `npm --version` and `tar --version`. Use the approved Linux Node.js 24.24.0 on PATH for the release. Clone the existing remote into `~/commerce-build` and keep the checkout, dependencies and build output on the Linux filesystem. [PowerShell on Ubuntu](https://learn.microsoft.com/en-us/powershell/scripting/install/install-ubuntu) · [Node.js 24.24.0 and checksums](https://nodejs.org/en/blog/release/v24.24.0/)

From Windows PowerShell, build the registration candidate with the existing automation. Use `-App admin` and the intended commit for a future admin release.

```powershell
wsl -d Ubuntu --exec bash -lc 'cd ~/commerce-build && git pull --ff-only && pwsh -NoProfile -File scripts/commerce.ps1 -Action Prepare -App storefront -Base 16259a8 -Commit 455529af2f53f1c664c9e6efefe34fe72e487728'
```

Review `MANIFEST`, compare its digest against `sha256sum release.tar.gz` and confirm that the archive contains `frontend/freshmooz-web/.next-local/BUILD_ID` and the Linux runtime dependencies. The artifact is under `~/commerce-build/.artifacts/commerce/<full-commit>/storefront/` in Ubuntu. Copy only the finished artifact and manifest to Windows if needed.

On the `gagan` workstation, Ubuntu's checkout tracks the verified Windows Git bundle. Refresh it after syncing Windows `main` through the existing Git remote. This workflow keeps repository authentication in Windows and transfers Git objects only. The Ubuntu build uses the Node and PowerShell installs in `~/.local/bin` and PowerShell's user-local ICU libraries.

```powershell
git bundle create .artifacts/wsl-bootstrap/commerce-main.bundle refs/heads/main
wsl -d Ubuntu -u gagan --exec bash -lc 'export PATH=$HOME/.local/bin:$PATH; export LD_LIBRARY_PATH=$HOME/.local/opt/commerce-icu/usr/lib/x86_64-linux-gnu; cd ~/commerce-build && git pull --ff-only && pwsh -NoProfile -File scripts/commerce.ps1 -Action Prepare -App storefront -Base 16259a8 -Commit 455529af2f53f1c664c9e6efefe34fe72e487728'
```

For an admin release, select `-App admin` and the approved commit. If the intended artifact directory already exists, verify and reuse its manifest and archive. If a build failed before packaging, retain the failure evidence and move the incomplete directory aside before retrying.

### Controlled cutover

Production operations belong to an authorized human using a controlled root console. Keep production SSH identities, console sessions, environment contents and database credentials outside autonomous development sessions. Use the generated handoff to stage the operator, its target helper and artifacts together. The standalone commands below are for controlled diagnostics or recovery with the corresponding verified scripts. New production activation requires the QA acceptance recorded by the coordinator. Check peak disk and inode capacity for staging, dependencies, the backup and the retained previous application. Review the archive SHA-256 against the build output.

```bash
export COMMERCE_TARGET=production
bash scripts/commerce-production.sh preflight api "$commit" --plan
bash scripts/commerce-production.sh preflight api "$commit"
bash scripts/commerce-production.sh backup api "$commit"
bash scripts/commerce-production.sh verify-backup api "$commit"
bash scripts/commerce-production.sh activate api "$commit"
bash scripts/commerce-production.sh health api "$commit"
# Run only after approving a return to the immediately preceding release.
bash scripts/commerce-production.sh rollback api "$commit"
```

The operator types the action, target, application and full commit in an interactive terminal. Activation also binds approval to the archive digest. `--plan` prints the intended paths without opening a connection or reading configuration. The terminal prompt reinforces operator review. Restricted production access is the actual security boundary.

Use `COMMERCE_TARGET=production bash scripts/commerce-cutover.sh --plan "$commit" api storefront` to preview a standalone action sequence. Use the shared coordinator for activation. The sequence completes preflight, backup and backup verification for all selected applications before the first activation. It then activates each selected application in API, admin and storefront order and verifies its health before proceeding. Any failed step stops the sequence. Each production action still prompts for human approval in the existing operator script. If an app activated successfully before a later failure, review the resulting state before approving rollback.

Keep migrations, environment changes, write coordination and payment reconciliation in the coordinated runbook. Before approving activation, check migration compatibility, Razorpay mode, verification flags, campaign state and the expected rollback API checksum against the checkpoint. Use read-only public checks and separately authorized staff smoke checks as appropriate.

Backups are root-only in `/opt/smartsofto/api-backups/commerce-<full-commit>-<app>`. The script checks archive readability and checksums. A failed activation restores the prior application. Rollback checks that the target release is still active before restoring its predecessor. Retain the active and last supported rollback application, dependencies, runtime, state and verified backups. Review symlinks and running process paths before removing unused artifacts. If the predecessor reintroduces a security defect, restrict affected routes as part of the operator-approved rollback. Database recovery requires separate approval and reconciliation of newer writes and payments.

### Coordinated readiness cutover

Use the [coordinated operator instructions](COORDINATED_RELEASE.md) and the [production readiness acceptance checklist](PRODUCTION_READINESS.md#end-to-end-acceptance). Tasks 11 through 11B add no database migration. All three applications passed Ubuntu WSL2 startup checks. Check the actual production host and prepare the archives again from the approved commit before activation.

1. Use a single approved full commit for all apps. From the approved Windows or Linux checkout prepare the API with `./scripts/commerce.ps1 -Action Prepare -App api -Commit $commit`. From Ubuntu PowerShell on WSL2 run `./scripts/commerce.ps1 -Action Prepare -App admin,storefront -Commit $commit` with verified Node v24.24.0 on PATH. Reuse verified artifacts for that exact commit. Generate and review incremental idempotent SQL from the operator-confirmed migration history. Confirm the pending chain includes `20261218180359_ProtectDeliveryPhones`, `20261218190122_AddCustomerSupport`, and `20261218204513_AddInvoiceNumberSequence` in that order, with any earlier required migrations in history order.
2. Transfer manifests, archives, reviewed migration SQL and existing operator scripts via the established SSH account. Independently verify the full commit, app identity and each SHA-256 against locally verified values before root staging. Provision Node v24.24.0 under `/opt/smartsofto/releases/next16-5fb5f74/node24/node-v24.24.0-linux-x64/bin/node` from the verified upstream archive. Keep the previous runtime for recovery.
3. In the authorized root console, preview with `commerce-cutover.sh --plan "$commit" api admin storefront`. For a release with SQL, use `commerce-production.sh` to run `preflight`, `backup`, and `verify-backup` for each app before migration. Each prompt is exactly `<action> <app> <full-commit>`. Check space and inodes on the release, database, backup and media filesystems. Retain verified database and media backups and rehearse restoring them in isolation. Preserve a separately protected key backup.
4. Pause invoice-producing and delivery-phone writes, including checkout recovery and workers, using the approved maintenance window. Account for outstanding captures and gateway retry delivery. Confirm the SQL digest independently before applying the reviewed migration as the authorized database owner with `ON_ERROR_STOP`. Check the migration history and sequence state. Keep `Razorpay__RefundSubmissionEnabled=false`. When this window requires stopping the API, use `commerce-production.sh activate api "$commit" --api-stopped` after the backup and migration. It verifies the stopped unit and requires the existing commit-and-digest approval. On failed activation it restores the previous files and leaves the service stopped.
5. Activate API, admin, then storefront, checking each before proceeding. The activation prompt is exactly `activate <target> <app> <full-commit> <archive-sha256>`, followed by `health <target> <app> <full-commit>` for the standalone health action. Check API `/health/ready`, the signed-in and signed-out acceptance paths, and all three manifests before resuming writes. Keep order email delivery disabled until the approved controlled-mailbox test and backlog review. Use the existing application-only coordinator for releases with no SQL step.
6. Stop at the first failure. If interrupted, inspect migrations, service and process state, and activation receipts before rerunning any step. Retain all backups, scripts, prior release trees and pinned runtimes. Use `commerce-cleanup.sh "$commit" --plan` only after all three services pass health checks. The later independent confirmation is `cleanup <target> <full-commit>`. Review live and immediate rollback paths and retained backups. The cleanup script limits deletion to eligible release stages and verified duplicate uploads. Recovery keys, media and database backups belong outside those stages.

#### Encryption-aware recovery

An application rollback uses `rollback <app> <full-commit>` at the existing prompt. Restore an application only after verifying compatibility with the current schema, watermark, invoice allocator, accepted payment snapshots and key versions. The activation script can attempt an automatic application rollback on failure, so keep affected writers paused through activation and validation. After encrypted-only phone writes or scrub, use a compatible API with all retained keys to recover forward. After the invoice sequence is in use, retain a sequence-aware writer. Preserve current PostgreSQL records and reconcile later gateway events. A database restore over a later financial state requires separate recovery approval and reconciliation.

#### Configuration and operator diagnostics

| Area | Required verification |
| --- | --- |
| API | Protected `/etc/smartsofto/commerce-api.env`. Review JWT signing secret, issuer, audience and lifetime without dumping the environment. Verify the least-privileged PostgreSQL connection, sequence permission, time and OTP hash key. Remove bootstrap credentials after initial provisioning. |
| Delivery phones | Provision `/etc/smartsofto/commerce-phone-keys.json` to the API service identity with mode `0600`. Keep keys out of source, builds, ordinary environment backups and dumps. Test separately secured key recovery, then follow [copy, verification and scrub approvals](#delivery-phone-encryption-cutover). |
| Payments and email | Use approved Razorpay test credentials and webhook signing secret for acceptance. Keep outbound refund submission off. Set the approved HTTPS `StorefrontBaseUrl` and optionally `StaffRecoveryBaseUrl` to the authorized admin origin. Configure Brevo TLS, sender authentication, approved staff mailbox and reset-link delivery without click rewriting. Confirm SPF, DKIM and DMARC with a controlled mailbox. |
| Nginx and systemd | Limit backend listeners to loopback. Confirm trusted Nginx supplies the final forwarded client IP and scheme, applies TLS and appropriate HTTPS headers, and excludes reset URLs and request bodies from logs. Check upload limits and actual public product-media paths. If the storefront image optimizer needs another approved HTTPS origin, build with `NEXT_PUBLIC_PRODUCT_MEDIA_BASE` set to a dedicated image directory; redirects are disabled. |
| Business | Verify approved public contacts, seller/GSTIN, product disclosures and privacy, retention, refund, and delivery policies. Keep SMS and introductory campaigns behind their existing disabled controls until separately approved. |

From the authorized host, inspect only the service properties necessary for verification. Sanitize logs before sharing.

```bash
nginx -t
systemctl is-active smartsofto-commerce-api.service freshmooz-admin.service freshmooz-web.service
systemctl show smartsofto-commerce-api.service -p User -p WorkingDirectory -p MainPID -p FragmentPath
stat -c '%a %U %G' /etc/smartsofto/commerce-phone-keys.json
pg_isready -h /var/run/postgresql -d smartsofto_commerce
curl --fail --silent --show-error https://api.smartsofto.com/health/live
curl --fail --silent --show-error https://api.smartsofto.com/health/ready
journalctl -u smartsofto-commerce-api.service --since '30 minutes ago' --no-pager -p warning
```

Use [aggregate operational queries](freshmooz-operational-checks.sql) with a read-only operator connection to identify pending or ambiguous email, refunds, captured checkouts, cancellations and overdue support. Reconcile ambiguous SMTP against Brevo and payment records against Razorpay before approving retries.

### Phase 3 inventory cutover

Use `commerce-cutover.sh <full-commit> api admin` after staging both verified artifacts. The release requires no migration and uses the existing inventory ledger. The admin product editor supplies the quantity it originally loaded. The API rejects stale absolute stock changes with HTTP 409. During the short interval between API and admin activation, use the existing Inventory screen for quantity changes. External product editors can supply `expectedQuantity` on a product PUT or use the inventory adjustment endpoint.

Verify admin product editing and the inventory ledger, then monitor checkout and payment reconciliation. Razorpay captures that cannot be fulfilled remain eligible for the existing recovery flow. Cancellation restores stock and applied order credit. Cash and gateway refund policy is separate from this release.

For rollback, review which applications activated. Restore admin first if both applications need rollback, then restore the API. The prior API retains Phases 1 and 2 but restores the earlier inventory behavior. Reconcile any stock discrepancies or captured payments before considering separate data recovery.

### Phase 4 financial integrity cutover

Stage the API and admin manifests and archives as usual. Stage the reviewed incremental migration SQL with the API release. Compare all three SHA-256 digests with the release handoff. Pause staff financial submissions and integration retries during the cutover. Keep the existing Razorpay reconciliation routes available. The API requires a UUID in `Idempotency-Key` for staff order creation, manual invoice payments, advances, adjustments, consolidated invoice creation, and legacy sale creation and payments. Customers and Razorpay reconciliation use their existing contracts.

Run preflight, backup and backup verification for both apps. After approving the exact migration and verifying its digest, apply it through the existing local PostgreSQL socket as the database owner. Activate and check the API before activating and checking admin. Resume staff writes after operators reload their admin tabs and API integrations supply a stable key per operation. Old clients receive HTTP 400 from the new API when no key is sent. The old API does not enforce retry keys. Keep staff writes paused until both applications match the intended release.

An already processed key returns HTTP 409 even when the submitted amount or other fields change. Check the ledger before starting a new operation after an uncertain response. Keep the additive receipts table and reconcile in-flight financial requests if application rollback is required. Roll back admin before the API if both changed. Keep financial writes paused while reviewing any rollback to an API that lacks replay protection.

### Delivery phone encryption cutover

Release Tasks 4 and 5 together. The API uses `/etc/smartsofto/commerce-phone-keys.json` by default. The optional `DeliveryPhones__KeyRingPath` setting contains a path only. Use a dedicated regular file with mode `0600`, owned by the API service identity. Keep the file outside the application tree, Git, appsettings, PostgreSQL, artifact staging and the environment-file backup. PostgreSQL stores key fingerprints and nonce reservations alongside ciphertext so the API can reject key material changes under an existing identifier and enforce nonce uniqueness.

#### Provision and recover keys

1. Verify the API unit's effective service identity. An authorized operator provisions a new random 32-byte key through the approved secret-management procedure. The file is JSON with the shape `{"activeKeyId":"phone-2026-01","keys":{"phone-2026-01":"<Base64 key>"}}`. Use distinct key material and IDs across environments. Install the owner-only file atomically from protected staging. Avoid command-line arguments, shell history, console output and editor backup files that contain the key.
2. Before cutover, store a separately encrypted, access-controlled off-server copy of the ring and its key IDs. Keep it separate from database backups, WAL, disk snapshots and `commerce-api.env`. Test recovery with a disposable database restored under separate access. A lost key makes the corresponding phone data unreadable.
3. On rotation, add a fresh identifier and key, preserve the previous keys and make the new key active. Restart the API through the approved procedure before rotating data so new writes use the new key. Run the maintenance `rotate` operation. It verifies the migrated records, rewrites non-active ciphertext and confirms that live ciphertext uses the active key. Retain retired keys offline while any retained backup or snapshot needs them. Avoid reusing a key ID or key material. When restoring an older database, recover its original keys and provision a fresh active key before allowing writes.

#### Apply schema and migrate data

Use the existing verified release, preflight, backup, SQL approval and activation procedure. Keep `Razorpay__RefundSubmissionEnabled=false` during cutover. Apply any pending migrations through `20261218180359_ProtectDeliveryPhones`. This migration adds nullable ciphertext fields, a nonce reservation table and a key fingerprint table. It leaves existing values and accepted checkouts in place.

Review and pause delivery-address and order writers during the API transition, including older API instances. Coordinate outstanding Razorpay captures and webhook retries through the existing reconciliation procedure. The new API reads historical plaintext when no ciphertext exists and immediately encrypts all new delivery phone writes. Test activation and recovery with the verified key ring before resuming checkout. Keep deployment approvals and health checks in the existing operator scripts. The application-only cutover script has no database step.

Use the verified Task 5 API executable. Run maintenance on the API host under its service identity with the same database configuration, using an authorized interactive terminal. With the currently documented root service identity, an example after activation is below. For a different service identity add the corresponding `User=` property and use the same protected configuration.

```bash
systemd-run --wait --collect --pty \
  --property=WorkingDirectory=/opt/smartsofto/api \
  --property=EnvironmentFile=/etc/smartsofto/commerce-api.env \
  /opt/smartsofto/api/SmartSofto.Commerce.Api --delivery-phone-maintenance copy
```

Use the same command with the appropriate final argument. At each prompt type exactly `delivery phones <operation>`, substituting the selected argument.

| Operation | Effect |
| --- | --- |
| `copy` | Encrypts historical phone values and retains the legacy copies. |
| `verify` | Authenticates ciphertext and compares it to any legacy value. |
| `scrub` | Re-verifies the dataset, clears verified legacy values, and installs PostgreSQL guards against further plaintext writes. Run only after approving plaintext removal and pausing delivery-phone writers for the brief final schema lock. |
| `verify-clean` | Authenticates current ciphertext and checks that legacy values are absent. |
| `rotate` | After cleanup, re-encrypts existing ciphertext under the active key and verifies the result. |

Run `copy`, then `verify`. Confirm recovery of a previously accepted Razorpay checkout and verify saved address and authorized order detail behavior. Obtain separate operator approval for `scrub`, then run `verify-clean`. If a batch is interrupted or reports a concurrency conflict, review the failure and rerun the same operation. Previously committed batches are safe to rerun. Address and checkout updates use concurrency checks to prevent stale writes during maintenance. The maintenance command reports counts and failure types without printing phones or keys.

#### Rollback and retention

Retain the schema and key ring during application rollback. An older API can read untouched legacy plaintext during the copy phase. It cannot recover encrypted-only phones created by Task 5 or phones whose legacy values have been cleared. Before allowing writes after any rollback, use a phone-encryption-capable API and reconcile unresolved checkouts. Keep checkout and staff fulfillment paused if the only rollback binary lacks support. Database restoration requires separate approval and reconciliation of later writes and payments.

Account and verified mobile data retain their existing policies. Review and approve these delivery-phone retention decisions before implementing any automatic cleanup.

- **Saved addresses** — Retain the number while the customer keeps that address. Apply the existing customer address deletion workflow when it is removed.
- **Completed orders** — Retain the delivery number through the approved delivery-support, returns and dispute window. Review removing the phone separately from the order and financial records once that purpose ends.
- **Accepted checkouts** — Retain the phone through capture recovery, refund reconciliation and the approved audit window. Keep the financial snapshot and consider removing just the phone when those purposes end.
- **Backups, WAL and disk snapshots** — Use the approved recovery and retention windows. Retain every required decryption key through the lifetime of its last approved copy. Clearing database fields leaves historical backup and snapshot content subject to its own retention and access controls.

A full droplet snapshot can contain both the key ring on disk and PostgreSQL data. Treat those snapshots as combined sensitive material and review whether the snapshot and key placement policy provides the required separation.

### FreshMooz financial integrity review

Apply `20261218204513_AddInvoiceNumberSequence` after any pending migrations through `20261218190122_AddCustomerSupport`, using the established verified backup and migration approval procedure. Pause invoice-producing writes, including payment capture fulfillment, for the migration and API activation window. Ensure the API role can use the new sequence. All writers must use the new API before resuming. Keep the sequence during rollback and leave invoice-producing writes paused if the active API predates sequence allocation. The migration reads existing references, preserves duplicates for accounting review, and seeds the sequence beyond the greatest supported numeric `INV` reference. A failed financial transaction can leave a number skipped. Retain the issued series and approve documenting sequence gaps before rollout.

#### Task 15 dairy operations

- Apply `20261219013005_AddDairyOperations` after `20261219010743_AddRetailFinancialResolution` with reviewed incremental SQL and verified database and key recovery backups. Coordinate API, workers and both frontends. Pause writes and support access for cutover. Refresh old admin sessions because inventory adjustments now require the existing idempotency key. Run the updated phone maintenance only against the upgraded schema. It includes encrypted guest inquiry phones.
- Confirm the API business date (server local time), staff device clocks and timezone match the approved India operation. Verify the packing date around local midnight. Reconcile legacy prepared cancellations manually if necessary. No backfill changes historical stock.
- Require an approved private `Support__BulkInbox` for Bhupinder. Without it, bulk tickets remain in the staff queue without a bulk alert. There is no fallback to `Support__StaffInbox`. Verify the approved `Support__AdminOrigin`, staff inbox, outbox and mail settings before enabling alerts under separate approval. Verify `Support__Email`, `Support__Phone`, `Support__WhatsApp`, `Support__Hours`, `Support__GrievanceName`, `Support__GrievanceDesignation`, `Support__GrievanceEmail`, `Support__GrievancePhone`, `Support__AcknowledgeHours` and `Support__ResolveDays` with the owner. Keep `Razorpay__RefundSubmissionEnabled=false`. Do not activate SMS or campaigns.
- After new writes, keep old readers, writers and workers offline on failure. Older code can expose private ticket actions, misroute alerts, ignore delivery holds or restore prepared stock. Preserve the additive schema, records and keys. Reconcile outstanding tickets, inventory, orders and notification state before an approved compatible recovery. Prefer a forward repair. See the [operating and approval checklist](LAUNCH_CHECKLIST.md#task-15-operating-procedure-for-approval).

#### Task 14 retail financial resolution

- Use the existing coordinated deployment with approved revisions and verified database, application and encryption key backups. Pause financial writers including workers and capture fulfillment. From the verified baseline include all pending migrations through `20261219002726_AddCheckoutRecoveryEvents` and then `20261219010743_AddRetailFinancialResolution`. Confirm the recovery history, manual refund journal, filtered unique request index and nullable invoice snapshot column before resuming writes on the updated API, admin and storefront. Keep `Razorpay__RefundSubmissionEnabled=false`.
- Check the original and allocated receipt in each application. Reconcile open captures and manual cancellation balances before acceptance. For an unfulfillable capture, recheck the payment, place it on financial review, and record one request for the verified remainder. The hold prevents order creation. A separately authorized operator must check existing provider refunds and use Razorpay for any actual transfer. Recheck uncertain submissions before taking further action. Only verified processed amounts close the case. Orderless cases use the checkout and provider references and have no sales documents.
- For manual returns, require evidence and a unique transaction or cash voucher reference. Match each return to its receipt. Staff then finish the cancellation after confirming fulfillment has stopped. The journal retains the actual refund date and confirmation time. Collections use confirmation time. Do not convert a cash return to account credit. Escalate missing allocations, adjusted orders, advance-funded payments and shared invoice settlements for reconciliation. Inspect handed-over stock separately.
- Before launch the owner and accountant must approve the document type for each supply mix, seller and jurisdiction, HSN and rate mapping, delivery allocation, numbering and any external credit-note procedure. The existing invoice heading is unchanged. No statutory notes are created. If an external register is approved, retain the original invoice number and date, order or checkout ID, receipt, provider refund or manual voucher and adjustment IDs, reason, actual amounts and dates, goods and delivery tax breakdown, reviewer, decision and external document reference. Reconcile the register against the payment and refund journals and issued documents.
- Prefer a forward fix. A downgrade drops issued-party data, refund evidence and request history. Older binaries ignore resolution records and may allow conflicting writes. Keep writers paused during recovery, retain all journals, reconcile external transfers since the backup and require explicit approval for rollback. Do not replay refunds or overwrite current financial history from a backup.

#### Financial definitions and reconciliation

- **Order and tax values.** Cart and Razorpay use server-priced, GST-inclusive merchandise. A line is rounded to paise, then its at-sale discount and delivery are applied. Checkout locks accepted rates, HSN, seller state and delivery tax data for future capture. The existing price model assumes tax-inclusive merchandise, including staff orders with authorized price overrides. GST-exclusive entry has no separate configuration.
- **Collections.** The dashboard and analytics use recorded source payments with valid tenant-scoped order allocations, counted once at the receipt's UTC journal time. Verified refunds linked to a source receipt are subtracted once at their verified journal time. Consolidated invoice totals, allocations of previously collected credit, outstanding invoice values, legacy payments lacking a source receipt, unmatched pre-fulfillment refunds, and separate legacy sales are outside this metric. It is distinct from net sales, cash deposit reconciliation, and GST turnover.
- **Issued documents and adjustments.** Order and consolidated PDFs display the recorded goods delivery state as place of supply for the supported direct delivery workflow. Source payments linked by allocation render as receipts. Cancelled orders display no amount due. New individual invoices use issued seller and buyer snapshots. Older invoices without these fields use historical details and linked profiles as a fallback. Retain archived originals for exact historical copies. Archive actual issued PDFs and retain legal seller profiles when registration details change. Review historical display-only differences against issued records.
- **Refund review.** Reconciliation records gateway movement against the original capture, including delivery in the captured gross amount. Pending and failed refunds do not count as money returned. Paid cancellation still requires a verified full refund where supported and retains the existing credit and inventory safeguards. Current storefront Razorpay does not support credit plus gateway payment. Use staff reconciliation for ambiguous or unsupported allocations. Confirmed manual returns are recorded separately by receipt.

Run the [read-only reconciliation queries](freshmooz-financial-reconciliation.sql) with an approved tenant ID on an authorized read-only database or copy. Review each result against the issued invoice, allocation history, provider records and the GST ledger. The report flags conditions for investigation and does not infer missing tax allocations. An accountant must approve any correction. Use linked accounting entries or credit notes where appropriate and preserve original invoices, references and balances for audit.

#### GST approval before rollout

- Confirm the seller GST registration type, GSTIN and State per establishment, match the configured PINs and delivery regions to actual addresses, and confirm the applicable place-of-supply treatment for B2B, B2C ship-to and bill-to exceptions. Direct delivery comparison uses seller and supplied shipping state. PIN serviceability alone does not verify the state. IGST Act sections 7, 8 and 10 distinguish interstate and intrastate supplies. The unregistered-recipient invoice address rule took effect October 1, 2023. [IGST Act](https://www.indiacode.nic.in/bitstream/123456789/2251/4/a2017-13.pdf#page=8)
- Confirm each dairy SKU and packaging-specific HSN/exemption against the 2025 rate and exemption schedules and subsequent amendments. Review CBIC Notifications 9/2025 and 10/2025 (Central Tax Rate), dated September 17, 2025, and corresponding State/IGST instruments. The dairy revisions took effect September 22, 2025. In particular, the exemption schedule lists chena/paneer under 0406. Keep fixture tax rates separate from catalog configuration. [CBIC exemption schedule](https://taxinformation.cbic.gov.in/view-pdf/1010444/ENG/Notifications) · [GST Council dairy FAQ](https://gstcouncil.gov.in/sites/default/files/2025-09/faq_0.pdf#page=3)
- Keep paid delivery disabled until the accountant confirms whether delivery belongs in the value of each goods supply, follows a principal supply, or qualifies as a separate service. Proportional allocation across discounted tax groups and separately configured service GST/SAC remain available as approved by the accountant. Section 15 includes certain incidental and delivery-related amounts and governs at-sale discounts. Sections 2(30) and 8 govern composite supplies. [CGST Act section 15](https://taxinformation.cbic.gov.in/content-page/explore-act/1000284/1000001) · [CBIC composite-supply guidance](https://cbic-gst.gov.in/hindi/pdf/e-version-gst-fliers/Composite-Mixed-Supply-Online-Version_20_July.pdf#page=1)
- Confirm when to issue a tax invoice, bill of supply for exempt or composition supplies, or invoice-cum-bill of supply where permitted for mixed supplies to an unregistered buyer. The renderer still needs an approved document-classification policy for GST-exempt, composition and mixed supplies. Confirm the registered supplier, invoice particulars, signature, applicable HSN digits and document timing. For e-invoicing, verify PAN-wide turnover history, customer type and exceptions. Notification 10/2023-Central Tax sets the threshold above ₹5 crore from August 1, 2023. The portal's 30-day reporting restriction applies to AATO of ₹10 crore or more from April 1, 2025. [CGST Act section 31](https://taxinformation.cbic.gov.in/content-page/explore-act/1000300/1000001/invoice/ACTS) · [CBIC invoice rules](https://cbic-gst.gov.in/gst-invoice-rules.html) · [E-invoicing notification](https://gstcouncil.gov.in/node/4365) · [IRP timing advisory](https://einvoice6.gst.gov.in/content/revised-time-limit-for-e-invoice-reporting-for-businesses-with-aato-of-%E2%82%B910-crores-above/)
- A Razorpay refund moves money. A commercial adjustment changes the agreed charge. A GST credit note requires an approved section 34 basis and original-invoice taxable value and GST allocation. Confirm the tax-incidence and ITC reversal conditions and applicable reporting deadline, generally November 30 following the financial year of supply or the relevant annual return date if earlier. The revised post-supply discount provisions took effect November 1, 2026. Route unallocated refunds to staff and accounting. Record the invoice reference, refund or adjustment ID, reason, original tax buckets, and accounting approval in the existing reconciliation process. [CGST Act section 34](https://www.indiacode.nic.in/indiacode/bitstream/123456789/15689/1/A2017-12.pdf#page=44) · [Finance Act 2026](https://egazette.gov.in/WriteReadData/2026/271439.pdf#page=77) · [CBIC Rule 53 credit-note details](https://taxinformation.cbic.gov.in/content-page/explore-rules/1000144/1000001)

#### Local acceptance and example

With fictional rates, a ₹105.00 taxable line at 5% and an exempt ₹100 line have a ₹205.00 goods subtotal. A ₹20.50 proportional GST-inclusive delivery charge splits into ₹10.50 taxable and ₹10.00 exempt. The taxable delivery base is ₹10.00 and tax is ₹0.50. Overall taxable/exempt base totals ₹220.00 and GST totals ₹5.50. The ₹225.50 charge is 22,550 paise. Interstate GST is ₹5.50. An intrastate calculation splits the tax by component while preserving the exact ₹5.50 total.

Rehearse taxable, exempt, mixed, discounted, and free and paid delivery fixtures in a disposable environment. Compare server quote, requested paise, accepted snapshot, order totals, billing PDF and email content. Check an unpaid cancellation clears the displayed balance, a processed refund appears in the correct UTC period, and a refund replay leaves net collections and credit unchanged. Check a manual payment still uses the matching order receipt and does not create a second tax invoice PDF. Confirm reviewed historical exceptions, refund submission settings, and accounting approval before accepting taxable live orders.

### Razorpay refund automation cutover

Apply any pending fulfillment and cancellation migrations before `20261218041857_AddRazorpayRefundIntents`. Use the reviewed incremental idempotent SQL with the existing backup, migration and API activation sequence. Then activate admin and storefront. The new table starts empty and has no historical backfill. Keep the refund journal and intents during an application rollback.

Keep `Razorpay__RefundSubmissionEnabled=false` through cutover and health checks. The signed refund webhooks and worker reconciliation still operate with the flag off. In an isolated Razorpay test environment, verify a full cancellation, a partial refund, an externally initiated pending refund, and recovery after an uncertain submission. Confirm that the configured Razorpay account can read the original payment, payment refund collection and disputes before approving activation. [Razorpay Normal Refund API](https://razorpay.com/docs/api/refunds/create-normal/) · [Razorpay disputes API](https://razorpay.com/docs/api/disputes/fetch-all/)

Review the queued work before enabling outbound submission. The flag enables eligible customer cancellation and staff intents together, including queued work. Coordinate dashboard refunds with the worker to avoid competing requests for the same capture. Use **Recheck** on the existing intent when submission is uncertain. A provider-confirmed failed refund can be followed by a new explicit staff request.

For a separately approved QA refund exercise, first complete the cutover with the flag off. Confirm the QA API is using the intended Razorpay Test Mode account, check the exact captures, remaining balances, existing refunds and disputes, and pause other QA refund activity. Review the full queue because the setting is global. Set the single `Razorpay__RefundSubmissionEnabled=true` entry in `/etc/freshmooz-qa/commerce-api.env` and restart only `freshmooz-qa-api.service`. Verify readiness and keep SMTP and customer email disabled. To end the exercise or prepare the next cutover, restore `false` and restart the QA API. Use the existing provider journal to reconcile any already accepted or ambiguous submission.

The optional promotion restriction compares one normalized delivery phone per campaign using the existing `Promotions__IdentityKeyBase64` key. Provision a stable independent QA key in the protected QA API environment before enabling this setting in Admin. A delivery phone is separate from verified account identity. Historical purchases use their accepted checkout snapshot when available. Older purchases without a usable retained phone cannot be matched reliably.

FreshMooz has no chargeback accounting workflow. The worker checks provider disputes and holds orders with a linked dispute or an incomplete verification for staff reconciliation. Staff handle mixed settlements, adjustments and disputed amounts using their existing reconciliation procedure. After handover, staff confirm fulfillment has stopped and inspect returned goods before a separate stock adjustment.

### Phase 5 Razorpay refund cutover

Stage the verified API and admin releases and the incremental `AddRazorpayRefundReconciliation` SQL. Use the Phase 4 sequence for preflight, backup verification, operator approval of the migration, API activation and admin activation. Keep the existing checkout webhook and captured-payment recovery available. Coordinate with refund operators during cutover so notifications are handled by the Phase 5 API. The storefront needs no activation.

On the same Razorpay webhook and account, subscribe to `refund.created`, `refund.processed` and `refund.failed`. Preserve the existing webhook secret and payment events. Check for missing events and replay eligible deliveries through Razorpay. Confirm earlier refunds against the gateway dashboard when replay is unavailable. The application fetches records from Razorpay for reconciliation. Operators continue to initiate refunds through their existing authorized procedure. Razorpay remains in test mode at this checkpoint. [Razorpay refund webhooks](https://razorpay.com/docs/webhooks/refunds)

Verify refund status and retained original payment on the admin order, invoice PDF and client ledger. Pending and failed refunds do not create ledger reversals. Processed refunds are reported separately from the original GST invoice and do not create customer credit or reopen the amount due. Review any required GST credit note through the existing accounting process. An eligible pending Razorpay order can be cancelled once its entire capture is confirmed refunded and no additional payments remain. The existing cancellation operation restores stock and applied credit. A refund alone does not change the fulfillment status or restock a delivered order.

Keep the refund journal if applications are rolled back. Pause refund and Razorpay-order cancellation work while the previous API is active. Reconcile and replay outstanding events before resuming after reactivation. Avoid restoring the database over later gateway activity.

### Delivery GST cutover

Use the Phase 4 operator sequence for API, admin and storefront. Verify the production migration history first. If `20261214185144_AddRazorpayRefundReconciliation` is pending, include it before `20261217075855_AddDeliveryGstSettings` in the reviewed migration SQL. Stage and verify all three application artifacts and the SQL. Complete preflight and verify backups before applying the migration. Keep Razorpay reconciliation available. Activate and check API, admin and storefront in that order. The application-only cutover script has no migration step.

Keep paid delivery disabled through activation, health checks and verification of the free-delivery path. With accounting approval and Razorpay in test mode, verify a paid quote, payment and invoice in a controlled zone before enabling paid delivery more broadly. Preserve the additive schema and backups during rollback. Once a paid-delivery checkout has been issued, retain a delivery-GST-capable API for capture recovery, refund reconciliation and invoice rendering. Disabling paid delivery stops new paid checkouts while preserving the accepted snapshots.

## Earlier deployment records

This record is based on the preserved deployment artifacts and repository history. The available artifacts establish the API service configuration and release formats. Several operator steps from the previous deployments are missing from the available records.

## Access and configuration

| Item | Recorded configuration |
| --- | --- |
| Production SSH | `charn@178.128.235.178` using the existing user-profile SSH key `.ssh/smartsofto_codex`. Batch-mode authentication and strict host-key checking were verified. |
| API public hostname | The saved nginx config declares `api.smartsofto.com` and proxies to `http://127.0.0.1:5079`. The installed nginx configuration is unverified. |
| API service | `smartsofto-commerce-api.service` runs as `root` according to the saved systemd unit. The unit identifies the service account only. |
| API deployment directory | `/opt/smartsofto/api`. |
| API executable | `/opt/smartsofto/api/SmartSofto.Commerce.Api`. |
| API environment | The systemd unit loads `/etc/smartsofto/commerce-api.env`. |
| PostgreSQL | The API uses Npgsql and the `ConnectionStrings:DefaultConnection` configuration key. The operator connection method used for backups and migrations is unverified. |
| Admin and storefront environment | Both clients read `NEXT_PUBLIC_API_BASE` and `NEXT_PUBLIC_STORE_API_BASE`. Their production environment file paths are unverified. |

### Connect from PowerShell

```powershell
$keyPath = Join-Path $HOME '.ssh\smartsofto_codex'
ssh -i $keyPath -o BatchMode=yes -o StrictHostKeyChecking=yes charn@178.128.235.178
```

Use the existing trusted host-key entry. The server has `psql` installed. The API environment file is owned by root with mode `0600`. The `charn` account cannot read it, and a non-interactive sudo check returned `a password is required`. No usable PostgreSQL client profile was found for this SSH account. A separately provisioned PostgreSQL read-only connection is needed to run the product review from this account.

## Release artifacts and deployment

### API

The preserved API releases include Linux archives such as `.deploy/api-7de0233.tar.gz`. The systemd unit starts the executable from `/opt/smartsofto/api`. The prior upload and extraction commands, service restart sequence, and rollback steps are unverified.

### Admin

The admin application is in `frontend/freshmooz-admin`. Its package defines `npm run build` for `next build` and `npm run start` for `next start`. The previous production artifact transfer, deployment directory, service name, and restart procedure are unverified.

### Storefront

The storefront application is in `frontend/freshmooz-web`. Its package defines `npm run build` for `next build` and `npm run start` for `next start`. The previous production artifact transfer, deployment directory, service name, and restart procedure are unverified.

### Next.js 16 build and runtime

Build both clients on Linux with a supported Node.js LTS release. Run `npm ci --include=dev --no-audit --no-fund` and `npm run build` from each application directory. Include the tracked `frontend/public` directory in staging because the storefront imports shared homepage media at build time. Preserve the adjacent `frontend/ui-core` package for the admin's local dependency. Confirm the admin build marker at `.next/BUILD_ID` and the storefront marker at `.next-local/BUILD_ID` before switching either service.

Run `npm run lint` separately because Next.js 16 runs type checking during builds and delegates linting to the ESLint CLI. Keep the existing production environment files in place. Supply the supported Node.js runtime to both systemd units during the approved cutover.

### Disk space and release retention

Before staging or activating a release, run `df -h /opt /var/www /var/lib` and `df -i /opt /var/www /var/lib`. Measure the staged and unpacked artifacts, dependency installation, backups and retained rollback copy on each target filesystem. Check that all of them fit at peak usage with room for production writes. After cleanup, aim for root filesystem usage of 65% or less. Preserve required recovery files when they prevent reaching that target.

Use `systemctl show -p MainPID -p WorkingDirectory -p ExecStart -p DropInPaths` for the three service units. Resolve the running processes' executable and working directory under `/proc`, then follow their runtime, package and release symlinks. Verify the release manifests and HTTP health before and after deleting obsolete artifacts.

Keep the active application directories, their supported Node.js runtime, local package dependencies and all recovery manifest and archive targets. For `45de340`, retain `/opt/smartsofto/releases/next16-5fb5f74` and the API archive, migration SQL, protected configuration and checksums it references in `coordinated-5fb5f74`. Until a second supported release is available, recover by restoring the verified `45de340` artifacts and preserving the current environment and additive schema. For subsequent releases, retain the last verified, security-supported, schema-compatible release with its runtime and dependencies before cutover.

Retire Next.js 14 builds from the rollback procedure. Removing the frontend systemd overrides would select legacy paths and is unsafe as a routine rollback. Keep protected environment files, PostgreSQL data, product media and verified backups outside release cleanup. Remove only positively identified, reproducible, unreferenced artifacts. Leave uncertain directories in place and record them for review.

## Backups and database migrations

- **PostgreSQL backups.** The previous backup command, secure connection mechanism, and backup destination are unverified.
- **Product media backups.** The API uses `ProductMedia:RootPath` for the filesystem media root and `ProductMedia:PublicBaseUrl` for serving URLs. The live root path, archive command, and backup destination are unverified.
- **EF Core migrations.** The deployment artifacts include Linux EF migration bundles such as `.deploy/efbundle-6736a6b-linux-x64` and an idempotent migration SQL artifact at `.deploy/production-idempotent.sql`. The exact prior production invocation, connection injection, and sequencing with backups are unverified.

## Health checks

The API exposes `GET /health/live` for process liveness and `GET /health/ready` for a bounded database connectivity check. `GET /health` aliases readiness. Responses report a coarse status and are uncached. Key registration must succeed before startup. The existing operator script also checks the public product read and the selected frontend routes. Live host routing and proxy behavior require controlled acceptance.

## JWT signing configuration

Before activating Phase 2, have the operator verify `JwtSettings__SecretKey` in the protected systemd environment at `/etc/smartsofto/commerce-api.env` without printing or copying the value. The API requires an explicit key of at least 32 UTF-8 bytes and rejects previously shipped keys, placeholders and trivial repeated values. For a new key, encode at least 32 cryptographically random bytes as Base64 and set the encoded text as the value. The API uses the text itself as the key. Keep the existing issuer and audience. Local development also requires an explicit key, which can be stored in .NET user secrets or a local environment override.

Keep the existing valid key unless rotation is required. Rotating it invalidates all outstanding JWTs. Customers with tokens issued before Task 11 must sign in again to receive a session claim bound to their current password. Staff tokens remain bound to the current Identity security stamp. After activation, check admin and wholesale sign-in, storefront sign-in and an authenticated request for each. The API looks up active accounts, active tenants and current roles in PostgreSQL when validating a bearer token. No migration is required. Rolling back to the previous API restores its earlier JWT and account checks.

New environments can set `BootstrapAdmin__Password` temporarily to provision the initial administrator, then remove it. Existing administrator accounts keep their passwords. If an account still uses the previously shipped bootstrap password, reset it through the existing administrator password workflow before cutover.

## Customer contact verification rollout

Both enforcement flags default to `false` in the API configuration. Use the existing root-only API environment file at `/etc/smartsofto/commerce-api.env` for production overrides.

| Environment variable | Production setup |
| --- | --- |
| `ContactVerification__RequireEmail` | Leave `false` for the initial release. Enable after verifying end-to-end email delivery and confirmation with the existing `Smtp__*` settings. |
| `ContactVerification__RequireMobile` | Leave `false` until a working `ISmsSender` provider adapter is configured and tested. The default sender reports SMS as unavailable. |
| `ContactVerification__HashKeyBase64` | Set through the secure environment file to a dedicated Base64-encoded secret of at least 32 random bytes. A key change invalidates outstanding codes. |

1. Take a verified PostgreSQL backup and a root-only copy of the API environment. Keep the current API and storefront releases for rollback.
2. Check for duplicate non-null `NormalizedEmail` values in `AspNetUsers`. Resolve any collisions before migration because password recovery looks up account emails globally. The migration aborts on a collision and leaves existing verification timestamps unset.
3. Apply `20261204182449_AddDeliveryZones` if pending, followed by `20261204191414_AddCustomerContactVerification`. Activate the API before the storefront so the verification endpoints are available when the new UI loads. Deploy the admin alongside the delivery-zone release if that release is still pending. Contact verification itself requires no admin UI release.
4. With both flags off, verify customer registration, sign-in, password recovery, profile access, and checkout. Test delivery, confirmation, resend limits, and password-confirmed contact replacement with dedicated accounts before enabling a channel. Verify the new-purchase guard and recovery of already accepted Razorpay payments.
5. To roll back enforcement, set both flags to `false` and restart the API. For an application rollback, restore compatible API and storefront releases. Keep the additive schema and verification records in place, and reconcile pending or captured payments before considering a database restore.

## Brevo transactional email

Email verification, email changes and password recovery use the existing SMTP sender and the shared `TransactionalEmail` layout. Keep account security mail in Brevo Transactional Emails and keep campaign templates, marketing links and marketing lists out of these flows.

Brevo adds `List-Unsubscribe` to transactional messages at the relay. The email body does not need an unsubscribe link. Brevo documents replacement with `List-Help` for eligible Enterprise accounts through its approval process. [Brevo header FAQ](https://help.brevo.com/hc/en-us/articles/19100260472850-FAQs-About-list-unsubscribe-and-list-help-headers-in-emails)

The layout adds no tracking pixels or tracking parameters. For full suppression of relay-added tracking, ask Brevo support to confirm whether it can disable transactional opens and click rewriting for the account. The dashboard’s **Settings → Automations → Transactional emails → Tracking** setting can anonymize transactional opens and clicks. It still collects aggregate engagement. After any provider-side change, inspect a received message for link rewrites and pixels, and verify the password reset link end to end. [Brevo tracking settings](https://help.brevo.com/hc/en-us/articles/11643306229906-Can-I-anonymize-the-tracking-of-opens-and-clicks-for-my-emails)

## Storefront customer sign-in and password reset

Deploy the API before the storefront for releases that introduce `/api/auth/customer`. The anonymous customer endpoints resolve the active tenant by `StorefrontTenantCode`, which defaults to `freshmooz`. New reset emails use `StorefrontBaseUrl` and put the account email and reset token in the URL fragment. The browser removes the fragment before rendering the form and sends the reset credentials only in POST bodies. Keep request-body logging and analytics capture disabled for the reset endpoints and page. Previously sent query-string links remain usable until their Identity token expires or the password changes, and their first request can still reach access logs. Verify that Brevo delivers reset links without click rewriting before enabling the new storefront flow.

### Customer transactional email

Apply the reviewed `20261217181254_AddCustomerEmailOutbox` and `20261217193850_ExtendCustomerEmailOutbox` migrations before activating the API, then activate the storefront. The migrations add the queue and its order, refund and invoice associations. Keep the additive schema during an application rollback to preserve delivery records. Registration uses the existing SMTP and contact verification hash settings. Contact enforcement and mobile verification retain their existing settings.

To start delivery after operator approval, set `CustomerEmails__Enabled=true` and configure `StorefrontBaseUrl` as the canonical FreshMooz HTTPS origin. The worker uses the existing Brevo SMTP sender with `Smtp__EnableSsl=true`. The setting controls delivery, so inspect the backlog before enabling it. Confirm the configured From domain in Brevo and use a controlled mailbox to confirm SPF, DKIM and DMARC alignment and check the final destinations of delivered shopping, order, invoice and reset links.

The first successful email verification queues the welcome message. Successful Razorpay fulfillment queues confirmation and invoice work. Confirmation attaches the eligible server-generated invoice when available. When it becomes available later, the invoice message directs the customer through the authenticated order page. A committed delivered or cancelled transition and each processed Razorpay refund queue their own notices. Dispatch email requires an authoritative dispatch event. Existing orders and refunds are eligible for future events as they occur. This release performs no historical backfill.

Order emails require an active, verified account and current ownership. Explicit temporary SMTP rejections are retried. A broken connection or interrupted send can leave the record in `Submitting`. Compare the submission time and recipient with Brevo's transactional logs. Requeue only when those records establish that the message was rejected or never accepted. An invoice attached to an ambiguous submission stays reserved until the submission is reconciled.

## FreshMooz support and grievances

Use the existing verified backup, migration approval and application activation procedure. Add `20261218190122_AddCustomerSupport` to the incremental idempotent SQL from the verified production baseline. Activate the API before the admin and storefront. Keep the preceding order, refund and delivery-phone prerequisites and approval gates. Retain the additive support structures during rollback to preserve customer requests and audit history. The migration performs no backfill.

The following optional API settings use the normal configuration providers. Publish only owner-approved and verified public information. Values apply to FreshMooz.

| Environment variable | Purpose |
| --- | --- |
| `Support__Email`, `Support__Phone`, `Support__WhatsApp`, `Support__Hours` | Public customer care contact and operating hours |
| `Support__GrievanceName`, `Support__GrievanceDesignation`, `Support__GrievanceEmail`, `Support__GrievancePhone` | Public officer block, shown when name, designation and at least one contact method are configured |
| `Support__StaffInbox`, `Support__AdminOrigin` | Approved internal support mailbox and `https://admin.freshmooz.com`. Configure both before accepting requests that require staff email alerts. |
| `Support__AcknowledgeHours`, `Support__ResolveDays` | Defaults are 48 hours and one calendar month from receipt. Optional shorter targets apply when a ticket is created. |

New account requests and staff replies, information requests and resolutions queue notices atomically with the ticket entries. Staff alerts cover new requests and customer replies or reopenings when an inbox is configured. Guests receive the reference on screen. Staff handle any guest follow-up through the approved mailbox after confirming what can safely be shared. Guest addresses are unverified. Keep order and account information in authenticated channels. The queue identifies overdue acknowledgement and resolution targets, retains the original deadlines on reopening, and counts resolutions from the last seven days. The first substantive staff response is recorded separately from automated receipt.

Support uses the shared `CustomerEmails__Enabled` delivery switch. Pending support emails accumulate while the worker is disabled. Review the backlog before enabling it. Account emails require current ticket ownership and a verified FreshMooz account address. Ambiguous SMTP outcomes remain `Submitting` and use the existing Brevo reconciliation procedure. Confirm the approved sender and inbox with a controlled mailbox after separately authorizing mail delivery.

Limit queue access to authorized staff, restrict exports and backups, and keep support form bodies, conversation text and guest addresses out of request logging and analytics. The operational database stores complaint text and guest email under standard application and database access controls. It does not automatically purge records. Approve a retention schedule covering conversations, internal notes, guest addresses, audit records and outbox rows, along with legal holds and access requests, before introducing any cleanup.

### Indian grievance requirements and owner decisions

Confirm the legal entity, e-commerce model, applicable seller disclosures and grievance officer appointment before launch. Under Rule 4 of the 2020 E-Commerce Rules, publish the entity's legal name, principal headquarters and branch addresses, website details, customer care contacts, and the designated officer's name, designation and contact details prominently. Staff must acknowledge consumer complaints within 48 hours and redress them within one month of receipt. The system records automated receipts separately from staff responses. The owner should document staffing and coverage for complaints from all channels. For entities within amended Rule 4(1), confirm the resident nodal officer or alternate senior designated functionary. [2020 E-Commerce Rules](https://consumeraffairs.gov.in/public/upload/files/E%20commerce%20rules_1732703966.pdf#page=9) · [2021 amendment](https://consumeraffairs.gov.in/public/upload/files/Consumer%20Protection%20%28E-Commerce%29%20%28Amendment%29%20Rules%2C%202021_1732704241.pdf#page=2)

Gazette notification G.S.R. 789(E) takes effect on January 1, 2027. The owner should approve prominent customer care and grievance contact disclosures, including email, landline and mobile details as specified, a process to give complainants a copy of the complaint as recorded by the grievance officer, and participation in National Consumer Helpline convergence. The authenticated ticket includes the submitted complaint, but staff still need an approved process to supply the officer's recorded copy to account holders and guests. Review the full amendment for provisions applicable to the seller and sales model. [2026 Gazette amendment](https://egazette.gov.in/WriteReadData/2026/276125.pdf?v=20261211043915#page=5) · [National Consumer Helpline](https://consumeraffairs.gov.in/index.php/pages/nch)

### Local support acceptance

1. Sign in as a fixture customer, open an order, and submit a missing-item request. Check the reference, history, order link and initial status. Repeat submission with the same operation ID and try the order and ticket from a different account.
2. Sign in as an authorized fixture administrator. Filter by reference, date and category. Assign or unassign the request, add a private note, reply, and request information. Confirm the private note only appears for staff. Verify that an overdue fixture shows the correct deadline.
3. Reply as the customer and confirm the ticket returns to the actionable queue. Resolve with a reply as staff, reopen as the customer, then resolve and close as staff. Verify order, invoice, cancellation and refund state in the associated order screen.
4. Open an enquiry while signed out. Submit a general or login question, check the on-screen reference, and verify the guest queue entry. Inspect all five fictional email previews and test signed-out sign-in return paths with a controlled local account.

## FreshMooz support and grievances

Use the existing verified backup, migration approval and application activation procedure. Add `20261218190122_AddCustomerSupport` to the incremental idempotent SQL from the verified production baseline. Activate the API before the admin and storefront. Keep the preceding order, refund and delivery-phone prerequisites and approval gates. Retain the additive support structures during rollback to preserve customer requests and audit history. The migration performs no backfill.

The following optional API settings use the normal configuration providers. Publish only owner-approved and verified public information. Values apply to FreshMooz.

| Environment variable | Purpose |
| --- | --- |
| `Support__Email`, `Support__Phone`, `Support__WhatsApp`, `Support__Hours` | Public customer care contact and operating hours |
| `Support__GrievanceName`, `Support__GrievanceDesignation`, `Support__GrievanceEmail`, `Support__GrievancePhone` | Public officer block, shown when name, designation and at least one contact method are configured |
| `Support__StaffInbox`, `Support__AdminOrigin` | Approved internal support mailbox and `https://admin.freshmooz.com`. Configure both before accepting requests that require staff email alerts. |
| `Support__AcknowledgeHours`, `Support__ResolveDays` | Defaults are 48 hours and one calendar month from receipt. Optional shorter targets apply when a ticket is created. |

New account requests and staff replies, information requests and resolutions queue notices atomically with the ticket entries. Staff alerts cover new requests and customer replies or reopenings when an inbox is configured. Guests receive the reference on screen. Staff handle any guest follow-up through the approved mailbox after confirming what can safely be shared. Guest addresses are unverified. Keep order and account information in authenticated channels. The queue identifies overdue acknowledgement and resolution targets, retains the original deadlines on reopening, and counts resolutions from the last seven days. The first substantive staff response is recorded separately from automated receipt.

Support uses the shared `CustomerEmails__Enabled` delivery switch. Pending support emails accumulate while the worker is disabled. Review the backlog before enabling it. Account emails require current ticket ownership and a verified FreshMooz account address. Ambiguous SMTP outcomes remain `Submitting` and use the existing Brevo reconciliation procedure. Confirm the approved sender and inbox with a controlled mailbox after separately authorizing mail delivery.

Limit queue access to authorized staff, restrict exports and backups, and keep support form bodies, conversation text and guest addresses out of request logging and analytics. The operational database stores complaint text and guest email under standard application and database access controls. It does not automatically purge records. Approve a retention schedule covering conversations, internal notes, guest addresses, audit records and outbox rows, along with legal holds and access requests, before introducing any cleanup.

### Indian grievance requirements and owner decisions

Confirm the legal entity, e-commerce model, applicable seller disclosures and grievance officer appointment before launch. Under Rule 4 of the 2020 E-Commerce Rules, publish the entity's legal name, principal headquarters and branch addresses, website details, customer care contacts, and the designated officer's name, designation and contact details prominently. Staff must acknowledge consumer complaints within 48 hours and redress them within one month of receipt. The system records automated receipts separately from staff responses. The owner should document staffing and coverage for complaints from all channels. For entities within amended Rule 4(1), confirm the resident nodal officer or alternate senior designated functionary. [2020 E-Commerce Rules](https://consumeraffairs.gov.in/public/upload/files/E%20commerce%20rules_1732703966.pdf#page=9) · [2021 amendment](https://consumeraffairs.gov.in/public/upload/files/Consumer%20Protection%20%28E-Commerce%29%20%28Amendment%29%20Rules%2C%202021_1732704241.pdf#page=2)

Gazette notification G.S.R. 789(E) takes effect on January 1, 2027. The owner should approve prominent customer care and grievance contact disclosures, including email, landline and mobile details as specified, a process to give complainants a copy of the complaint as recorded by the grievance officer, and participation in National Consumer Helpline convergence. The authenticated ticket includes the submitted complaint, but staff still need an approved process to supply the officer's recorded copy to account holders and guests. Review the full amendment for provisions applicable to the seller and sales model. [2026 Gazette amendment](https://egazette.gov.in/WriteReadData/2026/276125.pdf?v=20261211043915#page=5) · [National Consumer Helpline](https://consumeraffairs.gov.in/index.php/pages/nch)

### Local support acceptance

1. Sign in as a fixture customer, open an order, and submit a missing-item request. Check the reference, history, order link and initial status. Repeat submission with the same operation ID and try the order and ticket from a different account.
2. Sign in as an authorized fixture administrator. Filter by reference, date and category. Assign or unassign the request, add a private note, reply, and request information. Confirm the private note only appears for staff. Verify that an overdue fixture shows the correct deadline.
3. Reply as the customer and confirm the ticket returns to the actionable queue. Resolve with a reply as staff, reopen as the customer, then resolve and close as staff. Verify order, invoice, cancellation and refund state in the associated order screen.
4. Open an enquiry while signed out. Submit a general or login question, check the on-screen reference, and verify the guest queue entry. Inspect all five fictional email previews and test signed-out sign-in return paths with a controlled local account.

## Storefront promotions rollout

1. Take a verified database backup and retain the previous API, admin and storefront releases. Apply `20261205030129_AddStorefrontPromotions` after the delivery and contact-verification migrations. The migration records completed and captured Razorpay checkouts without creating coupon redemptions or changing their accepted prices. Historical order sources without a reliable storefront marker require review before enabling first-order campaigns.
2. Activate the API before the admin and storefront. Keep `Promotions__EnableIntroductoryCampaigns=false` until end-to-end email and SMS verification both work. The API also requires a configured SMTP sender, a working SMS provider adapter, the OTP secret, and a separate promotion identity secret before intro campaigns can be activated. The current default SMS sender reports unavailable.
3. Set `Promotions__IdentityKeyBase64` in the protected API environment file to a dedicated Base64-encoded secret of at least 32 random bytes. Provision it before taking new orders so verified contact and household fingerprints can be recorded while introductory campaigns are still disabled. Back up the key separately under the same access controls. Confirm a key migration procedure before rotating it, since existing fingerprints depend on the original key.
4. Verify a general campaign through cart, checkout, Razorpay test payment, order history and invoice totals. Verify a no-coupon checkout and a resumed checkout after a pricing change. Confirm stock, GST snapshots, consolidated invoices and the admin redemption counts. Reconcile any still-payable pre-rollout checkout orders before enabling introductory campaigns.

For first-order checks, the purchase ledger stores keyed tenant-specific fingerprints and internal identifiers. Released reservations have their fingerprints cleared. Keep completed and captured evidence while first-order rules depend on it, including after cancellations or refunds. Review retention with the data owner when introductory campaigns are retired. Restrict access to the ledger and key, and keep raw contact or address details out of exception reasons. Legacy checkouts have accepted shipping snapshots where recorded, but their original verified contact values may be unavailable.

A failed Razorpay payment attempt leaves its order potentially payable. The admin release action reconciles against the persisted gateway creation fence and releases only reservations proven never sent to Razorpay. Orders already issued to Razorpay or with uncertain submission stay reserved pending reconciliation. [Razorpay Orders API](https://razorpay.com/docs/api/orders/fetch-with-id/)

Delivery waivers produce a zero delivery charge. The campaign dashboard counts waived orders and reports booked merchandise discounts separately. Positive delivery charges remain disabled pending a decision on GST classification, rate and invoice presentation.

For application rollback, deactivate campaigns and allow the promotions-capable API to reconcile outstanding gateway orders first. Keep the additive migration and accepted snapshots in place so captured payments and audit history can still be recovered.

During reconciliation, match the checkout receipt to the Razorpay order and review its payment attempts. Resume a captured checkout through the existing verification or webhook flow using its accepted snapshot. Keep the reservation when gateway submission is uncertain or the order can still accept payment. A failed attempt or elapsed time alone provides insufficient evidence to release it.
