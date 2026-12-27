param(
    [string]$AutoCadRoot = 'D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
    [string]$MSBuild = 'D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe',
    [string]$PluginPath
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrEmpty($PluginPath)) {
    $PluginPath = Join-Path $repo 'Installer/Build/XYDSignTool.bundle/Contents/AutoCAD2021-2024/XYDSignTool.dll'
}
$plugin = (Resolve-Path -LiteralPath $PluginPath).Path
$id = [Guid]::NewGuid().ToString('N')
$output = Join-Path $repo "artifacts/v16-tests/$id"
$trusted = (Resolve-Path -LiteralPath (Join-Path $env:ProgramFiles 'Autodesk/ApplicationPlugins')).Path
$stage = [IO.Path]::GetFullPath((Join-Path $trusted "XYDV16Test_$id"))
if (-not $stage.StartsWith($trusted + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid staging path.' }
New-Item -ItemType Directory -Path $stage, $output | Out-Null
$previousRoot = $env:XYD_V16_TEST_ROOT
$previousOutput = $env:XYD_V16_TEST_OUTPUT
try {
    & $MSBuild (Join-Path $PSScriptRoot 'V13Tests.csproj') /t:Build /nologo /v:minimal "/p:AcadRefDir=$AutoCadRoot" "/p:XYDPluginPath=$plugin" "/p:OutputPath=$output/" "/p:BaseIntermediateOutputPath=$output/obj/"
    if ($LASTEXITCODE) { throw 'V1.6 test harness build failed.' }
    Copy-Item -LiteralPath $plugin, (Join-Path $output 'V13Tests.dll') -Destination $stage
    Copy-Item -LiteralPath (Join-Path $repo 'Blocks') -Destination $stage -Recurse
    $drawing = Join-Path $stage 'test-input.dwg'
    Copy-Item -LiteralPath (Join-Path $stage 'Blocks/XYD_TitleBlocks.dwg') -Destination $drawing
    $script = Join-Path $stage 'run.scr'
    $scriptDir = $stage.Replace('\', '/')
    [IO.File]::WriteAllLines($script, @(
        '_.NETLOAD', ('"' + $scriptDir + '/' + [IO.Path]::GetFileName($plugin) + '"'),
        '_.NETLOAD', ('"' + $scriptDir + '/V13Tests.dll"'),
        'XYD_V16_INSERT_FRAME', '10000,0',
        'XYD_V16_ROTATED_FRAME', '3000,400,0',
        'XYD_V16_TEST',
        'XYD_V13_INSERT_SIGN', 'A', '0,0',
        'XYD_V16_REUSE_FIXTURE',
        'XYD_V13_INSERT_SIGN', 'D', '100000,0',
        'XYD_V16_LOCK_FIXTURE', 'XYD_LOCK_SIGNS', 'XYD_V16_LOCK_CHECK',
        '_.U', 'XYD_V16_UNDO_CHECK',
        'XYD_V16_BLOCK_LAYER_FIXTURE', 'XYD_UNLOCKBLOCKLAYERS', 'XYD_V16_BLOCK_LAYER_CHECK',
        '_.U', 'XYD_V16_BLOCK_LAYER_UNDO',
        '_.QUIT', '_Y', ''
    ), [Text.Encoding]::ASCII)
    $env:XYD_V16_TEST_ROOT = $repo
    $env:XYD_V16_TEST_OUTPUT = $output
    $process = Start-Process -FilePath (Join-Path $AutoCadRoot 'accoreconsole.exe') -WorkingDirectory $output -ArgumentList @(
        '/i', ('"' + $drawing + '"'), '/s', ('"' + $script + '"'), '/l', 'en-US'
    ) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output 'console.log') -RedirectStandardError (Join-Path $output 'console.err')
    try {
        if (-not $process.WaitForExit(55000)) {
            Stop-Process -Id $process.Id
            throw "AutoCAD test timed out. Logs: $output"
        }
    } finally { $process.Dispose() }

    foreach ($file in 'results.txt', 'lock-undo.txt', 'frame-insert.txt', 'rotated-frame.txt', 'block-layers.txt') {
        $result = Join-Path $output $file
        if (-not (Test-Path -LiteralPath $result)) { throw "Missing $file. Logs: $output" }
        $lines = Get-Content -LiteralPath $result
        Write-Output $lines
        if ($lines -match '^FAIL') { throw "V1.6 regression failed. Logs: $output" }
    }
    (Get-FileHash -LiteralPath $plugin).Hash | Set-Content (Join-Path $output 'tested-plugin.sha256')
    Write-Output "V1.6 test artifacts: $output"
} finally {
    $env:XYD_V16_TEST_ROOT = $previousRoot
    $env:XYD_V16_TEST_OUTPUT = $previousOutput
    if (Test-Path -LiteralPath $stage) {
        $resolved = (Resolve-Path -LiteralPath $stage).Path
        if ($resolved.Equals($stage, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
