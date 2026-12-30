# Compile RedOtter.exe with the machine Framework 4 WPF assemblies.
# Output: exports/launcher/ (never the repo root).
[CmdletBinding()]
param(
    [string]$OutDir,
    [string]$Version = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$src = Join-Path $root 'tools/install/launcher'
$profileCatalog = Get-Content -LiteralPath (Join-Path $root 'assets/compatibility/proxy-profiles.json') -Raw -Encoding UTF8 | ConvertFrom-Json
# The embedded catalog is authoritative. Keep PowerShell's parameter/probe aliases in contract.
$profileExpected = @($profileCatalog.proxies | Sort-Object)
$overrideCatalogPath = Join-Path $root 'assets/compatibility/launcher-overrides.json'
if (Test-Path -LiteralPath $overrideCatalogPath -PathType Leaf) {
    $overrideCatalog = Get-Content -LiteralPath $overrideCatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $overrideProxies = @($overrideCatalog.proxies | Sort-Object)
    if (($overrideProxies -join '|') -ne ($profileExpected -join '|')) { throw 'Proxy catalog mismatch: assets/compatibility/launcher-overrides.json' }
}
foreach ($proxyContract in @(
    @{ Path = 'tools/install/proxy-probe.ps1'; Pattern = '^\$CandidateNames\s*=' },
    @{ Path = 'tools/install/install.ps1'; Pattern = 'ValidateSet.*dxgi\.dll' },
    @{ Path = 'tools/install/uninstall.ps1'; Pattern = '^\$proxyNames\s*=' }
)) {
    $proxyLine = Get-Content -LiteralPath (Join-Path $root $proxyContract.Path) -Encoding UTF8 |
        Where-Object { $_ -match $proxyContract.Pattern } | Select-Object -First 1
    $proxyActual = @([regex]::Matches([string]$proxyLine, "'([^']+\.dll)'") | ForEach-Object { $_.Groups[1].Value } | Sort-Object)
    if (($proxyActual -join '|') -ne ($profileExpected -join '|')) { throw "Proxy catalog mismatch: $($proxyContract.Path)" }
}
if (-not $OutDir) { $OutDir = Join-Path $root 'exports/launcher' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wpf = Join-Path $fw 'WPF'
foreach ($need in @($csc, (Join-Path $wpf 'PresentationFramework.dll'))) {
    if (-not (Test-Path -LiteralPath $need)) { throw "Missing compiler dependency: $need" }
}

$exe = Join-Path $OutDir 'RedOtter.exe'
$obj = Join-Path $OutDir 'obj'
New-Item -ItemType Directory -Force -Path $obj | Out-Null
$cs = @(
    'AssemblyInfo.cs', 'Program.cs', 'MainWindow.cs', 'Protocol.cs', 'WorkerClient.cs', 'GamePaths.cs',
    'DialogTheme.cs', 'FolderGameScanner.cs', 'ProxyRecommendations.cs',
    'MainController.Library.cs', 'MainController.Recommendations.cs', 'MainController.Modes.cs', 'LauncherTheme.cs', 'MainController.Presentation.cs',
    'MainController.Profiles.cs', 'BuiltInAsiPresets.cs', 'PresetBrowserChrome.cs', 'MainController.CameraFilters.cs', 'MainController.ShareCode.cs', 'MainController.Hotkeys.cs', 'MainController.ModelImport.cs', 'MochizukiShareCode.cs', 'ModelDependencyLock.cs', 'MainController.Diagnostics.cs', 'MainController.LogPack.cs', 'RedRtDiagnostics.cs', 'RtLogTriage.cs', 'IniProfiles.cs', 'LocalArtwork.cs',
    'MainController.CommunityPresets.cs', 'CommunityPresetClient.cs', 'CommunityPresetHardwareReader.cs',
    'MainController.UnlockerPlugin.cs', 'UnlockerPlugin.cs', 'LauncherUpdates.cs', 'MainController.Updates.cs'
) | ForEach-Object { Join-Path $src $_ }
$versionFile = Join-Path $root 'VERSION'
$productVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) {
    ($Version.Trim() -replace '^[vV]+', '')
} elseif (Test-Path -LiteralPath $versionFile -PathType Leaf) {
    (([string](Get-Content -LiteralPath $versionFile -Encoding UTF8 -TotalCount 1)).Trim() -replace '^[vV]+', '')
} else {
    '2.0.0'
}
if (-not $productVersion) { $productVersion = '2.0.0' }
if ($productVersion -notmatch '^[0-9A-Za-z._-]+$') { throw "Invalid launcher version: $productVersion" }
$numericVersion = '2.0.0.0'
if ($productVersion -match '^(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?') {
    $vMaj = $Matches[1]
    $vMin = $Matches[2]
    $vPat = if ($Matches[3]) { $Matches[3] } else { '0' }
    $vRev = if ($Matches[4]) { $Matches[4] } else { '0' }
    $numericVersion = "$vMaj.$vMin.$vPat.$vRev"
}
$escapedInfoVersion = $productVersion.Replace('\', '\\').Replace('"', '\"')
$pinsFile = Join-Path $root 'tools/build/upstream-pins.json'
$pins = if (Test-Path -LiteralPath $pinsFile -PathType Leaf) { Get-Content -LiteralPath $pinsFile -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }
$dlssnrVersion = if ($pins -and $pins.dlssnr -and $pins.dlssnr.version) { ([string]$pins.dlssnr.version).Trim() } else { '0.1.0m9' }
$openRrVersion = if ($pins -and $pins.openrr -and $pins.openrr.version) { ([string]$pins.openrr.version).Trim() } else { '0.1.7.1plus6' }
$openSrVersion = if ($pins -and $pins.opensr -and $pins.opensr.version) { ([string]$pins.opensr.version).Trim() } else { '0.1.0plus1' }
$cameraFiltersVersion = if ($pins -and $pins.cameraFilters -and $pins.cameraFilters.version) { ([string]$pins.cameraFilters.version).Trim() } else { '2.0.0' }
$rtxMcVersion = if ($pins -and $pins.rtxRemixMc -and $pins.rtxRemixMc.version) { ([string]$pins.rtxRemixMc.version).Trim() } else { '0.1.1-amd.3' }
$redRtVersion = if ($pins -and $pins.redrt -and $pins.redrt.version) { ([string]$pins.redrt.version).Trim() } else { '' }
$escapedDlssnrVersion = $dlssnrVersion.Replace('\', '\\').Replace('"', '\"')
$escapedOpenRrVersion = $openRrVersion.Replace('\', '\\').Replace('"', '\"')
$escapedOpenSrVersion = $openSrVersion.Replace('\', '\\').Replace('"', '\"')
$escapedCameraFiltersVersion = $cameraFiltersVersion.Replace('\', '\\').Replace('"', '\"')
$escapedRtxMcVersion = $rtxMcVersion.Replace('\', '\\').Replace('"', '\"')
$escapedRedRtVersion = $redRtVersion.Replace('\', '\\').Replace('"', '\"')
$verInfoCs = Join-Path $obj 'AssemblyVersionInfo.cs'
@(
    'using System.Reflection;'
    'using System.Runtime.Versioning;'
    '[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]'
    "[assembly: AssemblyVersion(`"$numericVersion`")]"
    "[assembly: AssemblyFileVersion(`"$numericVersion`")]"
    "[assembly: AssemblyInformationalVersion(`"$escapedInfoVersion`")]"
    ''
    'namespace OptScalerNR.Launcher'
    '{'
    '    internal static class BundledVersions'
    '    {'
    "        public const string Dlssnr = `"$escapedDlssnrVersion`";"
    "        public const string OpenRr = `"$escapedOpenRrVersion`";"
    "        public const string OpenSr = `"$escapedOpenSrVersion`";"
    "        public const string CameraFilters = `"$escapedCameraFiltersVersion`";"
    "        public const string RtxRemixMc = `"$escapedRtxMcVersion`";"
    "        public const string RedRt = `"$escapedRedRtVersion`";"
    '    }'
    '}'
) | Set-Content -LiteralPath $verInfoCs -Encoding UTF8
$cs += $verInfoCs
$refs = @(
    (Join-Path $fw 'mscorlib.dll'),
    (Join-Path $fw 'System.dll'),
    (Join-Path $fw 'System.Core.dll'),
    (Join-Path $fw 'System.Runtime.Serialization.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $fw 'System.Drawing.dll'),
    (Join-Path $fw 'System.IO.Compression.dll'),
    (Join-Path $fw 'System.IO.Compression.FileSystem.dll')
)
$win32 = Join-Path $fw 'Microsoft.Build.Tasks.v4.0.dll'
$mainXamlBytes = [IO.File]::ReadAllBytes((Join-Path $src 'MainWindow.xaml'))
$packedMainXamlPath = Join-Path $obj 'MainWindow.xaml.gz'
$packedMainXamlFile = [IO.File]::Create($packedMainXamlPath)
try {
    $packedMainXaml = [IO.Compression.GZipStream]::new($packedMainXamlFile, [IO.Compression.CompressionLevel]::Optimal, $true)
    try { $packedMainXaml.Write($mainXamlBytes, 0, $mainXamlBytes.Length) }
    finally { $packedMainXaml.Dispose() }
} finally {
    $packedMainXamlFile.Dispose()
}
$packedPresetsPath = Join-Path $obj 'filter-presets.json.gz'
$presetsBytes = [IO.File]::ReadAllBytes((Join-Path $root 'tools/linux/launcher/web/filter-presets.json'))
$packedPresetsFile = [IO.File]::Create($packedPresetsPath)
try {
    $packedPresets = [IO.Compression.GZipStream]::new($packedPresetsFile, [IO.Compression.CompressionLevel]::Optimal, $true)
    try { $packedPresets.Write($presetsBytes, 0, $presetsBytes.Length) }
    finally { $packedPresets.Dispose() }
} finally {
    $packedPresetsFile.Dispose()
}
$res = @(
    "/resource:`"$(Join-Path $src 'App.xaml')`",OptScalerNR.Launcher.App.xaml",
    "/resource:`"$packedMainXamlPath`",OptScalerNR.Launcher.MainWindow.xaml.gz",
    "/resource:`"$(Join-Path $src 'DialogTheme.xaml')`",OptScalerNR.Launcher.DialogTheme.xaml",
    "/resource:`"$(Join-Path $src 'app.ico')`",OptScalerNR.Launcher.app.ico",
    "/resource:`"$(Join-Path $root 'assets/compatibility/proxy-profiles.json')`",OptScalerNR.Launcher.proxy-profiles.json",
    "/resource:`"$packedPresetsPath`",OptScalerNR.Launcher.filter-presets.json.gz",
    "/resource:`"$overrideCatalogPath`",OptScalerNR.Launcher.launcher-overrides.json"
)
$argFile = Join-Path $obj 'csc.rsp'
$lines = @(
    '/nologo',
    '/t:winexe',
    '/platform:x64',
    '/optimize+',
    '/debug:pdbonly',
    "/out:`"$exe`"",
    "/win32icon:`"$(Join-Path $src 'app.ico')`"",
    "/win32manifest:`"$(Join-Path $src 'app.manifest')`"",
    "/define:TRACE"
)
$lines += $refs | ForEach-Object { "/r:`"$_`"" }
$lines += $res
$lines += $cs | ForEach-Object { "`"$_`"" }
Set-Content -LiteralPath $argFile -Value $lines -Encoding ASCII
& $csc "@$argFile"
if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
if (-not (Test-Path -LiteralPath $exe)) { throw "Launcher EXE was not produced" }
Copy-Item -LiteralPath (Join-Path $src 'mock-worker.ps1') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $src 'PROTOCOL.md') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $root 'tools/install/launcher-worker.ps1') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $root 'tools/install/proxy-probe.ps1') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $root 'tools/install/library-scan.ps1') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $root 'tools/install/install-capabilities.ps1') -Destination $OutDir -Force
Copy-Item -LiteralPath (Join-Path $root 'tools/install/xess-compat.ps1') -Destination $OutDir -Force
$srcFiles = Get-ChildItem -LiteralPath $src -File | Where-Object { $_.Extension -match '\.(cs|xaml|manifest|ico|md|ps1)$' }
if (Test-Path -LiteralPath $versionFile -PathType Leaf) { $srcFiles += Get-Item -LiteralPath $versionFile }
if (Test-Path -LiteralPath $pinsFile -PathType Leaf) { $srcFiles += Get-Item -LiteralPath $pinsFile }
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'assets/compatibility/proxy-profiles.json')
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/linux/launcher/web/filter-presets.json')
$srcFiles += Get-Item -LiteralPath $overrideCatalogPath
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/install/launcher-worker.ps1')
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/install/proxy-probe.ps1')
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/install/library-scan.ps1')
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/install/install-capabilities.ps1')
$srcFiles += Get-Item -LiteralPath (Join-Path $root 'tools/install/xess-compat.ps1')
$sha = [Security.Cryptography.SHA256]::Create()
$concat = New-Object IO.MemoryStream
$verBytes = [Text.Encoding]::UTF8.GetBytes("version:$productVersion`n")
$concat.Write($verBytes, 0, $verBytes.Length)
foreach ($f in ($srcFiles | Sort-Object FullName)) {
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    $concat.Write($bytes, 0, $bytes.Length)
}
$sourceHash = ([BitConverter]::ToString($sha.ComputeHash($concat.ToArray()))).Replace('-','').ToLowerInvariant()
function Get-Sha256File([string]$path) {
    $h = [Security.Cryptography.SHA256]::Create()
    try {
        $fs = [IO.File]::OpenRead($path)
        try { return ([BitConverter]::ToString($h.ComputeHash($fs))).Replace('-','').ToLowerInvariant() }
        finally { $fs.Dispose() }
    } finally { $h.Dispose() }
}
$refHash = @{}
foreach ($r in $refs) {
    $refHash[[IO.Path]::GetFileName($r)] = Get-Sha256File $r
}
$stamp = Join-Path $OutDir 'build.json'
@{
    exe = $exe
    version = $productVersion
    length = (Get-Item -LiteralPath $exe).Length
    utc = [DateTime]::UtcNow.ToString('o')
    csc = $csc
    sourceHash = $sourceHash
    references = $refHash
    target = 'netfx4-wpf-x64'
} | ConvertTo-Json | Set-Content -LiteralPath $stamp -Encoding UTF8
Write-Host "LAUNCHER_OK $exe"
