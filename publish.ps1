<#
  MCModMigrator publish script

  Usage:
    powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1 -Mode folder
    powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1 -Mode framework -Version 1.0.1

  Modes:
    single     Self-contained SINGLE-FILE exe (default). One ~62 MB exe, no runtime needed.
               Output: publish\
    folder     Self-contained FOLDER (not single-file). exe + dlls + runtime, no runtime needed,
               faster startup than single-file (no self-extract). Output: publish-folder\
    framework  Framework-dependent FOLDER. Smallest (~2 MB), requires .NET 10 Desktop Runtime.
               Output: publish-framework\

  NOTE: Never add -p:PublishTrimmed=true -- WPF locates XAML types by reflection and crashes when trimmed.

  Output messages are ASCII on purpose: Windows PowerShell 5.1 reads UTF-8 scripts without BOM as ANSI.
#>
param(
    [ValidateSet('single', 'folder', 'framework')]
    [string]$Mode = 'single',

    [string]$Version = '1.0.1',

    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src/MCModMigrator.App'
$rid = 'win-x64'

$outDir = switch ($Mode) {
    'single' { Join-Path $root 'publish' }
    'folder' { Join-Path $root 'publish-folder' }
    'framework' { Join-Path $root 'publish-framework' }
}

if (Test-Path $outDir) {
    Remove-Item $outDir -Recurse -Force
}

$publishArgs = @(
    'publish', $project
    '-c', 'Release'
    '-r', $rid
    "-p:Version=$Version"
    '-p:DebugType=embedded'
    '-o', $outDir
    '--nologo'
)

switch ($Mode) {
    'single' {
        $publishArgs += '--self-contained'
        $publishArgs += 'true'
        $publishArgs += '-p:PublishSingleFile=true'
        $publishArgs += '-p:EnableCompressionInSingleFile=true'
    }
    'folder' {
        $publishArgs += '--self-contained'
        $publishArgs += 'true'
        $publishArgs += '-p:PublishSingleFile=false'
    }
    'framework' {
        $publishArgs += '--self-contained'
        $publishArgs += 'false'
        $publishArgs += '-p:PublishSingleFile=false'
    }
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit $LASTEXITCODE)"
}

# Ship the end-user usage txt next to the exe.
# NOTE: use a wildcard instead of a Chinese file name literal -- Windows PowerShell 5.1
# reads this UTF-8 script as ANSI, so non-ASCII path literals turn into mojibake.
$docsDir = Join-Path $root 'docs'
if (Test-Path $docsDir) {
    Get-ChildItem $docsDir -Filter '*.txt' -File | ForEach-Object {
        Copy-Item $_.FullName -Destination $outDir -Force
    }
}

$files = Get-ChildItem $outDir -File
$totalMb = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Host ""
Write-Host "Mode: $Mode   Version: $Version"
Write-Host "Output: $outDir  ($($files.Count) files, $totalMb MB)"

if (-not $NoZip) {
    $distDir = Join-Path $root 'dist'
    if (-not (Test-Path $distDir)) {
        New-Item -ItemType Directory -Path $distDir | Out-Null
    }

    $zipPath = Join-Path $distDir "MCModMigrator-$Version-$Mode-$rid.zip"
    if (Test-Path $zipPath) {
        Remove-Item $zipPath -Force
    }

    Compress-Archive -Path (Join-Path $outDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
    Write-Host "Archive: $zipPath  ($zipMb MB)"
}

Write-Host ""
Write-Host "Smoke test:  & '$outDir\MCModMigrator.exe' --ui-smoke"
Write-Host "Reminder: unsigned exe -> Windows SmartScreen will warn on first run (More info -> Run anyway)."
