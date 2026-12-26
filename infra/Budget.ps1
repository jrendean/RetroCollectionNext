param([Parameter(Mandatory)][guid]$Subscription,[Parameter(Mandatory)][string]$Email)
$ErrorActionPreference='Stop'
if(([mailaddress]$Email).Address -cne $Email){throw 'Supply a single email address.'}
$group=az group show -n RetroCollection --subscription $Subscription --query id -o tsv
if($LASTEXITCODE -or !$group){throw 'Check target group.'}
$uri="https://management.azure.com$group/providers/Microsoft.Consumption/budgets/RetroCollection-30?api-version=2024-08-01"
$body=@{properties=@{
    category='Cost'
    amount=30
    timeGrain='Monthly'
    timePeriod=@{startDate=[datetime]::UtcNow.ToString("yyyy-MM-01T00:00:00Z");endDate=[datetime]::UtcNow.AddYears(10).ToString("yyyy-MM-01T00:00:00Z")}
    notifications=@{
        Actual100=@{
            enabled=$true
            operator='GreaterThanOrEqualTo'
            threshold=100
            thresholdType='Actual'
            contactEmails=@($Email)
            contactRoles=@()
            contactGroups=@()
        }
    }
}}
$path=[System.IO.Path]::GetTempFileName()
try{
    [IO.File]::WriteAllText($path,($body|ConvertTo-Json -Depth 10),[Text.UTF8Encoding]::new($false))
    az rest --method put --url $uri --body "@$path" --output none
    if($LASTEXITCODE){throw 'Budget setup failed.'}
}finally{
    Remove-Item -LiteralPath $path -Force
}
$budget=az rest --method get --url $uri -o json | ConvertFrom-Json
$n=$budget.properties.notifications.Actual100
if($LASTEXITCODE -or !$n.enabled -or $n.threshold -ne 100 -or $n.operator -ne 'GreaterThanOrEqualTo' -or $n.contactEmails -notcontains $Email -or $budget.properties.amount -ne 30 -or $budget.properties.timeGrain -ne 'Monthly'){throw 'Budget read-back failed.'}
Write-Host 'Verified $30 monthly resource-group budget and actual spend notification at 100%.'
