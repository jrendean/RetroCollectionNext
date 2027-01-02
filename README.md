# RetroCollectionNext

[Contributor rules](docs/CODEX_NOTES.md) · [Dependencies and assets](docs/THIRD_PARTY.md) · [CI and production](.github/workflows/catalog.yml)

## Verification and delivery

Use .NET 10, Node 24 and PowerShell. Restore with `dotnet restore RetroCollectionNext.slnx --locked-mode` and `npm --prefix web ci --ignore-scripts`. Run `dotnet test tests` for an offline API unit pass. For the full Windows test run, have Edge and the WSL container runtime available, move any previous work/coverage folder aside, run `npm --prefix web run coverage`, then launch Aspire in a separate terminal with `dotnet run --project apphost -- --Verify=true`. Verify that the **checks** resource exits successfully. Run `./tests/check-coverage.ps1` from the repository root. The Aspire test branch uses temporary SQL and blob resources and the isolated loopback port. Stop that AppHost when finished.

Open a pull request against main. The Verify job installs locked dependencies, audits, builds the solution, runs xUnit, an isolated SQL Server and Azurite, and drives Chromium using synthetic data. Coverage must reach 80% independently for the API and client. See the Actions summary for counts. The CI production build uses the normal Vite entry point. The dedicated test site under work/ is instrumented separately.

A successful main run produces a release ZIP. The production job checks the current main commit, signs in via GitHub OIDC and deploys that ZIP to the existing App Service. Inspect both public hosts and perform the private owner check after significant changes. For rollback, revert the change in a new pull request and rerun the workflow. Confirm schema compatibility first. The separately authorized infrastructure and schema scripts below are for provisioning, outside the routine release path.

## Public home and private catalog

