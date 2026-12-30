# Build from a clean checkout. No catalog, credentials, source or browser instrumentation in this archive.
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$target="work/catalog-release.zip"
$folder="work/release-"+[guid]::NewGuid().ToString("N")
npm --prefix web run build
if($LASTEXITCODE){throw 'React release build failed'}
dotnet publish server -c Release --no-restore -p:UseAppHost=false -o $folder
if($LASTEXITCODE){throw 'Publish failed'}
$assets="$folder/wwwroot"
if(!(Test-Path "$assets/index.html")){throw 'Missing production web bundle'}
foreach($file in 'collection-icons.png','favicon.svg','robots.txt','tdmrep.json'){
    if((Get-FileHash "$assets/$file").Hash -ne (Get-FileHash "web/public/$file").Hash){
        throw "Unexpected public file: $file"
    }
}
$folderPath=(Resolve-Path $folder).Path
foreach($file in Get-ChildItem $folder -Recurse -File -Force){
    $relative=$file.FullName.Substring($folderPath.Length+1).Replace('\','/')
    if($relative.StartsWith('wwwroot/')){
        if($relative -notmatch '^wwwroot/(collection-icons\.png|(favicon\.svg|robots\.txt|tdmrep\.json|index\.html|assets/index-[a-zA-Z0-9_-]+\.(css|js))(\.(gz|br))?)$'){
            throw "Unexpected asset $relative"
        }
        if($relative.EndsWith('.js') -and (Select-String -SimpleMatch '__coverage__' -Quiet -Path $file.FullName)){
            throw 'Unexpected coverage instrumentation'
        }
    }elseif($relative -notmatch '(\.dll|\.pdb|\.deps\.json|\.runtimeconfig\.json|\.staticwebassets\.endpoints\.json|web\.config|\.so|\.dylib)$'){
        throw "Unexpected publish file $relative"
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $folder).Path,(Join-Path $PWD $target))
