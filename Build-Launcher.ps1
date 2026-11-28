# Compiles the standalone single-file Project Beaches WPF Launcher (release\ProjectBeaches.exe)
$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Missing C# compiler at $csc"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$victoryExe = Join-Path $repoRoot "target\release\victory.exe"
$warmExe = Join-Path $repoRoot "target\release\victory-warm.exe"
if (-not (Test-Path $victoryExe) -or -not (Test-Path $warmExe)) {
    throw "Missing victory runtime binaries in target\release. Run: cargo build --release --locked -p victory --features diagnostics --bins"
}

$releaseDir = Join-Path $repoRoot "release"
if (Test-Path $releaseDir) {
    Get-ChildItem -Path $releaseDir -Force | Remove-Item -Recurse -Force
} else {
    New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
}

$outExe = Join-Path $releaseDir "ProjectBeaches.exe"
$src = Join-Path $PSScriptRoot "Program.cs"

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /out:$outExe `
    /resource:"$victoryExe,victory.exe" `
    /resource:"$warmExe,victory-warm.exe" `
    /reference:"$wpfDir\PresentationFramework.dll" `
    /reference:"$wpfDir\PresentationCore.dll" `
    /reference:"$wpfDir\WindowsBase.dll" `
    /reference:"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll" `
    /reference:"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll" `
    $src

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Write-Host "Built standalone release folder ($releaseDir) containing ONLY: $(Split-Path -Leaf $outExe)"
Get-ChildItem -Path $releaseDir
