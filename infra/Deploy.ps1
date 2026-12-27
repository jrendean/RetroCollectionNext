# Run from a trusted Windows workstation with az login, after Generate.ps1 and the release checks.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Subscription,
    [string]$Group='RetroCollection',
    [switch]$Apply,
    [guid]$Registration,
    [string]$AdminIPv4
)
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
function Azure {
    $json=& az @args --only-show-errors --output json
    if($LASTEXITCODE){throw "Azure CLI failed at $($args[0]) $($args[1])."}
    if($json){($json -join "`n") | ConvertFrom-Json}
}
$account=Azure account show
if($account.id -ne $Subscription.ToString() -or $account.state -ne 'Enabled'){throw 'Select the intended active subscription first.'}
$groupInfo=Azure group show -n $Group
if($groupInfo.location -ne 'westus3'){throw 'This cost profile is for West US 3.'}
$owner=(Azure ad signed-in-user show).id
if(!$owner){throw 'Sign in with the catalog owner account.'}
# Use the same owner binding as the runtime and schema operator.
$env:Entra__Tenant=$account.tenantId
$env:Entra__Owner=$owner
$catalogName=dotnet run --no-launch-profile --project server -c Release --no-build -- catalog-name
if($LASTEXITCODE -or $catalogName -cnotmatch '^rc-[0-9a-f]{56}$' -or @($catalogName).Count -ne 1){throw 'Verify the release build and catalog owner.'}
$databases=@(Azure sql server list -g $Group | ForEach-Object {
    Azure sql db list -g $Group -s $_.name | Where-Object name -ne master
})
if($databases.Count -and ($databases.Count -ne 1 -or $databases[0].name -cne $catalogName)){
    throw 'Back up and migrate the current owner before provisioning a different database.'
}
$deployArgs=@('-g',$Group,'--subscription',$account.id,'--template-file','work/catalog.azure.json','--parameters',"owner=$owner","catalogName=$catalogName",'ownerName=catalog-owner')
# Preserve a verified custom domain on release upgrades.
$custom='retrocollection.app'
$binding=Azure webapp list -g $Group | Where-Object { $_.hostNameSslStates | Where-Object { $_.name -eq $custom -and $_.sslState -eq 'SniEnabled' } }
if($binding){$deployArgs+="verifiedHost=$custom"}
if(!$Apply){
    & az deployment group what-if @deployArgs "client=$owner" --validation-level ProviderNoRbac
    if($LASTEXITCODE){throw 'Preview failed.'}
    return
}
if(!(Test-Path work/package-live/wwwroot/index.html)){throw 'Build React and publish the API first.'}
$art=(Resolve-Path work/package-live/wwwroot/collection-icons.png).Path
if((Get-FileHash $art).Hash -ne (Get-FileHash web/public/collection-icons.png).Hash){throw 'Unexpected collection artwork.'}
$forbidden=Get-ChildItem work/package-live -File -Recurse | Where-Object {
    $_.FullName -ne $art -and $_.Name -match '\.(pfx|pem|key|cmd|exe|log|heic|png|jpe?g|env|sql|bak|webp|mov|avif)$'
}
if($forbidden){
    throw 'Unexpected package content. Publish a clean framework-dependent build.'
}
if($AdminIPv4){
    $ip=[ipaddress]::Parse($AdminIPv4)
    if($ip.AddressFamily -ne 'InterNetwork' -or $ip.ToString() -ne $AdminIPv4 -or $AdminIPv4 -eq '0.0.0.0'){
        throw 'Specify one canonical client IPv4 address.'
    }
}
$label="RetroCollection-$Group"
if(!$Registration){
    if(Azure ad app list --display-name $label){throw 'For an existing registration pass -Registration with its application ID.'}
    if(Azure resource list -g $Group){throw 'Initial provisioning expects an empty resource group.'}
    $app=Azure ad app create --display-name $label --sign-in-audience AzureADMyOrg
    Write-Host "Reuse -Registration $($app.appId) for later releases."
}else{
    $app=Azure ad app show --id $Registration
    if($app.displayName -ne $label -or $app.signInAudience -ne 'AzureADMyOrg'){throw 'Unexpected application registration.'}
}
if(!(Azure ad sp list --filter "appId eq '$($app.appId)'")){
    Azure ad sp create --id $app.appId | Out-Null
}
$deployment=Azure deployment group create @deployArgs "client=$($app.appId)" --name retro-catalog --mode Incremental
$out=$deployment.properties.outputs
$site=$out.webApp.value
$url=$out.ownerUrl.value
$principal=$out.catalogIdentity.value
$server=$out.databaseServer.value
if(!$site -or !$principal -or !$server -or $url -ne "https://$site.azurewebsites.net"){throw 'Unexpected deployment outputs.'}
$callbacks=@("$url/signin-oidc")
if($binding){$callbacks+="https://$custom/signin-oidc"}
Azure ad app update --id $app.id --web-redirect-uris @callbacks | Out-Null
$credential=@{
    name='catalog-runtime'
    issuer="https://login.microsoftonline.com/$($account.tenantId)/v2.0"
    subject=$principal
    audiences=@('api://AzureADTokenExchange')
}
$existing=Azure ad app federated-credential list --id $app.id
$trust=$existing | Where-Object name -eq $credential.name
if(!$trust){
    $credential | ConvertTo-Json | Set-Content work/trust.json -Encoding Ascii
    Azure ad app federated-credential create --id $app.id --parameters '@work/trust.json' | Out-Null
}elseif($trust.subject -cne $principal -or $trust.issuer -cne $credential.issuer){
    throw 'The registration points at a different identity.'
}
# Use a unique, temporary firewall rule only for schema provisioning. Never open it to all Azure services.
$rule='catalog-init-'+[guid]::NewGuid().ToString('N')
try {
    if($AdminIPv4){
        Azure sql server firewall-rule create -g $Group -s $server -n $rule --start-ip-address $AdminIPv4 --end-ip-address $AdminIPv4 | Out-Null
    }
    # Azure SQL TYPE=E uses the managed identity's application (client) ID.
    # The federated credential and Blob RBAC instead use its directory object ID.
    $runtime=Azure identity list -g $Group | Where-Object { $_.principalId -eq $principal }
    if(!$runtime.clientId){throw 'Verify the assigned managed identity before granting SQL access.'}
    dotnet work/package-live/RetroCollection.Api.dll init-catalog $out.databaseEndpoint.value $runtime.clientId
    if($LASTEXITCODE){throw 'Schema provisioning failed. Verify the operator IP and Entra admin propagation.'}
}finally{
    if($AdminIPv4){Azure sql server firewall-rule delete -g $Group -s $server -n $rule | Out-Null}
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$target=Join-Path $PWD ("work/catalog-"+[guid]::NewGuid().ToString("N")+".zip")
$root=(Resolve-Path work/package-live).Path
$archive=[IO.Compression.ZipFile]::Open($target,[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($file in Get-ChildItem $root -File -Recurse){
        $entry=$file.FullName.Substring($root.Length+1).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$entry) | Out-Null
    }
}finally{$archive.Dispose()}
$archive=[IO.Compression.ZipFile]::OpenRead($target)
try {
    $paths=$archive.Entries.FullName
    if($paths -notcontains 'wwwroot/index.html' -or $paths -notcontains 'RetroCollection.Api.dll' -or ($paths | Where-Object { $_ -ne 'wwwroot/collection-icons.png' -and $_ -match '\.(jpeg|jpg|png|heic|pfx|sql|bak|log|env|webp|mov|avif)$' })){throw 'Unexpected release archive layout or content.'}
}finally{$archive.Dispose()}
az webapp deploy -g $group -n $site --src-path $target --type zip --timeout 300000 --only-show-errors -o none
if($LASTEXITCODE){throw 'Code deployment failed.'}
if((Invoke-WebRequest "$url/healthz" -UseBasicParsing).StatusCode -ne 200){throw 'Startup check failed.'}
try {
    Invoke-WebRequest "$url/api/drafts" -UseBasicParsing -MaximumRedirection 0 | Out-Null
    throw 'Unexpected public catalog response.'
}catch{
    if([int]$_.Exception.Response.StatusCode -ne 401){throw}
}
Write-Host "Check owner sign-in at $url"
