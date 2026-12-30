param([Parameter(Mandatory)][guid]$Subscription,[switch]$Apply)
$ErrorActionPreference='Stop'
function Azure {
    $raw=& az @args --only-show-errors -o json
    if($LASTEXITCODE){throw "Azure CLI error at $($args[0]) $($args[1])."}
    if($raw){($raw -join "`n")|ConvertFrom-Json}
}
if((Azure account show).id -ne $Subscription.ToString()){throw 'Select the catalog subscription.'}
$group='RetroCollection'
$domain='retrocollection.app'
$deployment=Azure deployment group show -g $group -n retro-catalog
$site=$deployment.properties.outputs.webApp.value
$original=$deployment.properties.outputs.ownerUrl.value
if(!$site -or $original -ne "https://$site.azurewebsites.net"){throw 'Check the catalog deployment.'}
$rid=(Azure webapp show -n $site -g $group).id
$web=(Azure rest --method get --url "https://management.azure.com${rid}?api-version=2024-11-01").properties
$address=$web.inboundIpAddress
$proof=$web.customDomainVerificationId
if(!$web.httpsOnly -or !$address -or !$proof){throw 'Verify App Service settings.'}
Write-Host "A @ $address"
Write-Host "TXT asuid $proof"
function Lookup($hostName,$kind){
    $records=Invoke-RestMethod "https://dns.google/resolve?name=$hostName&type=$kind" -TimeoutSec 12
    $records.Answer | Where-Object type -eq $kind | ForEach-Object {$_.data.Trim('"')}
}
$txt=@(Lookup "asuid.$domain" 16)
$ips=@(Lookup $domain 1)
if($txt -notcontains $proof -or $ips.Count -ne 1 -or $ips[0] -ne $address -or (Lookup $domain 28)){
    throw 'DNS is pending or conflicting. Check the apex A/AAAA and asuid TXT.'
}
if(!$Apply){Write-Host 'DNS verified.';return}
$app=Azure ad app show --id $deployment.properties.parameters.client.value
if($app.signInAudience -ne 'AzureADMyOrg' -or $app.web.redirectUris -notcontains "$original/signin-oidc"){throw 'Check the Entra registration.'}
if($web.hostNames -notcontains $domain){
    Azure webapp config hostname add -g $group --webapp-name $site --hostname $domain | Out-Null
}
$state=($web.hostNameSslStates|Where-Object name -eq $domain).sslState
if($state -ne 'SniEnabled'){
    $cert=Azure webapp config ssl list -g $group | Where-Object canonicalName -eq $domain
    if(!$cert){$cert=Azure webapp config ssl create -g $group -n $site --hostname $domain}
    if(!$cert.thumbprint){throw 'Wait for Azure managed certificate issuance and rerun.'}
    Azure webapp config ssl bind -g $group -n $site --hostname $domain --certificate-thumbprint $cert.thumbprint --ssl-type SNI | Out-Null
}
$redirects=@($app.web.redirectUris)
if($redirects -notcontains "https://$domain/signin-oidc"){
    $redirects+="https://$domain/signin-oidc"
    Azure ad app update --id $app.id --web-redirect-uris @redirects | Out-Null
}
$settings=Azure webapp config appsettings list -g $group -n $site
if(($settings|Where-Object name -eq PublicHost).value -ne $domain){
    Azure webapp config appsettings set -g $group -n $site --settings "PublicHost=$domain" | Out-Null
}
Add-Type -AssemblyName System.Net.Http
$handler=[Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect=$false
$client=[Net.Http.HttpClient]::new($handler)
try{
    foreach($origin in @("https://$domain",$original)){
        $welcome=$client.GetAsync("$origin/").GetAwaiter().GetResult()
        $login=$client.GetAsync("$origin/catalog").GetAwaiter().GetResult()
        $api=$client.GetAsync("$origin/api/drafts").GetAwaiter().GetResult()
        if([int]$welcome.StatusCode -ne 200 -or [int]$login.StatusCode -ne 302 -or $login.Headers.Location.Host -ne 'login.microsoftonline.com' -or
          ![uri]::UnescapeDataString($login.Headers.Location.Query).Contains("redirect_uri=$origin/signin-oidc") -or
          [int]$api.StatusCode -ne 401){throw "Check TLS and sign-in for $origin."}
        Write-Host "Verified $origin HTTPS, callback and unauthorized API response."
    }
}finally{$client.Dispose()}
