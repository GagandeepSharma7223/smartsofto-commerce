# Coordinated Commerce release on the shared droplet

Use one reviewed and pushed main revision. Both targets reuse the Windows-built self-contained Linux x64 API. Next.js embeds public endpoints, so the WSL2 builder caches separate QA and production frontends. No service builds on the droplet. Never copy a QA archive into the production stage.

## One-time prerequisites

- Point the A records for `qa.freshmooz.com`, `qa-admin.freshmooz.com` and `qa-api.smartsofto.com` directly at the existing droplet. Remove conflicting AAAA records unless the same IPv6 controls are deliberately provisioned. Keep the existing production records. Use DNS-only routing with direct client addresses. Never allowlist a shared reverse proxy or CDN.
- Keep TCP 80 reachable for Let's Encrypt HTTP-01 and TCP 443 for QA HTTPS. The droplet needs its existing Certbot executable. Nginx must load `/etc/nginx/conf.d/*.conf` and have no conflicting QA virtual hosts. Internal application and database ports stay private. Have a contact email for the dedicated QA ACME account.
- Retain the existing pinned SSH host and `charn` deployment identity. Verify its host key independently. Both uploads use the same SSH destination with environment-specific filenames. The account uploads only. The authorized operator activates from the root console.
- Have the approved tester public IPv4 addresses and dedicated Razorpay test credentials available. If enabling the test webhook, also have its independent secret in the operator's password manager. Enter them only at the console prompts. Never reuse production credentials or data. Use a long random alphanumeric webhook secret. Choose webhook access only if approved. If enabled, configure the test account endpoint `https://qa-api.smartsofto.com/api/checkout/razorpay/webhook` with the same test webhook secret. The proxy admits signed POST requests on this exact route. The existing API verifies the payload signature. Other QA routes require the approved IPs or local loopback. An allowlisted egress IP authorizes everyone sharing it at the network boundary. Use designated tester or VPN egress only. Normal application authentication remains required.
- The host needs systemd with cgroup v2, Ubuntu PostgreSQL 15+ server and client binaries, Nginx, OpenSSL, Python 3, standard Linux operator tools and the existing API native dependencies. The QA setup reads the installed PostgreSQL major version through the production socket. It does not alter its cluster. Ensure the QA names, accounts and ports below are unused.
- **Production only, before its approved window.** Verify the root-owned regular file `/etc/smartsofto/commerce-environment` is mode 0644 with the single value `production`. If absent, have the operator install it after verifying the machine. Require a single explicit `Razorpay__RefundSubmissionEnabled=false` and `Promotions__EnableIntroductoryCampaigns=false` in the production API environment. The QA setup never edits those files. Confirm the actual migration history, compatible rollback artifacts, financial sign-off and key recovery before any production change.

## Two commands per target

Run from the Windows repository root after approving and pushing the automation revision. PowerShell checks HEAD, local main, a clean tree and live origin/main. It handles the pinned SDK, verified Node archive, Git bundle, WSL2 fast-forward, build reuse, incremental SQL and checksummed upload. Omit `-Upload` to package only. The command is saved at `.artifacts/commerce/<commit>/<target>/DEPLOY-COMMAND.txt`.

**QA browser access**

The QA hosts share a certificate. A request on a sibling QA host's TLS connection gets HTTP 421 before proxying. The browser can retry on a new connection with matching SNI. Other mismatches still get 403. Matching requests still require an approved tester IP except for the existing signed webhook route. Verify storefront to Admin and Admin to storefront in a single browser session with HTTP/2 enabled. Keep the installed QA Nginx configuration, its deployment copy and any webhook recovery templates consistent.

Phase 8 access check (23 December 2026 UTC). Direct requests were 200 from the existing tester address, while a Chromium session reusing the storefront HTTP/2 connection received 403 on both Admin routes. The reverse order reproduced the issue. The regular fieldbook browser uses `--disable-http2`, so verify this separately in a normal browser. After the QA-only repair, the anonymous Chromium checks in both orders passed in 14.4 s. Admin rendered the sign-in form on both routes, storefront products loaded and API readiness returned 200. Unapproved addresses still received 403. QA access logging remained off.

