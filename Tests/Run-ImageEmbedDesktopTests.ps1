param(
    [Parameter(Mandatory)][string]$PluginPath,
    [string]$AutoCadRoot = 'D:\Program Files\autodesk\AutoCAD 2024\AutoCAD 2024',
    [string]$Language = 'zh-CN',
    [ValidateSet('DIB', 'EMF')][string]$Format = 'DIB',
    [switch]$SuspendInstalledBundle,
    [string]$Python = 'python',
    [string]$PdfToPpm = 'pdftoppm',
    [string]$MSBuild = 'D:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe'
)
$ErrorActionPreference = 'Stop'

if (Get-Process acad, accoreconsole -ErrorAction SilentlyContinue) {
    throw 'Close AutoCAD before running the isolated desktop regression.'
}
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw 'Run this script in an STA PowerShell process (powershell.exe -STA).'
}

$repository = Split-Path -Parent $PSScriptRoot
$plugin = (Resolve-Path -LiteralPath $PluginPath).Path
$native = Join-Path (Split-Path -Parent $plugin) 'XYDImageEmbed.dll'
if (-not (Test-Path -LiteralPath $native -PathType Leaf)) { throw "Native module is missing next to $plugin" }
if ([Reflection.AssemblyName]::GetAssemblyName($plugin).Version -ne [version]'1.6.0.0') { throw 'V1.6 assembly required' }
$cad = Join-Path $AutoCadRoot 'acad.exe'
$core = Join-Path $AutoCadRoot 'accoreconsole.exe'
$template = Join-Path $AutoCadRoot "UserDataCache/$($Language.ToLowerInvariant())/Template/acadiso.dwt"
if (-not (Test-Path -LiteralPath $template -PathType Leaf)) {
    $localizedTemplate = Get-ChildItem -LiteralPath (Join-Path $AutoCadRoot 'UserDataCache') -Filter 'acadiso.dwt' -Recurse -File | Select-Object -First 1
    if ($null -eq $localizedTemplate) { throw 'AutoCAD acadiso.dwt template was not found' }
    $template = $localizedTemplate.FullName
}
$fixtures = Join-Path $PSScriptRoot 'ImageEmbedFixtures.py'

& $MSBuild (Join-Path $PSScriptRoot 'ImageEmbedDesktopTests.csproj') /v:minimal /nologo "/p:AcadRefDir=$AutoCadRoot"
if ($LASTEXITCODE) { throw 'Desktop test harness compilation failed' }

