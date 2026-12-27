param(
    [Parameter(Mandatory)][string]$Fixture,
    [string]$AutoCadRoot = 'D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
    [string]$MSBuild = 'D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$inputFile = (Resolve-Path -LiteralPath (Join-Path $Fixture 'width.dwg')).Path
$id = [Guid]::NewGuid().ToString('N')
$output = (New-Item -ItemType Directory -Path (Join-Path $repo "artifacts/frame-next/desktop-$id")).FullName
$trustedRoot = (Resolve-Path -LiteralPath (Join-Path $env:ProgramFiles 'Autodesk/ApplicationPlugins')).Path
$stage = [IO.Path]::GetFullPath((Join-Path $trustedRoot "XYDFrameTest_$id"))
if ((Split-Path -Parent $stage) -ne $trustedRoot) { throw 'Invalid test staging path' }

# A unique assembly name prevents the installed plugin from satisfying the test reference.
& $MSBuild (Join-Path $repo 'XYDSignTool.csproj') /p:Platform=x64 /p:Configuration=Release /p:AssemblyName=XYDFrameDesktopQA "/p:AcadRefDir=$AutoCadRoot" "/p:OutputPath=$output/" "/p:BaseIntermediateOutputPath=$output/obj/" /nologo /v:minimal
if ($LASTEXITCODE) { throw 'Desktop test plugin build failed' }
& $MSBuild (Join-Path $PSScriptRoot 'V13Tests.csproj') "/p:AcadRefDir=$AutoCadRoot" "/p:XYDPluginPath=$output/XYDFrameDesktopQA.dll" "/p:OutputPath=$output/" "/p:BaseIntermediateOutputPath=$output/tests/" /nologo /v:minimal
if ($LASTEXITCODE) { throw 'Desktop test harness build failed' }

$drawing = Join-Path $output 'frame-desktop-test.dwg'
Copy-Item -LiteralPath $inputFile -Destination $drawing
$previous = $env:XYD_FRAME_DESKTOP_OUTPUT
$proc = $null
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $env:XYD_FRAME_DESKTOP_OUTPUT = $output
    Copy-Item -LiteralPath "$output\XYDFrameDesktopQA.dll","$output\V13Tests.dll" -Destination $stage
    $script = Join-Path $stage 'test.scr'
    [IO.File]::WriteAllLines($script,@(
        '_.NETLOAD', ('"' + $stage.Replace('\','/') + '/V13Tests.dll"'),
        'XYD_FRAME_DESKTOP_TEST', '_.QUIT', '_N', ''
    ),[Text.Encoding]::ASCII)
    $proc = Start-Process -FilePath (Join-Path $AutoCadRoot 'acad.exe') -WorkingDirectory $output -ArgumentList @(
        ('"' + $drawing + '"'), '/nologo', '/b', ('"' + $script + '"')
    ) -WindowStyle Hidden -PassThru
    if (!$proc.WaitForExit(90000)) { throw "AutoCAD did not finish. Check PID $($proc.Id) and $output" }
    $lines = Get-Content -LiteralPath "$output/desktop.txt" -Encoding UTF8
    Write-Output $lines
    if ($lines -match '^FAIL' -or @($lines -match '^PASS').Count -ne 3) { throw "Desktop tests failed. See $output" }
    foreach ($file in 'fields.png','extended.png','edit.png','width.png','overflow.png','write.png','frame.pdf') {
        if (!(Test-Path -LiteralPath (Join-Path $output $file))) { throw "Missing $file in $output" }
    }
    Write-Output "Desktop artifacts: $output"
} finally {
    $env:XYD_FRAME_DESKTOP_OUTPUT = $previous
    if ((!$proc -or $proc.HasExited) -and (Resolve-Path -LiteralPath $stage).Path -eq $stage) {
        foreach ($file in 'test.scr','V13Tests.dll','XYDFrameDesktopQA.dll') {
            $target = Join-Path $stage $file
            if (Test-Path -LiteralPath $target -PathType Leaf) { Remove-Item -LiteralPath $target }
        }
        if (!(Get-ChildItem -LiteralPath $stage -Force)) { Remove-Item -LiteralPath $stage }
    }
    if ($proc) { $proc.Dispose() }
}
