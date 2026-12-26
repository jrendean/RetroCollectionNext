# RetroCollectionNext

[Contributor rules](docs/CODEX_NOTES.md) · [Dependencies and assets](docs/THIRD_PARTY.md) · [CI and production](.github/workflows/catalog.yml)

## Verification and delivery

Use .NET 10, Node 24 and PowerShell. Restore with `dotnet restore RetroCollectionNext.slnx --locked-mode` and `npm --prefix web ci --ignore-scripts`. Run `dotnet test tests` for an offline API unit pass. For the full Windows test run, have Edge and the WSL container runtime available, move any previous work/coverage folder aside, run `npm --prefix web run coverage`, then launch Aspire in a separate terminal with `dotnet run --project apphost -- --Verify=true`. Verify that the **checks** resource exits successfully. Run `./tests/check-coverage.ps1` from the repository root. The Aspire test branch uses temporary SQL and blob resources and the isolated loopback port. Stop that AppHost when finished.

Open a pull request against main. The Verify job installs locked dependencies, audits, builds the solution, runs xUnit, an isolated SQL Server and Azurite, and drives Chromium using synthetic data. Coverage must reach 80% independently for the API and client. See the Actions summary for counts. The CI production build uses the normal Vite entry point. The dedicated test site under work/ is instrumented separately.

A successful main run produces a release ZIP. The production job checks the current main commit, signs in via GitHub OIDC and deploys that ZIP to the existing App Service. Inspect both public hosts and perform the private owner check after significant changes. For rollback, revert the change in a new pull request and rerun the workflow. Confirm schema compatibility first. The separately authorized infrastructure and schema scripts below are for provisioning, outside the routine release path.

## Open the code

Open **RetroCollectionNext.slnx** in Visual Studio with .NET 10 support. The solution contains the Aspire AppHost, ASP.NET Core API, tests, and solution folders for React and infrastructure. In VS Code open **RetroCollectionNext.code-workspace** or run `code .` here. Edit React in `web/src`. The build writes compiled assets to `server/wwwroot`.

## Cataloging

Use **Add item** in a collection for its compatible types, or start from the home page to pick any type. A capacitor selects Electronic components. A game cartridge selects Video games. A shared part such as a CPU keeps your chosen computer collection. Clear the type to change families. Older mismatches are corrected in the form for review when you edit. Existing records keep their original data until Save.

**Condition** applies to systems and parts outside Electronic components. Search or filter by the current state. Record dated test results and repair details with **History**. Use **+ Add** for a new dropdown value, then save the item. Manufacturers and locations come from the inventory. Specification suggestions and custom fields come from items of the same type. Editing or deleting the last use of a custom value removes it from future lists. Fixed choices and compatibility live in `web/src/collection-rules.json` and preset values in `web/src/Choice.tsx`. The API and web app share the collection rules.

Choose **Add item** from a collection or the header. Choose a type to see the built-in fields and custom field names from items of that type. Use one record per physical part or a quantity for a loose lot. Use the phone camera or photo library within the form. **Cancel** discards the form. Saving adds the item directly to inventory. The upgrade makes older drafts available there with the same numbers and photo references.

Search across collections or open an item from its collection. Edit the details or photos there. A record can have eight images, 20 MiB each and 100 MiB combined. Originals can contain EXIF location data. Browser HEIC preview support varies. Before deleting a system or installed item, detach the relevant parts.

Use **Inventory → Create system** to select loose parts. To record a nested build, install RAM and the CPU on the motherboard, then install the board in the computer. Use **Remove** on a particular component to make it loose again, optionally entering a location. Removing the board keeps its remaining parts on it. **History** records moves and service notes. JSON exports include private details and photo references. They are not backups of the image files.

## Windows and Wi-Fi

Run from this directory with .NET 10, Node/npm, Aspire 17 and Windows WSLc. Start-Capture restores missing dependencies, builds React, and runs SQL Server, Azurite and the .NET API. The first start may pull emulator images.

```powershell
.\Start-Capture.ps1 -LanAddress 192.168.1.37
```

The local Aspire trial opens Collections immediately. Use https://127.0.0.1:7443/ on the PC. The default listener accepts loopback only. For phone access, supply this PC's private IPv4 address on a trusted Windows Private network. Everyone who can reach that address can view, change and delete local records and photos. Stop the host when finished. Keep the dashboard private.

