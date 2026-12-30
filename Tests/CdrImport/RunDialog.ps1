param(
    [string] $Output='artifacts/cdr-import',
    [string] $Compiler='D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe'
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Output).Path
if (!(Test-Path -LiteralPath "$root\parking.cdr")) {throw 'Place the parking sample copy in the output directory.'}
& $Compiler /nologo /platform:x64 /utf8output "/out:$root\DialogTest.exe" CdrImport\Model.cs CdrImport\Geometry.cs CdrImport\CorelReader.cs CdrImport\Vector*.cs CdrImport\Preview.cs CdrImport\ImportDialog.cs "$PSScriptRoot\Dialog.cs"
if ($LASTEXITCODE) {throw 'Dialog test build failed'}
Push-Location -LiteralPath $root
try {
    & .\DialogTest.exe | Tee-Object -FilePath dialog.log
    if ($LASTEXITCODE) {throw 'Dialog test failed'}
} finally {
    Pop-Location
}
