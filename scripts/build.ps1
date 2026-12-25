param(
    [switch]$NoPackage
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$native = Join-Path $root "native"
$vendor = Join-Path $root "vendor\webview2"
$assets = Join-Path $root "assets"
$dist = Join-Path $root "dist"
# Keep this script ASCII-only: Windows PowerShell 5.1 reads BOM-less .ps1 files
# using the ANSI code page, which would corrupt Chinese file names.
$exeBase = -join @(
    [char]0x4E91, [char]0x9E23, [char]0x6F6E,
    [char]0x5168, [char]0x5C4F, [char]0x7248
)
$exeName = $exeBase + ".exe"
$exePath = Join-Path $dist $exeName
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework 4.x C# compiler: $csc"
}
foreach ($required in @(
    (Join-Path $vendor "Microsoft.Web.WebView2.Core.dll"),
    (Join-Path $vendor "WebView2Loader.dll"),
    (Join-Path $native "injected.js"),
    (Join-Path $assets "icon.ico")
)) {
    if (-not (Test-Path $required)) { throw "Missing build input: $required" }
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null

$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/debug-",
    "/out:$exePath",
    "/win32icon:$(Join-Path $assets 'icon.ico')",
    "/win32manifest:$(Join-Path $native 'app.manifest')",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Net.Http.dll",
    "/r:$(Join-Path $vendor 'Microsoft.Web.WebView2.Core.dll')",
    "/resource:$(Join-Path $vendor 'Microsoft.Web.WebView2.Core.dll'),YMC.WebView2.Core.dll",
    "/resource:$(Join-Path $vendor 'WebView2Loader.dll'),YMC.WebView2Loader.dll",
    "/resource:$(Join-Path $native 'injected.js'),YMC.injected.js",
    (Join-Path $native "Program.cs"),
    (Join-Path $native "NativeMethods.cs"),
    (Join-Path $native "DataRootResolver.cs"),
    (Join-Path $native "NetworkMonitor.cs"),
    (Join-Path $native "ProcessTuner.cs"),
    (Join-Path $native "AppHost.cs")
)

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$file = Get-Item $exePath
Write-Host ("Built: {0} ({1:N0} bytes)" -f $file.FullName, $file.Length)

if ($NoPackage) { exit 0 }

$version = "1.1.0"
$setupName = "YunMingChaoFullscreen-Setup-$version.exe"
$setupPath = Join-Path $dist $setupName
$portableZipName = "YunMingChaoFullscreen-Portable-$version-win-x64.zip"
$portableZip = Join-Path $dist $portableZipName

# Build native GUI/silent installer with embedded app exe + usage notes.
$installerDir = Join-Path $root "installer"
New-Item -ItemType Directory -Force -Path $installerDir | Out-Null
$readmePath = Join-Path $root "使用说明.txt"
if (-not (Test-Path $readmePath)) { $readmePath = Join-Path $root "README.md" }

$installerArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/debug-",
    "/out:$setupPath",
    "/win32icon:$(Join-Path $assets 'icon.ico')",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/resource:$(Join-Path $dist $exeName),Payload.AppExe",
    "/resource:$readmePath,Payload.ReadmeTxt",
    (Join-Path $installerDir "Installer.cs")
)
& $csc $installerArgs
if ($LASTEXITCODE -ne 0) { throw "installer csc failed with exit code $LASTEXITCODE" }
Write-Host ("Installer built: {0} ({1:N0} bytes)" -f $setupPath, (Get-Item $setupPath).Length)

# Clean portable zip with ASCII filename (safe for GitHub Release URLs).
$portStage = Join-Path $dist "_port_stage"
if (Test-Path $portStage) { Remove-Item -Recurse -Force $portStage }
New-Item -ItemType Directory -Force -Path (Join-Path $portStage $exeBase) | Out-Null
Copy-Item $exePath (Join-Path (Join-Path $portStage $exeBase) $exeName) -Force
foreach ($doc in @((Join-Path $root "使用说明.txt"), (Join-Path $root "README.md"))) {
    if (Test-Path $doc) {
        $dest = Join-Path (Join-Path $portStage $exeBase) ([IO.Path]::GetFileName($doc))
        Copy-Item $doc $dest -Force
    }
}
if (Test-Path $portableZip) { Remove-Item -Force $portableZip }
Compress-Archive -Path (Join-Path $portStage $exeBase) -DestinationPath $portableZip -CompressionLevel Optimal
Remove-Item -Recurse -Force $portStage

# Remove legacy redundant zips from earlier builds in dist.
Get-ChildItem $dist -Filter "*-win-x64.zip" -File | Where-Object { $_.FullName -ne $portableZip } | ForEach-Object {
    Remove-Item -LiteralPath $_.FullName -Force
}

$sha1 = (Get-FileHash $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
$sha2 = (Get-FileHash $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sha3 = (Get-FileHash $portableZip -Algorithm SHA256).Hash.ToLowerInvariant()
$shaLine = "{0}  {1}`r`n{2}  {3}`r`n{4}  {5}" -f $sha1, $exeName, $sha2, $setupName, $sha3, $portableZipName
[IO.File]::WriteAllText((Join-Path $dist "SHA256SUMS.txt"), $shaLine + "`r`n", (New-Object Text.UTF8Encoding($false)))
Write-Host ("Packaged: {0} ({1:N0} bytes)" -f $portableZip, (Get-Item $portableZip).Length)
