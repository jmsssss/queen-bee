$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Invoke-DotnetChecked {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed $LASTEXITCODE" }
}
Invoke-DotnetChecked restore --locked-mode
Invoke-DotnetChecked build -c Release --no-restore
Invoke-DotnetChecked test -c Release --no-build
$out = Join-Path $PWD 'artifacts/0.4.0/win-x64'
foreach ($p in 'Desktop','Agent','Runtime.Worker','Cli') {
    Invoke-DotnetChecked publish "src/QueenBee.$p" -r win-x64 -c Release --no-restore --self-contained true -o $out
}
& node packaging/stage-runtime.mjs win-x64 "$out"
if ($LASTEXITCODE -ne 0) { throw 'runtime staging failed' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $PWD "artifacts/0.4.0/QueenBee-win-x64-dev.zip"
if (Test-Path $zip) { [System.IO.File]::Delete($zip) }
[System.IO.Compression.ZipFile]::CreateFromDirectory($out, $zip)
Get-FileHash artifacts/0.4.0/QueenBee-win-x64-dev.zip | Format-List | Out-File artifacts/0.4.0/QueenBee-win-x64-dev.zip.sha256

$compiler=Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
if(Test-Path $compiler){
    & $compiler packaging/QueenBee.iss
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
    Get-FileHash artifacts/0.4.0/QueenBee-win-x64-setup-dev.exe | Format-List | Out-File artifacts/0.4.0/QueenBee-win-x64-setup-dev.exe.sha256
}
