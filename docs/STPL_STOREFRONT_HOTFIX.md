# FreshMooz STPL storefront review

Approved public identity changes and storefront-only release. The deployment baselines below were verified before activation.

## Confirmed live state

| Environment | API | Admin | Storefront | Database migrations |
| --- | --- | --- | --- | --- |
| Production | `bea15b529ccb6ece721c3f7ec1a2d530012e2c09` | same | same | 40 through `20261218204513_AddInvoiceNumberSequence` |
| QA | `8023843732d67ce2eb32351ad86ef90374b7040f` | same | same | 43 through `20261219013005_AddDairyOperations` |

Running API files matched their rollout hashes. Admin and storefront working directories matched their release markers. GitHub main is `dfc40743adca7bfc5ae62ef66f4189a7f899bc64`. Production API, Admin and storefront PIDs were 788, 773 and 776. Preserve existing revisions and process identities outside the selected storefront. Both environments have automatic refunds and introductory campaigns disabled.

### Anonymous accessibility findings

- DigitalOcean authoritative servers and the sampled public resolver returned apex A `178.128.235.178`, with no apex AAAA. They returned NXDOMAIN for `www`. Apex HTTP redirects to HTTPS with path and query preserved. The seven requested apex identity and policy routes returned HTTP 200 on the workstation; the independent web checker loaded the homepage, but could not verify the About and Contact routes. The STPL network and an India-based probe remain unverified.
- The current Let's Encrypt apex certificate is valid through 10 February 2027 and covers only `freshmooz.com`. A pinned connection to the droplet confirmed hostname validation fails for HTTPS `www`. Plain HTTP `www` reaches an existing Nginx fallback returning 404. Thus DNS alone would leave two public failures.
- Nginx listens on 80 and 443. The QA no-index header stays in place. Apex TLS chain validation and public API readiness passed. Sampled API/storefront journal warning/error counts were zero over the last 24 hours. At the time of the baseline check the droplet had about 868 MiB available RAM and 32 GiB free disk. These are snapshots. Network-provider firewall rules and STPL routing were not independently verified.

### Proposed www correction

1. Publish only a `www` CNAME pointing to `freshmooz.com.` in the existing DigitalOcean zone. Leave the apex and DNS for email, APIs, payments and QA in place. Confirm authoritative and public resolver answers.
2. Split `www` from the existing apex vhosts. Keep the current apex TLS lineage and HTTPS proxy. Put a dedicated `www` HTTP server on the existing Nginx listener. Serve ACME HTTP-01 from a dedicated webroot and return 301 to `https://freshmooz.com$request_uri` for other requests.
3. Issue a separate renewable Let's Encrypt certificate for `www.freshmooz.com` with Certbot webroot. Add the dedicated TLS vhost returning the same 301. Validate each configuration with `nginx -t` before reload. Verify apex, www, path/query preservation, TLS and the dedicated renewal dry run. Restore the saved Nginx file if any required health check fails. If necessary, remove only the newly created alias after an unsuccessful infrastructure rollout.