For a local template check in Ubuntu, run `bash -n scripts/commerce-qa.sh` and render both webhook states using `export COMMERCE_TARGET=qa; source scripts/commerce-target.sh; source scripts/commerce-qa.sh; for webhook in no yes; do qa_nginx 192.0.2.1; done`. The six sibling rejections are the only changes to each generated configuration. On the host, `nginx -t` passed before `systemctl reload nginx`. QA recovery copies are retained in the root-only QA configuration directory. No application restart or release change.

**First QA install**

Run from local PowerShell after approval, commit and push.

```powershell
./Deploy-Commerce.ps1 -Target qa -Commit (git rev-parse HEAD) -Baseline 0 -Upload
```

Paste the **single command printed by PowerShell** into the authorized DigitalOcean root console. This includes first-time setup, protected prompts for provider credentials, automated HTTPS issuance and renewal validation, QA PostgreSQL and services, proxy validation, backup, migration, activation and checks. The command includes the actual hashes and commit. Do not reconstruct it or use a prior release's command. Before approving migration, protect the newly generated QA key ring with a separate encrypted backup and verify recovery. Keep the database backup apart from the key. First installation has no earlier QA application to restore. After success, use the root-only `/etc/freshmooz-qa/tester-credentials` to transfer the generated passwords for `admin@example.invalid` and `customer@example.invalid` through your approved secret manager. Rotate the passwords and remove the file. The application seeds Example QA Dairy, an online `QA-SAMPLE` product with 20 units of opening stock, and a test delivery zone for PIN `122001`. Use fictional order details and the Razorpay sandbox.

Expect HTTP 200 over verified HTTPS for the QA API `/health/ready`, Admin `/login` and Storefront `/` from the operator's loopback probes. The production API readiness, Admin login and Storefront home must also return 200 before and after, with the same production application PIDs. An approved tester should reach the QA pages from an allowlisted address. Other clients receive HTTP 403 on QA HTTPS, except the approved signed test webhook. Ordinary requests on QA HTTP receive 404.

**Recover an interrupted first QA activation**

Keep the existing QA database, configuration, certificate and key ring. Read the actual latest migration and verify the original handoff digest and backup before selecting recovery. Example below uses variables containing the verified values and replacement commit.

```powershell
./Deploy-Commerce.ps1 -Target qa -Commit $release -Baseline $qaBaseline -RecoverQaCommit $priorRelease -RecoverQaHandoff $priorDigest -Upload
```

The generated command binds recovery to the first QA release and verified handoff. It requires no previously completed QA cutover and a full match between the recorded and current migration history. If the old API files match its verified archive, they are retained in the old release stage and the original QA placeholder is restored. The replacement creates a fresh backup of the already-migrated QA database. A normal activation creates receipts only after health and runtime identity checks pass. The QA operator now waits up to 150 seconds for API readiness or frontend health and stops early if the service fails or production health changes. A failed activation with a successful rollback retains the failed candidate for inspection and permits the same handoff to retry.

For an existing QA deployment using an independently configured test webhook secret, add `-EnableQaWebhook` to publish the exact Razorpay route after release health checks. Other QA routes retain the tester allowlist. In the Test Mode dashboard, subscribe to `payment.captured`, `payment.failed`, `refund.created`, `refund.processed`, and `refund.failed`. The handler also accepts `refund.speed_changed` if needed. `order.paid` is currently ignored and is unnecessary for fulfillment. Deliver to `https://qa-api.smartsofto.com/api/checkout/razorpay/webhook`. Transport the QA webhook secret privately, never in chat, Git or logs. If QA and production share Razorpay test API credentials, the provider sends account-wide Test Mode events. An independent signature secret and the checkout lookup in the selected environment’s database protect local writes. Separate test accounts are required for provider-level isolation.

**Subsequent QA**

```powershell
./Deploy-Commerce.ps1 -Target qa -Commit (git rev-parse HEAD) -Upload
```

