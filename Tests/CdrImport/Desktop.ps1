param([string]$Name="color",[string]$AutoCadRoot='D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
      [string]$Compiler='D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe')
$ErrorActionPreference="Stop"
$root=(Resolve-Path 'artifacts\cdr-import').Path
& $Compiler /nologo /platform:x64 /target:library "/r:$AutoCadRoot\acdbmgd.dll" "/r:$AutoCadRoot\accoremgd.dll" "/r:$AutoCadRoot\acmgd.dll" "/r:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" "/out:$root\Desktop.dll" "$PSScriptRoot\Desktop.cs"
if ($LASTEXITCODE) {throw 'Desktop test build failed'}
if (!(Test-Path -LiteralPath "$root\$Name.dwg")) {throw 'Create test drawings with Run.ps1 first'}
$trusted=Join-Path $env:ProgramFiles 'Autodesk\ApplicationPlugins\XYDSignTool.bundle'
$stage=[IO.Path]::GetFullPath((Join-Path $trusted ('Verification_'+[Guid]::NewGuid().ToString('N'))))
if (!$stage.StartsWith($trusted+'\Verification_') -or $Name -notin @("color","edges","baseline","both")) {throw 'Invalid desktop test'}
New-Item -ItemType Directory -Path $stage | Out-Null
$old=$env:XYD_CDR_DESKTOP
try {
    $env:XYD_CDR_DESKTOP=$root
    Copy-Item -LiteralPath "$root\Desktop.dll" -Destination $stage
    $slash=$stage.Replace('\','/')
    $scr=@"
_.NETLOAD
"$slash/Desktop.dll"
XYD_CDR_DESKTOP

"@
    [IO.File]::WriteAllText("$stage\run.scr",$scr,[Text.Encoding]::ASCII)
    $proc=Start-Process -FilePath "$AutoCadRoot\acad.exe" -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList @(('"' + $root + '\'+$Name+'.dwg"'),'/nologo','/b',('"' + $stage + '\run.scr"'))
    Write-Output "Started test $Name (PID $($proc.Id))"
    if (!$proc.WaitForExit(1200000)) {throw "Script didn't exit. Inspect only the test process $($proc.Id)"}
    Get-Content -LiteralPath "$root\desktop.log" -Tail 9
} finally {
    $env:XYD_CDR_DESKTOP=$old
    if ($null -eq $proc -or $proc.HasExited) { Remove-Item -LiteralPath $stage -Recurse -Force }
    if ($null -ne $proc) { $proc.Dispose() }
}
