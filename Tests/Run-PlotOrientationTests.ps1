param(
    [string]$AutoCadRoot = 'D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
    [string]$MSBuild = 'D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe',
    [string]$Python = 'python',
    [string]$PdfToPpm = 'pdftoppm'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$id = [Guid]::NewGuid().ToString('N')
$output = Join-Path $repo "artifacts/plot-orientation-tests/$id"
$pluginDirectory = Join-Path $output 'plugin'
$testDirectory = Join-Path $output 'harness'
$assemblyName = 'XYDSignToolPlotOrientationQA'
$pluginPath = Join-Path $pluginDirectory "$assemblyName.dll"
$trustedRoot = (Resolve-Path -LiteralPath (Join-Path $env:ProgramFiles 'Autodesk/ApplicationPlugins')).Path
$stage = [IO.Path]::GetFullPath((Join-Path $trustedRoot "XYDPlotOrientation_$id"))
if (-not $stage.StartsWith($trustedRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid trusted staging path.' }
New-Item -ItemType Directory -Path $output, $stage | Out-Null

$previousOutput = $env:XYD_PLOT_ORIENTATION_TEST_OUTPUT
try {
    & $MSBuild (Join-Path $repo 'XYDSignTool.csproj') /t:Build /p:Configuration=Release /p:Platform=x64 /nologo /v:minimal "/p:AcadRefDir=$AutoCadRoot" "/p:AssemblyName=$assemblyName" "/p:OutputPath=$pluginDirectory/" "/p:BaseIntermediateOutputPath=$output/obj-plugin/"
    if ($LASTEXITCODE) { throw 'Plot test plug-in build failed.' }
    & $MSBuild (Join-Path $PSScriptRoot 'V13Tests.csproj') /t:Build /nologo /v:minimal "/p:AcadRefDir=$AutoCadRoot" "/p:XYDPluginPath=$pluginPath" "/p:OutputPath=$testDirectory/" "/p:BaseIntermediateOutputPath=$output/obj-tests/"
    if ($LASTEXITCODE) { throw 'Plot test harness build failed.' }

    Copy-Item -LiteralPath $pluginPath, (Join-Path $testDirectory 'V13Tests.dll') -Destination $stage
    $drawing = Join-Path $stage 'orientation-input.dwg'
    Copy-Item -LiteralPath (Join-Path $repo 'Blocks/XYD_TitleBlocks.dwg') -Destination $drawing
    $script = Join-Path $stage 'run.scr'
    $scriptStage = $stage.Replace('\', '/')
    [IO.File]::WriteAllLines($script, @(
        '_.NETLOAD', ('"' + $scriptStage + '/' + $assemblyName + '.dll"'),
        '_.NETLOAD', ('"' + $scriptStage + '/V13Tests.dll"'),
        'XYD_PLOT_ORIENTATION_TEST', '_.QUIT', '_N', ''
    ), [Text.Encoding]::ASCII)

    $env:XYD_PLOT_ORIENTATION_TEST_OUTPUT = $output
    $core = Join-Path $AutoCadRoot 'accoreconsole.exe'
    $process = Start-Process -FilePath $core -WorkingDirectory $stage -ArgumentList @(
        '/i', ('"' + $drawing + '"'), '/s', ('"' + $script + '"'), '/l', 'en-US'
    ) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output 'console.log') -RedirectStandardError (Join-Path $output 'console.err')
    try {
        if (-not $process.WaitForExit(55000)) {
            Stop-Process -Id $process.Id
            throw "Plot test timed out. Logs: $output"
        }
    } finally {
        $process.Dispose()
    }

    $results = Get-Content -LiteralPath (Join-Path $output 'results.txt') -Raw
    Write-Output $results
    if ($results -notmatch '^PASS') { throw "Plot regression failed. Logs: $output" }
    foreach ($name in 'baseline', 'rotated-model', 'paper-from-model', 'paper-active', 'oblique-paper') {
        & $PdfToPpm -r 120 -gray -singlefile (Join-Path $output "$name.pdf") (Join-Path $output $name)
        if ($LASTEXITCODE) { throw "Could not rasterize $name. Logs: $output" }
    }
    & $Python (Join-Path $PSScriptRoot 'Verify-PlotOrientation.py') $output
    if ($LASTEXITCODE) { throw "PDF orientation regression failed. Logs: $output" }
    Write-Output "Plot orientation test artifacts: $output"
} finally {
    $env:XYD_PLOT_ORIENTATION_TEST_OUTPUT = $previousOutput
    if (Test-Path -LiteralPath $stage) {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        if ($resolvedStage.Equals($stage, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