No DNS mutation access was exercised or confirmed during read-only preparation. References for the proposed operations are the [DigitalOcean record guide](https://docs.digitalocean.com/products/networking/dns/how-to/manage-records/) and the [Certbot webroot and renewal guide](https://eff-certbot.readthedocs.io/en/stable/using.html).

## Proposed public text and scope

**About Us**

> FreshMooz is an online shopping platform operated in India by Standard Paneer Gurugram, a proprietorship of Bhupinder Singh Bali. It offers dairy products, traditional foods and everyday essentials.
>
> Customers can browse available products, place orders and get delivery and customer support through FreshMooz.
>
> Standard Paneer Gurugram manages Indian retail operations, including order fulfilment, delivery and customer support.

**Footer and policy identity:** FreshMooz is operated in India by Standard Paneer Gurugram.

**Contact Us:** Brand FreshMooz. Indian operator Standard Paneer Gurugram. Proprietor Bhupinder Singh Bali. GSTIN 06DBRPS5510N1ZZ. House No. 3, Mohyal Colony, Sector 40, Gurugram, Haryana – 122001, India. Official website https://freshmooz.com. Existing support enquiry and account support routes remain available.

The production seller matched the supplied business name and GSTIN. The stored address includes an additional landmark. The owner approved the supplied public address above and instructed that the seller and invoice records be preserved. No approved FSSAI licence number was found in this review. The public explanation describes the operating relationship.

Both candidates update public identity, contact navigation, empty homepage section handling, sitemap/robots and explicit environment API binding. The production worktree is based on the live production SHA. Its changes are limited to the storefront. Main retains its current Tasks 13–15 code and QA test history. Checkout, payment, refund, inventory, authentication, database and policy rules remain on their respective baselines. No migrations are packaged. QA remains separately configured and retains O0001.

## Build, release and rollback controls

- Review-only WSL builds are under `.artifacts/stpl/preview-assets`. They are based on the respective local worktrees, with the correct API origin and an archive checksum. Review builds carry no published commit identity and cannot be activated as operator releases.
- After approval, publish the exact production hotfix branch and main candidates without rewriting history. Use `commerce-stpl-prepare.sh` in a clean Linux checkout of each published commit. It verifies the GitHub ref, scope, Node checksum, shared WSL lock, opposite API origin exclusion, manifest and archive digest. Check the exact resulting serving payload before upload.
- Activate the approved QA storefront first using the existing environment-bound operator, then verify its public identity and its unchanged QA API/Admin health, database history, and O0001. Record the exact QA storefront SHA and archive digest. No coordinated API or Admin rollout is needed.
- The production-only `--stpl-storefront` option accepts only `activate storefront`. The approved controlled operator requires a root-owned `stpl-storefront-acceptance` file in the production stage containing `stpl-storefront <production-commit> <production-archive-sha> <qa-storefront-commit> <qa-archive-sha>`. Create that record only after verified QA deployment and isolated acceptance of the exact production candidate. The operator checks the approved production baseline, currently running QA storefront, stage artifacts and SHA-256, API environment, verified backups and service health. The standard same-commit QA gate still applies to ordinary production releases.
- The production activation confirmation includes the exact production commit and archive digest. Keep the existing release directory and drop-in for rollback. Only the selected storefront restarts. Nginx reloads only for the separately approved host correction. The existing rollback path restores the prior storefront drop-in and checks health if activation fails. Check API/Admin and QA PIDs and health after the operation. No database restore is part of an application rollback.

## Local verification

Both WSL production builds and TypeScript checks passed. The production-baseline storefront passed 9 regression tests and QA passed 17. Targeted ESLint reported five existing React hook warnings per candidate and zero errors. Scans of compiled browser and server files found no opposite-environment API URLs. Preserve the explicit environment API setting when producing the published candidates.

Chromium checked nine routes on each candidate at 1440, 390 and 360 pixels. It checked identity text, About and Contact navigation, contact enquiry presence, empty section behavior and viewport overflow. The local preview gallery is `.artifacts/stpl/preview-assets/index.html`. This visual pass used localhost and did not submit a storefront order or customer enquiry.

Bash syntax and both existing storefront dry runs passed. Disposable release checks rejected wrong target, branch, commit, unpublished SHA, scope, dirty workspace and concurrent build. A mocked storefront rollback restored the previous configuration and restarted only the mocked storefront service. Root-host acceptance and the SHA-bound deploy and rollback remain gated by approval.

The source-free production preview archive was unpacked and booted separately. Its Contact route, both anonymous checkout routes and the production and QA robots responses passed smoke checks. The mocked STPL acceptance gate rejected a changed QA archive and an overly permissive acceptance record. The final read-only hosted check confirmed O0001 and unchanged production process identities.

| Runtime preview archive | SHA-256 |
| --- | --- |
| `production-runtime-preview.tar.gz` | `78f5f41f78b6947c9c6391e4b77340e01fca7bd88d1b6537c95964c020a1d3a5` |
| `qa-runtime-preview.tar.gz` | `978d22fb3d8ad7274a777e06e48ec3f369c1471b84116a6b387f24d143be5b15` |

## STPL evidence after publication

- Verify the anonymous home, About and Contact routes, www redirects and TLS. Save dated desktop and mobile captures. Obtain an independent India-based check.
- The public pages are https://freshmooz.com, https://freshmooz.com/about and https://freshmooz.com/contact. Confirm with STPL whether the website evidence meets their request. Keep any domain or registration documents private until separately approved for submission.

**Draft email, for review only**

Subject: Request to reconsider the FRMOOZ sender header

Hello STPL team,

Please reconsider our request for the FRMOOZ sender header. The FreshMooz website now identifies Standard Paneer Gurugram, the proprietorship of Bhupinder Singh Bali, as the operator of FreshMooz in India. Its About and Contact pages show the relationship and business information.

- https://freshmooz.com
- https://freshmooz.com/about
- https://freshmooz.com/contact

Please let us know if you require additional supporting documents. Thank you.
