$ErrorActionPreference='Stop'
node infra/sync-solution.mjs --check
if($LASTEXITCODE){throw 'Synchronize solution items before verification.'}
if(Test-Path work/coverage){throw 'Move the previous work/coverage directory before starting checks.'}
New-Item -ItemType Directory -Path work/coverage -Force | Out-Null
$env:CATALOG_INTEGRATION='true'
dotnet test tests -c Release --no-restore --collect:"XPlat Code Coverage" --settings tests/coverage.runsettings --results-directory work/coverage
if($LASTEXITCODE){throw 'API or browser test failure'}
& ./tests/check-coverage.ps1
