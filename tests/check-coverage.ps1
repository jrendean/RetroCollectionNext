$ErrorActionPreference='Stop'
$reports=@(Get-ChildItem work/coverage/*/coverage.cobertura.xml -File)
if($reports.Count -ne 1){throw 'Expected one fresh Cobertura report. Use a clean work/coverage directory.'}
[xml]$doc=Get-Content $reports[0].FullName -Raw
$package=$doc.coverage.packages.package
if($package.name -ne 'RetroCollection.Api'){throw "Missing API results"}
$total=[int]$doc.coverage.'lines-valid'
$covered=[int]$doc.coverage.'lines-covered'
if(!$total -or $covered -gt $total){throw 'Invalid API report'}
$api="API lines: $covered/$total ({0:P2})" -f ($covered/$total)
Write-Host $api
$browser=node web/report.cjs
$code=$LASTEXITCODE
$browser|Write-Output
if($env:GITHUB_STEP_SUMMARY){
    @("### Code coverage",$api,$browser[-1]) | Add-Content -Path $env:GITHUB_STEP_SUMMARY
}
if($code -ne 0 -or 100*$covered -lt 80*$total){throw 'Both the API and the browser must cover at least 80% of lines.'}