[RetroCollection](https://retrocollection.app/) stays on the public welcome page for both visitors and the owner. **Try the demo** opens the separate sample catalog. **Sign in** opens [the owner catalog](https://retrocollection.app/catalog) through the tenant's Microsoft sign-in. Only the configured tenant and owner object ID in the verified identity are accepted. New sign-ins always return to the fixed `/catalog` route. The same URL opens the inventory directly with a valid owner cookie. The trusted Aspire trial still opens the local inventory at `/`.

The catalog’s left menu contains collection, system and backup commands. The monitor wordmark links back to the website. The round account button shows a Microsoft profile photo when available and initials otherwise. Open it to see the owner's name. **Sign out** ends this site's session and returns to the landing page. Other Microsoft apps retain their sessions. The next visit to the signed-out catalog requires explicit Microsoft sign-in. The owner can also sign out on the landing page.

The default owner session lasts up to eight hours, including while active. Browsers may discard the session cookie when closed. On a private device, sign in, open the account circle and check **Stay signed in for 7 days on this device**. The catalog shows the local expiration time. The encrypted cookie lasts at most seven days from the original sign-in, even after repeated visits. Unchecking switches back to a browser session for at most eight more hours within that same limit. Signing out clears the choice. Each browser and device opts in separately. The Microsoft directory profile used by the app can have a different picture from a personal Microsoft account. Check the directory photo on [My Account](https://myaccount.microsoft.com/) and sign out and back in after it updates.

At sign-in Microsoft may ask for delegated **User.Read** permission. After validating the owner, the server requests a 96×96 JPEG from [Microsoft Graph](https://learn.microsoft.com/en-us/graph/api/profilephoto-get?view=graph-rest-1.0) and discards the access token. It holds the thumbnail in memory for up to the session lifetime and removes it on sign-out. A cache miss shows initials until the next sign-in. Use `/catalog?photo=off` to sign in with initials only if consent is unavailable.

Both sites use the same monitor icon and publish a site-wide exclusion in `/robots.txt`, HTML robots directives, `X-Robots-Tag` response headers and a text and data mining reservation at `/.well-known/tdmrep.json`. These requests depend on client cooperation. Content already indexed may require a search engine removal request. Public resources can still be copied. Owner verification protects every hosted private asset, original, export and API.

Search by catalog number to find a particular copy. Select the item and open **History** to see its catalog ID. Cards and lists use human-readable labels.

## Managing dropdowns

Open **Navigation menu → Manage dropdowns** and choose a field such as **Motherboard · Expansion slots**. Use **Add value** even before creating an item. Choose a saved option to rename it, combine it with another option or remove it. Review the affected items before confirmation. Deleting an in-use option clears that field on those active items and records the change in their history. Locations and manufacturers apply across active items. Specifications are scoped to one item type. Archived history stays intact. If a shared model has archived copies, restore them or unlink the active copies before changing shared fields.

The owner's SQL table `dbo.DropdownValues` supplies the editable options. The initial migration reads the installation data file and active catalog once. Later upgrades preserve deleted and renamed options. The item editor and system builder use the SQL list, and new values saved with an item join that list in the same transaction. The separate browser demo starts from sample lists and saves edits in its tab. Rules for collection compatibility, status and condition still apply. ZIP exports include the dropdown table. Earlier backups initialize their lists on local import.

In **Inventory**, **Create system** and **Archive & trash**, use **Has photo → No photo** to find records without their own pictures. Choose **Has photo** for records with pictures. The inventory export follows the filter.

## Interactive public demo

[Try the demo](https://demo.retrocollection.app/) in a fresh tab. It starts with fictional items. Reset demo restores those examples. Edits and reduced photo previews live in sessionStorage on the demo origin. Reload keeps changes. Close the tab or reset before sharing a device. Browser storage limits apply. Research uses fixed fictional examples, and the demo omits private backups, restore and account operations.

The browser demo and App Service use the same `web/public/favicon.svg`, `robots.txt` and `tdmrep.json`. Check their contents, the legacy `/favicon.ico` fallback, the rendered copyright and both sites’ response headers after a release. The Free demo has a locked Static Web Apps configuration. For an approved policy file update, limit the configuration update window to the reviewed main release and re-lock as soon as the new policy is installed. Confirm the resulting public headers and existing API denial. A normal code-only deploy keeps the configuration lock.

Both builds enter through `web/src/main.tsx` and reuse collection policy, validation, editors, navigation and all collection views. Only the demo build substitutes `web/demo/transport.ts` for the authenticated HTTP transport. Add new operations to both implementations and extend the same Playwright journey in `web/catalog-flow.cjs` when changing inventory behavior. The demo has no API or sign-in dependency. Keep fixtures and pictures intentionally synthetic. Never copy a backup into the static tree.

From the repository root after setup, use `npm --prefix web run demo` and `node web/demo-check.cjs`. For the independent 80% demo coverage gate, run `npm --prefix web run demo -- --mode coverage` then `node web/demo-check.cjs --coverage`. CI checks the separate owner and demo builds on every catalog PR. It runs the shared workflow with disposable SQL and blobs and against the demo. Demo checks reject unexpected files, API calls and external requests.

Main publishes the tested `work/public-demo` directory to the Free Azure Static Web App. A squash title starting with `[demo-only] ` skips only the private deployment on that push. Use the normal release for shared changes intended for both sites. Rerunning via workflow dispatch on main releases both. Revert through a PR to roll back. Check the deployed asset hash, browser policy and trusted HTTPS on both demo hostnames after publication.

The main-only GitHub environment `demo` supplies AZURE_CLIENT_ID, AZURE_TENANT_ID, AZURE_SUBSCRIPTION_ID, DEMO_SITE and DEMO_HOST. Its dedicated OIDC identity can read the static site and retrieve its deployment key at that site only. Keep the deployment token masked and out of artifacts. The site has no API, managed identity, database or photo account. In Namecheap keep just the `demo` CNAME pointing to the site's default hostname for Azure TLS validation and renewal. Keep the main domain and sign-in independent.

## Open the code

Open **RetroCollectionNext.slnx** in Visual Studio with .NET 10 support. The solution contains the Aspire AppHost, ASP.NET Core API, tests, and solution folders for React and infrastructure. In VS Code open **RetroCollectionNext.code-workspace** or run `code .` here. Edit React in `web/src`. The build writes compiled assets to `server/wwwroot`.

VS Code opens the whole tree. The sync task reads MSBuild’s file list for each SDK project and adds remaining tracked files as solution items. After staging additions, moves or deletions, run **Tasks → Run Task → Sync solution files** in the workspace or `node infra/sync-solution.mjs` from the root. Stage any solution changes. Verification checks the solution against Git and checks the workspace root and default solution.

## Private catalog backup

Choose **Navigation menu → Export catalog → Download ZIP** while signed in as the owner or on the Aspire host using the loopback address. The download includes every saved item, draft, installation, movement, research run and schema version, plus all current originals in the private photo container, including unlinked files. It can include private notes, serial numbers and EXIF coordinates. Keep the unencrypted ZIP in protected storage. Avoid editing during a download. Retry if a photo changes or goes missing.

Extract the ZIP and follow `README.txt`. Run the self-contained `restore.sql` in a new blank SQL Server or Azure SQL database with compatibility level 130 or higher. It restores the schema and rows in one transaction, retains IDs and relationships, and regenerates SQL rowversions. Compare counts against `catalog.json`. Copy the contents of `originals/` to a separate private container (`originals` for the regular Aspire trial, the matching owner container for Azure), preserving paths and MIME types in `photos.json`. Verify photos and installed parts before switching databases. Configure identity grants separately. The archive covers application data and excludes cloud configuration, credentials and deleted blob versions.

### Restore an Azure ZIP into a local Aspire sandbox

1. Sign in to Azure-hosted RetroCollection and use **Export catalog → Download ZIP**. Keep this private file outside the checkout. Choose a time when you can leave the collection alone for the download.
2. Stop your local Aspire AppHost. From the repository root in PowerShell run `.\Start-Capture.ps1 -Sandbox test1`. Choose a new name for each copy (1–32 lowercase letters or digits, optionally separated with single dashes). Use the local trial certificate procedure below.
3. Open **https://127.0.0.1:7444/** on the PC. Check the sandbox banner. Choose **Navigation menu → Import backup**, select the intact ZIP, and click **Restore backup** once. Keep the page open until the record and photo counts appear. Compare them with `README.txt` and open an item with a photo and installed parts.
4. Edit the copy freely. Restart with the same sandbox name to reopen it. To return to your normal local collection stop Aspire and run `.\Start-Capture.ps1` without the switch. It uses its usual port 7443. A different fresh name lets you import a newer backup.

Each sandbox uses its own database (`Sandbox_<name>`) and private container (`sandbox-<name>`) in the existing local SQL Server and Azurite volumes. It persists on the PC, including private notes and EXIF metadata. Sandboxes require loopback, disable research calls and have no Azure sync. The dashboard and host PC should stay private. SQL rows and original photos both take local disk space.

The importer accepts current baseline and earlier pilot ZIPs up to 16 GiB, with a 64 MiB catalog, 32 MiB photo manifest, up to 100,000 originals and 20 MiB per original. Allow temporary disk space for the ZIP. Use only your own trusted exports. The app reads JSON, binds the values to a fixed SQL command and never runs the included SQL script. It checks linked files and validates SHA-256 for photos in newer backups. Earlier ZIPs still work without the hash. It preserves identifiers, placements, history and original file paths. SQL generates fresh rowversions.

Import requires empty storage. If another import, edits or leftover files block it, start a fresh sandbox. After an interrupted connection, reopen the same sandbox and check its contents first. Keep your original ZIP.

## Item provenance

Open a physical item and choose **History**. Creation, most recent modification and service activity show local dates and times. UTC and creator/editor labels are server assigned. Azure uses the authenticated owner’s display name, falling back to **Catalog owner**. The unsigned PC trial and named sandboxes show their environment because there is no individual login there. Original creator and editor information survives ZIP export and local restoration.

The research summary distinguishes completed lookups, failed attempts and local simulations. **AI suggestions saved** shows the most recent Save that retained a reviewed field or source from a completed real lookup. A lookup can be rejected. A cancelled form, removed suggestion or simulation cannot set this date. The API checks the successful run and item or new request ID. The catalog keeps usage metadata and your saved values. Older records retain the creation date, existing history and linked research outcomes. Missing authors, edits or suggestion acceptance remain unknown. A new approval for an unsaved form links to that record only on successful creation.

## Models and individual copies

1. Save an item with a model name. On the item choose **Create shared model**. This explicitly creates one reference entry for this hardware revision. Similar names are never matched automatically.
2. Choose **Navigation menu → Shared models** to search the library, browse physical copies or **Add a copy**. A new copy starts with its own blank serial number, photos, location, condition, notes and title. To associate a saved item, open **Edit details**, choose the correct item type and select **Shared model**. Review the replacement fields before saving. **Reuse an existing model** is still available for independent one-time copies.

   **Edit model** opens the shared fields directly. Review the list of affected copies and confirm the change, including archived copies. **Delete model** removes the template and unlinks every physical copy in one transaction. Each item keeps its specifications, photos, personal details, installations and history. A template with zero copies can also be edited or deleted.

   The existing SQL runtime principal needs object-level DELETE permission on dbo.SharedModels to remove a template, even with no linked copies. An owner-authorized SQL operator can verify the existing principal and check its effective permission in the owner database before applying the missing table grant from [the catalog provisioning code](server/Database/Provision.cs). The application release does not perform this action. Verify the permission separately. Keep schema and role administration outside the web app.

   On a laptop, compare the **Stock** and **Configured** columns for each attribute. Stock is the factory specification shared by a model. Configured values belong to each physical laptop. Built-in and maximum RAM, and shipped and maximum OS versions, each have separate rows. Earlier unqualified specifications keep their saved keys. When a factory field already contains a different value, the older entry stays available below the paired fields. Inventory details show the configured values. The editor keeps the side-by-side comparison. Lookups offer only changes compared with the current form, including unsaved edits.
3. On a linked item edit the manufacturer, model, part number, revision, description, references or specifications. Review the number of affected records and confirm the shared update to save. **All linked copies** includes sold and trashed items. Shared edits are transactional and recorded on each affected item. A stale copy or model version requires a refresh.
4. For a variant or custom board, choose **Independent item** before editing. The last shared values stay with this copy. You can create a separate model from it. Individual notes, serial number, title, condition, photos, quantity, placements and repair histories stay with the physical record.

## Ownership and recovery

Use **Catalog status** on an item to record a sale, loan or retirement. Enter an event date and optional history note such as the sale price and currency or the loan return arrangements. A change covers the entire tracked lot. For a system, review all nested parts and explicitly confirm their inclusion. Remove any parts you plan to keep first. Physical condition stays independent of ownership.

Choose **Navigation menu → Archive & trash** to search or filter these records, view originals and history, or **Return to inventory**. **Move to trash** is recoverable. **Restore item** restores the previous ownership state, with the same ID, notes, original photos, installations and history. A restored sold item stays sold until returned to inventory separately. There is no automatic purge. Archive and trash stay out of the active collection, component pickers and active inventory totals. Private ZIP backups include the full collection, linked models and trash.

## Photos and defaults

Check **No photo** in inventory, the system part picker or archive to find items missing their own pictures. Uncheck it to include every item again.

The first picture is the default. In **Edit photos**, select a picture, choose **Set as default** and **Save photos**. The star marks the default. Selecting a picture for viewing never changes it. Removing the default promotes the first remaining photo. The choice is saved as the first original in the existing ordered list, so the normal concurrency check and backup preserve it.

The owner app generates a JPEG up to 384 pixels on the longest edge when a default changes. Existing photos, other gallery thumbnails and restored originals get derivatives when first requested. The private cache at `thumbnails/v1/` is in the same owner container. Previews have orientation applied and metadata removed. The app checks the record and filename before serving a thumbnail or original. Originals retain their original bytes, including any embedded metadata. Derivatives are disposable and excluded from backups.

Tap **Enlarge photo** to view it across the browser viewport. Use **100%** for original pixel dimensions, **Fit** to see the whole picture, or **+** and **−** to zoom. Drag or scroll to pan. Double-click to zoom around a detail. **Escape** or **Close** returns to the gallery. The browser loads images through the protected catalog endpoint. For HEIC and HEIF it requests a full-dimension JPEG view. Unsupported or damaged images and files outside decoding limits retain their originals even if no preview can be drawn.

## Cataloging

Use **Add item** in a collection for its compatible types, or start from the home page to pick any type. A capacitor selects Electronic components. A game cartridge selects Video games. A shared part such as a CPU keeps your chosen computer collection. Clear the type to change families. Older mismatches are corrected in the form for review when you edit. Existing records keep their original data until Save.

**Condition** describes the physical item today. Under **Manage dropdowns → Condition**, add, rename or merge labels and delete unused ones. A merge changes the current value on the affected copies, preserving earlier events. Use **History → Test** to record the result and **History → Repair** for the work performed. An item can go straight from Untested to Working. Sale, loan, retirement and review are independent of condition. Electronic components use quantities.

### Motherboard specifications

Processor family, CPU socket and CPU appear together. **RAM sockets** describes the board’s connectors. **Installed RAM** records module count, the same editable type, and capacity per module in KB, MB or GB. **Expansion slots** pairs counts with editable bus types. Add a row for each different type or capacity. A change to a socket type in Manage dropdowns also updates matching module rows while preserving counts and capacities. Older free text stays editable until you choose to replace it with rows.

Paste a board page into **References** and choose **Look up on The Retro Web**. Compare revisions and select the fields you want before saving. The server sends the public board identifier to a fixed host with at least six seconds between requests. If the site refuses the hosted request (HTTP 403), choose **Try from this browser**. Your browser requests only the public board address without cookies or a referrer and sends the page to your signed-in catalog for the same specification preview. The catalog parses up to 512 KiB without running scripts or loading images. If the browser cannot share the page, open the link and paste its final address after any redirects. Board names can contain periods and commas. The lookup follows up to two same-site motherboard redirects to handle revision-specific pages. Confirm the revision in the preview. The preview describes board capabilities. Enter the fitted processor and memory from your own inspection. The public demo shows a synthetic example. See [source and attribution](docs/THIRD_PARTY.md). Lookup errors show the public board page, failure stage, any upstream HTTP status and redirect count. A successful download with zero recognized rows means the reader could not identify supported fields. Record the URL, revision, stage and status to reproduce it. Credentials, page bodies and private item data are excluded.

Choose **Add item** from a collection or the header. Choose a type to see the built-in fields and custom field names from items of that type. Use one record per physical part or a quantity for a loose lot. Use the phone camera or photo library within the form. **Cancel** discards the form. Saving adds the item directly to inventory. The upgrade makes older drafts available there with the same numbers and photo references.

Search across collections or open an item from its collection. Edit the details or photos there. A record can have eight images, 20 MiB each and 100 MiB combined. Originals can contain EXIF location data. Browser HEIC preview support varies. Before deleting a system or installed item, detach the relevant parts.

Use **Inventory → Create system** to choose loose parts from the selected collection. Use **List view** or **Grid view** to identify them by their photos. Choose **Filter type** to see the specifications stored for that type. For example, choose **Motherboard** and then a form factor or **Hard drive** and then an interface. Changing the search, filters or layout keeps your selections. Switching collections drops incompatible parts.

You can save an incomplete system. Each computer can have at most one motherboard, including boards in attached assemblies. Selecting another sound card shows a reminder to check resources. Multiple video cards and drives are supported. For drives, check the physical bays, power leads and controller connections. The initial request accepts up to 100 loose parts at once. You can install more later.

To record a nested build, install RAM and the CPU on the motherboard, then install the board in the computer. Use **Remove** on a particular component to make it loose again, optionally entering a location. Removing the board keeps its remaining parts on it. **History** records moves and service notes. JSON exports include private details and photo references. They are not backups of the image files.

## Windows and Wi-Fi

Run from this directory with .NET 10, Node/npm, Aspire 17 and Windows WSLc. Start-Capture restores missing dependencies, builds React, and runs SQL Server, Azurite and the .NET API. The first start may pull emulator images.

```powershell
.\Start-Capture.ps1 -LanAddress 192.168.1.37
```

The local Aspire trial opens Collections immediately. Use https://127.0.0.1:7443/ on the PC. The default listener accepts loopback only. For phone access, supply this PC's private IPv4 address on a trusted Windows Private network. Everyone who can reach that address can view, change and delete local records and photos. Stop the host when finished. Keep the dashboard private.

On a phone, open the HTTPS URL printed by the capture resource in Aspire. Verify the self-signed certificate against the SHA-256 fingerprint in those logs. A restart creates a new certificate. The certificate lasts seven days. Allow browser camera access or select photos from the library. Access to the live catalog requires the owner's Microsoft account.

The local catalog uses SQL volume retrocollectionnext-sql and Blob emulator volume retrocollectionnext-azurite. Back up both together while stopped. Keep the original SQL project user secrets too. Database version 1 is the consolidated baseline. Pilot catalogs are upgraded in place under a transaction. Existing inventory, history and research rows are retained. Only the old pilot migration markers are replaced. In Azure, the authorized operator applies the schema before the protected application release. The runtime has read, add and update access to the shared model table. Startup imports missing referenced local originals without deleting the files. The cloud starts empty. There is no automatic synchronization.

## Optional research

Editing and saving never invoke inference. On Add item or Edit details, open **Research with AI**, select public fields or up to two photos, optionally check web search, review the local estimate and explicitly approve. GPT-5 nano uses a pay-as-you-go Global Standard deployment. Search is separately opt-in for each approval. The model can return manufacturer references for specifications, datasheets, manuals and drivers. Inspect the links before using them.

**15 live approvals per UTC day in the hosted catalog.** The API reserves one slot before any model request, even if the provider fails. Estimates, viewing results, saving and simulations do not use live slots. Attempts reset at 00:00 UTC. One web tool invocation can issue several billable requests. The estimate assumes three search requests for a web-enabled lookup. Actual charges vary. The Azure budget is an alert only.

### Optional model upgrade for web search

The shipped owner configuration uses GPT-5 nano. An operator can keep photo-only and identification requests there and opt into GPT-5 mini for lookups with web search enabled.

1. Review cost, regional availability and web search support in [Microsoft Foundry](https://learn.microsoft.com/en-us/azure/ai-foundry/openai/how-to/web-search). With owner approval, deploy **gpt-5-mini** version **2025-08-07** as **catalog-mini**, Global Standard, in the same Azure OpenAI account. Match the model and version since the estimate uses that model's rates.
2. Set the owner App Service environment variable `Research__MiniDeployment` to that deployment alias. Keep `Research__Deployment` on the existing nano deployment. Coordinate the optional setting with the owner's environment configuration before applying infrastructure changes. A malformed alias disables research.
3. Review the model and estimated USD amount before approval. Switching web search off returns to the base deployment. Remove `Research__MiniDeployment` to use nano for both paths. Changing providers or adding a deployment requires separate owner approval.

For planning, 10,000 input tokens, 1,500 output tokens and three Azure web searches at USD 0.007 each come to USD 0.0221 on nano or USD 0.0265 on mini. The estimator uses USD 0.05/0.40 per million input/output tokens for nano and USD 0.25/2.00 for mini. These are reference rates, not a billing guarantee. Check the [Azure price sheet](https://azure.microsoft.com/en-us/pricing/details/azure-openai/) for your own offer. Use the same public model references for a small comparison. Verify board revisions and prefer manufacturer documentation for installed components, firmware and drivers.

Live lookups run only in the owner-authenticated App Service. The remaining balance and the approval check both use the existing SQL ResearchRuns history. The API acquires the SQL transaction lock, validates the item revision, counts eligible rows for the current UTC date, and saves one reservation before contacting the model. The lock is released before the outbound call. Pending, completed and failed approvals count, including pre-inventory checks and items deleted later. Simulations and legacy attempts blocked before inference are excluded. Midnight UTC starts a new day without erasing history.

Catalog photos stay in the private container selected for the catalog. The SQL research history contains timestamps, mode, outcome and usage totals. No additional quota storage is needed. Viewing usage and requesting an estimate do not contact the model. The daily limit applies only to approved catalog lookups. Direct Azure use is billed independently.

Aspire publishes disabled raw settings. The Bicep overlay configures the production account, deployment, optional search and 15 daily approvals. The normal CI release deploys code only. Preview infrastructure changes separately.

### Debug without a bill

Stop the current local host. In a fresh PowerShell session, run the following from the repository root.

```powershell
$env:Research__Provider='Simulation'
$env:Research__Enabled='true'
$env:Research__CallsPerDay='5'
$env:Research__AllowSearch='true'
.\Start-Capture.ps1
```

In Add item or Edit details, open Research with AI. Choose public markings or a test photo, estimate and run the simulation. It uses the normal approval, version checks, SQL quota accounting and review screen, returns a fixed sample suggestion and an optional example link, and sends nothing externally. Applied examples become real local edits if saved. Simulation has a separate daily counter. Stop Aspire and close that shell to clear the overrides. Production refuses simulation. Verification uses isolated SQL and Blob emulators and mock providers.

### Manual testing

Test paid photo identification, real web results and source quality manually after signing into the hosted catalog. The first step estimates cost locally. Only approve a live request when you are ready to send the selection. Network rules and owner authorization remain in force.

Aspire starts with research off. It ignores old work/research.local.json profiles. Local trial mode refuses both Azure OpenAI and direct OpenAI even when environment variables enable them. No Azure sign-in is needed to debug the catalog. Local database and photo emulation work without a cloud network connection. The optional loopback simulation above never sends a paid request. CI uses synthetic data, mocks and concurrent attempts against disposable blob emulation.

Web search can take public terms outside the Azure compliance boundary. Review [Microsoft search rates](https://learn.microsoft.com/en-us/web-iq/resources/pricing) and [model prices](https://azure.microsoft.com/en-us/pricing/details/azure-openai/). The direct OpenAI provider uses separate billing and requires explicit configuration.

Select just the fields and up to two photos to send. The browser re-encodes images to JPEG at up to 768 pixels without original EXIF. Readable serials and labels are still visible. The server holds the selection in memory for three minutes while you review the estimate. A single-use approval, a version check and the shared UTC quota reservation precede each outbound call. Attempts consume quota even if the provider fails. Price estimates in server/Research.cs are approximate. Review the evidence and links, apply individual suggestions and save your edits. Review source pages before downloading drivers. The app never downloads or runs them.

## Verify and package

```powershell
npm.cmd --prefix web run build
dotnet test tests --artifacts-path work/unittest
dotnet publish server -c Release -p:UseAppHost=false -o work/package-live
```

The integration suite above uses port 7744 and disposable data. Each browser starts with a fresh context and checks direct catalog access. Keep the personal API on port 7443. Run verification from a separate checkout if the normal Aspire host is running. Check physical iOS capture separately.

## Azure release

The hosted app accepts exactly one configured Microsoft Entra directory and owner. It validates both the tenant ID (`tid`) and the directory object ID (`oid`) at sign-in and on authenticated requests. The API uses the same pair for the SQL database and private Blob container. Each uses `rc-` plus the first 56 lowercase hex digits of SHA-256 over the two lowercase GUIDs without braces or internal dashes, joined with one hyphen. The name identifies a storage location. Access requires the validated owner session and managed identity grants. Aspire continues to use its existing local catalog and Azurite originals.

Each hosted catalog holds its own inventory, shared models, installation history and research usage. The application checks the signed-in user's directory and object IDs before it opens that catalog. Photo references resolve inside the same owner's private container. SQL and Blob permissions are granted to the application identity. A second account would require separate provisioning, explicit authorization and a trusted way to select those grants. Changing the configured owner would switch to a different catalog and would not transfer any records.

For provisioning, set `Entra__Tenant` and `Entra__Owner` in the operator process. Run `dotnet run --no-launch-profile --project server -c Release --no-build -- catalog-name` after the Release build. Treat the result as private. Before moving a legacy site, back up and rehearse recovery, freeze writes, verify the private container copy including content types and hashes, and rename the existing database in place. Pin the App Service catalog connection to that name. Verify the free allowance, SQL grants and container-scoped Blob Data Contributor role, then release through protected main. Retire the account-wide blob role. During rollback, keep writes frozen and reconcile any new originals before switching back.

The signed-in Windows operator is the sole catalog owner and Azure SQL Entra administrator. Deployment needs resource creation, role-assignment and single-tenant app registration rights. The Azure CLI, Aspire CLI and Bicep must be available. The private local CLI can be added to the current process path if needed.

```powershell
if(Test-Path work/azure-cli/bin/az.cmd){$env:PATH="$PWD/work/azure-cli/bin;$env:PATH"}
$subscription=az account show --query id -o tsv
.\infra\Generate.ps1
.\infra\Deploy.ps1 -Subscription $subscription
```

Generate.ps1 publishes the Aspire graph, validates its resource settings, applies infra/catalog.template and compiles the generated Bicep. Use -ReusePublish for an existing local publish. Review the preview and generated modules. Deploy only the compiled overlay. The raw Aspire environment includes a container registry path, broad SQL grants and other defaults that are intentionally excluded from this profile.

The preview uses the signed-in user's object ID as a placeholder for the future client ID. The explicit -Apply switch creates billable resources and an Entra registration. Supply -AdminIPv4 with a single trusted workstation egress IPv4 for database setup. The script removes its temporary SQL firewall rule in a finally block. If interrupted, verify that there is no catalog-init rule left. Reuse the printed -Registration application ID for subsequent deployments. Verify owner sign-in, a rejected account, photo upload and recovery before relying on the cloud copy. A failed deployment can leave billable resources. Redeploy a known good release for code rollback. Restore SQL and Blob from matching recovery points if data recovery is needed.

The Linux B1 plan runs one .NET 10 instance serving React and the API. Azure SQL General Purpose serverless has the free monthly allowance enabled, with 32 GiB for metadata, local backup redundancy and AutoPause when the free allowance is depleted. There is no paid SQL fallback. The first connection after an idle pause may take a minute. If the allowance is exhausted the database pauses until the next month. Check the free-limit settings before any tier change. Private Standard LRS blobs store the originals. Network service endpoints limit data access to the integration subnet. HTTPS and Entra protect the public sign-in surface. The assigned identity authenticates to storage and SQL and is the app registration's federated credential. No application password, SQL password or storage shared key is required.

At the reviewed West US 3 rates, Linux B1 costs USD 0.017 per hour and Standard LRS hot blob capacity starts at USD 0.0184 per GiB per month. Allow about USD 13 per month for light personal use with AI off, plus transaction and bandwidth charges. Review [regional prices](https://prices.azure.com/api/retail/prices) before applying. Monitor the existing subscription's total spend as well as this group. The [Cost Management budget](https://learn.microsoft.com/en-us/azure/cost-management-billing/costs/tutorial-acm-create-budgets) named RetroCollection-30 is scoped to the group. infra/Budget.ps1 accepts -Subscription and -Email, sets USD 30 monthly and checks the actual-spend threshold of 100%. The address stays out of source control. Alerts can be delayed and do not stop charges.

The original interactive design is in [design/index.html](design/index.html).

## License

[GNU General Public License version 3](license.md) (GPL-3.0-only). See [third-party notices](docs/THIRD_PARTY.md) for dependencies and assets.
