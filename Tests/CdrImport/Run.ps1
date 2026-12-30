param(
    [switch] $Large,
    [switch] $Alignment,
    [string] $AutoCadRoot='D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
    [string] $Output='artifacts/cdr-import',
    [string] $Plugin='artifacts/cad-package/AutoCAD2021-2024/XYDSignTool.dll',
    [string] $Compiler='D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe'
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Output).Path
if ($Alignment -and $Large) {throw 'Choose one test at a time.'}
if (!$Alignment -and !$Large -and !(Test-Path -LiteralPath "$root\parking.cdr")) {throw 'Place the parking sample copy in the output directory.'}
& $Compiler /nologo /platform:x64 /target:library "/r:$AutoCadRoot\acdbmgd.dll" "/r:$AutoCadRoot\accoremgd.dll" "/r:$AutoCadRoot\acmgd.dll" "/r:$Plugin" "/out:$root\CdrImportTests.dll" "$PSScriptRoot\Host.cs" "$PSScriptRoot\Alignment.cs"
if ($LASTEXITCODE) {throw 'Test build failed'}
$trust=Join-Path $env:ProgramFiles 'Autodesk\ApplicationPlugins\XYDSignTool.bundle'
$stage=[IO.Path]::GetFullPath((Join-Path $trust ('Verification_'+[Guid]::NewGuid().ToString('N'))))
if (!(Test-Path -LiteralPath $trust) -or !$stage.StartsWith($trust+'\Verification_')) {throw 'Invalid test path'}
New-Item -ItemType Directory -Path $stage | Out-Null
$old=$env:XYD_CDR_TEST
try {
    $env:XYD_CDR_TEST=$root
    $env:XYD_CDR_LOG=if ($Large) {'rail-results.txt'} elseif ($Alignment) {'alignment-results.txt'} else {'results.txt'}
    Copy-Item -LiteralPath $Plugin,"$root\CdrImportTests.dll" -Destination $stage
    Copy-Item -LiteralPath Blocks\XYD_TitleBlocks.dwg -Destination "$stage\input.dwg"
    $slash=$stage.Replace('\','/')
    $scr=@"
NETLOAD
"$slash/XYDSignTool.dll"
NETLOAD
"$slash/CdrImportTests.dll"
XYD_CDR_CHECK
_.U
XYD_CDR_UNDO
_.QUIT
_N

"@
    if($Large){ $scr=$scr -replace '(?s)XYD_CDR_CHECK.*?XYD_CDR_UNDO','XYD_CDR_LARGE' }
    if($Alignment){ $scr=$scr -replace '(?s)XYD_CDR_CHECK.*?XYD_CDR_UNDO','XYD_CDR_ALIGNMENT' }
    [IO.File]::WriteAllText("$stage\run.scr",$scr,[Text.Encoding]::ASCII)
    [IO.File]::WriteAllText("$root\$env:XYD_CDR_LOG",'')
    $process=Start-Process -FilePath "$AutoCadRoot\accoreconsole.exe" -WorkingDirectory $stage -WindowStyle Hidden -PassThru -ArgumentList @('/i',('"' + $stage + '\input.dwg"'),'/s',('"' + $stage + '\run.scr"'),'/l','en-US') -RedirectStandardOutput "$root\console.txt" -RedirectStandardError "$root\errors.txt"
    if (!$process.WaitForExit(240000)) { $process.Kill(); throw 'AutoCAD test timeout' }
    $log=Get-Content -LiteralPath "$root\$env:XYD_CDR_LOG" -Raw
    Write-Output $log
    if ($log -match 'FAIL' -or $log -notmatch 'DONE') {throw 'CDR regression failed'}
} finally {
    $env:XYD_CDR_TEST=$old
    if ($null -ne $process) { $process.Dispose() }
    for ($attempt=0;$attempt -lt 4;$attempt++) {
        try { Remove-Item -LiteralPath $stage -Recurse -Force; break }
        catch { if ($attempt -eq 3) {throw}; Start-Sleep -Milliseconds 500 }
    }
}