$identity = [Guid]::NewGuid().ToString('N')
$output = Join-Path $repository ("artifacts/image-embed-regression/" + $Format.ToLowerInvariant() + '-' + $identity)
$testRoot = [IO.Path]::GetFullPath((Join-Path $env:TEMP ('XYD-ImageEmbedQA-' + $identity)))
$trustedRoot = [IO.Path]::GetFullPath((Join-Path $env:ProgramFiles 'Autodesk/ApplicationPlugins'))
$stage = [IO.Path]::GetFullPath((Join-Path $trustedRoot ('XYDImageEmbedRegression_' + $identity)))
if (-not $stage.StartsWith($trustedRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid trusted staging directory' }
New-Item -ItemType Directory -Path $output, $testRoot, $stage | Out-Null
$testDll = Join-Path $stage 'ImageEmbedDesktopTests.dll'
$pluginDll = Join-Path $stage 'XYDSignTool.dll'
$prepareDrawing = Join-Path $testRoot 'ImageEmbedPrepare.dwg'
$seedDrawing = Join-Path $testRoot 'ImageEmbedSeed.dwg'
$importDrawing = Join-Path $testRoot 'ImageEmbedImport.dwg'
$reopenDirectory = Join-Path $testRoot 'dwg-only'
$reopenedDrawing = Join-Path $reopenDirectory 'ImageEmbedReopen.dwg'
$oldRoot = $env:XYD_IMAGE_EMBED_TEST_ROOT
$oldFormat = $env:XYD_IMAGE_EMBED_TEST_FORMAT
$clipboardWindow = [IntPtr]::Zero
$clipboardSession = [IntPtr]::Zero
$manifest = Join-Path $trustedRoot 'XYDSignTool.bundle/PackageContents.xml'
$suspendedManifest = $manifest + '.image-embed-qa-' + $identity
$manifestHash = $null
$savedDemandLoads = [Collections.Generic.List[object]]::new()

function Write-CadScript([string]$Name, [string[]]$Commands) {
    $path = Join-Path $stage ($Name + '.scr')
    [IO.File]::WriteAllLines($path, @($Commands) + @(''), [Text.Encoding]::ASCII)
    return $path
}

function Send-Phase([string]$Drawing, [string]$Script, [switch]$Desktop) {
    $drawingArgument = '"' + $Drawing + '"'
    $scriptArgument = '"' + $Script + '"'
    $logPrefix = Join-Path $testRoot ([IO.Path]::GetFileNameWithoutExtension($Script))
    if ($Desktop) {
        # This is the graphics-host pass, including the interactive display and native OLE.
        $profileArgument = '"' + (Get-Content -LiteralPath (Join-Path $testRoot 'autocad-profile.txt') -Raw -Encoding UTF8).Trim() + '"'
        $process = Start-Process -FilePath $cad -WorkingDirectory $testRoot -ArgumentList @($drawingArgument, '/p', $profileArgument, '/nologo', '/b', $scriptArgument) -WindowStyle Normal -PassThru
    } else {
        $process = Start-Process -FilePath $core -WorkingDirectory $testRoot -ArgumentList @('/i', $drawingArgument, '/s', $scriptArgument, '/l', $Language) -WindowStyle Hidden -PassThru -RedirectStandardOutput ($logPrefix + '.log') -RedirectStandardError ($logPrefix + '.err')
    }
    $deadline = [DateTime]::UtcNow.AddMinutes(7)
    try {
        while (-not $process.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -ge $deadline) {
                $process.Kill()
                throw "AutoCAD test phase timed out ($Script). See $testRoot"
            }
        }
        $exitCode = $process.ExitCode
        if ($null -ne $exitCode -and $exitCode -ne 0) {
            if (-not $Desktop) { throw "AutoCAD test phase exited $exitCode. See $testRoot" }
            # A desktop exit status alone does not establish whether its DWG or PDF was written.
            # The next phase independently checks the recorded results and real output files.
            Write-Warning "AutoCAD desktop exited $exitCode in $Script. Checking its output files."
        }
    } finally {
        $process.Dispose()
    }
}

function Read-Results([string]$Expected) {
    $resultsPath = Join-Path $testRoot 'results.txt'
    if (-not (Test-Path -LiteralPath $resultsPath)) { throw "No results for $Expected" }
    $result = Get-Content -LiteralPath $resultsPath -Raw
    if ($result -match '(?m)^FAIL\b' -or $result -notmatch ('(?m)^PASS ' + [Regex]::Escape($Expected) + '\r?$')) {
        throw "Regression phase failed ($Expected).`n$result"
    }
}

function Start-ClipboardIsolation {
    if (-not ('ImageEmbedTestClipboard' -as [type])) {
        Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ImageEmbedTestClipboard {
    [DllImport(@"$native", ExactSpelling = true)] public static extern int XydBeginImageClipboard(IntPtr hwnd, out IntPtr session);
    [DllImport(@"$native", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int XydPublishImage(IntPtr session, string path, int format, out int width, out int height);
    [DllImport(@"$native", ExactSpelling = true)] public static extern int XydEndImageClipboard(IntPtr session);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameters);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hwnd);
}
"@
    }
    $script:clipboardWindow = [ImageEmbedTestClipboard]::CreateWindowEx(0, 'Static', 'ImageEmbedQA Clipboard', 0, 0, 0, 0, 0, [IntPtr](-3), [IntPtr]::Zero, [IntPtr]::Zero, [IntPtr]::Zero)
    if ($clipboardWindow -eq [IntPtr]::Zero) { throw 'Cannot create a clipboard owner for the regression' }
    $result = [ImageEmbedTestClipboard]::XydBeginImageClipboard($clipboardWindow, [ref]$script:clipboardSession)
    if ($result -lt 0) { throw ('Could not save QA clipboard data (0x{0:X8})' -f $result) }
    $width = 0
    $height = 0
    $placeholder = Join-Path $testRoot 'clipboard-placeholder.bmp'
    $result = [ImageEmbedTestClipboard]::XydPublishImage($clipboardSession, $placeholder, 0, [ref]$width, [ref]$height)
    if ($result -lt 0 -or $width -ne 1 -or $height -ne 1) { throw ('Could not isolate QA clipboard data (0x{0:X8})' -f $result) }
}

function Suspend-XYDBundle {
    if (-not $SuspendInstalledBundle -or -not (Test-Path -LiteralPath $manifest)) { return }
    $script:manifestHash = (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash
    Move-Item -LiteralPath $manifest -Destination $suspendedManifest
    $productKey = (Get-Content -LiteralPath (Join-Path $testRoot 'autocad-product-key.txt') -Raw -Encoding UTF8).Trim()
    $applications = 'Registry::HKEY_CURRENT_USER\' + $productKey + '\Applications'
    $installedDirectory = [IO.Path]::GetFullPath((Split-Path -Parent $manifest)) + '\'
    foreach ($key in Get-ChildItem -LiteralPath $applications -ErrorAction SilentlyContinue) {
        $path = $key.GetValue('LOADER', '')
        if ($path.StartsWith($installedDirectory, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($path) -ieq 'XYDSignTool.dll' -and $null -ne $key.GetValue('LOADCTRLS', $null)) {
            $savedDemandLoads.Add(@{ Path = $key.PSPath; Value = $key.GetValue('LOADCTRLS'); Kind = $key.GetValueKind('LOADCTRLS') })
            Set-ItemProperty -LiteralPath $key.PSPath -Name LOADCTRLS -Value 0
        }
    }
}

function Restore-XYDBundle {
    try {
        foreach ($entry in $savedDemandLoads) {
            if (Test-Path -LiteralPath $entry.Path) {
                Set-ItemProperty -LiteralPath $entry.Path -Name LOADCTRLS -Value $entry.Value -Type $entry.Kind
            }
        }
    } finally {
        if (Test-Path -LiteralPath $suspendedManifest) {
            Move-Item -LiteralPath $suspendedManifest -Destination $manifest
            if ((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -ne $manifestHash) {
                throw 'Restored installed bundle manifest checksum changed.'
            }
        }
    }
}

$testCommand = @('_.NETLOAD', ('"' + $testDll.Replace('\', '/') + '"'))
$logStart = @(
    '(setq xyd-qa-log-path (getvar "LOGFILEPATH") xyd-qa-log-mode (getvar "LOGFILEMODE"))',
    ('(setvar "LOGFILEPATH" "' + $testRoot.Replace('\', '/') + '/")'),
    '_.LOGFILEON'
)
$logEnd = '(progn (setvar "LOGFILEMODE" xyd-qa-log-mode) (setvar "LOGFILEPATH" xyd-qa-log-path))'
try {
    Copy-Item -LiteralPath (Join-Path $repository 'artifacts/image-embed-regression/harness/ImageEmbedDesktopTests.dll') -Destination $testDll
    Copy-Item -LiteralPath $plugin -Destination $pluginDll
    Copy-Item -LiteralPath $native -Destination $stage
    Copy-Item -LiteralPath $template -Destination $prepareDrawing
    Get-FileHash -LiteralPath $plugin, $native -Algorithm SHA256 | Format-Table -AutoSize | Out-String -Width 350 | Set-Content -LiteralPath (Join-Path $output 'tested-binaries.txt')
    & $Python $fixtures build $testRoot | Tee-Object -FilePath (Join-Path $output 'fixture-sizes.txt')
    if ($LASTEXITCODE) { throw 'Fixture creation failed' }

    $env:XYD_IMAGE_EMBED_TEST_ROOT = $testRoot
    $env:XYD_IMAGE_EMBED_TEST_FORMAT = if ($Format -eq 'DIB') { '0' } else { '1' }
    $prepareScript = Write-CadScript 'prepare' ($testCommand + @('XYD_IMGQA_DISABLE_AUTOLOAD', 'XYD_IMGQA_SEED', '_.QUIT', '_N'))
    Send-Phase $prepareDrawing $prepareScript
    Read-Results 'disable-autoload'
    Read-Results 'seed drawing'
    Copy-Item -LiteralPath $seedDrawing -Destination $importDrawing
    Suspend-XYDBundle

    $importScript = Write-CadScript 'import' ($logStart + $testCommand + @(
        'XYD_IMGQA_IMPORT_UNDO', '_.U', 'XYD_IMGQA_CHECK_UNDO',
        'XYD_IMGQA_SELECTED_FILES', '_.U', 'XYD_IMGQA_CHECK_UNDO',
        'XYD_IMGQA_IMPORT', '_.QSAVE', $logEnd, '_.QUIT', '_N'))
    Send-Phase $importDrawing $importScript -Desktop
    Read-Results 'one U removes the batch'
    Read-Results 'import only selected files in filename order'
    Read-Results 'import small, large and mixed batches'

    New-Item -ItemType Directory -Path $reopenDirectory | Out-Null
    Copy-Item -LiteralPath $importDrawing -Destination $reopenedDrawing
    $sourceFolder = Join-Path $testRoot 'fixtures'
    $offlineFolder = Join-Path $testRoot 'fixtures-offline'
    Move-Item -LiteralPath $sourceFolder -Destination $offlineFolder
    Start-ClipboardIsolation
    $reopenScript = Write-CadScript 'reopen' ($logStart + $testCommand + @('XYD_IMGQA_REOPEN', $logEnd, '_.QUIT', '_N'))
    Send-Phase $reopenedDrawing $reopenScript -Desktop
    Read-Results 'fresh-process DWG and PDF verification'

    foreach ($name in 'model-reopened','paper-reopened') {
        & $PdfToPpm -f 1 -l 1 -r 110 -png -singlefile (Join-Path $testRoot ($name + '.pdf')) (Join-Path $testRoot $name)
        if ($LASTEXITCODE) { throw "PDF rasterization failed for $name" }
    }
    & $Python $fixtures check $testRoot | Tee-Object -FilePath (Join-Path $testRoot 'visual-results.txt')
    if ($LASTEXITCODE) { throw 'Reopened CAD plot contents did not match the embedded image fixtures' }
} finally {
    try {
        Restore-XYDBundle
    } finally {
      try {
        if (Test-Path -LiteralPath (Join-Path $testRoot 'appautoload-before.txt')) {
            $restoreScript = Write-CadScript 'restore' ($testCommand + @('XYD_IMGQA_RESTORE_AUTOLOAD', '_.QUIT', '_N'))
            Send-Phase $prepareDrawing $restoreScript
            if ((Get-Content -LiteralPath (Join-Path $testRoot 'results.txt') -Raw) -notmatch '(?m)^PASS restore-autoload\r?$') {
                throw "AutoCAD APPAUTOLOAD could not be restored. See $testRoot"
            }
        }
      } finally {
        try {
            if ($clipboardSession -ne [IntPtr]::Zero) {
                $result = [ImageEmbedTestClipboard]::XydEndImageClipboard($clipboardSession)
                if ($result -lt 0) { Write-Warning ('Could not restore QA clipboard data (0x{0:X8})' -f $result) }
            }
        } finally {
            if ($clipboardWindow -ne [IntPtr]::Zero) {
                $null = [ImageEmbedTestClipboard]::DestroyWindow($clipboardWindow)
            }
            $env:XYD_IMAGE_EMBED_TEST_ROOT = $oldRoot
            $env:XYD_IMAGE_EMBED_TEST_FORMAT = $oldFormat
            Get-ChildItem -LiteralPath $testRoot -File | Where-Object Extension -in '.pdf','.png','.log','.err','.txt' | Copy-Item -Destination $output
            if (Test-Path -LiteralPath $reopenedDrawing) {
                Copy-Item -LiteralPath $reopenedDrawing -Destination $output
            }
            if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
            Write-Host "Test artifacts: $output"
        }
      }
    }
}
