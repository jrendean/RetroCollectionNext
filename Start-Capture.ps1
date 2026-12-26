param([string] $LanAddress = '127.0.0.1')
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$env:PATH = "$env:ProgramFiles\WSL;$env:PATH"
$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'
$env:LanAddress = $LanAddress
if (!(Get-Command wslc -ErrorAction SilentlyContinue)) {
    throw 'This project needs Windows WSLc. Check wslc version.'
}
if ($LanAddress -ne '127.0.0.1') {
    $address = Get-NetIPAddress -AddressFamily IPv4 -IPAddress $LanAddress
    $profile = Get-NetConnectionProfile -InterfaceIndex $address.InterfaceIndex
    if ($profile.NetworkCategory -ne 'Private') { throw 'Use a private network for phone testing.' }
    Write-Warning "Trusted LAN mode: anyone who can reach this PC at $LanAddress can view and edit the local catalog and photos."
}
if (!(Test-Path web/node_modules)) {
    npm.cmd --prefix web ci
    if ($LASTEXITCODE) { throw 'Unable to restore the web dependencies.' }
}
npm.cmd --prefix web run build
if ($LASTEXITCODE) { throw 'Unable to build the capture app.' }
dotnet run --project apphost
