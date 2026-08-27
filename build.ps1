param(
    [switch]$SkipSelfTest
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceRoot = Join-Path $projectRoot 'src'
$distRoot = Join-Path $projectRoot 'dist'
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "C# compiler not found: $compiler"
}

New-Item -ItemType Directory -Force -Path $distRoot | Out-Null
$output = Join-Path $distRoot 'ValorantStretch.exe'
$manifest = Join-Path $projectRoot 'app.manifest'
$logoPng = Join-Path $projectRoot 'assets\logo.png'
$logoIco = Join-Path $projectRoot 'assets\logo.ico'
$sources = Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName

if (-not (Test-Path -LiteralPath $logoPng) -or -not (Test-Path -LiteralPath $logoIco)) {
    throw "Brand assets missing. Run: python tools\build-brand-assets.py"
}

$manifestArg = "/win32manifest:$manifest"
$iconArg = "/win32icon:$logoIco"
$outputArg = "/out:$output"
$logoPngResourceArg = "/resource:$logoPng,ValorantStretch.Logo.png"
$logoIcoResourceArg = "/resource:$logoIco,ValorantStretch.Logo.ico"

& $compiler `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /debug:pdbonly `
    $manifestArg `
    $iconArg `
    $outputArg `
    $logoPngResourceArg `
    $logoIcoResourceArg `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Management.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

if (-not $SkipSelfTest) {
    $process = Start-Process -FilePath $output -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) {
        throw "Self-test failed with exit code $($process.ExitCode). See dist\self-test-report.txt"
    }
}

$hash = Get-FileHash -LiteralPath $output -Algorithm SHA256
[pscustomobject]@{
    Exe = $output
    Bytes = (Get-Item -LiteralPath $output).Length
    SHA256 = $hash.Hash
    SelfTest = if ($SkipSelfTest) { 'SKIPPED' } else { 'PASS' }
}