Enter the verified QA baseline, then paste its new generated command into the root console. Record the full QA revision and complete [acceptance](PRODUCTION_READINESS.md#end-to-end-acceptance). Include actual tester access, negative access, fixture payments, webhook reconciliation, media and stock handling. Use fictional data only. SMTP and the customer outbox stay off. Test email content through the mocked suite.

**Production after QA acceptance and approval**

```powershell
./Deploy-Commerce.ps1 -Target production -Commit (git rev-parse HEAD) -Upload
```

Use the same release workspace and exact accepted commit. Supply the verified production baseline. Paste the generated **production** command in the root console. The coordinator checks the matching QA upload, activated release, API archive and frontend targets. The operator confirms actual acceptance before production migration. If main advanced, stop and qualify the new revision. Each target may have a different baseline. To avoid the baseline prompt, add `-Baseline <verified-last-migration>`. Use a read-only connection to the selected database to obtain the ID. The full ordered history is checked before writing.

```sql
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1 DESC LIMIT 1;
```

Review generated SQL and hashes before proceeding. The exact prompts substitute the printed values into `upload <target> <commit> <manifest-digest>`, first-time `setup qa <commit>`, `deploy <target> <commit> <manifest-digest>`, production-only `accept qa <commit> <api-archive-sha256>`, `prepare <target> api <commit>` and `activate <target> <app> <commit> <archive-sha256>`. Quiesce only the selected environment's writers. The production approval includes a separate maintenance window, verified encrypted key recovery, reviewed backups and [launch gates](LAUNCH_CHECKLIST.md#task-15-operating-procedure-for-approval). See [phone backfill](DEPLOYMENT.md#delivery-phone-encryption-cutover). No scrub, refund automation, campaign or SMS activation is part of deployment.

## Isolation and capacity

| Resource | QA | Production |
| --- | --- | --- |
| Services | freshmooz-qa-api, freshmooz-qa-admin, freshmooz-qa-web, freshmooz-qa-db | Existing smartsofto-commerce-api, freshmooz-admin, freshmooz-web and PostgreSQL |
| Loopback API, admin, web | 6079, 3101, 3100 | Existing API, 3001, 3000 |
| PostgreSQL | freshmooz_qa database and login, fmq-db peer, port 55432, /run/freshmooz-qa-db | smartsofto_commerce, smartsofto, 5432, /var/run/postgresql |
| Applications, releases, backups | /opt/freshmooz-qa/{api,releases,api-backups} | /opt/smartsofto/{api,releases,api-backups} |
| Environment, JWT, phone ring | /etc/freshmooz-qa | /etc/smartsofto |
| Media and isolated database storage | /var/lib/freshmooz-qa/{product-media,pgdata} | /var/lib/freshmooz/product-media and existing cluster |

The QA database runs the installed PostgreSQL binaries with its own small data directory and service. This avoids production grants, authentication changes or restarts. Only the QA vhosts are added to the shared Nginx. The operator checks production TLS health and process IDs before and after QA work. A production discrepancy stops the workflow. The QA frontend units resolve QA hosts through a private hosts-file mount for server-rendered requests. QA and production share the pinned runtime version with separate installation paths.

The 1 vCPU, 2 GB RAM, 50 GB SSD droplet is for limited QA concurrency. The QA slice caps CPU at 35%, starts memory throttling at 576 MiB, caps memory at 704 MiB and limits tasks to 192. PostgreSQL uses 32 MiB shared buffers and at most 14 connections. QA checks 960 MiB available plus existing slice use and at least 256 MiB available. Allow 5 GiB disk headroom in addition to actual archive expansion and backup estimates. The scripts report free memory, load, disk, inodes, slice consumption and memory events. Review `systemctl status freshmoozqa.slice`, `systemd-cgtop` and `cat /sys/fs/cgroup/freshmoozqa.slice/memory.events` during the first hosted run. If pressure, OOM kills or production latency appear, pause QA and reassess. Avoid parallel heavy QA and production activity. Do not reduce guards to force a cutover.

## QA certificates and renewal

First-time setup verifies that the three names resolve directly to the droplet. It adds a QA-only HTTP vhost that serves only the ACME challenge and uses the installed Certbot executable in webroot mode. It checks certificate expiry and hostname coverage, then tests the isolated lineage against Let's Encrypt staging. Nginx configuration is tested before reload. The final HTTPS health checks verify the trusted certificate for each hostname.

QA's Certbot account, certificate and renewal configuration live under `/etc/freshmooz-qa/letsencrypt`. A completed dedicated lineage is reused on resume. Certificates and renewal jobs in the existing production Certbot directories are left in place. The service timer `freshmooz-qa-certbot.timer` checks the QA lineage twice a day. Its deploy hook validates Nginx and reloads it only after QA renewal. Keep the QA HTTP challenge vhost, DNS and port 80 available.

On a failed setup, fix the reported DNS, HTTP routing or Certbot issue and rerun the same handoff. Preserve the QA certificate files and QA install marker. For renewal troubleshooting, review `journalctl -u freshmooz-qa-certbot.service`. After correcting the problem, run the QA-only renewal service from the root console. It renews only if due.

```bash
systemctl start freshmooz-qa-certbot.service
```

## Recovery, cleanup and QA-only reset

Local preparation reports Windows C: free space and warns below 20 GB. Ubuntu coordination and direct PowerShell builds take the same exclusive lock for checkout synchronization and artifact preparation. A competing operation stops with a lock error and can be retried. Leave the lock file in place. The operating system releases the lock when its owner exits.

Each build owns a separate `.build.<id>` workspace so tools left running after an interruption cannot write into a retry's workspace. The builder removes its intermediates and publishes the archive and manifest together after success. It keeps failed workspaces for diagnosis. Coordinated preparation reuses verified output and preserves older partial output in an `.incomplete.<id>` directory.

After verifying the deployed handoff and completing acceptance, run the local cleanup command printed by the upload step. `.\Deploy-Commerce.ps1 -Target <target> -Commit <commit> -AcceptLocalHandoff <handoff-digest>` checks the local upload receipt and asks for acceptance of that exact handoff before removing the generated staging copy. Verified archives, manifests, current and rollback releases, and server backups remain available. The command operates locally.

- Stop at the first failure. Retain the original upload, handoff, stage, verified backup and key material. Repeat the same PowerShell command with the same baseline after a build or upload interruption. Complete archives are checked and reused. Incomplete builds are moved aside. Paste the same generated server command after an interruption with verified state. It resumes completed stages and rejects partial or inconsistent activation. Never discard the QA install markers, overwrite an unknown existing unit or reuse a stage for another revision.
- If the QA proxy fails validation, inspect the rejected QA site and certificate. No reload is attempted on invalid configuration. If a reload affects production checks, the coordinator attempts to withdraw only the new QA vhost and reload a validated configuration. Stop and check production before retrying. Never restart production applications to repair QA.
- If a migration or activation fails, inspect the selected service, history and rollback files before resuming. Keep writers stopped if schema or encrypted data compatibility is uncertain. An approved application rollback uses the **currently activated commit** and the corresponding stage. Reverse order is storefront, admin, API. Example for one QA application after separate approval, with `commit` set to its full revision:

```bash
COMMERCE_TARGET=qa bash "/opt/freshmooz-qa/releases/commerce-$commit-storefront/commerce-production.sh" rollback storefront "$commit"
```

For production use the production stage under `/opt/smartsofto/releases` with `COMMERCE_TARGET=production`. Never roll back to a reader that exposes private support actions, loses encrypted phones, ignores holds or incorrectly restores stock. Database restore requires separate approval and financial reconciliation. First QA failure has no previous executable. Preserve evidence, keep the failed service stopped and resolve incomplete state before retrying.

- Subsequent releases automatically preview cleanup. Review the printed environment-specific cleanup command after acceptance, then approve `cleanup <target> <commit>` only for the expected candidates. Active and immediate rollback targets, references, verified backups and runtimes are retained. Coordinated handoffs and upload tar files are reported separately and retained. No automatic deletion on a successful deployment.
- The destructive reset is optional and separate from deployment. With the current approved QA SHA in `commit`, first use the command below with `--plan` appended. The actual operation requires `reset qa freshmooz_qa <commit>` and issues new fictional account credentials in the same root-only file.

```bash
COMMERCE_TARGET=qa bash "/opt/freshmooz-qa/releases/commerce-$commit-api/commerce-production.sh" reset api "$commit"
```

The reset verifies the service identity, active release, dedicated socket, PostgreSQL data directory, port and SQL checksum. It stops QA applications, creates and verifies a timestamped backup, and recreates only the QA public schema in a single transaction. Existing media is retained. On error keep QA stopped until the database and backup are verified. Recheck the fictional fixtures and repeat QA acceptance. There is no production reset mode.
