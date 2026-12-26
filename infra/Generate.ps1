param([switch]$ReusePublish)
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
if(!$ReusePublish){
    $cli="$env:USERPROFILE/.nuget/packages/aspire.cli.win-x64/17.0.2/tools/any/win-x64/aspire.exe"
    if(!(Test-Path $cli)){$cli='aspire'}
    & $cli publish --apphost apphost/RetroCollection.AppHost.csproj -o infra/generated --non-interactive --nologo
    if($LASTEXITCODE){throw "Aspire publish failed."}
}
node infra/harden.mjs
if ($LASTEXITCODE) {throw 'Refusing a changed or unsupported publish layout.'}
$compiler="$env:USERPROFILE/.azure/bin/bicep.exe"
if(!(Test-Path $compiler)){$compiler='bicep'}
& $compiler build infra/catalog.bicep --outfile work/catalog.azure.json
if($LASTEXITCODE){throw 'Bicep validation failed.'}
