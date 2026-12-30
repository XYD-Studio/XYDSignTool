param([string]$Drawing="color",[string]$Name="checking",[string]$AutoCadRoot='D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024')
$ErrorActionPreference='Stop'
$root=(Resolve-Path 'artifacts\cdr-import').Path
$compiler='D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe'
& $compiler /nologo /platform:x64 /target:library "/r:$AutoCadRoot\acdbmgd.dll" "/r:$AutoCadRoot\accoremgd.dll" "/r:$AutoCadRoot\acmgd.dll" "/out:$root\Plot.dll" "$PSScriptRoot\Plot.cs"
if($LASTEXITCODE){throw 'Plot test compile failed'}
$trusted=Join-Path $env:ProgramFiles 'Autodesk\ApplicationPlugins\XYDSignTool.bundle'
$stage=[IO.Path]::GetFullPath((Join-Path $trusted ('Verification_'+[Guid]::NewGuid().ToString('N'))))
if (!$stage.StartsWith($trusted+'\Verification_')) {throw 'Invalid plot test path'}
New-Item -ItemType Directory -Path $stage|Out-Null
$env:XYD_PLOT_RESULT="$root\$Name.pdf"
try {
    Copy-Item -LiteralPath "$root\Plot.dll" -Destination $stage
    Copy-Item -LiteralPath "$root\$Drawing.dwg" -Destination "$stage\plot.dwg"
    $slash=$stage.Replace('\','/')
    $scr=@"
_.NETLOAD
"$slash/Plot.dll"
XYD_CDR_PLOT
_.QUIT
_Y

"@
    [IO.File]::WriteAllText("$stage\run.scr",$scr,[Text.Encoding]::ASCII)
    $proc=Start-Process -FilePath "$AutoCadRoot\accoreconsole.exe" -WorkingDirectory $stage -WindowStyle Hidden -PassThru -ArgumentList @('/i',('"' + $stage + '\plot.dwg"'),'/s',('"' + $stage + '\run.scr"'),'/l','en-US') -RedirectStandardOutput "$root\$Name-plot.log" -RedirectStandardError "$root\$Name-plot.err"
    if(!$proc.WaitForExit(90000)){ $proc.Kill();throw 'Plot timeout' }
    if(Test-Path -LiteralPath "$root\$Name.pdf.log"){Get-Content -LiteralPath "$root\$Name.pdf.log"}
    if(!(Test-Path -LiteralPath "$root\$Name.pdf")){throw 'No PDF'}
    & pdftoppm -singlefile -scale-to 1290 -png "$root\$Name.pdf" "$root\$Name"
} finally {
    if($null -ne $proc){$proc.Dispose()}
    for ($attempt=0;$attempt -lt 6;$attempt++) {
        try { Remove-Item -LiteralPath $stage -Recurse -Force; break }
        catch { if($attempt -eq 5){throw};Start-Sleep -Milliseconds 500 }
    }
}