On a phone, open the HTTPS URL printed by the capture resource in Aspire. Verify the self-signed certificate against the SHA-256 fingerprint in those logs. A restart creates a new certificate. The certificate lasts seven days. Allow browser camera access or select photos from the library. The Azure site requires the owner's Microsoft account.

The local catalog uses SQL volume retrocollectionnext-sql and Blob emulator volume retrocollectionnext-azurite. Back up both together while stopped. Keep the original SQL project user secrets too. The versioned upgrade in server/Database preserves pilot IDs and adds inventory details, concurrency and component history. Startup imports missing referenced local originals without deleting the files. The cloud starts empty. There is no automatic synchronization.

## Optional research

Editing and saving never invoke inference. On Add item or Edit details, open **Research with AI**, select public fields or up to two photos, optionally check web search, review the local estimate and explicitly approve. GPT-5 nano uses a pay-as-you-go Global Standard deployment. Search is separately opt-in for each approval. The model can return manufacturer references for specifications, datasheets, manuals and drivers. Inspect the links before using them.

**Five live approvals per UTC day across App Service and Aspire combined.** The API reserves one slot before any model request, even if the provider fails. Estimates, viewing results, saving and simulations do not use live slots. Attempts reset at 00:00 UTC. One web tool invocation can issue several billable requests. The estimate assumes three search requests for a web-enabled lookup. Actual charges vary. The Azure budget is an alert only.

Aspire owns the setting names and publishes disabled raw defaults. The generated App Service overlay binds the account, model deployment and shared counter from the two research modules, enables research, permits optional search and sets five calls. The standard CI release ships code only. Apply infrastructure changes separately after preview. Azure SQL, the private photo store and local emulators remain independent. An isolated, Entra-only Standard LRS account holds zero-byte UTC date/slot markers in the private approvals container. There are no inventory identifiers or content in that container. The app and the developer have container-scoped Blob access. Existing catalog network rules stay in effect. The server refuses live Azure research without the shared counter. SQL keeps local per-attempt audit data. Only catalog approvals use this allowance. Separate Azure CLI or portal requests are billed independently.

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

### Live debugging with Aspire

Use the loopback trial. Sign in with `az login` as the owner and select the catalog subscription. A local app reads the optional ignored `work/research.local.json` when launched from Aspire or Visual Studio. To set up another workstation, run the following in PowerShell with the Azure CLI available. Only the allowlisted resource names and switches are written.

```powershell
$site = az webapp list -g RetroCollection --query '[0].name' -o tsv
if ($LASTEXITCODE -or !$site) { throw 'Select the catalog subscription.' }
$rows = az webapp config appsettings list -g RetroCollection -n $site --query "[?name=='Research__Provider' || name=='Research__AzureResourceName' || name=='Research__Deployment' || name=='Research__Enabled' || name=='Research__CallsPerDay' || name=='Research__AllowSearch' || name=='Research__QuotaAccount'].[name,value]" -o json | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Cannot read research configuration.' }
$settings = @{}
foreach ($pair in $rows) {
    if ($pair[0] -match '^Research__(Provider|AzureResourceName|Deployment|QuotaAccount|Enabled|CallsPerDay|AllowSearch)$') {
        $settings[$Matches[1]] = $pair[1]
    }
}
if ($settings.Count -ne 7 -or $settings.Provider -ne 'AzureOpenAI') { throw 'Check live configuration.' }
New-Item work -ItemType Directory -Force | Out-Null
[IO.File]::WriteAllText("$PWD/work/research.local.json",(@{Research=$settings}|ConvertTo-Json))
.\Start-Capture.ps1
```

Both debugging and production use managed tokens. The API uses Azure CLI locally and the assigned managed identity in Azure, each with Cognitive Services OpenAI User on this account. Local debugging recognizes Azure CLI on PATH or already available in work/azure-cli/bin. Set `Research__Enabled=false` in the shell or remove the ignored profile to disable live calls at restart. Environment variables override the local file. LAN trials and isolated verification ignore the live file. Simulation uses the offline approval path. Azure SQL and photos stay separate from local SQL and Azurite.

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
