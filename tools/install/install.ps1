<#
.SYNOPSIS
  Install official OptiScaler together with dlssnr-amd.asi and OtterRR.asi into a game folder.
  Run RedOtter.exe, or pass -GameDir to Setup.ps1.
#>
[CmdletBinding()]
param(
    [string]$GameDir = '',
    [ValidateSet('dxgi.dll','winmm.dll','d3d12.dll','winhttp.dll','wininet.dll','dbghelp.dll','version.dll')]
    [string]$Proxy = 'dxgi.dll',
    [string]$Root,
    [ValidateSet("auto", "mochizuki", "all", "none")]
    [string]$Backend = "auto",
    [ValidateSet('both', 'all', 'small', 'experimental', 'original', 'int4', 'optimized')]
    [string]$MochizukiModels,
    [string[]]$MochizukiNetworks,
    [ValidateSet('small', 'experimental', 'original', 'int4', 'optimized')]
    [string]$MochizukiActiveModel,
    [string[]]$Backends,
    [string]$ActiveBackend,
    [switch]$NonInteractive,
    [switch]$UninstallExisting,
    [switch]$NoPause,
    [ValidateSet('full', 'auto')]
    [string]$OpenRrSpoof = 'auto',
    [ValidateSet('optiscaler', 'rtx-remix-mc', 'standalone', 'reshade-feeder', 'reshade-feeder-dx9', 'reshade-feeder-vulkan')]
    [string]$InstallMode = 'optiscaler',
    [ValidateSet('on', 'off')]
    [string]$RenoDX = 'on',
    [ValidateSet('on', 'off')]
    [string]$Lumenite = 'off',
    [string]$LumeniteZip = '',
    [string]$DecisionJson,
    [ValidateSet('32', '64')]
    [int]$GameBitness = 64,
    [ValidateSet('', 'rdna4', 'rdna3')]
    [string]$Gpu = '',
    [string]$UpdatesDir = ''
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$OutputEncoding = [Console]::OutputEncoding

# Purge legacy model backups from %LocalAppData% (models belong only in the launcher/game folders).
try {
    $localApp = [Environment]::GetFolderPath('LocalApplicationData')
    if ($localApp) {
        foreach ($legacyDir in @(
            (Join-Path $localApp 'OptScalerNR\ModelStore'),
            (Join-Path $localApp 'OptScalerNR\Launcher\models')
        )) {
            if (Test-Path -LiteralPath $legacyDir -PathType Container) {
                Remove-Item -LiteralPath $legacyDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
} catch { }
$setupSourceStage = $null
$uninstallStarted = $false
$mochizukiModelStage = $null

function Pause-Exit([int]$code) {
    if ($mochizukiModelStage -and (Test-Path -LiteralPath $mochizukiModelStage)) {
        try { Remove-Item -LiteralPath $mochizukiModelStage -Recurse -Force -ErrorAction Stop }
        catch { Write-Warning "Mochizuki model staging cleanup failed: $($_.Exception.Message)" }
    }
    if ($setupSourceStage -and $uninstallStarted -and $code -ne 0) {
        Write-Warning "Reinstall inputs kept at $setupSourceStage."
    } elseif ($setupSourceStage) {
        try {
            $full = Assert-LmxxfUnlinkedPath $setupSourceStage
            if ([IO.Path]::GetDirectoryName($full) -ine (Assert-LmxxfUnlinkedPath $game) -or
                [IO.Path]::GetFileName($full) -notmatch '^\.amd-presr-source-[0-9a-f]{32}$') {
                throw "Unexpected installer source staging path: $full"
            }
            $null = @(Get-LmxxfUnlinkedFiles $full)
            Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
        } catch { Write-Warning "Installer source cleanup failed: $($_.Exception.Message)" }
    }
    if (-not $NonInteractive -and -not $NoPause) {
        Write-Host ''
        Write-Host 'Press any key to exit...'
        [void][Console]::ReadKey($true)
    }
    exit $code
}

function Fail([string]$msg) {
    Write-Host "ERROR: $msg" -ForegroundColor Red
    Write-Host ''
    Write-Host 'Install FAILED.' -ForegroundColor Red
    Pause-Exit 1
}

trap { Fail ("Unexpected install error: " + $_.Exception.Message) }

$launcherDecisions = $null
if ($DecisionJson) {
    if (-not [IO.Path]::IsPathRooted($DecisionJson)) { Fail 'DecisionJson must be an absolute path.' }
    $launcherDecisions = Get-Content -LiteralPath $DecisionJson -Raw -Encoding UTF8 | ConvertFrom-Json
}
$hasBackendSelection = $PSBoundParameters.ContainsKey('Backends')
$hasOpenRrSpoofSelection = $PSBoundParameters.ContainsKey('OpenRrSpoof')
if ($launcherDecisions) {
    if (-not $hasBackendSelection -and $launcherDecisions.PSObject.Properties['backends']) {
        $Backends = @($launcherDecisions.backends | ForEach-Object { [string]$_ })
        $hasBackendSelection = $true
    }
    if (-not $PSBoundParameters.ContainsKey('MochizukiNetworks') -and
        $launcherDecisions.PSObject.Properties['mochizukiNetworks'] -and $launcherDecisions.mochizukiNetworks) {
        $MochizukiNetworks = @($launcherDecisions.mochizukiNetworks | ForEach-Object { [string]$_ })
    }
    if (-not $PSBoundParameters.ContainsKey('MochizukiActiveModel') -and
        $launcherDecisions.PSObject.Properties['mochizukiActiveModel'] -and $launcherDecisions.mochizukiActiveModel) {
        $MochizukiActiveModel = [string]$launcherDecisions.mochizukiActiveModel
        if ($MochizukiActiveModel -notin @('small','experimental','original','int4','optimized')) {
            Fail 'DecisionJson mochizukiActiveModel must be small, experimental, original, int4, or optimized.'
        }
    }
    if (-not $PSBoundParameters.ContainsKey('MochizukiModels') -and $launcherDecisions.mochizukiModels) {
        $MochizukiModels = [string]$launcherDecisions.mochizukiModels
        if ($MochizukiModels -notin @('both','all','small','experimental','original','int4','optimized')) {
            Fail 'DecisionJson mochizukiModels must be both, all, small, experimental, original, int4, or optimized.'
        }
    }
    if (-not $PSBoundParameters.ContainsKey('OpenRrSpoof') -and
        $launcherDecisions.PSObject.Properties['openRrSpoof'] -and $launcherDecisions.openRrSpoof) {
        $OpenRrSpoof = ([string]$launcherDecisions.openRrSpoof).Trim().ToLowerInvariant()
        $hasOpenRrSpoofSelection = $true
        if ($OpenRrSpoof -notin @('full', 'auto')) {
            Fail 'DecisionJson openRrSpoof must be full or auto.'
        }
    }
    if (-not $PSBoundParameters.ContainsKey('InstallMode') -and
        $launcherDecisions.PSObject.Properties['installMode'] -and $launcherDecisions.installMode) {
        $InstallMode = ([string]$launcherDecisions.installMode).Trim().ToLowerInvariant()
        if ($InstallMode -notin @('optiscaler', 'rtx-remix-mc', 'standalone', 'reshade-feeder', 'reshade-feeder-dx9', 'reshade-feeder-vulkan')) {
            Fail "DecisionJson installMode is invalid: $InstallMode"
        }
    }
    if (-not $PSBoundParameters.ContainsKey('RenoDX') -and
        $launcherDecisions.PSObject.Properties['renoDX'] -and $launcherDecisions.renoDX) {
        $RenoDX = ([string]$launcherDecisions.renoDX).Trim().ToLowerInvariant()
        if ($RenoDX -notin @('on', 'off')) { Fail 'DecisionJson renoDX must be on or off.' }
    }
    if (-not $PSBoundParameters.ContainsKey('Lumenite') -and
        $launcherDecisions.PSObject.Properties['lumenite'] -and $launcherDecisions.lumenite) {
        $Lumenite = ([string]$launcherDecisions.lumenite).Trim().ToLowerInvariant()
        if ($Lumenite -notin @('on', 'off')) { Fail 'DecisionJson lumenite must be on or off.' }
    }
    if (-not $PSBoundParameters.ContainsKey('LumeniteZip') -and
        $launcherDecisions.PSObject.Properties['lumeniteZip'] -and $launcherDecisions.lumeniteZip) {
        $LumeniteZip = ([string]$launcherDecisions.lumeniteZip).Trim('"')
    }
    if (-not $PSBoundParameters.ContainsKey('Gpu') -and
        $launcherDecisions.PSObject.Properties['dlssnrGpu'] -and $launcherDecisions.dlssnrGpu) {
        $Gpu = ([string]$launcherDecisions.dlssnrGpu).Trim().ToLowerInvariant()
        if ($Gpu -notin @('', 'rdna4', 'rdna3')) { Fail 'DecisionJson dlssnrGpu must be rdna4 or rdna3.' }
    }
}
$isRtxRemixMc = ($InstallMode -eq 'rtx-remix-mc')
$isOptiMode = ($InstallMode -eq 'optiscaler' -or $isRtxRemixMc)
$reshadeDll = "ReShade$GameBitness.dll"
$reshadeAddon = "dlssnr_amd.addon$GameBitness"
$reshadeLayer = "vk-override\implicit_layer\ReShade$GameBitness.json"
$reshadeArchFolder = if ($GameBitness -eq 32) { 'x86\' } else { '' }
if ($GameBitness -eq 32 -and $InstallMode -notlike 'reshade-feeder*') {
    Fail '32-bit games support ReShade mode only.'
}
$effectiveProxy = if ($isRtxRemixMc) { 'OptiScaler.dll' } else { $Proxy }
if ($InstallMode -eq 'standalone') {
    $RenoDX = 'on'
    $Lumenite = 'off'
    $LumeniteZip = ''
} elseif ($isOptiMode) {
    $Lumenite = 'off'
    $LumeniteZip = ''
} elseif ($LumeniteZip -and $Lumenite -ne 'on') {
    $Lumenite = 'on'
}

if ($PSBoundParameters.ContainsKey('ActiveBackend')) {
    if (-not $hasBackendSelection) { Fail 'ActiveBackend requires an explicit -Backends list (or DecisionJson backends).' }
    if ($ActiveBackend -notin @('mochizuki','none')) { Fail 'ActiveBackend must be mochizuki or none.' }
}

function Assert-LmxxfUnlinkedPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if ($full.Length -gt [IO.Path]::GetPathRoot($full).Length) { $full = $full.TrimEnd('\', '/') }
    $cursor = $full
    while ($cursor) {
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing linked module path (symlink/junction/reparse point): $cursor"
        }
        $cursor = [IO.Path]::GetDirectoryName($cursor.TrimEnd('\', '/'))
    }
    return $full
}

function ConvertTo-LongPath([string]$Path) {
    if ([string]::IsNullOrEmpty($Path)) { return $Path }
    $p = $Path.Replace('/', '\')
    if ($p.StartsWith('\\?\', [StringComparison]::Ordinal) -or $p.StartsWith('\\.\', [StringComparison]::Ordinal)) { return $p }
    if ($p.Length -lt 240) { $p = [IO.Path]::GetFullPath($p) }
    if ($p.StartsWith('\\', [StringComparison]::Ordinal)) { return '\\?\UNC\' + $p.Substring(2) }
    if ($p.Length -ge 2 -and $p[1] -eq ':') { return '\\?\' + $p }
    return $p
}

function Copy-FileLongPath([string]$Source, [string]$Destination) {
    $srcLong = ConvertTo-LongPath $Source
    $dstLong = ConvertTo-LongPath $Destination
    if ([IO.File]::GetAttributes($srcLong) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing linked module path (symlink/junction/reparse point): $Source"
    }
    $sep = $dstLong.LastIndexOf('\')
    if ($sep -gt 0) {
        $parent = $dstLong.Substring(0, $sep)
        if ($parent -notmatch '^(\\\\\?\\[A-Za-z]:|\\\\\?\\UNC\\[^\\]+\\[^\\]+|[A-Za-z]:)$') {
            [void][IO.Directory]::CreateDirectory($parent)
        }
    }
    if ([IO.File]::Exists($dstLong)) {
        $attr = [IO.File]::GetAttributes($dstLong)
        if ($attr -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing linked module path (symlink/junction/reparse point): $Destination"
        }
        if ($attr -band [IO.FileAttributes]::ReadOnly) {
            [IO.File]::SetAttributes($dstLong, ($attr -band (-bnot [IO.FileAttributes]::ReadOnly)))
        }
    }
    [IO.File]::Copy($srcLong, $dstLong, $true)
}

function Get-LmxxfUnlinkedFiles([string]$Directory) {
    $full = Assert-LmxxfUnlinkedPath $Directory
    if (-not (Test-Path -LiteralPath $full -PathType Container)) { throw "Missing module directory: $full" }
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new((ConvertTo-LongPath $full)))
    while ($pending.Count) {
        foreach ($item in $pending.Pop().EnumerateFileSystemInfos()) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing linked module path (symlink/junction/reparse point): $($item.FullName)"
            }
            if ($item -is [IO.DirectoryInfo]) { $pending.Push($item) }
            else {
                $logical = $item.FullName
                if ($logical.StartsWith('\\?\UNC\', [StringComparison]::OrdinalIgnoreCase)) { $logical = '\\' + $logical.Substring(8) }
                elseif ($logical.StartsWith('\\?\', [StringComparison]::Ordinal)) { $logical = $logical.Substring(4) }
                [PSCustomObject]@{ FullName = $logical; Name = $item.Name }
            }
        }
    }
}
# $Root must not be a param default of $PSScriptRoot: when invoked via powershell -File,
# $PSScriptRoot is not yet assigned during parameter binding (assigned inside script body).
# Setup.bat uses -File.
if (-not $Root) { $Root = $PSScriptRoot }

# Package layout: everything is in the package root (matching upstream OptiScaler packages).
# Early packages placed DLLs under release\, check there as a fallback.
$release = $Root
if (!(Test-Path -LiteralPath (Join-Path $release 'OptiScaler.dll')) -and
    (Test-Path -LiteralPath (Join-Path $Root 'release\OptiScaler.dll'))) {
    $release = Join-Path $Root 'release'
}

$productTitle = 'OptiScaler(NR)'
$versionFile = Join-Path $release 'VERSION'
if (Test-Path -LiteralPath $versionFile -PathType Leaf) {
    $productVersion = ([IO.File]::ReadAllText($versionFile)).Trim()
    # This title is also embedded into the fallback batch launcher.
    if ($productVersion -match '^[0-9]+(?:\.[0-9]+){2,3}(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
        $productTitle += ' ' + $productVersion
    }
}
Write-Host $productTitle -ForegroundColor Cyan
Write-Host '==============================================================================' -ForegroundColor Yellow
if (-not $launcherDecisions -or $launcherDecisions.language -ne 'en') {
    Write-Host '  本软件免费，如付费购买请立即退款！' -ForegroundColor Yellow
}
if (-not $launcherDecisions -or $launcherDecisions.language -ne 'zh') {
    Write-Host '  This software is free. If you paid for it, request a refund immediately!' -ForegroundColor Yellow
}
Write-Host '==============================================================================' -ForegroundColor Yellow

# Do not use Get-FileHash: it belongs to Microsoft.PowerShell.Utility and relies on module autoloading.
# When PSModulePath points to PowerShell 7 module directories (e.g. launched from pwsh
# or in CI within shell: pwsh invoking powershell -File), the 5.1 child process cannot load it
# and throws CommandNotFoundException. Setup.bat via cmd takes this exact path.
# Compute SHA256 using .NET directly without module dependencies.
function Get-Sha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [IO.File]::OpenRead($path)
        try { return ([BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '') }
        finally { $fs.Dispose() }
    } finally { $sha.Dispose() }
}

function Test-FilesEqualFast([string]$pathA, [string]$pathB) {
    if ([string]::IsNullOrEmpty($pathA) -or [string]::IsNullOrEmpty($pathB)) { return $false }
    if (-not (Test-Path -LiteralPath $pathA -PathType Leaf) -or -not (Test-Path -LiteralPath $pathB -PathType Leaf)) { return $false }
    try {
        $lenA = (Get-Item -LiteralPath $pathA -ErrorAction Stop).Length
        $lenB = (Get-Item -LiteralPath $pathB -ErrorAction Stop).Length
        if ($lenA -ne $lenB) { return $false }
        return ((Get-Sha256 $pathA) -eq (Get-Sha256 $pathB))
    } catch { return $false }
}

function Remove-OwnedTreeSafe([string]$dir) {
    if ([string]::IsNullOrEmpty($dir) -or -not (Test-Path -LiteralPath $dir -PathType Container)) { return }
    $full = Assert-LmxxfUnlinkedPath $dir
    $longPath = if ($full.StartsWith('\\')) { '\\?\UNC\' + $full.Substring(2) } else { '\\?\' + $full }
    $readOnlyFiles = [Collections.Generic.List[IO.FileInfo]]::new()
    $stack = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $stack.Push([IO.DirectoryInfo]::new($longPath))
    while ($stack.Count -gt 0) {
        foreach ($entry in $stack.Pop().EnumerateFileSystemInfos()) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing linked path inside owned folder: $($entry.FullName)"
            }
            if ($entry -is [IO.DirectoryInfo]) {
                $stack.Push($entry)
            } elseif ($entry.IsReadOnly) {
                $readOnlyFiles.Add($entry)
            }
        }
    }
    foreach ($ro in $readOnlyFiles) { $ro.IsReadOnly = $false }
    [IO.Directory]::Delete($longPath, $true)
}

function Clear-OptiScalerOwnedDeps([string]$gameOptiDir, [string]$pkgOptiDir, [hashtable]$keepFiles) {
    if ([string]::IsNullOrEmpty($gameOptiDir) -or -not (Test-Path -LiteralPath $gameOptiDir -PathType Container)) { return }
    $null = Assert-LmxxfUnlinkedPath $gameOptiDir

    # Whitelist only OptiScaler-owned subdirectories and dependency files so user-managed folders
    # (such as OptiScaler\plugins, OptiScaler\custom, OptiScaler\streamline) and user-placed files
    # (e.g. amdxc64.dll, nvngx_dlss*.dll) are never deleted during overwrite install/update.
    $ownedDirs = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @('D3D12_OptiScaler', 'Licenses')) { [void]$ownedDirs.Add($d) }

    $ownedRootFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($f in @(
        'amd_fidelityfx_dx12.dll', 'amd_fidelityfx_loader_dx12.dll', 'amd_fidelityfx_upscaler_dx12.dll',
        'amd_fidelityfx_framegeneration_dx12.dll', 'amd_fidelityfx_denoiser_dx12.dll',
        'amd_fidelityfx_vk.dll', 'amd_fidelityfx_loader_vk.dll', 'amd_fidelityfx_upscaler_vk.dll',
        'amd_fidelityfx_framegeneration_vk.dll', 'dlssg_to_fsr3_amd_is_better.dll',
        'Streamlined_fetcher_windows.bat', 'libxess.dll', 'libxess_dx11.dll', 'libxess_fg.dll', 'libxell.dll'
    )) { [void]$ownedRootFiles.Add($f) }

    if ($pkgOptiDir -and (Test-Path -LiteralPath $pkgOptiDir -PathType Container)) {
        foreach ($pkgChild in @(Get-ChildItem -LiteralPath $pkgOptiDir -Force -ErrorAction SilentlyContinue)) {
            if ($pkgChild.PSIsContainer) {
                if ($pkgChild.Name -ine 'plugins' -and $pkgChild.Name -ine 'custom' -and $pkgChild.Name -ine 'streamline') {
                    [void]$ownedDirs.Add($pkgChild.Name)
                }
            } else {
                [void]$ownedRootFiles.Add($pkgChild.Name)
            }
        }
    }

    foreach ($child in @(Get-ChildItem -LiteralPath $gameOptiDir -Force -ErrorAction SilentlyContinue)) {
        if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        if ($child.PSIsContainer) {
            if ($ownedDirs.Contains($child.Name)) {
                Remove-OwnedTreeSafe $child.FullName
            }
        } elseif ($ownedRootFiles.Contains($child.Name) -and (-not $keepFiles -or -not $keepFiles.ContainsKey($child.Name))) {
            Remove-Item -LiteralPath $child.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

function Reset-ModelResourceTree([string]$dir, [string[]]$keep) {
    # Same-volume renames preserve the only copy, including on a partial restore.
    $stage = Join-Path (Split-Path -Parent $dir) ('.dlssnr-models-stage-' + [guid]::NewGuid().ToString('N'))
    $stagingStarted = $false
    try {
        if ($keep.Count) {
            [void][IO.Directory]::CreateDirectory($stage)
            $stagingStarted = $true
            foreach ($name in $keep) {
                [IO.File]::Move((Join-Path $dir $name), (Join-Path $stage $name))
            }
        }
        Remove-OwnedTreeSafe $dir
        [void][IO.Directory]::CreateDirectory($dir)
        foreach ($name in $keep) {
            [IO.File]::Move((Join-Path $stage $name), (Join-Path $dir $name))
            Write-Host "Preserved model: dlssnr-amd/$name" -ForegroundColor Cyan
        }
        if ($keep.Count) { [IO.Directory]::Delete($stage) } # Empty only.
    } catch {
        if ($stagingStarted) {
            throw "Model refresh failed: $($_.Exception.Message) Check $dir and recover staged models from $stage."
        }
        throw
    }
}

# PE-image SHA256 (headers + section raw bytes). 0.5.0+ may append a default ini
# after the PE; game-folder copies drop it, so whole-file hash forks. Pre-0.5.0
# has no overlay and the PE hash equals the whole-file hash.
function Get-PeSha256([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $end = $bytes.Length
    try {
        if ($bytes.Length -ge 0x40 -and $bytes[0] -eq 0x4D -and $bytes[1] -eq 0x5A) {
            $e = [int64][BitConverter]::ToUInt32($bytes, 0x3C)
            if ($e -gt 0 -and ($e + 24) -lt [int64]$bytes.Length -and $bytes[$e] -eq 0x50 -and $bytes[$e+1] -eq 0x45) {
                $nsec = [BitConverter]::ToUInt16($bytes, $e + 6)
                $optsz = [BitConverter]::ToUInt16($bytes, $e + 20)
                $sec = $e + 24 + $optsz
                $last = [int64]0
                for ($i = 0; $i -lt $nsec; $i++) {
                    $o = $sec + $i * 40
                    if (($o + 24) -gt [int64]$bytes.Length) { break }
                    $rsz = [BitConverter]::ToUInt32($bytes, $o + 16)
                    $raw = [BitConverter]::ToUInt32($bytes, $o + 20)
                    $off = [int64]$raw + [int64]$rsz
                    if ($off -gt $last -and $off -le [int64]$bytes.Length) { $last = $off }
                }
                if ($last -gt 0) { $end = [int]$last }
            }
        }
    } catch { }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash($bytes, 0, $end))).Replace('-', '')
    } finally { $sha.Dispose() }
}

function Test-OptiProxy([string]$path) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    try {
        $vi = (Get-Item -LiteralPath $path).VersionInfo
        if ($vi.ProductName -eq 'OptiScaler' -or $vi.FileDescription -eq 'OptiScaler') { return $true }
    } catch { }
    try {
        $pkgOpti = Join-Path $release 'OptiScaler.dll'
        if (Test-Path -LiteralPath $pkgOpti -PathType Leaf) {
            if ((Get-Sha256 $path) -eq (Get-Sha256 $pkgOpti)) { return $true }
        }
    } catch { }
    return $false
}

function Test-ValidPePlugin([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    try {
        $fs = [IO.File]::OpenRead($path)
        try {
            if ($fs.Length -lt 2048 -or $fs.Length -gt 33554432) { return $false }
            $buf = New-Object byte[] 64
            $read = $fs.Read($buf, 0, 64)
            if ($read -lt 64 -or $buf[0] -ne 0x4D -or $buf[1] -ne 0x5A) { return $false }
            $peOffset = [BitConverter]::ToUInt32($buf, 0x3C)
            if ($peOffset -lt 64 -or $peOffset -gt ($fs.Length - 26)) { return $false }
            [void]$fs.Seek([int64]$peOffset, [IO.SeekOrigin]::Begin)
            $hdr = New-Object byte[] 26
            $readHdr = $fs.Read($hdr, 0, 26)
            if ($readHdr -lt 26) { return $false }
            if ($hdr[0] -ne 0x50 -or $hdr[1] -ne 0x45 -or $hdr[2] -ne 0 -or $hdr[3] -ne 0) { return $false }
            $machine = [BitConverter]::ToUInt16($hdr, 4)
            $characteristics = [BitConverter]::ToUInt16($hdr, 22)
            $optMagic = [BitConverter]::ToUInt16($hdr, 24)
            return ($machine -eq 0x8664 -and (($characteristics -band 0x2000) -ne 0) -and $optMagic -eq 0x020B)
        } finally {
            $fs.Dispose()
        }
    } catch {
        return $false
    }
}

function Ask-Choice([string]$title, [string[]]$options) {
    Write-Host ''
    Write-Host $title -ForegroundColor Yellow
    for ($i = 0; $i -lt $options.Count; $i++) {
        Write-Host ("  [{0}] {1}" -f ($i + 1), $options[$i])
    }
    do {
        $ans = Read-Host 'Enter number'
        $n = 0
        if ([int]::TryParse($ans, [ref]$n) -and $n -ge 1 -and $n -le $options.Count) { return $n }
        Write-Host 'Invalid choice.'
    } while ($true)
}

function Ask-UninstallExisting {
    Write-Host ''
    Write-Host "Existing OptiScaler installation detected in: $game" -ForegroundColor Yellow
    Write-Host 'Recommended: uninstall before installing this version to avoid conflicts with old files and settings.' -ForegroundColor Yellow
    Write-Host '  Y = uninstall automatically, then install (Recommended; resets OptiScaler settings)'
    Write-Host '  N = continue with an overwrite installation'
    Write-Host 'Weights and existing backup folders will be kept.'
    while ($true) {
        $answer = (Read-Host 'Uninstall before installing? [Y/N]').Trim()
        if ($answer -match '^(?i)y(es)?$') { return $true }
        if ($answer -match '^(?i)n(o)?$') { return $false }
        Write-Host 'Please type Y or N (not case sensitive).'
    }
}

# An install can reuse runtime/shader files from the game, or even run from a
# package extracted there. Preserve just the sources we need before uninstalling;
# never recursively copy the entire game folder.
function Save-ReinstallSource([string]$Path) {
    if (-not $Path) { return $null }
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = $game.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $Path }
    $null = Assert-LmxxfUnlinkedPath $full
    if (-not $script:setupSourceStage) {
        $script:setupSourceStage = Join-Path $game ('.amd-presr-source-' + [guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($script:setupSourceStage)
    }
    $dest = Join-Path $script:setupSourceStage $full.Substring($prefix.Length)
    if (Test-Path -LiteralPath $full -PathType Container) {
        $null = @(Get-LmxxfUnlinkedFiles $full)
        [void][IO.Directory]::CreateDirectory($dest)
        Get-ChildItem -LiteralPath $full -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $dest -Recurse -Force -ErrorAction Stop
        }
    } else {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        Copy-Item -LiteralPath $full -Destination $dest -Force -ErrorAction Stop
    }
    return $dest
}

function Get-LastGameDir {
    try {
        $p = Get-ItemProperty -Path 'HKCU:\Software\OptiScaler-AMD-PreSR' -Name LastGameDir -ErrorAction Stop
        $v = [string]$p.LastGameDir
        if ($v -and (Test-Path -LiteralPath $v -PathType Container)) { return $v }
    } catch { }
    return ''
}

function Save-LastGameDir([string]$Path) {
    try {
        if ([string]::IsNullOrWhiteSpace($Path)) { return }
        if (!(Test-Path -LiteralPath 'HKCU:\Software\OptiScaler-AMD-PreSR')) {
            New-Item -Path 'HKCU:\Software\OptiScaler-AMD-PreSR' -Force | Out-Null
        }
        Set-ItemProperty -Path 'HKCU:\Software\OptiScaler-AMD-PreSR' -Name LastGameDir -Value $Path
    } catch { }
}

# Shared per-game OpenRR override exe lists (from launcher-overrides.json; hot-update aware).
function Get-LauncherOverrideExeList([string]$propertyName, [string[]]$fallback) {
    $bundledDoc = $null
    $bundledRev = [long]0
    $cands = New-Object System.Collections.Generic.List[string]
    if ($Root) { [void]$cands.Add((Join-Path $Root 'launcher-overrides.json')) }
    if ($release) { [void]$cands.Add((Join-Path $release 'launcher-overrides.json')) }
    if ($Root) { [void]$cands.Add((Join-Path $Root 'assets\compatibility\launcher-overrides.json')) }
    foreach ($cand in $cands) {
        if ($cand -and (Test-Path -LiteralPath $cand -PathType Leaf)) {
            try {
                $parsed = Get-Content -LiteralPath $cand -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($parsed) {
                    $bundledDoc = $parsed
                    if ($parsed.PSObject.Properties['revision']) { $bundledRev = [long]$parsed.revision }
                    break
                }
            } catch { }
        }
    }
    $chosenDoc = $bundledDoc
    if ($env:LOCALAPPDATA) {
        $cachedPath = Join-Path $env:LOCALAPPDATA 'OptScalerNR\Launcher\compatibility\launcher-overrides.json'
        if (Test-Path -LiteralPath $cachedPath -PathType Leaf) {
            try {
                $cachedDoc = Get-Content -LiteralPath $cachedPath -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($cachedDoc -and $cachedDoc.PSObject.Properties[$propertyName] -and $null -ne $cachedDoc.$propertyName) {
                    $cachedRev = if ($cachedDoc.PSObject.Properties['revision']) { [long]$cachedDoc.revision } else { [long]0 }
                    if (-not $bundledDoc -or $cachedRev -ge $bundledRev) {
                        $chosenDoc = $cachedDoc
                    }
                }
            } catch { }
        }
    }
    if ($chosenDoc -and $chosenDoc.PSObject.Properties[$propertyName] -and $null -ne $chosenDoc.$propertyName) {
        $clean = New-Object System.Collections.Generic.List[string]
        foreach ($item in @($chosenDoc.$propertyName)) {
            $name = ([string]$item).Trim()
            if ($name -and $name.IndexOfAny([char[]]@('/', '\')) -lt 0 -and $name.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)) {
                [void]$clean.Add($name)
            }
        }
        return $clean.ToArray()
    }
    return $fallback
}

function Get-OpenRrVulkanAutoExes {
    return Get-LauncherOverrideExeList 'openRrVulkanAutoExes' @('TheGreatCircle.exe', 'DOOMTheDarkAges.exe', 'yysls.exe', 'wwm.exe')
}

function Get-OpenRrFullSpoofExes {
    return Get-LauncherOverrideExeList 'openRrFullSpoofExes' @('CrimsonDesert.exe')
}

function Find-OpenRrVulkanAutoExemptExe([string]$gameDir) {
    if (-not $gameDir -or -not (Test-Path -LiteralPath $gameDir -PathType Container)) { return $null }
    foreach ($exeName in @(Get-OpenRrVulkanAutoExes)) {
        if ($exeName -and (Test-Path -LiteralPath (Join-Path $gameDir $exeName) -PathType Leaf)) {
            return $exeName
        }
    }
    return $null
}

function Find-OpenRrFullSpoofExe([string]$gameDir) {
    if (-not $gameDir -or -not (Test-Path -LiteralPath $gameDir -PathType Container)) { return $null }
    foreach ($exeName in @(Get-OpenRrFullSpoofExes)) {
        if ($exeName -and (Test-Path -LiteralPath (Join-Path $gameDir $exeName) -PathType Leaf)) {
            return $exeName
        }
    }
    return $null
}

function Ask-GameFolder {
    # IFileDialog + FOS_PICKFOLDERS: address bar works. A parentless console
    # dialog often shows an empty nav pane unless it has an owner window.
    $initial = Get-LastGameDir
    try {
        Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public static class AmdFolderPick {
    // Scope the change to this UI thread; leave the PowerShell host's process DPI alone.
    sealed class DpiScope : IDisposable {
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        IntPtr previous;
        public DpiScope() {
            previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // Per-monitor v2.
            if (previous == IntPtr.Zero)
                previous = SetThreadDpiAwarenessContext(new IntPtr(-3)); // Per-monitor.
        }
        public void Dispose() {
            if (previous != IntPtr.Zero) {
                SetThreadDpiAwarenessContext(previous);
                previous = IntPtr.Zero;
            }
        }
    }
    public static IDisposable BeginDpiScope() { return new DpiScope(); }
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, IntPtr filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IntPtr folder);
        void SetFolder(IntPtr folder);
        void GetFolder(out IntPtr folder);
        void GetCurrentSelection(out IntPtr item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName(out IntPtr name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IntPtr item);
        void AddPlace(IntPtr item, int order);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
        void GetResults(out IntPtr items);
        void GetSelectedItems(out IntPtr items);
    }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem {
        void BindToHandler(IntPtr bc, ref Guid bh, ref Guid riid, out IntPtr ppv);
        void GetParent(out IntPtr ppsi);
        void GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IntPtr psi, uint hint, out int piOrder);
    }
    const uint FOS_PICKFOLDERS = 0x20;
    const uint FOS_FORCEFILESYSTEM = 0x40000;
    const uint FOS_NOCHANGEDIR = 0x8;
    const uint SIGDN_FILESYSPATH = 0x80058000;
    const uint SIGDN_NORMALDISPLAY = 0;
    static readonly Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    // This PC / My Computer — populates the left navigation tree.
    const string ThisPcParsingName = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        IntPtr pbc, ref Guid riid, out IntPtr ppv);
    static IntPtr ItemFromParsingName(string path) {
        Guid iid = IID_IShellItem;
        IntPtr item;
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
        return hr == 0 ? item : IntPtr.Zero;
    }
    public static string PickFolder(string title, string initialPath) {
        using (BeginDpiScope()) { return PickFolderCore(title, initialPath); }
    }
    static string PickFolderCore(string title, string initialPath) {
        var dlg = (IFileDialog)new FileOpenDialogRCW();
        uint opts;
        dlg.GetOptions(out opts);
        // Do NOT set FOS_FORCEFILESYSTEM: it can leave the left nav tree empty
        // for a parentless console host. FOS_PICKFOLDERS is enough.
        dlg.SetOptions(opts | FOS_PICKFOLDERS | FOS_NOCHANGEDIR);
        if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
        // Parentless IFileDialog often shows a blank nav pane. A tiny hidden
        // owner window gives the shell a host to hang the tree on.
        IntPtr owner = IntPtr.Zero;
        try {
            var form = new Form {
                ShowInTaskbar = false,
                WindowState = FormWindowState.Minimized,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(1, 1)
            };
            form.Show();
            form.Hide();
            owner = form.Handle;
        } catch { owner = IntPtr.Zero; }
        IntPtr start = IntPtr.Zero;
        if (!string.IsNullOrEmpty(initialPath) && System.IO.Directory.Exists(initialPath)) {
            start = ItemFromParsingName(initialPath);
        }
        if (start == IntPtr.Zero) start = ItemFromParsingName(ThisPcParsingName);
        if (start != IntPtr.Zero) {
            try { dlg.SetDefaultFolder(start); } catch { }
            try { dlg.SetFolder(start); } catch { }
            Marshal.Release(start);
        }
        int hr = dlg.Show(owner);
        if (owner != IntPtr.Zero) {
            try {
                var form = Control.FromHandle(owner) as Form;
                if (form != null) form.Dispose();
            } catch { }
        }
        if (hr != 0) return null;
        IntPtr result;
        dlg.GetResult(out result);
        var isi = (IShellItem)Marshal.GetObjectForIUnknown(result);
        IntPtr pathPtr;
        isi.GetDisplayName(SIGDN_FILESYSPATH, out pathPtr);
        string path = Marshal.PtrToStringUni(pathPtr);
        Marshal.FreeCoTaskMem(pathPtr);
        Marshal.Release(result);
        return path;
    }
}
"@ -ErrorAction Stop
        $picked = [AmdFolderPick]::PickFolder('Select the game folder that contains the game .exe', $initial)
        if ($picked) { return $picked }
        return $null
    } catch {
        Add-Type -AssemblyName System.Windows.Forms
        $dpiScope = $null
        $dlg = $null
        try {
            if ('AmdFolderPick' -as [type]) { $dpiScope = [AmdFolderPick]::BeginDpiScope() }
            $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
            $dlg.Description = 'Select the game folder that contains the game .exe'
            $dlg.ShowNewFolderButton = $false
            if ($initial) { $dlg.SelectedPath = $initial }
            if ($dlg.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { return $dlg.SelectedPath }
            return $null
        } finally {
            if ($dlg) { $dlg.Dispose() }
            if ($dpiScope) { $dpiScope.Dispose() }
        }
    }
}

# Double-click Setup.bat: no path argument → open a folder picker.
if ([string]::IsNullOrWhiteSpace($GameDir)) {
    if ($NonInteractive) { Fail 'GameDir is required in -NonInteractive mode.' }
    Write-Host 'Pick the game folder (the one with the game .exe)…' -ForegroundColor Yellow
    $GameDir = Ask-GameFolder
    if ([string]::IsNullOrWhiteSpace($GameDir)) {
        Write-Host 'Cancelled — no folder selected.'
        Pause-Exit 0
    }
    Save-LastGameDir $GameDir
}

if (!(Test-Path -LiteralPath $GameDir -PathType Container)) {
    Fail "Game folder not found: $GameDir"
}
# Resolve-Path keeps 8.3 names such as RUNNER~1. GetFullPath expands them.
$game = [IO.Path]::GetFullPath((Resolve-Path -LiteralPath $GameDir).Path)
# The install record remembers the last OpenRR spoof policy (written only while OpenRR is installed).
$priorOpenRrSpoof = $null
$priorOpenRrInstalled = $false
$priorOpenRrPluginDirs = @((Join-Path $game 'OptiScaler\plugins'), (Join-Path $game 'plugins'))
$priorRecordPath = Join-Path $game 'amd-presr-install.txt'
$priorInstallMode = $null
$priorRecordIsProject = $false
if (Test-Path -LiteralPath $priorRecordPath -PathType Leaf) {
    foreach ($line in [IO.File]::ReadAllLines($priorRecordPath, [Text.Encoding]::UTF8)) {
        $cleanPriorLine = $line.TrimStart([char]0xFEFF).Trim()
        if ($cleanPriorLine -match '^(?i)project=(?:OptScaler\(NR\)|OptiScaler AMD pre-SR)$') {
            $priorRecordIsProject = $true
        }
        if ($cleanPriorLine -match '^(?i)installMode=(.+)$') {
            $priorInstallMode = $Matches[1].Trim().ToLowerInvariant()
        }
        if ($cleanPriorLine -match '^(?i)openRrSpoof=(full|auto)$') {
            $priorOpenRrSpoof = $Matches[1].ToLowerInvariant()
        }
        if ($cleanPriorLine -match '^(?i)pluginDir=(.+)$') {
            $priorDir = $Matches[1]
            if (-not [IO.Path]::IsPathRooted($priorDir)) { $priorDir = Join-Path $game $priorDir }
            $priorOpenRrPluginDirs += $priorDir
        }
    }
    if (-not $priorInstallMode -and $priorRecordIsProject) { $priorInstallMode = 'optiscaler' }
}
# Capture legacy installation evidence before an uninstall/update removes it.
$priorOpenRrInstalled = [bool]$priorOpenRrSpoof -or
    (Test-Path -LiteralPath (Join-Path $game 'OtterRR.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'openrr-amd.ini') -PathType Leaf)
$priorOpenSrInstalled = Test-Path -LiteralPath (Join-Path $game 'opensr-amd') -PathType Container
foreach ($priorDir in $priorOpenRrPluginDirs) {
    foreach ($priorName in @('OtterRR.asi', 'openrr-amd.asi', 'openrr.asi')) {
        if (Test-Path -LiteralPath (Join-Path $priorDir $priorName) -PathType Leaf) { $priorOpenRrInstalled = $true }
    }
    if (Test-Path -LiteralPath (Join-Path $priorDir 'opensr-amd.asi') -PathType Leaf) { $priorOpenSrInstalled = $true }
}
if (-not $hasOpenRrSpoofSelection) {
    if ($priorOpenRrSpoof) { $OpenRrSpoof = $priorOpenRrSpoof }
    elseif (Find-OpenRrFullSpoofExe $game) { $OpenRrSpoof = 'full' }
}
Save-LastGameDir $game
$proxies = @(
    'dxgi.dll','winmm.dll','d3d12.dll','version.dll',
    'winhttp.dll','wininet.dll','dbghelp.dll','dinput8.dll'
)

# Store packages: WindowsApps is not a writable install target (ACL / TrustedInstaller).
if ($game -match '(?i)\\WindowsApps\\') {
    Fail @"
Refusing to install into WindowsApps:
  $game

That path is not a reliable write target.
Pick the writable game folder (the one that contains the game .exe and accepts file copies).
"@
}

# The game must be closed: it holds dxgi/pass/weights while running.
function Test-FileLocked([string]$path) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    try {
        $fs = [IO.File]::Open($path, 'Open', 'ReadWrite', 'None')
        $fs.Close()
        return $false
    } catch [System.IO.IOException] { return $true }
    catch { return $false }
}

# Legacy standalone NR core is not used by our integrated runtimes. Only this
# exact DLL and DLSS Enabler's disposable logs are retired; keep its DLL/INI.
# Collect and check locks before changing the installation, including store logs.
$legacyCleanupFiles = @()
foreach ($legacyRoot in @($game, (Join-Path $game '_storage_'))) {
    if (-not (Test-Path -LiteralPath $legacyRoot -PathType Container)) { continue }
    try { $null = Assert-LmxxfUnlinkedPath $legacyRoot }
    catch { Write-Warning "Legacy cleanup skipped linked directory: $legacyRoot"; continue }
    foreach ($file in (Get-ChildItem -LiteralPath $legacyRoot -File -Force)) {
        if ($file.Name -ine 'dlssnr_core.dll' -and
            $file.Name -notmatch '^dlss-enabler(\.[0-9]+)?\.log(\.[0-9]+)?$') { continue }
        try { $legacyCleanupFiles += Assert-LmxxfUnlinkedPath $file.FullName }
        catch { Write-Warning "Legacy cleanup skipped linked file: $($file.FullName)" }
    }
}

$locked = @()
foreach ($name in ($proxies + @('d3d9.dll', 'vulkan-1.dll', 'dlssnr-amd.asi', 'dlssnr_amd.addon32', 'dlssnr_amd.addon64', 'ReShade32.dll', 'ReShade64.dll', 'LmxxfNrRuntime.dll', 'OpenNrRrRuntime.dll', 'dlssnr_amd_pass1.dll', 'dlssnr_amd_pass2.dll', 'dlssnr_amd_pass3.dll', 'dlssnr_on_amd_weights.bin'))) {
    $p = Join-Path $game $name
    if (Test-FileLocked $p) { $locked += $name }
}
foreach ($path in $legacyCleanupFiles) {
    if (Test-FileLocked $path) { $locked += $path }
}
if ($locked.Count -gt 0) {
    Fail @"
The game is still running (file lock detected):
  $($locked -join ', ')

Close the game completely, then run Setup.bat again.
"@
}
# Also flag a live process whose image lives in the game folder.
# Our own running binaries are not the game: users who extract the whole package into the game
# folder would otherwise self-lock (the launcher itself launched this installer).
# Crash reporters are excluded: Crashpad/Unreal/Unity helpers and WER routinely outlive a crashed
# game (or belong to unrelated apps that ship the same helper name), and they never hold the DLLs
# we replace. Real file locks are already caught by the check above.
$crashHelperNames = '^(crashpad_handler|unitycrashhandler(32|64)?|crashreportclient(editor)?|werfault|werfaultsecure)$'
$gameExes = @(Get-ChildItem -LiteralPath $game -Filter '*.exe' -File -ErrorAction SilentlyContinue |
    Where-Object {
        $_.Name -notin @('RedOtter.exe', 'OptiScalerNRLauncher.exe', 'OptScalerNR.Launcher.exe', 'dlssnr_on_amd_setup.exe', 'person-worker.exe') -and
        $_.BaseName -notmatch $crashHelperNames
    } |
    Select-Object -ExpandProperty Name)
if ($gameExes.Count -gt 0) {
    $gamePrefix = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'
    $running = Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $n = "$($_.ProcessName).exe"
        if ($gameExes -notcontains $n) { return $false }
        # A same-named process elsewhere on the machine (another app's helper) is not the game.
        $image = $null
        try { $image = $_.Path } catch { }
        if ([string]::IsNullOrEmpty($image)) { return $true }
        return $image.StartsWith($gamePrefix, [StringComparison]::OrdinalIgnoreCase)
    }
    if ($running) {
        $names = ($running | ForEach-Object { "$($_.ProcessName).exe (PID $($_.Id))" }) -join ', '
        Fail @"
A game process is still running:
  $names

Close the game completely, then run Setup.bat again.
"@
    }
}

if ($isOptiMode) {
    if (!(Test-Path -LiteralPath (Join-Path $release 'OptiScaler.dll'))) {
        Fail @"
Missing OptiScaler.dll.
Looked in:
  $release\OptiScaler.dll
  $Root\release\OptiScaler.dll

Run Setup.bat from the folder you unzipped the package into, so that
OptiScaler.dll sits next to Setup.ps1.
"@
    }
    if ($isRtxRemixMc) {
        $mcBridgeCheck = @((Join-Path $Root 'rtx-remix-mc\remixbridge.dll'), (Join-Path $release 'rtx-remix-mc\remixbridge.dll')) |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        if (-not $mcBridgeCheck) {
            Fail 'Missing RTX Remix for Minecraft patch component: rtx-remix-mc\remixbridge.dll. Re-extract the complete package.'
        }
    }
} elseif ($InstallMode -eq 'standalone') {
    foreach ($reqFile in @('standalone\dxgi.dll', 'vulkan\vulkan-1.dll', 'standalone\vk-override\implicit_layer\dlssnr_standalone.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root "components\dlssnr\$reqFile") -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $release "components\dlssnr\$reqFile") -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $Root $reqFile) -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $release $reqFile) -PathType Leaf)) {
            Fail "Missing Standalone route component: $reqFile. Re-extract the complete package."
        }
    }
} else {
    $reshadeFiles = @("reshade\$reshadeDll", "reshade\$reshadeAddon", 'reshade\reshade-shaders\Shaders\DLSS5_Feed.fx')
    if ($InstallMode -in @('reshade-feeder-dx9', 'reshade-feeder-vulkan')) {
        $reshadeFiles += @("vulkan\${reshadeArchFolder}vulkan-1.dll", "reshade\$reshadeLayer")
    }
    if ($InstallMode -eq 'reshade-feeder-dx9') {
        $reshadeFiles += @("dxvk\${reshadeArchFolder}d3d9.dll", "dxvk\${reshadeArchFolder}dxgi.dll")
    }
    foreach ($reqFile in $reshadeFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root "components\dlssnr\$reqFile") -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $release "components\dlssnr\$reqFile") -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $Root $reqFile) -PathType Leaf) -and
            -not (Test-Path -LiteralPath (Join-Path $release $reqFile) -PathType Leaf)) {
            Fail "Missing $GameBitness-bit ReShade route component: $reqFile. Re-extract the complete package."
        }
    }
}

# Ask once, immediately after selecting and checking the game folder. The actual
# uninstall waits until the new package and any reusable sources are ready.
$existingOpti = @($proxies | Where-Object { Test-OptiProxy (Join-Path $game $_) }).Count -gt 0
$existingOptiDirect = $isRtxRemixMc -and (Test-OptiProxy (Join-Path $game 'OptiScaler.dll'))
$existingRecord = Join-Path $game 'amd-presr-install.txt'
$existingModeRecord = $existingOpti -or $existingOptiDirect -or [bool]$priorInstallMode -or (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd-install.txt') -PathType Leaf)
if (-not $existingModeRecord -and (Test-Path -LiteralPath $existingRecord -PathType Leaf)) {
    $existingModeRecord = [IO.File]::ReadAllText($existingRecord) -match '(?m)^project=(?:OptScaler\(NR\)|OptiScaler AMD pre-SR)\r?$'
}
$modeSwitching = $existingModeRecord -and $priorInstallMode -and ($priorInstallMode -ine $InstallMode)
$uninstallFirst = $false
if ($modeSwitching) {
    $uninstallFirst = $true
    Write-Host "Switching install mode ($priorInstallMode -> $InstallMode); uninstalling previous files first (model weights preserved)." -ForegroundColor Cyan
} elseif ((-not $isOptiMode -or $isRtxRemixMc) -and $existingModeRecord) {
    $uninstallFirst = $true
    Write-Host "Existing installation found; cleanly resetting binaries before reinstalling $InstallMode (original game backups & model weights preserved)." -ForegroundColor Cyan
} elseif ($existingModeRecord) {
    if ($UninstallExisting) { $uninstallFirst = $true }
    elseif ($launcherDecisions -and $launcherDecisions.existingInstall) {
        if ($launcherDecisions.existingInstall -eq 'uninstall') { $uninstallFirst = $true }
        elseif ($launcherDecisions.existingInstall -eq 'overwrite') { $uninstallFirst = $false }
        else { Fail 'DecisionJson existingInstall must be uninstall or overwrite.' }
    }
    elseif (-not $NonInteractive) { $uninstallFirst = Ask-UninstallExisting }
    if (-not $uninstallFirst) { Write-Host 'Continuing with an overwrite installation.' -ForegroundColor Cyan }
}

# Interactive proxy pick (like older 1.7.x installers). dinput8 is invalid for this build.
if ($isOptiMode -and -not $isRtxRemixMc -and -not $NonInteractive -and -not $PSBoundParameters.ContainsKey('Proxy')) {
    $proxyOptions = @(
        'dxgi.dll (default; if the game fails to start, try winmm.dll)',
        'winmm.dll (recommended by some games)',
        'd3d12.dll',
        'winhttp.dll',
        'wininet.dll',
        'dbghelp.dll',
        'version.dll'
    )
    $pi = Ask-Choice 'Which proxy DLL should OptiScaler install as?' $proxyOptions
    $Proxy = ($proxyOptions[$pi - 1] -split '\s+')[0]
    Write-Host "Selected proxy: $Proxy"
}

function Confirm-Continue([string]$title) {
    if ($launcherDecisions) {
        if ([string]$launcherDecisions.shortFileContinue -eq 'continue') { return }
        Fail $title
    }
    if ($NonInteractive) { Fail $title }
    $choice = Ask-Choice $title @('Cancel and exit', 'Continue anyway')
    if ($choice -eq 1) { Write-Host 'Cancelled.'; Pause-Exit 0 }
}

function Find-FirstFile([string[]]$paths) {
    foreach ($p in $paths) {
        if ($p -and (Test-Path -LiteralPath $p -PathType Leaf)) { return $p }
    }
    return $null
}

# Always use the new package's uninstaller, and check it before changing the game.
$ps1Src = Find-FirstFile @(
    (Join-Path $release 'Uninstall_OptiScaler_NR.ps1'),
    (Join-Path $Root 'Uninstall_OptiScaler_NR.ps1'),
    (Join-Path $PSScriptRoot 'uninstall.ps1'),
    (Join-Path $PSScriptRoot 'uninstall-amd-presr.ps1')
)
if (-not $ps1Src) { Fail 'Missing Uninstall_OptiScaler_NR.ps1 next to Setup.ps1.' }
$batSrc = Find-FirstFile @(
    (Join-Path $release 'Uninstall_OptiScaler_NR.bat'),
    (Join-Path $Root 'Uninstall_OptiScaler_NR.bat')
)
$xessCompatSrc = Find-FirstFile @(
    (Join-Path $release 'xess-compat.ps1'),
    (Join-Path $Root 'xess-compat.ps1'),
    (Join-Path $PSScriptRoot 'xess-compat.ps1'),
    (Join-Path $PSScriptRoot 'install/xess-compat.ps1')
)

# Hash: only known danielblnc runtimes are supported. The RVA layout is pinned to
# each binary — a different build will not run correctly. Fail closed.
# Identity is the PE image (Get-PeSha256); 0.5.0+ may append a default ini overlay.
# 0.3.0 = kAmd03; ... 0.4.3 = kAmd043; 0.5.0 = kAmd050; 0.5.1 = kAmd051.
$expectedA030 = '8321CAE728D28CB7632D0D58D3D913E91132BF7645C126505698FBE4CD5A0138'
$expectedA031 = 'B108D6407EB7F094A4F9111EDD778EEE7B978B648D413A9FC7AEEDFDD914C154'
$expectedA032 = 'B92F7481BC03FA41F443B1E1E54B502789DF2BBBCEFE48C680DF7BB02A33FC1E'
$expectedA033 = '907B30A61644A6D7E43E58A43A9D97A04A24B1A764A88BDEF3954AC807E8D112'
$expectedA040 = 'D62BE3D8B9FBB3C6C81982C4DDB3DFA00EB9662E3206925CBE5B7E1BC6798B80'
$expectedA041 = '823063EB4C76B1334FD1800C41798873AE61D4016AF0406F1F0B9DCE57B1D376'
$expectedA042 = '8AA2DCC5B6596ACA97995DBFD4E0A9790D8C15108495E0ED154DD15DBB5B465A'
$expectedA043 = 'D1E320862A8763AC39E7CE194536D4B6C55BA61BAE9E8A92753CEC32DF67A457'
$expectedA050 = 'CDDFB09E019347957BF7B96C95C0E900E8D3062DFAED697A8A96B0A039AEC31A'
$expectedA051 = '493B4A3B80A21F7255109172AB7BB01BA08D35F2941718F441768F1ABFC48ACD'
$expectedA060 = '195C4A891B6EAC4C1CB7671E10FF62BBBE2B17F1DFAE1344DC5A6714E4775721'
$knownA0217  = 'BC97F3B06718E19042ACAF227BFE15D1E43D4977F9DC2E39994FCC511445FF4E'
$expectedAuthor = @($expectedA030, $expectedA031, $expectedA032, $expectedA033, $expectedA040, $expectedA041, $expectedA042, $expectedA043, $expectedA050, $expectedA051, $expectedA060)

function Get-DlssnrLocalDataDirs {
    $dirs = New-Object System.Collections.Generic.List[string]
    try {
        $localApp = [Environment]::GetFolderPath('LocalApplicationData')
        if ($localApp) {
            $base = Join-Path $localApp 'DLSSNR-AMD'
            if (Test-Path -LiteralPath $base -PathType Container) {
                foreach ($sub in @((Join-Path $base 'models'), (Join-Path $base 'dlssnr-amd'), $base)) {
                    if ((Test-Path -LiteralPath $sub -PathType Container) -and -not $dirs.Contains($sub)) {
                        [void]$dirs.Add($sub)
                    }
                }
                $appsDir = Join-Path $base 'apps'
                if (Test-Path -LiteralPath $appsDir -PathType Container) {
                    foreach ($child in @(Get-ChildItem -LiteralPath $appsDir -Directory -ErrorAction SilentlyContinue | Select-Object -First 24)) {
                        if (-not ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                            [void]$dirs.Add($child.FullName)
                            $subDlss = Join-Path $child.FullName 'dlssnr-amd'
                            if (Test-Path -LiteralPath $subDlss -PathType Container) { [void]$dirs.Add($subDlss) }
                        }
                    }
                }
            }
        }
    } catch { }
    return @($dirs)
}
$dlssnrLocalDataDirs = @(Get-DlssnrLocalDataDirs)

$modelSourceCandidates = @(
    (Join-Path $Root 'nvngx_dlssnr.dll'),
    (Join-Path $game 'nvngx_dlssnr.dll')
)
foreach ($ld in $dlssnrLocalDataDirs) {
    $modelSourceCandidates += (Join-Path $ld 'nvngx_dlssnr.dll')
}
if ($launcherDecisions -and $launcherDecisions.modelSourceDll) {
    $chosenModelSource = [string]$launcherDecisions.modelSourceDll
    if (-not [IO.Path]::IsPathRooted($chosenModelSource) -or -not (Test-Path -LiteralPath $chosenModelSource -PathType Leaf)) { Fail 'Selected model source DLL no longer exists. Select nvngx_dlssnr.dll again.' }
    $chosenModelSource = Assert-LmxxfUnlinkedPath $chosenModelSource
    $modelSourceCandidates = @($chosenModelSource) + $modelSourceCandidates
}
$nv = Find-FirstFile $modelSourceCandidates
function Compare-ComponentVersion([string]$A, [string]$B) {
    if (-not $A -or -not $B) { return $null }
    $aText = $A.Trim().TrimStart('v', 'V')
    $bText = $B.Trim().TrimStart('v', 'V')
    $semver = '^(\d+(?:\.\d+){1,3})(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$'
    $aSem = [regex]::Match($aText, $semver)
    $bSem = [regex]::Match($bText, $semver)
    if ($aSem.Success -and $bSem.Success) {
        $aCore = $aSem.Groups[1].Value.Split('.')
        $bCore = $bSem.Groups[1].Value.Split('.')
        for ($part = 0; $part -lt 4; $part++) {
            $aNum = if ($part -lt $aCore.Length) { [long]$aCore[$part] } else { 0L }
            $bNum = if ($part -lt $bCore.Length) { [long]$bCore[$part] } else { 0L }
            if ($aNum -ne $bNum) { return $aNum.CompareTo($bNum) }
        }
        $aText = $aSem.Groups[2].Value
        $bText = $bSem.Groups[2].Value
        if (-not $aText -and -not $bText) { return 0 }
        if (-not $aText) { return 1 }
        if (-not $bText) { return -1 }
    }
    $ta = [regex]::Matches($aText, '\d+|[A-Za-z]+')
    $tb = [regex]::Matches($bText, '\d+|[A-Za-z]+')
    if ($ta.Count -eq 0 -or $tb.Count -eq 0) { return $null }
    $n = [Math]::Min($ta.Count, $tb.Count)
    for ($i = 0; $i -lt $n; $i++) {
        $sa = $ta[$i].Value; $sb = $tb[$i].Value
        $na = 0L; $nb = 0L
        $ia = [long]::TryParse($sa, [ref]$na)
        $ib = [long]::TryParse($sb, [ref]$nb)
        if ($ia -and $ib) {
            if ($na -ne $nb) { return $na.CompareTo($nb) }
        } else {
            $c = [StringComparer]::OrdinalIgnoreCase.Compare($sa, $sb)
            if ($c -ne 0) { return $c }
        }
    }
    return $ta.Count.CompareTo($tb.Count)
}
$bundledDlssnrVer = ''
$bundledOpenRrVer = ''
$bundledOpenSrVer = ''
$bundledCameraFiltersVer = ''
$bundledRtxMcVer = ''
try {
    $bvPath = Find-FirstFile @((Join-Path $Root 'bundled-versions.json'), (Join-Path $release 'bundled-versions.json'))
    if ($bvPath) {
        $bvObj = Get-Content -LiteralPath $bvPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($bvObj) {
            $bundledDlssnrVer = [string]$bvObj.dlssnr
            $bundledOpenRrVer = [string]$bvObj.openrr
            if ($bvObj.PSObject.Properties['opensr']) { $bundledOpenSrVer = [string]$bvObj.opensr }
            if ($bvObj.PSObject.Properties['cameraFilters']) { $bundledCameraFiltersVer = [string]$bvObj.cameraFilters }
            $bundledRtxMcVer = [string]$bvObj.rtxRemixMc
        }
    } else {
        $pinsPath = Join-Path $Root 'tools/build/upstream-pins.json'
        if (Test-Path -LiteralPath $pinsPath -PathType Leaf) {
            $pinsObj = Get-Content -LiteralPath $pinsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($pinsObj) {
                $bundledDlssnrVer = [string]$pinsObj.dlssnr.version
                $bundledOpenRrVer = [string]$pinsObj.openrr.version
                if ($pinsObj.PSObject.Properties['opensr']) { $bundledOpenSrVer = [string]$pinsObj.opensr.version }
                if ($pinsObj.PSObject.Properties['cameraFilters']) { $bundledCameraFiltersVer = [string]$pinsObj.cameraFilters.version }
                $bundledRtxMcVer = [string]$pinsObj.rtxRemixMc.version
            }
        }
    }
} catch { }
function Get-LauncherUpdatesRoots {
    $roots = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($UpdatesDir)) {
        $roots.Add($UpdatesDir)
        return $roots
    }
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $roots.Add((Join-Path $Root 'updates'))
    }
    if ($env:LOCALAPPDATA) {
        $roots.Add((Join-Path $env:LOCALAPPDATA 'OptScalerNR\Launcher\updates'))
    }
    return $roots
}
function Resolve-LauncherHotUpdateDir([string]$Component, [string]$RequiredSubDir, [string[]]$AsiCandidates, [string]$BundledVersion) {
    try {
        foreach ($updRoot in @(Get-LauncherUpdatesRoots)) {
            if ([string]::IsNullOrWhiteSpace($updRoot)) { continue }
            $base = Join-Path $updRoot $Component
            $ptrPath = Join-Path $base 'active.json'
            if (-not (Test-Path -LiteralPath $ptrPath -PathType Leaf)) { continue }
            $ptrItem = Get-Item -LiteralPath $ptrPath -Force -ErrorAction SilentlyContinue
            if ($ptrItem -and ($ptrItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
            $ptr = Get-Content -LiteralPath $ptrPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if (-not $ptr -or ([string]$ptr.dir) -notmatch '^[0-9a-f]{12}$' -or ([string]$ptr.sha256) -notmatch '^[0-9a-f]{64}$') { continue }
            $hasExplicitSource = ($ptr.PSObject.Properties['source'] -and -not [string]::IsNullOrWhiteSpace([string]$ptr.source))
            $bundledChange = if ($hasExplicitSource -and $ptr.PSObject.Properties['bundledAtInstall']) {
                Compare-ComponentVersion $BundledVersion ([string]$ptr.bundledAtInstall)
            }
            if ($BundledVersion -and (-not $hasExplicitSource -or $bundledChange -gt 0)) {
                $pv = [string]$ptr.version
                if (-not $pv) { continue }
                $cmp = Compare-ComponentVersion $pv $BundledVersion
                if ($null -ne $cmp -and $cmp -le 0) { continue }
            }
            $dir = Join-Path $base ([string]$ptr.dir)
            if (-not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
            $dirItem = Get-Item -LiteralPath $dir -Force -ErrorAction SilentlyContinue
            if ($dirItem -and ($dirItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
            if ($RequiredSubDir -and -not (Test-Path -LiteralPath (Join-Path $dir $RequiredSubDir) -PathType Container)) { continue }
            if ($AsiCandidates -and $AsiCandidates.Count -gt 0) {
                $okAsi = $false
                foreach ($rel in $AsiCandidates) {
                    $cand = Join-Path $dir $rel
                    if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Test-ValidPePlugin $cand)) { $okAsi = $true; break }
                }
                if (-not $okAsi) { continue }
            }
            return $dir
        }
        return $null
    } catch { return $null }
}
$hotDlssnrRoot = Resolve-LauncherHotUpdateDir 'dlssnr' 'dlssnr-amd\aco' @('OptiScaler\plugins\dlssnr-amd.asi', 'dlssnr-amd.asi') $bundledDlssnrVer
$hotOpenRrRoot = Resolve-LauncherHotUpdateDir 'openrr' 'OtterRR\shaders' @('OptiScaler\plugins\OtterRR.asi', 'OtterRR.asi') $bundledOpenRrVer
if (-not $hotOpenRrRoot) {
    $hotOpenRrRoot = Resolve-LauncherHotUpdateDir 'openrr' 'openrr-amd\shaders' @('OptiScaler\plugins\openrr-amd.asi', 'openrr-amd.asi') $bundledOpenRrVer
}
$hotOpenSrRoot = Resolve-LauncherHotUpdateDir 'opensr' 'opensr-amd\shaders' @('OptiScaler\plugins\opensr-amd.asi', 'opensr-amd.asi') $bundledOpenSrVer
$hotCameraFiltersRoot = Resolve-LauncherHotUpdateDir 'camera-filters' '' @('OptiScaler\plugins\CameraFilters.asi', 'CameraFilters.asi') $bundledCameraFiltersVer
$hotRtxMcRoot = Resolve-LauncherHotUpdateDir 'rtx-remix-mc' '' @('remixbridge.dll', 'rtx-remix-mc\remixbridge.dll') $bundledRtxMcVer
if ($hotDlssnrRoot) { Write-Host "Using hot-updated mochizuki (DLSSNR-AMD) cache: $hotDlssnrRoot" -ForegroundColor Cyan }
if ($hotOpenRrRoot) { Write-Host "Using hot-updated OtterRR cache: $hotOpenRrRoot" -ForegroundColor Cyan }
if ($hotOpenSrRoot) { Write-Host "Using hot-updated OpenSR-ASI cache: $hotOpenSrRoot" -ForegroundColor Cyan }
if ($hotCameraFiltersRoot) { Write-Host "Using hot-updated CameraFilters-ASI cache: $hotCameraFiltersRoot" -ForegroundColor Cyan }
if ($hotRtxMcRoot) { Write-Host "Using hot-updated RTX Remix Minecraft patch cache: $hotRtxMcRoot" -ForegroundColor Cyan }

$capHelperPath = Find-FirstFile @((Join-Path $PSScriptRoot 'install-capabilities.ps1'), (Join-Path $Root 'install-capabilities.ps1'))
if (-not $capHelperPath) { Fail 'Incomplete package: install-capabilities.ps1 is missing next to Setup.ps1. Re-extract the full package.' }
. $capHelperPath
function Get-DlssnrPkgBases { return @(Get-DlssnrSearchRoots $Root $hotDlssnrRoot $release) }
function Find-DlssnrPkgFile([string]$rel) { return Resolve-DlssnrPkgFile $Root $rel $hotDlssnrRoot $release }
function Find-DlssnrPkgDir([string]$rel) { return Resolve-DlssnrPkgDir $Root $rel $hotDlssnrRoot $release }
function Get-CanonicalDlssnrModelDir {
    $pkgComp = Join-Path $Root 'components\dlssnr'
    $relComp = Join-Path $release 'components\dlssnr'
    if (Test-Path -LiteralPath $pkgComp -PathType Container) { return Join-Path $pkgComp 'dlssnr-amd' }
    if (Test-Path -LiteralPath $relComp -PathType Container) { return Join-Path $relComp 'dlssnr-amd' }
    return Join-Path $Root 'dlssnr-amd'
}
function Move-LegacyRootDlssnrModels {
    $compDir = Join-Path $Root 'components\dlssnr'
    $legacyDir = Join-Path $Root 'dlssnr-amd'
    if (-not (Test-Path -LiteralPath $compDir -PathType Container)) { return }
    if (-not (Test-Path -LiteralPath $legacyDir -PathType Container)) { return }
    try {
        $null = Assert-LmxxfUnlinkedPath $compDir
        $null = Assert-LmxxfUnlinkedPath $legacyDir
    } catch { return }
    $destDir = Join-Path $compDir 'dlssnr-amd'
    foreach ($name in @(
        'CC_SMALL_FP8.bin', 'CC_SILVER_AARDWOLD.bin',
        'CC_SMALL_FP8_OPTIMIZED.bin', 'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin',
        'CC_SMALL_FP8_OPTIMIZED_INT4.bin', 'CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin',
        'CC_SILVER_AARDWOLD_OPTIMIZED.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin',
        'CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin'
    )) {
        $src = Join-Path $legacyDir $name
        if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { continue }
        try {
            $si = Get-Item -LiteralPath $src -Force -ErrorAction Stop
            if ($si.Length -le 0 -or ($si.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
            $dst = Join-Path $destDir $name
            if (Test-Path -LiteralPath $dst) { continue }
            [void][IO.Directory]::CreateDirectory($destDir)
            try {
                [IO.File]::Move($src, $dst)
                Write-Host "Migrated legacy model dlssnr-amd\$name -> components\dlssnr\dlssnr-amd\$name" -ForegroundColor Green
            } catch [IO.IOException] {
                if (-not (Test-Path -LiteralPath $dst)) {
                    $tmp = "$dst.mig-" + [guid]::NewGuid().ToString('N').Substring(0, 8)
                    try {
                        Copy-Item -LiteralPath $src -Destination $tmp -ErrorAction Stop
                        [IO.File]::Move($tmp, $dst)
                        Remove-Item -LiteralPath $src -Force -ErrorAction SilentlyContinue
                        Write-Host "Migrated legacy model dlssnr-amd\$name -> components\dlssnr\dlssnr-amd\$name" -ForegroundColor Green
                    } finally {
                        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
                    }
                }
            }
        } catch { }
    }
}

# Neural Rendering is the official dlssnr-amd.asi, not the retired built-in
# MochizukiNrRuntime.dll. Installation checks names and layout only.
$mochiAsiCands = @()
if ($hotDlssnrRoot) {
    $mochiAsiCands += @((Join-Path $hotDlssnrRoot 'OptiScaler/plugins/dlssnr-amd.asi'), (Join-Path $hotDlssnrRoot 'optiscaler/asi/dlssnr-amd.asi'), (Join-Path $hotDlssnrRoot 'dlssnr-amd.asi'))
}
$mochiAsiCands += @(
    (Join-Path $release 'OptiScaler/plugins/dlssnr-amd.asi'),
    (Join-Path $Root 'OptiScaler/plugins/dlssnr-amd.asi'),
    (Join-Path $release 'components/dlssnr/optiscaler/asi/dlssnr-amd.asi'),
    (Join-Path $Root 'components/dlssnr/optiscaler/asi/dlssnr-amd.asi'),
    (Join-Path $release 'dlssnr-amd.asi'),
    (Join-Path $Root 'dlssnr-amd.asi')
)
$mochizukiAsi = Find-FirstFile $mochiAsiCands
$mochizukiAssetsRoot = $null
foreach ($candidate in @(Get-DlssnrPkgBases)) {
    if (-not $mochizukiAssetsRoot -and
        (Test-Path -LiteralPath (Join-Path $candidate 'dlssnr-amd/shaders') -PathType Container)) {
        $mochizukiAssetsRoot = $candidate
    }
}
$mochizukiAssets = if ($mochizukiAssetsRoot) { Join-Path $mochizukiAssetsRoot 'dlssnr-amd' } else { $null }
$mochizukiTools = Find-DlssnrPkgFile 'model-tools/dlssnr_extract_model.exe'
$mochizukiInt4Tool = Find-DlssnrPkgFile 'model-tools/dlssnr-int4-weights.exe'
$mochizukiProbe = $null
if ($mochizukiAssets) { $mochizukiProbe = Find-FirstFile @((Join-Path $mochizukiAssets 'nr_present_probe.exe')) }
if (-not $mochizukiProbe) { $mochizukiProbe = Find-DlssnrPkgFile 'optiscaler/asi/nr_present_probe.exe' }
if (-not $mochizukiProbe) { $mochizukiProbe = Find-DlssnrPkgFile 'nr_present_probe.exe' }
$canMochizuki = [bool]($mochizukiAsi -and $mochizukiAssets -and $mochizukiTools)
if ($canMochizuki) {
    foreach ($required in @('dlssnr-amd/shaders', 'dlssnr-amd/aco')) {
        if (-not (Find-DlssnrPkgDir $required)) {
            Fail "Incomplete Mochizuki ASI package: missing $required. Re-extract the complete update."
        }
    }
    if ($mochizukiAssets -and -not (Test-Path -LiteralPath (Join-Path $mochizukiAssets 'aco') -PathType Container)) {
        # The root probe above finds shaders; ACO must live in the same tree.
        Fail 'Incomplete Mochizuki ASI package: dlssnr-amd/aco missing beside the resource tree.'
    }
    if ($mochizukiAssets) {
        if (-not (Test-Path -LiteralPath (Join-Path $mochizukiAssets 'aco/rdna3/d3d12_outer.nra') -PathType Leaf)) {
            Fail 'Incomplete Mochizuki ASI package: missing dlssnr-amd/aco/rdna3/d3d12_outer.nra. Re-extract the complete update.'
        }
        $hasRdna4Outer = (Test-Path -LiteralPath (Join-Path $mochizukiAssets 'aco/rdna4/d3d12_outer.nra') -PathType Leaf) -or
            (Test-Path -LiteralPath (Join-Path $mochizukiAssets 'aco/d3d12_outer.nra') -PathType Leaf)
        if (-not $hasRdna4Outer) {
            Fail 'Incomplete Mochizuki ASI package: missing dlssnr-amd/aco/rdna4/d3d12_outer.nra (or legacy dlssnr-amd/aco/d3d12_outer.nra). Re-extract the complete update.'
        }
    }
}
$installMochizuki = $false
$selectedActiveBackend = 'mochizuki'
if (-not $isOptiMode) {
    if (-not $canMochizuki) { Fail 'Mochizuki ASI payload is missing from the package.' }
    $installMochizuki = $true
    $selectedActiveBackend = 'mochizuki'
} elseif ($hasBackendSelection) {
    $seenBackend = @{}
    foreach ($id in @($Backends)) { $seenBackend[$id] = $true }
    if ($seenBackend.ContainsKey('mochizuki') -and -not $canMochizuki) {
        Fail 'Mochizuki ASI payload is missing from the package.'
    }
    $installMochizuki = [bool]$seenBackend.ContainsKey('mochizuki')
    $selectedActiveBackend = if ($installMochizuki) { 'mochizuki' } else { 'none' }
} elseif ($Backend -ieq 'none') {
    $installMochizuki = $false
    $selectedActiveBackend = 'none'
} else {
    if (-not $canMochizuki) { Fail 'Mochizuki ASI payload is missing from the package.' }
    $installMochizuki = $true
    $selectedActiveBackend = 'mochizuki'
}

# Resolve the requested model layout before writing to the game or migrating package files.
if ($installMochizuki) {
    $isDlssnrSchema3 = Test-DlssnrSchema3 $Root $hotDlssnrRoot $release
    $effectiveDlssnrGpu = ''
    $useRdna3Layout = $false
    $isRdna4Schema3 = $false
    if ($isDlssnrSchema3) {
        $effectiveDlssnrGpu = if ($Gpu) { $Gpu } else { Get-DlssnrGameGpu $Root $hotDlssnrRoot $release }
        if (-not $effectiveDlssnrGpu) {
            if ($NonInteractive) {
                Fail 'Could not uniquely determine AMD GPU architecture for DLSSNR-AMD 0.1.2+. Pass -Gpu rdna4 or -Gpu rdna3.'
            }
            $gpuChoice = Ask-Choice 'Could not uniquely determine the AMD GPU architecture for this game. Choose the model layout:' @(
                'RDNA 4 (RX 9000 series)'
                'RDNA 3 / 3.5 (RX 7000 / 700M / 800M series)'
            )
            $effectiveDlssnrGpu = if ($gpuChoice -eq 2) { 'rdna3' } else { 'rdna4' }
        }
        $useRdna3Layout = ($effectiveDlssnrGpu -eq 'rdna3')
        $isRdna4Schema3 = -not $useRdna3Layout
        Write-Host "DLSSNR-AMD schema 3 GPU layout: $effectiveDlssnrGpu" -ForegroundColor Cyan
    }
}

$probe = Join-Path $game ('.write-probe-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    [IO.File]::WriteAllText($probe, 'ok')
    Remove-Item -LiteralPath $probe -Force
} catch {
    $writeErr = $_.Exception.Message
    $me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if ($me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $aclSummary = ''
        try {
            $acl = Get-Acl -LiteralPath $game -ErrorAction Stop
            $owner = if ($acl.Owner) { $acl.Owner } else { 'unknown' }
            $denyRules = @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' } | ForEach-Object { "$($_.IdentityReference):$($_.FileSystemRights)" } | Select-Object -Unique)
            $adminAllow = @($acl.Access | Where-Object { $_.AccessControlType -eq 'Allow' -and ($_.IdentityReference.Value -match '(?i)\\Administrators$|^Administrators$|^Everyone$') } | ForEach-Object { "$($_.IdentityReference):$($_.FileSystemRights)" } | Select-Object -Unique)
            $itemAttr = ''
            try { $itemAttr = [string](Get-Item -LiteralPath $game -Force -ErrorAction Stop).Attributes } catch { }
            $parts = @("owner=$owner")
            if ($itemAttr) { $parts += "attrs=$itemAttr" }
            if ($denyRules.Count -gt 0) { $parts += ('deny=' + (($denyRules | Select-Object -First 4) -join '; ')) }
            if ($adminAllow.Count -gt 0) { $parts += ('allow=' + (($adminAllow | Select-Object -First 3) -join '; ')) }
            else { $parts += 'adminAllow=none' }
            $aclSummary = ' [' + ($parts -join ', ') + ']'
        } catch { }
        Fail "ELEVATED_WRITE_DENIED: Already running as Administrator, yet writing to $game was still denied ($writeErr).$aclSummary Likely blocked by antivirus / Windows Defender Controlled Folder Access, an active game/launcher anti-cheat driver, or restrictive NTFS folder permissions (ACL)."
    }
    if ($NonInteractive) {
        Fail "ADMIN_REQUIRED: Cannot write to $game without administrator privileges."
    }
    Write-Host ''
    Write-Host 'Target folder requires administrator rights:' -ForegroundColor Yellow
    Write-Host "  $game"
    $allowElevate = $false
    while ($true) {
        $ans = (Read-Host 'Request administrator privileges (UAC) and continue? [Y/N]').Trim()
        if ($ans -match '^(?i)y(es)?$') { $allowElevate = $true; break }
        if ($ans -match '^(?i)n(o)?$') { $allowElevate = $false; break }
        Write-Host 'Please type Y or N.'
    }
    if (-not $allowElevate) {
        Write-Host 'Cancelled.'
        Pause-Exit 0
    }
    $elevArgs = "-NoProfile -ExecutionPolicy Bypass -STA -File `"$PSCommandPath`" -GameDir `"$game`" -Root `"$Root`" -InstallMode $InstallMode -Proxy $Proxy -RenoDX $RenoDX -Lumenite $Lumenite -OpenRrSpoof $OpenRrSpoof"
    if ($LumeniteZip) { $elevArgs += " -LumeniteZip `"$LumeniteZip`"" }
    if ($effectiveDlssnrGpu) { $elevArgs += " -Gpu $effectiveDlssnrGpu" }
    elseif ($Gpu) { $elevArgs += " -Gpu $Gpu" }
    if ($GameBitness -eq 32) { $elevArgs += ' -GameBitness 32' }
    if ($MochizukiModels) { $elevArgs += " -MochizukiModels $MochizukiModels" }
    if ($MochizukiActiveModel) { $elevArgs += " -MochizukiActiveModel $MochizukiActiveModel" }
    if ($UninstallExisting) { $elevArgs += ' -UninstallExisting' }
    if ($DecisionJson) { $elevArgs += " -DecisionJson `"$DecisionJson`"" }
    $p = Start-Process powershell -Verb RunAs -ArgumentList $elevArgs -PassThru -Wait
    exit $p.ExitCode
}

if ($installMochizuki) { Move-LegacyRootDlssnrModels }
$knownOriginalSha = '2b41c888cf4155b8958c665ba64018ab0bd25c85fc71a2b6db86d0d04d1f7fbd'
$knownSmallSha    = '7e966e2639dbec6596aa0bac3b8761137d2c40ca8cb4aca30df7ca10043c6e33'

function Test-MochizukiModelFile([string]$Path, [uint32]$Entries = 599) {
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $stream = $null
    try {
        $stream = [IO.File]::OpenRead($Path)
        $flen = $stream.Length
        if ($flen -le 16) { return $false }
        $header = New-Object byte[] 16
        if ($stream.Read($header, 0, 16) -ne 16) { return $false }
        $magic = [Text.Encoding]::ASCII.GetString($header, 0, 8)
        $count = [BitConverter]::ToUInt32($header, 8)
        $reserved = [BitConverter]::ToUInt32($header, 12)
        if ($magic -cne 'NRMODEL1' -or $count -ne $Entries -or $reserved -ne 0) { return $false }

        # Check known fast SHA
        $stream.Position = 0
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hashStr = ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
        } finally { $sha.Dispose() }

        if ($Entries -eq 599 -and $hashStr -eq $script:knownOriginalSha) { return $true }
        if ($Entries -eq 255 -and $hashStr -eq $script:knownSmallSha) { return $true }

        $stream.Dispose(); $stream = $null
        if ($flen -ge 65536 -and (Get-Command Ensure-NativeModelExtractor -ErrorAction SilentlyContinue)) {
            Ensure-NativeModelExtractor
            $fam = if ($Entries -eq 255) { 'small' } else { 'original' }
            if ([OptScaler.NativeModelExtractor]::VerifyMochizukiPack($Path, $fam)) { return $true }
        }

        # No Python fallback: the embedded native verifier above is the single
        # validation path for lmxxf model packs. Missing it means not verified.
        return $false
    } catch {
        return $false
    } finally {
        if ($stream) { $stream.Dispose() }
    }
}

function Test-MochizukiModelHeader([string]$Path, [uint32]$Entries = 599) {
    return Test-MochizukiModelFile $Path $Entries
}
$mochizukiModel = $null
$modelCandidates = @(
    (Join-Path $Root 'components/dlssnr/dlssnr-amd/CC_SILVER_AARDWOLD.bin'),
    (Join-Path $release 'components/dlssnr/dlssnr-amd/CC_SILVER_AARDWOLD.bin'),
    (Join-Path $Root 'dlssnr-amd/CC_SILVER_AARDWOLD.bin'),
    (Join-Path $Root 'CC_SILVER_AARDWOLD.bin'),
    (Join-Path $Root 'dlssnr-amd/dlssnr.bin'),
    (Join-Path $Root 'dlssnr.bin')
)
if ($mochizukiAssets) {
    $modelCandidates += (Join-Path $mochizukiAssets 'CC_SILVER_AARDWOLD.bin')
    $modelCandidates += (Join-Path $mochizukiAssets 'dlssnr.bin')
}
$modelCandidates += (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin')
$modelCandidates += (Join-Path $game 'dlssnr-amd/dlssnr.bin')
foreach ($ld in $dlssnrLocalDataDirs) {
    $modelCandidates += (Join-Path $ld 'CC_SILVER_AARDWOLD.bin')
    $modelCandidates += (Join-Path $ld 'dlssnr-amd/CC_SILVER_AARDWOLD.bin')
    $modelCandidates += (Join-Path $ld 'dlssnr.bin')
}
foreach ($candidate in $modelCandidates) {
    # Presence only: the ASI owns the model format.
    if ((Test-Path -LiteralPath $candidate -PathType Leaf) -and (Get-Item -LiteralPath $candidate).Length -gt 0) {
        $mochizukiModel = $candidate; break
    }
}

$mochizukiSmallModel = $null
$smallModelCandidates = @(
    (Join-Path $Root 'components/dlssnr/dlssnr-amd/CC_SMALL_FP8.bin'),
    (Join-Path $release 'components/dlssnr/dlssnr-amd/CC_SMALL_FP8.bin'),
    (Join-Path $Root 'dlssnr-amd/CC_SMALL_FP8.bin'),
    (Join-Path $Root 'CC_SMALL_FP8.bin'),
    (Join-Path $Root 'dlssnr-amd/dlssnr-small.bin'),
    (Join-Path $Root 'dlssnr-small.bin')
)
if ($mochizukiAssets) {
    $smallModelCandidates += (Join-Path $mochizukiAssets 'CC_SMALL_FP8.bin')
    $smallModelCandidates += (Join-Path $mochizukiAssets 'dlssnr-small.bin')
}
$smallModelCandidates += (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin')
$smallModelCandidates += (Join-Path $game 'dlssnr-amd/dlssnr-small.bin')
foreach ($ld in $dlssnrLocalDataDirs) {
    $smallModelCandidates += (Join-Path $ld 'CC_SMALL_FP8.bin')
    $smallModelCandidates += (Join-Path $ld 'dlssnr-amd/CC_SMALL_FP8.bin')
    $smallModelCandidates += (Join-Path $ld 'dlssnr-small.bin')
}
foreach ($candidate in $smallModelCandidates) {
    if ((Test-Path -LiteralPath $candidate -PathType Leaf) -and (Get-Item -LiteralPath $candidate).Length -gt 0) {
        $mochizukiSmallModel = $candidate; break
    }
}
$mochizukiNewNvSha = '2bc19bc09a7b89dd44f73e2ac0108fcc586e2154bdd0830f242f4f040e28789f'
$mochizukiNvSha = 'e16bcf15e16e13f527491cdf7845b2fe6521a738d8f7c9c721866a8496e1fc8e'
Write-Host ''
Write-Host ("Detected Mochizuki NR ASI: ASI/resources={0}; model={1}" -f $canMochizuki, $(if ($mochizukiModel -or $mochizukiSmallModel) { 'present' } else { 'not extracted yet' })) -ForegroundColor Cyan

if ($installMochizuki) {
    try {
        $null = @(Get-LmxxfUnlinkedFiles $mochizukiAssets)
        $null = Assert-LmxxfUnlinkedPath (Join-Path $game 'dlssnr-amd')
        if (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd')) {
            $null = @(Get-LmxxfUnlinkedFiles (Join-Path $game 'dlssnr-amd'))
        }
    } catch { Fail $_.Exception.Message }
}

if ($installMochizuki) {
    # Models are the 0.0.8.2 ASI's own files. The official extractor writes them;
    # existing files are accepted when present and non-empty. No hash or model
    # header whitelist: a newer official model must remain usable.
    $mochizukiNv = $nv
    $networksExplicit = $MochizukiNetworks -and @($MochizukiNetworks).Count -gt 0
    if ($networksExplicit) {
        $MochizukiNetworks = @($MochizukiNetworks | ForEach-Object { ([string]$_).Split(',') } |
            ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ } | Select-Object -Unique)
        $badNetworks = @($MochizukiNetworks | Where-Object { $_ -notin @('small', 'experimental', 'original', 'int4', 'optimized') })
        if ($badNetworks.Count -gt 0) {
            Fail ("Unknown Mochizuki network(s): " + ($badNetworks -join ', '))
        }
        # The install range is explicit; legacy MochizukiModels only drives old
        # two-base callers and is not used for base selection here.
        $MochizukiModels = 'all'
    }
    $modelsExplicit = $networksExplicit -or (-not [string]::IsNullOrWhiteSpace($MochizukiModels))

    if (-not $modelsExplicit) {
        if ($mochizukiModel -and $mochizukiSmallModel) {
            if ($NonInteractive) {
                # Never block an unattended update on a prompt: both are present.
                $MochizukiModels = 'both'
                Write-Host 'Both Mochizuki ASI models are already present; installing both.' -ForegroundColor Cyan
            } else {
                Write-Host ''
                Write-Host 'Select the Mochizuki network to install and start with:' -ForegroundColor Yellow
                Write-Host '  1. Both base models (recommended)'
                Write-Host '  2. CC_SMALL_FP8'
                Write-Host '  3. CC_SMALL_FP8_OPTIMIZED (made from CC_SMALL_FP8)'
                Write-Host '  4. CC_SILVER_AARDWOLD'
                Write-Host '  5. CC_SILVER_AARDWOLD_OPTIMIZED (made from CC_SILVER_AARDWOLD)'
                Write-Host '  0. Cancel'
                while ($true) {
                    $choice = Read-Host 'Enter choice [1/2/3/4/5/0]'
                    if ($null -ne $choice) { $choice = $choice.Trim() }
                    if ($choice -eq '1') { $MochizukiModels = 'both'; break }
                    if ($choice -eq '2') { $MochizukiModels = 'small'; break }
                    if ($choice -eq '3') { $MochizukiModels = 'experimental'; break }
                    if ($choice -eq '4') { $MochizukiModels = 'original'; break }
                    if ($choice -eq '5') { $MochizukiModels = 'int4'; break }
                    if ($choice -eq '0') { Write-Host 'Cancelled.'; Pause-Exit 0 }
                    Write-Host 'Invalid choice. Enter 1, 2, 3, 4, 5, or 0.' -ForegroundColor Yellow
                }
            }
        } elseif ($mochizukiModel) {
            $MochizukiModels = 'original'
            Write-Host 'Only the original ASI model is present; installing it. Provide nvngx_dlssnr.dll 310.9.16 to add the small model.'
        } elseif ($mochizukiSmallModel) {
            $MochizukiModels = 'small'
            Write-Host 'Only the small ASI model is present; installing it. Provide nvngx_dlssnr.dll 310.8.0 to add the original model.'
        } elseif ($mochizukiNv) {
            $MochizukiModels = 'both'
            Write-Host 'No ASI model is installed yet; extracting from nvngx_dlssnr.dll.' -ForegroundColor Cyan
        } else {
            Fail 'No Mochizuki ASI model found. Put nvngx_dlssnr.dll (310.9.16 or 310.8.0) beside Setup.bat and run Setup again.'
        }
    }

    # Experimental is built from the small network; Optimized / INT4 from the original.
    if ($networksExplicit) {
        $wantSmall = @($MochizukiNetworks | Where-Object { $_ -in @('small', 'experimental') }).Count -gt 0
        $wantOriginal = @($MochizukiNetworks | Where-Object { $_ -in @('original', 'int4', 'optimized') }).Count -gt 0
        $generateExperimental = $MochizukiNetworks -contains 'experimental'
        $generateInt4 = ($MochizukiNetworks -contains 'int4') -or ($MochizukiNetworks -contains 'optimized')
        if ($MochizukiActiveModel -and $MochizukiNetworks -notcontains $MochizukiActiveModel) {
            Fail "Conflict: -MochizukiActiveModel '$MochizukiActiveModel' is not in the selected install range."
        }
    } else {
        $wantSmall = $MochizukiModels -in @('both', 'all', 'small', 'experimental')
        $wantOriginal = $MochizukiModels -in @('both', 'all', 'original', 'int4', 'optimized')
        $generateExperimental = $MochizukiModels -in @('both', 'all', 'experimental')
        $generateInt4 = $MochizukiModels -in @('both', 'all', 'int4', 'optimized')
        if ($MochizukiActiveModel) {
            $activeNeedsSmall = $MochizukiActiveModel -in @('small', 'experimental')
            $activeNeedsOriginal = $MochizukiActiveModel -in @('original', 'int4', 'optimized')
            if ($activeNeedsSmall -and -not $wantSmall) {
                Fail "Conflict: -MochizukiActiveModel '$MochizukiActiveModel' needs the small network, which -MochizukiModels does not install."
            }
            if ($activeNeedsOriginal -and -not $wantOriginal) {
                Fail "Conflict: -MochizukiActiveModel '$MochizukiActiveModel' needs the original network, which -MochizukiModels does not install."
            }
        }
    }

    $needExtractOriginal = $wantOriginal -and -not $mochizukiModel
    $needExtractSmall    = $wantSmall -and -not $mochizukiSmallModel
    if ($needExtractOriginal -or $needExtractSmall) {
        if (-not $mochizukiNv) {
            Fail 'Model preparation failed: put nvngx_dlssnr.dll 310.9.16 or 310.8.0 beside Setup.bat (or pass -Dll). The existing installation was preserved.'
        }
        if (-not $mochizukiTools) {
            Fail 'Model preparation failed: model-tools/dlssnr_extract_model.exe is missing from this package. Re-extract the complete update.'
        }
        $modelOutput = Join-Path ([IO.Path]::GetTempPath()) ('dlssnr-amd-model-' + [guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($modelOutput)
        $mochizukiModelStage = $modelOutput
        Write-Host 'Extracting Mochizuki ASI models from nvngx_dlssnr.dll...' -ForegroundColor Cyan
        & $mochizukiTools $mochizukiNv $modelOutput
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            Fail "Model preparation failed (extractor exit code $code). The existing installation was preserved."
        }
        $extractedOriginal = Join-Path $modelOutput 'CC_SILVER_AARDWOLD.bin'
        $extractedSmall = Join-Path $modelOutput 'CC_SMALL_FP8.bin'
        $gotOriginal = (Test-Path -LiteralPath $extractedOriginal -PathType Leaf) -and
            (Get-Item -LiteralPath $extractedOriginal).Length -gt 0
        $gotSmall = (Test-Path -LiteralPath $extractedSmall -PathType Leaf) -and
            (Get-Item -LiteralPath $extractedSmall).Length -gt 0
        if ($needExtractSmall -and -not $gotSmall -and -not $modelsExplicit -and $gotOriginal) {
            # 310.8.0 provides only the original network. An implicit "both" follows
            # what the official tool actually produced instead of failing.
            Write-Host 'Note: this DLL has no small model; installing the original model only.' -ForegroundColor Yellow
            $MochizukiModels = 'original'
            $wantSmall = $false
            $generateExperimental = $false
            $needExtractSmall = $false
        }
        if ($needExtractOriginal) {
            if (-not $gotOriginal) {
                Fail 'Model preparation failed: the extractor did not produce CC_SILVER_AARDWOLD.bin. The existing installation was preserved.'
            }
            $mochizukiModel = $extractedOriginal
        }
        if ($needExtractSmall) {
            if (-not $gotSmall) {
                Fail 'Model preparation failed: this DLL has no small model (CC_SMALL_FP8.bin); use the 310.9.16 DLL for both models, or install the original model only.'
            }
            $mochizukiSmallModel = $extractedSmall
        }
        # Keep the models in the package for later installs when that folder is writable.
        # Always persist into the package folder (never the ephemeral hot-update cache).
        $modelCacheDir = Get-CanonicalDlssnrModelDir
        try { [void][IO.Directory]::CreateDirectory($modelCacheDir) } catch { }
        # A failed cache copy must not delete the staged file the install still needs.
        foreach ($pair in @(@($extractedOriginal, 'CC_SILVER_AARDWOLD.bin'), @($extractedSmall, 'CC_SMALL_FP8.bin'))) {
            if (-not (Test-Path -LiteralPath $pair[0] -PathType Leaf)) { continue }
            $target = Join-Path $modelCacheDir $pair[1]
            try {
                Copy-Item -LiteralPath $pair[0] -Destination $target -Force -ErrorAction Stop
                if ($pair[1] -eq 'CC_SILVER_AARDWOLD.bin') { $mochizukiModel = $target } else { $mochizukiSmallModel = $target }
            } catch {
                Write-Host "Note: could not keep $($pair[1]) in the package folder; saving to %LOCALAPPDATA%\DLSSNR-AMD\models\ if writable." -ForegroundColor Yellow
                try {
                    $localApp = [Environment]::GetFolderPath('LocalApplicationData')
                    if ($localApp) {
                        $localModelDir = Join-Path $localApp 'DLSSNR-AMD\models'
                        [void][IO.Directory]::CreateDirectory($localModelDir)
                        $localTarget = Join-Path $localModelDir $pair[1]
                        Copy-Item -LiteralPath $pair[0] -Destination $localTarget -Force -ErrorAction Stop
                        if ($pair[1] -eq 'CC_SILVER_AARDWOLD.bin') { $mochizukiModel = $localTarget } else { $mochizukiSmallModel = $localTarget }
                    }
                } catch { }
            }
        }
    }

    if ($wantOriginal -and -not $mochizukiModel) {
        Fail 'The original ASI model is unavailable. Provide nvngx_dlssnr.dll 310.8.0 or 310.9.16 and run Setup again.'
    }
    if ($wantSmall -and -not $mochizukiSmallModel) {
        Fail 'The small ASI model is unavailable. Provide nvngx_dlssnr.dll 310.9.16 and run Setup again.'
    }
    if ($MochizukiActiveModel -in @('small', 'experimental') -and -not $mochizukiSmallModel) {
        Fail 'Conflict: the selected ASI network needs the small model, which this source does not provide.'
    }
    if ($MochizukiActiveModel -in @('original', 'int4', 'optimized') -and -not $mochizukiModel) {
        Fail 'Conflict: the selected ASI network needs the original model, which this source does not provide.'
    }
}
if ($installMochizuki) {
    $selectedModelNames = @()
    if ($wantOriginal) { $selectedModelNames += 'CC_SILVER_AARDWOLD.bin' }
    if ($wantSmall) { $selectedModelNames += 'CC_SMALL_FP8.bin' }
    foreach ($modelName in $selectedModelNames) {
        $modelTarget = Join-Path $game (Join-Path 'dlssnr-amd' $modelName)
        if (Test-FileLocked $modelTarget) {
            Fail "Model destination is locked: $modelTarget. Close the game completely before running Setup again."
        }
    }
}
function Test-ExcludedDlssdFolder([string]$name) {
    if ([string]::IsNullOrEmpty($name)) { return $true }
    if ($name -imatch 'backup') { return $true }
    return ($name.ToLowerInvariant() -in @('otterrr', 'openrr-amd', 'opennr-rr', 'opensr-amd', 'dlssnr-amd'))
}

function Test-ClimbableGameSubdir([string]$name) {
    if ([string]::IsNullOrEmpty($name)) { return $false }
    return ($name.ToLowerInvariant() -in @(
        'win64', 'wingdk', 'win32', 'binaries', 'bin', 'x64',
        'x64_dx12', 'x64_dx11', 'x86_64', 'retail', 'shipping',
        'release', 'game', 'pc'
    ))
}

function Test-AllowedDlssdSubdir([string]$name) {
    if (Test-ExcludedDlssdFolder $name) { return $false }
    $low = $name.ToLowerInvariant()
    if ($low -in @(
        'runtime', 'marketplace', 'thirdparty', 'vendor',
        'binaries', 'bin', 'win64', 'wingdk', 'x64', 'x64_dx12',
        'x86_64', 'plugins', 'sl', '.trex', 'core'
    )) { return $true }
    foreach ($kw in @('nvidia', 'streamline', 'dlss', 'ngx', 'rtx', 'remix', 'interposer')) {
        if ($low.Contains($kw)) { return $true }
    }
    return $false
}

function Test-DirectUePluginDlssd([string]$pluginRoot) {
    if ([string]::IsNullOrEmpty($pluginRoot) -or (-not [IO.Directory]::Exists($pluginRoot))) { return $false }
    $prefixes = @(
        'Runtime\Nvidia\Streamline',
        'Runtime\Nvidia\StreamlineCore',
        'Runtime\Nvidia\StreamlineDLSSG',
        'Runtime\Nvidia\DLSS',
        'Marketplace\Streamline',
        'Marketplace\StreamlineCore',
        'Marketplace\DLSS',
        'Nvidia\Streamline',
        'Nvidia\DLSS',
        'Streamline',
        'DLSS'
    )
    foreach ($prefix in $prefixes) {
        $pBase = Join-Path $pluginRoot $prefix
        foreach ($plat in @('Win64', 'WinGDK')) {
            $cand = Join-Path (Join-Path (Join-Path $pBase 'Binaries') 'ThirdParty') (Join-Path $plat 'nvngx_dlssd.dll')
            if ([IO.File]::Exists($cand)) { return $true }
        }
    }
    return $false
}

function Test-GameHasNativeDlssd([string]$gameDir) {
    if ([string]::IsNullOrEmpty($gameDir) -or (-not (Test-Path -LiteralPath $gameDir -PathType Container))) { return $false }
    try {
        # Tier 1: O(1) fixed-location probes (zero directory enumeration).
        if ([IO.File]::Exists((Join-Path $gameDir 'nvngx_dlssd.dll'))) { return $true }
        foreach ($sub in @('.trex', 'Streamline', 'dlss', 'nvngx', 'ThirdParty', 'bin', 'x64', 'Win64')) {
            if ([IO.File]::Exists((Join-Path (Join-Path $gameDir $sub) 'nvngx_dlssd.dll'))) { return $true }
        }

        $climbed = New-Object 'System.Collections.Generic.List[string]'
        $current = $gameDir
        $sawBinaries = $false
        for ($up = 0; $up -lt 4 -and (-not [string]::IsNullOrEmpty($current)); $up++) {
            $leaf = [IO.Path]::GetFileName($current.TrimEnd('\', '/'))
            if ($leaf -ieq 'Binaries') { $sawBinaries = $true }
            if (-not (Test-ClimbableGameSubdir $leaf)) { break }
            $parent = [IO.Path]::GetDirectoryName($current.TrimEnd('\', '/'))
            if ([string]::IsNullOrEmpty($parent) -or ($parent -ieq $current)) { break }
            $climbed.Add($parent)
            $current = $parent
        }
        $gameRoot = $current
        $ueRoot = $null
        if ($sawBinaries) {
            $p = [IO.Path]::GetDirectoryName($gameRoot.TrimEnd('\', '/'))
            if ((-not [string]::IsNullOrEmpty($p)) -and ($p -ine $gameRoot) -and [IO.Directory]::Exists($p)) {
                $ueRoot = $p
            }
        }

        foreach ($cDir in $climbed) {
            if ([IO.File]::Exists((Join-Path $cDir 'nvngx_dlssd.dll'))) { return $true }
        }
        if ($ueRoot -and [IO.File]::Exists((Join-Path $ueRoot 'nvngx_dlssd.dll'))) { return $true }
        foreach ($rel in @('Streamline', 'bin', 'bin\x64', 'bin\.trex', 'Plugins\x86_64')) {
            if ([IO.File]::Exists((Join-Path (Join-Path $gameRoot $rel) 'nvngx_dlssd.dll'))) { return $true }
        }

        $uePluginRoots = New-Object 'System.Collections.Generic.List[string]'
        $uePluginRoots.Add((Join-Path $gameRoot 'Plugins'))
        $uePluginRoots.Add((Join-Path (Join-Path $gameRoot 'Engine') 'Plugins'))
        if ($ueRoot) { $uePluginRoots.Add((Join-Path (Join-Path $ueRoot 'Engine') 'Plugins')) }
        foreach ($pr in $uePluginRoots) {
            if (Test-DirectUePluginDlssd $pr) { return $true }
        }

        try {
            if ([IO.Directory]::Exists($gameRoot)) {
                foreach ($dataDir in [IO.Directory]::GetDirectories($gameRoot, '*_Data')) {
                    if ([IO.File]::Exists((Join-Path (Join-Path (Join-Path $dataDir 'Plugins') 'x86_64') 'nvngx_dlssd.dll'))) { return $true }
                    if ([IO.File]::Exists((Join-Path (Join-Path $dataDir 'Plugins') 'nvngx_dlssd.dll'))) { return $true }
                }
            }
        } catch { }

        # Tier 2: shallow depth-1 check under gameDir + whitelist-pruned BFS (visited dedup, max 64 dirs).
        try {
            foreach ($sub in [IO.Directory]::GetDirectories($gameDir)) {
                $leaf = [IO.Path]::GetFileName($sub.TrimEnd('\', '/'))
                if (Test-ExcludedDlssdFolder $leaf) { continue }
                if ([IO.File]::Exists((Join-Path $sub 'nvngx_dlssd.dll'))) { return $true }
            }
        } catch { }

        $seeds = New-Object 'System.Collections.Generic.List[string]'
        foreach ($base in @($gameDir, $gameRoot)) {
            foreach ($rel in @('Plugins', 'Streamline', 'ThirdParty', '.trex', 'bin')) {
                $seeds.Add((Join-Path $base $rel))
            }
        }
        $seeds.Add((Join-Path (Join-Path $gameRoot 'Engine') 'Plugins'))
        if ($ueRoot) { $seeds.Add((Join-Path (Join-Path $ueRoot 'Engine') 'Plugins')) }

        $queue = New-Object 'System.Collections.Generic.Queue[object]'
        $visited = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        foreach ($seed in $seeds) {
            if ([IO.Directory]::Exists($seed)) {
                $queue.Enqueue(@($seed, 0))
            }
        }

        $maxDirs = 64
        $maxDepth = 7
        $visitedCount = 0
        while (($queue.Count -gt 0) -and ($visitedCount -lt $maxDirs)) {
            $item = $queue.Dequeue()
            $dir = [string]$item[0]
            $depth = [int]$item[1]
            $norm = [IO.Path]::GetFullPath($dir).TrimEnd('\', '/')
            if (-not $visited.Add($norm)) { continue }
            $visitedCount++
            if ([IO.File]::Exists((Join-Path $norm 'nvngx_dlssd.dll'))) { return $true }
            if ($depth -ge $maxDepth) { continue }
            $children = $null
            try { $children = [IO.Directory]::GetDirectories($norm) } catch { continue }
            foreach ($child in $children) {
                $cLeaf = [IO.Path]::GetFileName($child.TrimEnd('\', '/'))
                if (Test-AllowedDlssdSubdir $cLeaf) {
                    $queue.Enqueue(@($child, ($depth + 1)))
                }
            }
        }
    } catch { }
    return $false
}

$wantOpenRr = $isOptiMode -and ((-not $launcherDecisions) -or (-not $launcherDecisions.PSObject.Properties['openRr']) -or ([string]$launcherDecisions.openRr -ne 'skip'))
$wantOpenSr = $isOptiMode -and (-not $isRtxRemixMc) -and $launcherDecisions -and $launcherDecisions.PSObject.Properties['openSr'] -and ([string]$launcherDecisions.openSr -eq 'install')
$wantCameraFilters = $isOptiMode -and (-not $isRtxRemixMc) -and $launcherDecisions -and $launcherDecisions.PSObject.Properties['cameraFilters'] -and ([string]$launcherDecisions.cameraFilters -eq 'install')
$wantAmdSpoofing = $isOptiMode -and (-not $isRtxRemixMc) -and $launcherDecisions -and $launcherDecisions.PSObject.Properties['amdSpoofing'] -and ([string]$launcherDecisions.amdSpoofing -eq 'install')
$openRrExplicit = $isOptiMode -and $launcherDecisions -and $launcherDecisions.PSObject.Properties['openRr'] -and ([string]$launcherDecisions.openRr -eq 'install')
if ($wantOpenRr -and (-not $launcherDecisions) -and (-not (Test-GameHasNativeDlssd $game))) {
    $wantOpenRr = $false
    Write-Host 'Skipping OpenRR ASI plugin (no native nvngx_dlssd.dll found in game folder; game may not support DLSS Ray Reconstruction).' -ForegroundColor Cyan
}
function Test-SupportedOpenRrDlssdVersion([string]$Path) {
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $v = (Get-Item -LiteralPath $Path).VersionInfo
        if (-not $v) { return $false }
        if ($v.FileMajorPart -ne 310 -or $v.FileMinorPart -ne 9) { return $false }
        if ($v.FileBuildPart -ne 1 -and $v.FileBuildPart -ne 16) { return $false }
        if ($v.ProductName -and ($v.ProductName -notmatch 'Ray Reconstruction')) { return $false }
        return $true
    } catch { return $false }
}
$userDlssd = $null
if ($wantOpenRr) {
    foreach ($cand in @(
        (Join-Path $Root 'nvngx_dlssd.dll'),
        (Join-Path $release 'nvngx_dlssd.dll'),
        (Join-Path $Root 'OtterRR\nvngx_dlssd.dll'),
        (Join-Path $Root 'openrr-amd\nvngx_dlssd.dll'),
        (Join-Path $Root 'opennr-rr\nvngx_dlssd.dll'),
        (Join-Path $game 'OtterRR\nvngx_dlssd.dll'),
        (Join-Path $game 'openrr-amd\nvngx_dlssd.dll'),
        (Join-Path $game 'opennr-rr\nvngx_dlssd.dll'),
        (Join-Path $game 'nvngx_dlssd.dll')
    )) {
        if (Test-SupportedOpenRrDlssdVersion $cand) {
            $userDlssd = $cand
            break
        }
    }
    if (-not $userDlssd) {
        if ($openRrExplicit) {
            Fail 'OtterRR model preparation failed: put nvngx_dlssd.dll (310.9.1.0 or 310.9.16.0) beside Setup.bat (or import it in the Launcher), or uncheck OtterRR.'
        } elseif ($Backend -ieq 'none' -or (-not $installMochizuki)) {
            $wantOpenRr = $false
            Write-Host 'Skipping OtterRR ASI plugin (nvngx_dlssd.dll 310.9.1.0 / 310.9.16.0 is not present).' -ForegroundColor Cyan
        } else {
            $wantOpenRr = $false
            Write-Host 'Skipping OtterRR ASI plugin (nvngx_dlssd.dll 310.9.1.0 / 310.9.16.0 is not present; put nvngx_dlssd.dll beside Setup.bat to enable OtterRR).' -ForegroundColor Cyan
        }
    }
}
$openRrShadersSrc = $null
$openRrShadersGfx11Src = $null
$openRrAssetsSrc = $null
$openRrLayoutV2 = $false
if ($wantOpenRr) {
    $rrAssetCands = @()
    if ($hotOpenRrRoot) {
        $rrAssetCands += @(
            @{ Path = (Join-Path $hotOpenRrRoot 'OtterRR'); V2 = $true },
            @{ Path = (Join-Path $hotOpenRrRoot 'openrr-amd'); V2 = $false }
        )
    }
    $rrAssetCands += @(
        @{ Path = (Join-Path $release 'OtterRR'); V2 = $true },
        @{ Path = (Join-Path $Root 'OtterRR'); V2 = $true },
        @{ Path = (Join-Path $release 'openrr-amd'); V2 = $false },
        @{ Path = (Join-Path $Root 'openrr-amd'); V2 = $false }
    )
    foreach ($cand in $rrAssetCands) {
        if (Test-Path -LiteralPath (Join-Path $cand.Path 'shaders') -PathType Container) {
            $openRrAssetsSrc = $cand.Path
            $openRrLayoutV2 = [bool]$cand.V2
            break
        }
    }
    if ($openRrAssetsSrc) {
        $rrDirLabel = if ($openRrLayoutV2) { 'OtterRR' } else { 'openrr-amd' }
        foreach ($reqRr in @(
            'aco\gfx1201\openrr-d3d12-v1\manifest.msgpack',
            'aco\gfx1200\openrr-d3d12-v1\manifest.msgpack'
        )) {
            if (-not (Test-Path -LiteralPath (Join-Path $openRrAssetsSrc $reqRr) -PathType Leaf)) {
                Fail "Incomplete OtterRR ASI package: missing $rrDirLabel\$reqRr. Re-extract the complete update."
            }
        }
        $openRrShadersSrc = Join-Path $openRrAssetsSrc 'shaders'
        $gfx11Cand = Join-Path $openRrAssetsSrc 'shaders-gfx11'
        if (Test-Path -LiteralPath $gfx11Cand -PathType Container) { $openRrShadersGfx11Src = $gfx11Cand }
    } else {
        $openRrShadersSrc = @(
            (Join-Path $release 'OtterRR\shaders'), (Join-Path $Root 'OtterRR\shaders'),
            (Join-Path $release 'openrr-amd\shaders'), (Join-Path $Root 'openrr-amd\shaders'),
            (Join-Path $release 'opennr-rr\shaders'), (Join-Path $Root 'opennr-rr\shaders')
        ) | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        $openRrShadersGfx11Src = @(
            (Join-Path $release 'OtterRR\shaders-gfx11'), (Join-Path $Root 'OtterRR\shaders-gfx11'),
            (Join-Path $release 'openrr-amd\shaders-gfx11'), (Join-Path $Root 'openrr-amd\shaders-gfx11'),
            (Join-Path $release 'opennr-rr\shaders-gfx11'), (Join-Path $Root 'opennr-rr\shaders-gfx11')
        ) | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if ($openRrShadersSrc -and $openRrShadersSrc -match '(?i)[\\/]OtterRR[\\/]shaders$') {
            $openRrLayoutV2 = $true
        }
    }
}
# ---- LumeniteFX Kernel (ReShade routes only; fetched and verified before any changes) ----------
$LumeniteCommit = 'f80e98d716ad72e12af6f7baa727bcfeb4be5094'
function Strip-Comments([string]$text) {
    $text = [regex]::Replace($text, '/\*.*?\*/', ' ', [System.Text.RegularExpressions.RegexOptions]::Singleline)
    return [regex]::Replace($text, '//[^\n]*', '')
}
function Normal-Text([string]$text) { return [regex]::Replace($text, '\s+', '') }
function Get-ZipComment([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    for ($i = $bytes.Length - 22; $i -ge [Math]::Max(0, $bytes.Length - 65557); $i--) {
        if ($bytes[$i] -eq 0x50 -and $bytes[$i + 1] -eq 0x4B -and $bytes[$i + 2] -eq 0x05 -and $bytes[$i + 3] -eq 0x06) {
            $n = [BitConverter]::ToUInt16($bytes, $i + 20)
            if ($i + 22 + $n -le $bytes.Length) { return [System.Text.Encoding]::ASCII.GetString($bytes, $i + 22, $n).Trim() }
        }
    }
    return ''
}
function Read-Lumenite([string]$zipPath, [string]$feedPath) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    try { $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath) }
    catch { throw "$zipPath is not a zip that can be opened: $($_.Exception.Message)" }
    $found = @{}
    foreach ($e in $zip.Entries) {
        if ($e.FullName.EndsWith('/') -or $e.FullName.EndsWith('\')) { continue }
        $name = $e.FullName.Replace('\', '/')
        $m = [regex]::Match($name, '(?:^|/)((?:Shaders|Textures)/.+|LICENSE\.md|NOTICE)$')
        if ($m.Success -and -not $name.Substring(0, $m.Groups[1].Index).TrimEnd('/').Contains('/') -and
            -not $found.ContainsKey($m.Groups[1].Value)) { $found[$m.Groups[1].Value] = $e }
    }
    $read = { param($entry) $s = New-Object System.IO.StreamReader($entry.Open(), [System.Text.Encoding]::UTF8); try { $s.ReadToEnd() } finally { $s.Close() } }
    try {
        if (-not $found.ContainsKey('Shaders/lumenite_Kernel.fx')) { throw 'the zip has no Shaders/lumenite_Kernel.fx (not a LumeniteFX zip?)' }
        $kernel = Strip-Comments (& $read $found['Shaders/lumenite_Kernel.fx'])
        if ($kernel -cnotmatch '\btechnique\s+Lumenite_Kernel\b') {
            throw 'lumenite_Kernel.fx has no technique Lumenite_Kernel (this LumeniteFX version does not work with this package)'
        }
        foreach ($inc in [regex]::Matches($kernel, '#\s*include\s+"([^"]+)"')) {
            $name = $inc.Groups[1].Value.TrimStart('.', '/')
            if ('ReShade.fxh', 'ReShadeUI.fxh' -contains $name) { continue }
            if (-not $found.ContainsKey("Shaders/$name")) { throw "$name, included by lumenite_Kernel.fx, is not in the zip" }
        }
        $feed = [System.IO.File]::ReadAllText($feedPath)
        $part = [regex]::Match($feed, '#elif\s+DLSS5_MV_PROVIDER\s*==\s*3\b(.*?)#elif', [System.Text.RegularExpressions.RegexOptions]::Singleline)
        if (-not $part.Success) { throw "$feedPath has no DLSS5_MV_PROVIDER == 3 part" }
        $wanted = @([regex]::Matches((Strip-Comments $part.Groups[1].Value), 'texture2D\s+\w+\s*\{[^}]*\}\s*;') | ForEach-Object { $_.Value })
        if ($wanted.Count -eq 0 -or -not $part.Groups[1].Value.Contains('namespace Kernel')) { throw "the LumeniteFX part of $feedPath is not as expected" }
        if ($kernel -cnotmatch '\bnamespace\s+Kernel\b') {
            throw 'lumenite_Kernel.fx has no namespace Kernel (this LumeniteFX version does not work with this package)'
        }
        $flat = Normal-Text $kernel
        foreach ($decl in $wanted) {
            if (-not $flat.Contains((Normal-Text $decl))) {
                throw "$(($decl -split '\s+')[1]) in lumenite_Kernel.fx differs from what DLSS5_Feed.fx reads (this LumeniteFX version does not work with this package)"
            }
        }
    } catch { $zip.Dispose(); throw }
    return @{ zip = $zip; found = $found }
}
function Install-Lumenite($lum, [string]$dest) {
    $picked = @{ 'Shaders/lumenite_Kernel.fx' = 'Shaders\lumenite_Kernel.fx' }
    foreach ($name in $lum.found.Keys) {
        $parts = $name.Split('/')
        if ($name.StartsWith('Shaders/include/') -and $name.EndsWith('.fxh') -and $parts.Count -eq 3) { $picked[$name] = "Shaders\include\$($parts[2])" }
        elseif ($name.StartsWith('Textures/') -and $parts.Count -eq 2) { $picked[$name] = "Textures\$($parts[1])" }
    }
    if ($lum.found.ContainsKey('LICENSE.md')) { $picked['LICENSE.md'] = 'Shaders\LumeniteFX-LICENSE.md' }
    if ($lum.found.ContainsKey('NOTICE')) { $picked['NOTICE'] = 'Shaders\LumeniteFX-NOTICE.txt' }
    try {
        foreach ($name in $picked.Keys) {
            $out = Join-Path $dest $picked[$name]
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out) | Out-Null
            $in = $lum.found[$name].Open()
            try { $f = [System.IO.File]::Create($out); try { $in.CopyTo($f) } finally { $f.Close() } } finally { $in.Close() }
        }
    } finally { $lum.zip.Dispose() }
    return $picked.Count
}

$lumeniteFx = $null
if ($InstallMode -like 'reshade-feeder*' -and $Lumenite -eq 'on') {
    $feedFx = Find-DlssnrPkgFile 'reshade\reshade-shaders\Shaders\DLSS5_Feed.fx'
    if (-not $feedFx) { Fail 'Missing reshade\reshade-shaders\Shaders\DLSS5_Feed.fx in package.' }
    if ($LumeniteZip) {
        if (-not (Test-Path -LiteralPath $LumeniteZip -PathType Leaf)) { Fail "LumeniteFX zip not found: $LumeniteZip" }
        $lumeniteSrc = (Resolve-Path -LiteralPath $LumeniteZip).Path
    } else {
        $lumeniteSrc = Join-Path $Root "lumenite\LumeniteFX-$LumeniteCommit.zip"
        $localLumSrc = $null
        try {
            $localApp = [Environment]::GetFolderPath('LocalApplicationData')
            if ($localApp) { $localLumSrc = Join-Path $localApp "DLSSNR-AMD\lumenite\LumeniteFX-$LumeniteCommit.zip" }
        } catch { }
        if (-not (Test-Path -LiteralPath $lumeniteSrc -PathType Leaf) -and $localLumSrc -and (Test-Path -LiteralPath $localLumSrc -PathType Leaf)) {
            $lumeniteSrc = $localLumSrc
        }
        if (-not (Test-Path -LiteralPath $lumeniteSrc -PathType Leaf)) {
            $url = "https://github.com/umar-afzaal/LumeniteFX/archive/$LumeniteCommit.zip"
            Write-Host "Downloading LumeniteFX from GitHub ($url)..." -ForegroundColor Cyan
            $part = "$lumeniteSrc.part"
            try {
                try {
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $lumeniteSrc) | Out-Null
                    $probeLum = Join-Path (Split-Path -Parent $lumeniteSrc) ('.lum-' + [guid]::NewGuid().ToString('N'))
                    [IO.File]::WriteAllText($probeLum, ''); Remove-Item -LiteralPath $probeLum -Force -ErrorAction SilentlyContinue
                } catch {
                    if ($localLumSrc) {
                        $lumeniteSrc = $localLumSrc
                        $part = "$lumeniteSrc.part"
                        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $lumeniteSrc) | Out-Null
                    } else { throw }
                }
                [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
                Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $part
                Move-Item -LiteralPath $part -Destination $lumeniteSrc -Force
            } catch {
                Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue
                Fail ("LumeniteFX download failed ($($_.Exception.Message)). Download from https://github.com/umar-afzaal/LumeniteFX and pass it via LumeniteFX local ZIP picker.")
            }
        }
    }
    try { $lumeniteFx = Read-Lumenite $lumeniteSrc $feedFx }
    catch { Fail ("LumeniteFX validation failed: $($_.Exception.Message)") }
}

$gameIni = Join-Path $game 'OptiScaler.ini'
$anyExistingIni = (Test-Path -LiteralPath $gameIni -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'OtterRR.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'openrr-amd.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'CameraFilters.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'ReShade.ini') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $game 'ReShadePreset.ini') -PathType Leaf)
$overwriteIni = $false
if ($modeSwitching) {
    $overwriteIni = $true
} elseif ($lmxxfIniAction) {
    $overwriteIni = ($lmxxfIniAction -eq 'overwrite')
} elseif ($launcherDecisions -and $launcherDecisions.existingIni) {
    if ($launcherDecisions.existingIni -eq 'overwrite') { $overwriteIni = $true }
    elseif ($launcherDecisions.existingIni -eq 'keep') { $overwriteIni = $false }
    else { Fail 'DecisionJson existingIni must be overwrite or keep.' }
} elseif ($anyExistingIni) {
    # Recommended on a large version jump. -NonInteractive takes that option.
    if ($NonInteractive) {
        $overwriteIni = $true
    } else {
        $iniChoice = Ask-Choice 'Configuration files (.ini) already exist in the game folder.' @(
            'Overwrite existing .ini files (Recommended: major version update!)'
            'Keep the existing .ini files'
        )
        $overwriteIni = ($iniChoice -eq 1)
    }
}

$preservedGameModels = @{}
$preservedUserInis = @{}
if ($uninstallFirst) {
    try {
        foreach ($binName in @('CC_SILVER_AARDWOLD.bin', 'CC_SMALL_FP8.bin', 'CC_SMALL_FP8_OPTIMIZED.bin', 'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'CC_SMALL_FP8_OPTIMIZED_INT4.bin', 'CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin')) {
            $existingBin = Join-Path $game (Join-Path 'dlssnr-amd' $binName)
            if ((Test-Path -LiteralPath $existingBin -PathType Leaf) -and (Get-Item -LiteralPath $existingBin).Length -gt 0) {
                $preservedGameModels[$binName] = Save-ReinstallSource $existingBin
            }
        }
        if (-not $overwriteIni -and -not $modeSwitching) {
            foreach ($iniName in @('dlssnr-amd.ini', 'OptiScaler.ini', 'OtterRR.ini', 'openrr-amd.ini', 'CameraFilters.ini', 'ReShade.ini', 'ReShadePreset.ini')) {
                $existingIniFile = Join-Path $game $iniName
                if (Test-Path -LiteralPath $existingIniFile -PathType Leaf) {
                    $preservedUserInis[$iniName] = Save-ReinstallSource $existingIniFile
                }
            }
        }
        $optiDllCand = Join-Path $release 'OptiScaler.dll'
        if (Test-Path -LiteralPath $optiDllCand -PathType Leaf) {
            $optiSource = Save-ReinstallSource $optiDllCand
            $release = [IO.Path]::GetDirectoryName($optiSource)
        }
        foreach ($name in @('OptiScaler.ini', 'OptiScaler', 'rtx-remix-mc', 'components\dlssnr', 'dlssnr-amd-optiscaler-renodx.ini', 'dlssnr-amd-optiscaler.ini', 'dlssnr-amd-standalone.ini', 'dlssnr-amd-addon.ini', 'OtterRR.ini', 'openrr-amd.ini', 'standalone', 'reshade', 'dxvk', 'vulkan', 'Licenses')) {
            $path = Join-Path $release $name
            if (Test-Path -LiteralPath $path) { $null = Save-ReinstallSource $path }
            if ($Root -ne $release) {
                $rPath = Join-Path $Root $name
                if (Test-Path -LiteralPath $rPath) { $null = Save-ReinstallSource $rPath }
            }
        }
        if ($openRrAssetsSrc) {
            $openRrAssetsSrc = Save-ReinstallSource $openRrAssetsSrc
            $openRrShadersSrc = Join-Path $openRrAssetsSrc 'shaders'
            $gfx11Saved = Join-Path $openRrAssetsSrc 'shaders-gfx11'
            $openRrShadersGfx11Src = if (Test-Path -LiteralPath $gfx11Saved -PathType Container) { $gfx11Saved } else { $null }
        } else {
            $openRrShadersSrc = Save-ReinstallSource $openRrShadersSrc
            $openRrShadersGfx11Src = Save-ReinstallSource $openRrShadersGfx11Src
        }
        if ($installMochizuki) {
            if ($wantOriginal) { $mochizukiModel = Save-ReinstallSource $mochizukiModel }
            if ($wantSmall) { $mochizukiSmallModel = Save-ReinstallSource $mochizukiSmallModel }
            $mochizukiAsi = Save-ReinstallSource $mochizukiAsi
            $mochizukiAssets = Save-ReinstallSource $mochizukiAssets
            $mochizukiTools = Save-ReinstallSource $mochizukiTools
            if ($mochizukiInt4Tool) { $mochizukiInt4Tool = Save-ReinstallSource $mochizukiInt4Tool }
            if ($mochizukiProbe) { $mochizukiProbe = Save-ReinstallSource $mochizukiProbe }
            foreach ($deltaName in @(
                'CC_SMALL_FP8_OPTIMIZED\CC_SMALL_FP8_OPTIMIZED.delta',
                'CC_SMALL_FP8_OPTIMIZED\CC_SMALL_FP8_OPTIMIZED.bin.sha256',
                'CC_SMALL_FP8_OPTIMIZED\rdna3\CC_SMALL_FP8_OPTIMIZED.delta',
                'CC_SMALL_FP8_OPTIMIZED\rdna3\CC_SMALL_FP8_OPTIMIZED.bin.sha256',
                'CC_SILVER_AARDWOLD_OPTIMIZED\CC_SILVER_AARDWOLD_OPTIMIZED.delta',
                'CC_SILVER_AARDWOLD_OPTIMIZED\CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256',
                'CC_SILVER_AARDWOLD_OPTIMIZED\rdna3\CC_SILVER_AARDWOLD_OPTIMIZED.delta',
                'CC_SILVER_AARDWOLD_OPTIMIZED\rdna3\CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256',
                'model-tools\gpu-ids.txt',
                'model-tools\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin.sha256',
                'model-tools\CC_SMALL_FP8_OPTIMIZED_INT4.bin.sha256',
                'model-tools\CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin.sha256',
                'compat.json'
            )) {
                $dCand = Find-DlssnrPkgFile $deltaName
                if ($dCand) { $null = Save-ReinstallSource $dCand }
            }
        }
        if ($wantOpenRr -and $userDlssd) { $userDlssd = Save-ReinstallSource $userDlssd }
        $ps1Src = Save-ReinstallSource $ps1Src
        $batSrc = Save-ReinstallSource $batSrc
        if ($xessCompatSrc) { $xessCompatSrc = Save-ReinstallSource $xessCompatSrc }
        if ($setupSourceStage -and ($Root.TrimEnd('\', '/') -like ($game.TrimEnd('\', '/') + '*'))) {
            $Root = $setupSourceStage
            if (Test-Path -LiteralPath (Join-Path $setupSourceStage 'OptiScaler.dll') -PathType Leaf) { $release = $setupSourceStage }
        }
    } catch { Fail ("Could not preserve installation sources before uninstall: " + $_.Exception.Message) }

    Write-Host ''
    Write-Host 'Uninstalling the existing installation...' -ForegroundColor Cyan
    Write-Host ("Uninstall script: {0}" -f $ps1Src)
    # A child process isolates the uninstaller's exit statement. Y already grants
    # consent: no second confirmation, backup deletion, or intermediate pause.
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $uninstallStarted = $true
    & $powershell -NoProfile -ExecutionPolicy Bypass -File $ps1Src -GameDir $game -NonInteractive -NoPause
    if ($LASTEXITCODE -ne 0) { Fail "Uninstall failed (exit code $LASTEXITCODE). Installation stopped; fix the reported error and run Setup again." }
    if ($preservedUserInis.Count -gt 0 -and -not $overwriteIni -and -not $modeSwitching) {
        foreach ($iniName in @('dlssnr-amd.ini', 'OptiScaler.ini', 'OtterRR.ini', 'openrr-amd.ini', 'CameraFilters.ini')) {
            if ($preservedUserInis.ContainsKey($iniName) -and (Test-Path -LiteralPath $preservedUserInis[$iniName] -PathType Leaf)) {
                Copy-Item -LiteralPath $preservedUserInis[$iniName] -Destination (Join-Path $game $iniName) -Force
            }
        }
    }
    Write-Host 'Uninstall completed. Continuing installation...' -ForegroundColor Green
}

# --- inspect common injection DLLs after the optional uninstall ---
$priorExternalPlugins = @{}
$priorCameraFiltersDataDir = $null
$priorCameraFiltersDataFiles = New-Object System.Collections.Generic.List[string]
$priorCameraFiltersExtFiles = @{}
$priorInstallMark = Join-Path $game 'amd-presr-install.txt'
$gameRootPrefixForExt = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'
if (Test-Path -LiteralPath $priorInstallMark -PathType Leaf) {
    try {
        foreach ($line in [IO.File]::ReadAllLines($priorInstallMark, [Text.Encoding]::UTF8)) {
            $cleanLine = $line.TrimStart([char]0xFEFF).Trim()
            if ($cleanLine -match '^(?i)extPlugin=([a-f0-9]{64})\|(.+)$') {
                $extSha = $Matches[1].ToLowerInvariant()
                $extPath = [IO.Path]::GetFullPath($Matches[2].Trim())
                if ([IO.Path]::GetFileName($extPath) -in @('OptiPatcher.asi', 'dlssnr-amd.asi', 'OtterRR.asi', 'openrr-amd.asi', 'openrr.asi', 'openrr-ngx-host.dll', 'opensr-amd.asi', 'CameraFilters.asi', 'AmdSpoofing.asi', 'redrt_dx12_probe.asi') -and
                    -not $extPath.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) {
                    $priorExternalPlugins[$extPath] = $extSha
                }
            } elseif ($cleanLine -match '^(?i)cameraFiltersDataDir=(.+)$') {
                $cfDirRaw = $Matches[1].Trim()
                if ($cfDirRaw) { $priorCameraFiltersDataDir = [IO.Path]::GetFullPath($cfDirRaw) }
            } elseif ($cleanLine -match '^(?i)cameraFiltersDataFile=(.+)$') {
                $cfRel = $Matches[1].Trim().Replace('\', '/').TrimStart('/')
                if ($cfRel -and $cfRel -notmatch '(^|/)\.\.(/|$)' -and $cfRel -notmatch '[:]') {
                    $priorCameraFiltersDataFiles.Add($cfRel)
                }
            } elseif ($cleanLine -match '^(?i)cameraFiltersExtFile=([a-f0-9]{64})\|(.+)$') {
                $cfExtSha = $Matches[1].ToLowerInvariant()
                $cfExtPath = [IO.Path]::GetFullPath($Matches[2].Trim())
                if (-not $cfExtPath.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) {
                    $priorCameraFiltersExtFiles[$cfExtPath] = $cfExtSha
                }
            }
        }
    } catch {
        $priorExternalPlugins = @{}
        $priorCameraFiltersDataDir = $null
        $priorCameraFiltersDataFiles = New-Object System.Collections.Generic.List[string]
        $priorCameraFiltersExtFiles = @{}
    }
}
function Remove-PluginFileChecked([string]$pluginPath) {
    if (-not $pluginPath -or -not (Test-Path -LiteralPath $pluginPath -PathType Leaf)) { return $false }
    $full = [IO.Path]::GetFullPath($pluginPath)
    if ($full.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue
        return $true
    }
    try {
        $safeFull = Assert-LmxxfUnlinkedPath $full
        $expectedSha = $null
        foreach ($k in $priorExternalPlugins.Keys) {
            if ($k -ieq $safeFull) { $expectedSha = $priorExternalPlugins[$k]; break }
        }
        $actualSha = (Get-Sha256 $safeFull).ToLowerInvariant()
        if ($expectedSha -and $actualSha -eq $expectedSha) {
            Remove-Item -LiteralPath $safeFull -Force -ErrorAction SilentlyContinue
            [void]$priorExternalPlugins.Remove($safeFull)
            return $true
        } else {
            Write-Host "Kept unowned or modified external plugin: $safeFull" -ForegroundColor Cyan
            return $false
        }
    } catch {
        return $false
    }
}

$found = @()
if ($isOptiMode -and -not $isRtxRemixMc) {
    foreach ($name in $proxies) {
        $p = Join-Path $game $name
        if (Test-Path -LiteralPath $p -PathType Leaf) {
            $item = Get-Item -LiteralPath $p
            $found += [pscustomobject]@{
                Name = $name
                Path = $p
                Size = $item.Length
                IsOptiScaler = (Test-OptiProxy $p)
            }
        }
    }
}

Write-Host ''
Write-Host "Game folder: $game"
Write-Host "Mode:        $InstallMode"
if ($isRtxRemixMc) {
    Write-Host 'Proxy:       OptiScaler.dll (RTX Remix for Minecraft direct bridge load)'
} elseif ($isOptiMode) {
    Write-Host "Proxy:       $Proxy   (OptiScaler.dll installed under this name)"
    if ($found.Count -eq 0) {
        Write-Host 'No common injection DLLs found in the game folder.' -ForegroundColor Green
    } else {
        Write-Host 'Existing injection-related DLLs:' -ForegroundColor Yellow
        foreach ($f in $found) {
            $tag = if ($f.IsOptiScaler) { ' [OptiScaler]' } else { '' }
            Write-Host ("  - {0}  ({1} bytes){2}" -f $f.Name, $f.Size, $tag)
        }
        Write-Host 'For ReShade or another mod: choose Ignore only if you know they can coexist.'
    }
}

$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$backup = Join-Path $game "backup-amd-presr-$stamp"
$toMove = @()
# Files the user chose to keep. The install step must not overwrite these.
$keep = @{}

foreach ($f in $found) {
    $isTarget = ($f.Name -ieq $Proxy)
    # danielblnc native version.dll (hash already known) must not stay next to OptiScaler.
    $isAuthorNative = $false
    if ($f.Name -ieq 'version.dll' -and -not $f.IsOptiScaler) {
        try {
            $h = Get-PeSha256 $f.Path
            if ($expectedAuthor -contains $h -or $h -eq $knownA0217) { $isAuthorNative = $true }
        } catch { }
    }
    if ($isAuthorNative) {
        Write-Host ("{0} is the danielblnc NR runtime — moving aside (cannot coexist with OptiScaler)." -f $f.Name) -ForegroundColor Yellow
        $toMove += $f
        continue
    }
    if ($f.IsOptiScaler) {
        # Overwrite the target directly; retire other identified OptiScaler proxies
        # to avoid duplicate injection without retaining old package copies.
        $toMove += $f
        if (-not $isTarget) {
            Write-Host ("{0} is a previous OptiScaler proxy — removing it to prevent duplicate injection with {1}." -f $f.Name, $Proxy) -ForegroundColor Yellow
        }
    } else {
        $fp = $null
        if ($launcherDecisions -and $launcherDecisions.foreignProxy) {
            $rawFp = $launcherDecisions.foreignProxy
            $fpRows = @($rawFp)
            if ($fpRows.Count -gt 0 -and $null -ne $fpRows[0].PSObject.Properties['Key']) {
                foreach ($row in $fpRows) {
                    if ([string]$row.Key -ieq $f.Name) { $fp = [string]$row.Value; break }
                }
            } else {
                $prop = $rawFp.PSObject.Properties[$f.Name]
                if (-not $prop) { $prop = $rawFp.PSObject.Properties[$f.Name.ToLowerInvariant()] }
                if ($prop) { $fp = [string]$prop.Value }
            }
        }
        if ($fp) {
            switch ($fp) {
                'cancel' { Write-Host 'Cancelled.'; Pause-Exit 0 }
                'backup' { $toMove += $f }
                'keep' {
                    if ($isTarget) {
                        Fail ("You chose to keep {0}, but that is also the proxy name we would install as. Pick a different -Proxy." -f $f.Name)
                    }
                    $keep[$f.Name] = $true
                }
                default { Fail ("DecisionJson foreignProxy for {0} must be backup, keep, or cancel." -f $f.Name) }
            }
            continue
        }
        if ($NonInteractive) {
            if ($isTarget) {
                Fail ("{0} exists and is not OptiScaler. Refusing to overwrite in -NonInteractive. Backup/remove it or pick another -Proxy." -f $f.Name)
            }
            Write-Host ("WARNING: {0} exists (not OptiScaler); leaving it." -f $f.Name)
            $keep[$f.Name] = $true
            continue
        }
        $choice = Ask-Choice ("{0} exists and is not OptiScaler. How to continue?" -f $f.Name) @(
            'Cancel install'
            'Backup and move aside, then install'
            'Ignore and continue (keep this file)'
        )
        switch ($choice) {
            1 { Write-Host 'Cancelled.'; Pause-Exit 0 }
            2 { $toMove += $f }
            3 {
                if ($isTarget) {
                    Fail ("You chose to keep {0}, but that is also the proxy name we would install as. Pick a different -Proxy (e.g. winmm.dll) or choose Backup and move aside." -f $f.Name)
                }
                $keep[$f.Name] = $true
                Write-Host ("Keeping {0}." -f $f.Name)
            }
        }
    }
}

# Old OptiScaler files are ordinary overwrite data. Preserve a single copy only
# for the author runtime or another proxy explicitly selected for moving aside.
foreach ($f in $toMove) {
    if ($f.IsOptiScaler) {
        if ($f.Name -ine $effectiveProxy) { Remove-Item -LiteralPath $f.Path -Force -ErrorAction Stop }
        continue
    }
    if (-not (Test-Path -LiteralPath $backup)) {
        [void][System.IO.Directory]::CreateDirectory($backup)
    }
    Move-Item -LiteralPath $f.Path -Destination (Join-Path $backup ($f.Name + '.moved')) -Force
    Write-Host ("Moved {0} -> backup" -f $f.Name)
}

function Install-One([string]$src, [string]$rel) {
    $leaf = Split-Path -Leaf $rel
    if ($keep.ContainsKey($leaf)) {
        Write-Host ("Skip (user kept existing file): {0}" -f $rel)
        return
    }
    $dest = Join-Path $game $rel
    # Reuse a verified file that is already at the destination (e.g. weights/pass in game dir).
    try {
        $srcFull = [IO.Path]::GetFullPath($src)
        $destFull = [IO.Path]::GetFullPath($dest)
        if ($srcFull -ieq $destFull) {
            Write-Host ("Skip (already in place): {0}" -f $rel)
            return
        }
    } catch { }
    $isMochizukiModel = ($rel -in @('dlssnr-amd/CC_SILVER_AARDWOLD.bin', 'dlssnr-amd/CC_SMALL_FP8.bin'))
    $isWeight = ($rel -ieq 'dlssnr_on_amd_weights.bin') -or
                ($rel -ilike 'native-game-tiled-assets\*') -or
                ($rel -ilike 'native-game-tiled-assets/*') -or $isMochizukiModel

    $aside = $null
    try {
        if (Test-Path -LiteralPath $dest) {
            if ($isMochizukiModel) {
                $expectedEntries = if ($rel -eq 'dlssnr-amd/CC_SMALL_FP8.bin') { 255 } else { 599 }
                if ((Test-MochizukiModelFile $dest $expectedEntries) -and (Test-FilesEqualFast $dest $src)) {
                    Write-Host ("Skip (verified model already in place): {0}" -f $rel)
                    return
                }
                $aside = $dest + '.bak-' + (Get-Date -Format 'yyyyMMddHHmmss')
                Move-Item -LiteralPath $dest -Destination $aside -Force -ErrorAction Stop
                Write-Host "Backed up mismatched or invalid model: $dest -> $aside" -ForegroundColor Yellow
            } elseif ($isWeight) {
                return
            }
        }
        $ddir = Split-Path -Parent $dest
        if ($ddir) { [void][System.IO.Directory]::CreateDirectory($ddir) }
        Copy-Item -LiteralPath $src -Destination $dest -Force
    } catch [System.IO.IOException] {
        if ($aside -and (Test-Path -LiteralPath $aside)) {
            Move-Item -LiteralPath $aside -Destination $dest -Force -ErrorAction SilentlyContinue
        }
        Fail @"
Install failed on $rel :
  $($_.Exception.Message)

The file is probably locked by a running game.
Close the game completely, then run Setup.bat again.
Run Setup again after closing the game to finish the full-package overwrite.
"@
    } catch {
        if ($aside -and (Test-Path -LiteralPath $aside)) {
            Move-Item -LiteralPath $aside -Destination $dest -Force -ErrorAction SilentlyContinue
        }
        throw
    }
}

function Get-IniSetting([string]$iniPath, [string]$sectionName, [string]$key) {
    $inSection = $false
    foreach ($line in [System.IO.File]::ReadAllLines($iniPath)) {
        if ($line -match '^\s*\[([^\]]+)\]\s*$') {
            if ($inSection) { break }
            $inSection = ($Matches[1] -ieq $sectionName)
        } elseif ($inSection -and $line -match ('^\s*' + [regex]::Escape($key) + '\s*=(.*)$')) {
            return $Matches[1].Trim()
        }
    }
    return $null
}

function Set-IniSettings([string]$iniPath, [string]$sectionName, [System.Collections.IDictionary]$settings, [switch]$OnlyMissing) {
    if (-not (Test-Path -LiteralPath $iniPath -PathType Leaf)) { return }
    $rawBytes = [System.IO.File]::ReadAllBytes($iniPath)
    $hasBom = ($rawBytes.Length -ge 3 -and $rawBytes[0] -eq 0xEF -and $rawBytes[1] -eq 0xBB -and $rawBytes[2] -eq 0xBF)
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.AddRange([System.IO.File]::ReadAllLines($iniPath))
    $sectionIdx = -1
    for ($i = 0; $i -lt $lines.Count; ++$i) {
        if ($lines[$i] -match ('^\s*\[' + [regex]::Escape($sectionName) + '\]\s*$')) {
            $sectionIdx = $i
            break
        }
    }
    if ($sectionIdx -lt 0) {
        $lines.Add("")
        $lines.Add("[$sectionName]")
        foreach ($k in $settings.Keys) {
            $lines.Add("$k = $($settings[$k])")
        }
    } else {
        $endIdx = $sectionIdx + 1
        while ($endIdx -lt $lines.Count -and $lines[$endIdx] -notmatch '^\s*\[') { ++$endIdx }
        foreach ($k in $settings.Keys) {
            $found = $false
            for ($i = $sectionIdx + 1; $i -lt $endIdx; ++$i) {
                if ($lines[$i] -match ('^\s*' + [regex]::Escape($k) + '\s*=')) {
                    if (-not $OnlyMissing) { $lines[$i] = "$k = $($settings[$k])" }
                    $found = $true
                    break
                }
            }
            if (-not $found) {
                $lines.Insert($endIdx, "$k = $($settings[$k])")
                ++$endIdx
            }
        }
    }
    [System.IO.File]::WriteAllLines($iniPath, $lines, [System.Text.UTF8Encoding]::new($hasBom))
}

# OpenRR's policy choice is the user's authorization for these keys, including in a kept INI.
# auto (default) keeps Dxgi=auto and Vulkan=true + VulkanExtensionSpoofing=true, while exempting
# idTech 7/8 Vulkan RT titles (TheGreatCircle.exe, DOOMTheDarkAges.exe via launcher-overrides.json)
# to Vulkan=auto so OptiScaler CheckQuirks can apply Vulkan=false + VulkanExtensionSpoofing=true.
# full forces Dxgi=true + Vulkan=true + VulkanExtensionSpoofing=true; reset hands all spoofing back to auto.
function Set-OpenRrSpoof([string]$iniPath, [string]$mode, [string]$gameDir = $null) {
    if (-not (Test-Path -LiteralPath $iniPath -PathType Leaf)) { return }
    $isFull = ($mode -eq 'full' -or $mode -eq 'true')
    $isReset = ($mode -eq 'reset')
    $dxgiVal = if ($isFull) { 'true' } else { 'auto' }
    $exemptExe = if (-not $isFull -and -not $isReset -and $gameDir) { Find-OpenRrVulkanAutoExemptExe $gameDir } else { $null }
    $vkVal = if ($isReset) { 'auto' } elseif ($isFull) { 'true' } elseif ($exemptExe) { 'auto' } else { 'true' }
    $vkExtVal = if ($isReset) { 'auto' } else { 'true' }
    Set-IniSettings $iniPath 'Spoofing' ([ordered]@{
        'Dxgi'                    = $dxgiVal
        'Vulkan'                  = $vkVal
        'VulkanExtensionSpoofing' = $vkExtVal
    })
    if ($exemptExe) {
        Write-Host "Set [Spoofing] Dxgi=$dxgiVal, Vulkan=$vkVal, VulkanExtensionSpoofing=$vkExtVal in OptiScaler.ini (OpenRR; CheckQuirks Vulkan exemption matched $exemptExe)." -ForegroundColor Green
    } else {
        Write-Host "Set [Spoofing] Dxgi=$dxgiVal, Vulkan=$vkVal, VulkanExtensionSpoofing=$vkExtVal in OptiScaler.ini (OpenRR)." -ForegroundColor Green
    }
}

# Keep this standalone helper aligned with uninstall and PluginPath.h.
# Relative paths are anchored to the game executable directory, never the launcher's CWD.
function Get-PluginsTargetDirectory([string]$gameDir, [string]$iniPath) {
    $gameDir = [IO.Path]::GetFullPath($gameDir)
    $cfgPath = $null
    $mainPath = $null
    if (Test-Path -LiteralPath $iniPath -PathType Leaf) {
        $cfgPath = Get-IniSetting $iniPath 'Plugins' 'Path'
        $mainPath = Get-IniSetting $iniPath 'Libraries' 'OptiDllPath'
    }
    if ($cfgPath -and $cfgPath -ine 'auto') {
        # Setup creates an explicit plugin directory before the host checks it.
        $target = if ([IO.Path]::IsPathRooted($cfgPath)) { $cfgPath } else { Join-Path $gameDir $cfgPath }
        return [IO.Path]::GetFullPath($target)
    }
    if (-not $mainPath -or $mainPath -ieq 'auto') { $mainPath = 'OptiScaler' }
    if (-not [IO.Path]::IsPathRooted($mainPath)) { $mainPath = Join-Path $gameDir $mainPath }
    $mainPath = [IO.Path]::GetFullPath($mainPath)
    if (-not (Test-Path -LiteralPath $mainPath -PathType Container)) { $mainPath = $gameDir }
    return Join-Path $mainPath 'plugins'
}

$ini = Join-Path $release 'OptiScaler.ini'
$gameIni = Join-Path $game 'OptiScaler.ini'
$iniFromTemplate = $false
$asiMenuLanguage = $null
if ($launcherDecisions -and $launcherDecisions.PSObject.Properties['language']) {
    if ($launcherDecisions.language -eq 'zh') { $asiMenuLanguage = 'zh-CN' }
    elseif ($launcherDecisions.language -eq 'en') { $asiMenuLanguage = 'English' }
}
if (-not $asiMenuLanguage) {
    try {
        $uiCultureName = [System.Globalization.CultureInfo]::CurrentUICulture.Name
        if ($uiCultureName -like 'zh*') { $asiMenuLanguage = 'zh-CN' }
        else { $asiMenuLanguage = 'English' }
    } catch {
        $asiMenuLanguage = 'English'
    }
}

$rtxBridgeManifestLines = New-Object System.Collections.Generic.List[string]
$remixBridgePrePatched = $false
if ($isOptiMode) {
    Write-Host ''
    Write-Host "Installing $productTitle as $effectiveProxy ..." -ForegroundColor Cyan
    Install-One (Join-Path $release 'OptiScaler.dll') $effectiveProxy
    if ($isRtxRemixMc) {
        $rtxBridgeCands = @()
        if ($hotRtxMcRoot) {
            $rtxBridgeCands += @((Join-Path $hotRtxMcRoot 'remixbridge.dll'), (Join-Path $hotRtxMcRoot 'rtx-remix-mc\remixbridge.dll'))
        }
        $rtxBridgeCands += @(
            (Join-Path $Root 'rtx-remix-mc\remixbridge.dll'),
            (Join-Path $release 'rtx-remix-mc\remixbridge.dll')
        )
        $rtxBridgeSrc = Find-FirstFile $rtxBridgeCands
        if (-not $rtxBridgeSrc) { Fail 'Missing rtx-remix-mc\remixbridge.dll in package.' }
        $bridgeDst = Join-Path $game 'remixbridge.dll'
        $bridgeBakDir = Join-Path $game 'dlssnr-amd-backup'
        $bridgeBak = Join-Path $bridgeBakDir 'remixbridge.dll'
        $hasBridgeBackup = $false
        if (Test-Path -LiteralPath $bridgeBak -PathType Leaf) {
            $hasBridgeBackup = $true
        } elseif (Test-Path -LiteralPath $bridgeDst -PathType Leaf) {
            $alreadyPatched = $false
            try {
                $rawBridgeBytes = [IO.File]::ReadAllBytes($bridgeDst)
                $alreadyPatched = [Text.Encoding]::ASCII.GetString($rawBridgeBytes).IndexOf('OptiScaler.dll', [StringComparison]::OrdinalIgnoreCase) -ge 0
            } catch { $alreadyPatched = $false }
            if (-not $alreadyPatched) {
                if (-not (Test-Path -LiteralPath $bridgeBakDir -PathType Container)) {
                    [void][IO.Directory]::CreateDirectory($bridgeBakDir)
                }
                Copy-Item -LiteralPath $bridgeDst -Destination $bridgeBak -Force
                $hasBridgeBackup = $true
                Write-Host 'Backed up original NVIDIA remixbridge.dll -> dlssnr-amd-backup\remixbridge.dll' -ForegroundColor Green
            } else {
                $remixBridgePrePatched = $true
                Write-Host 'NOTE: existing remixbridge.dll is already AMD-patched (no original NVIDIA backup found). Updating in place; full uninstall will keep remixbridge.dll.' -ForegroundColor Yellow
            }
        }
        Install-One $rtxBridgeSrc 'remixbridge.dll'
        Unblock-File -LiteralPath $bridgeDst -ErrorAction SilentlyContinue
        Write-Host 'Installed AMD-patched remixbridge.dll -> remixbridge.dll' -ForegroundColor Green
        if ($hasBridgeBackup) {
            $rtxBridgeManifestLines.Add('B remixbridge.dll')
            $rtxBridgeManifestLines.Add('F remixbridge.dll')
        } elseif (-not $remixBridgePrePatched) {
            $rtxBridgeManifestLines.Add('F remixbridge.dll')
        }
    }
    if (Test-Path -LiteralPath $ini -PathType Leaf) {
        if (-not (Test-Path -LiteralPath $gameIni -PathType Leaf)) {
            Install-One $ini 'OptiScaler.ini'
            if (-not $keep.ContainsKey('OptiScaler.ini')) { $iniFromTemplate = $true }
        } elseif ($overwriteIni) {
            Install-One $ini 'OptiScaler.ini'
            if (-not $keep.ContainsKey('OptiScaler.ini')) { $iniFromTemplate = $true }
            Write-Host 'Replaced OptiScaler.ini with the package file.' -ForegroundColor Cyan
        } else {
            Write-Host 'Keeping the existing OptiScaler.ini.' -ForegroundColor Cyan
        }
    }
    $deps = Join-Path $release 'OptiScaler'
    if (Test-Path -LiteralPath $deps) {
        $gameOptiDir = Join-Path $game 'OptiScaler'
        if (Test-Path -LiteralPath $gameOptiDir -PathType Container) {
            try {
                Clear-OptiScalerOwnedDeps $gameOptiDir $deps $keep
            } catch {
                Write-Host "NOTE: could not pre-clean OptiScaler dependency folder: $($_.Exception.Message)" -ForegroundColor Yellow
            }
        }
        Get-ChildItem -LiteralPath $deps -Recurse -File | Where-Object {
            # Custom plugins go through the resolved-path/config-preservation flow below.
            $relative = $_.FullName.Substring($deps.Length)
            $relative -notmatch '^[\\/]plugins[\\/]' -or
                $relative -ieq '\plugins\OptScaler-NR-plugins-README.txt'
        } | ForEach-Object {
            $rel = Join-Path 'OptiScaler' $_.FullName.Substring($deps.Length).TrimStart('\','/')
            Install-One $_.FullName $rel
        }
    }
}

# Purge retired lmxxf / danielblnc runtime files from the game folder during install/upgrade
foreach ($retiredFile in @('LmxxfNrRuntime.dll', 'MochizukiNrRuntime.dll', 'OpenNrRrRuntime.dll', 'opennr_rr.dll', 'dlssnr_amd_pass1.dll', 'dlssnr_amd_pass2.dll', 'dlssnr_amd_pass3.dll', 'lmxxf-module-package.ps1')) {
    $rp = Join-Path $game $retiredFile
    if (Test-Path -LiteralPath $rp -PathType Leaf) {
        Remove-Item -LiteralPath $rp -Force -ErrorAction SilentlyContinue
        Write-Host "Removed retired runtime file: $retiredFile" -ForegroundColor DarkGray
    }
}
foreach ($retiredDir in @('lmxxf-modules', 'DLSS5-AMD')) {
    $rd = Join-Path $game $retiredDir
    if ((Test-Path -LiteralPath $rd -PathType Container) -and -not ((Get-Item -LiteralPath $rd -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $rd -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Removed retired directory: $retiredDir" -ForegroundColor DarkGray
    }
}
# Build CC_SMALL_FP8_EXPERIMENTAL or CC_SILVER_AARDWOLD_OPTIMIZED from its base pack and the vendored delta.
# Supports added entries ("performance/<name>") for CC_SILVER_AARDWOLD_OPTIMIZED's levels in one pack.
function New-MochizukiExperimentalWeights([string]$Small, [string]$Delta, [string]$Output) {
    $pack = [IO.File]::ReadAllBytes($Small)
    if ($pack.Length -lt 16 -or [Text.Encoding]::ASCII.GetString($pack, 0, 8) -ne 'NRMODEL1') {
        throw "$Small is not an NRMODEL1 model pack"
    }
    $countPack = [BitConverter]::ToUInt32($pack, 8)
    $index = @{}; $at = 16
    for ($k = 0; $k -lt $countPack; $k++) {
        if ($at + 4 -gt $pack.Length) { throw "${Small}: truncated entry" }
        $n = [BitConverter]::ToUInt32($pack, $at)
        if ($at + 4 + $n + 16 -gt $pack.Length) { throw "${Small}: truncated entry name" }
        $name = [Text.Encoding]::UTF8.GetString($pack, $at + 4, $n)
        $index[$name] = @([BitConverter]::ToUInt64($pack, $at + 4 + $n), [BitConverter]::ToUInt64($pack, $at + 12 + $n))
        $at += 4 + $n + 16
    }
    $indexEnd = $at
    $d = [IO.File]::ReadAllBytes($Delta)
    if ($d.Length -lt 12 -or [Text.Encoding]::ASCII.GetString($d, 0, 8) -ne 'NRXDIFF1') {
        throw "$Delta is not an NRXDIFF1 weights difference"
    }
    $count = [BitConverter]::ToUInt32($d, 8)
    $orig = $null; $at = 12
    for ($k = 0; $k -lt $count; $k++) {
        if ($at + 4 -gt $d.Length) { throw "${Delta}: truncated entry" }
        $n = [BitConverter]::ToUInt32($d, $at)
        if ($at + 4 + $n + 8 -gt $d.Length) { throw "${Delta}: truncated entry name" }
        if (-not $index.ContainsKey([Text.Encoding]::UTF8.GetString($d, $at + 4, $n))) { $orig = [byte[]]$pack.Clone(); break }
        $at += 4 + $n + 8 + [int64][BitConverter]::ToUInt64($d, $at + 4 + $n)
    }
    $added = New-Object System.Collections.Generic.List[object]
    $at = 12
    for ($k = 0; $k -lt $count; $k++) {
        if ($at + 4 -gt $d.Length) { throw "${Delta}: truncated entry" }
        $n = [BitConverter]::ToUInt32($d, $at)
        if ($at + 4 + $n + 8 -gt $d.Length) { throw "${Delta}: truncated entry name" }
        $name = [Text.Encoding]::UTF8.GetString($d, $at + 4, $n)
        $size = [BitConverter]::ToUInt64($d, $at + 4 + $n)
        $at += 4 + $n + 8
        if (-not $index.ContainsKey($name)) {
            $slash = $name.IndexOf('/')
            $base = if ($slash -ge 0) { $name.Substring($slash + 1) } else { '' }
            if (-not $index.ContainsKey($base) -or $index[$base][1] -ne $size) {
                throw "${name}: an added entry without $base of $size bytes in $Small"
            }
            if ($at + $size -gt $d.Length) { throw "${Delta}: truncated data for $name" }
            $boff = [int64]$index[$base][0]
            if ($boff + $size -gt $orig.Length) { throw "${Small}: entry $base exceeds the pack" }
            $bytes = New-Object byte[] $size
            for ([int64]$i = 0; $i -lt $size; $i++) { $bytes[$i] = $orig[$boff + $i] -bxor $d[$at + $i] }
            $added.Add(@($name, $bytes))
        } else {
            if ($index[$name][1] -ne $size) {
                throw "$name is not in $Small with $size bytes"
            }
            if ($at + $size -gt $d.Length) { throw "${Delta}: truncated data for $name" }
            $off = [int64]$index[$name][0]
            if ($off + $size -gt $pack.Length) { throw "${Small}: entry $name exceeds the pack" }
            for ([int64]$i = 0; $i -lt $size; $i++) {
                $pack[$off + $i] = $pack[$off + $i] -bxor $d[$at + $i]
            }
        }
        $at += [int64]$size
    }
    if ($at -ne $d.Length) { throw "$Delta has $($d.Length - $at) bytes left over" }
    if ($added.Count -gt 0) {
        $grow = 0; foreach ($e in $added) { $grow += 4 + [Text.Encoding]::UTF8.GetByteCount($e[0]) + 16 }
        $ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter($ms)
        $bw.Write($pack, 0, 8); $bw.Write([uint32]($countPack + $added.Count)); $bw.Write($pack, 12, 4)
        $at = 16
        for ($k = 0; $k -lt $countPack; $k++) {
            $n = [BitConverter]::ToUInt32($pack, $at)
            $bw.Write($pack, $at, 4 + $n)
            $bw.Write([uint64]([BitConverter]::ToUInt64($pack, $at + 4 + $n) + $grow))
            $bw.Write([uint64]([BitConverter]::ToUInt64($pack, $at + 12 + $n)))
            $at += 4 + $n + 16
        }
        $end = [uint64]($pack.Length + $grow)
        foreach ($e in $added) {
            $nb = [Text.Encoding]::UTF8.GetBytes($e[0])
            $bw.Write([uint32]$nb.Length); $bw.Write($nb); $bw.Write([uint64]$end); $bw.Write([uint64]$e[1].Length); $end += [uint64]$e[1].Length
        }
        $bw.Write($pack, $indexEnd, $pack.Length - $indexEnd)
        foreach ($e in $added) { $bw.Write([byte[]]$e[1]) }
        $bw.Flush(); $pack = $ms.ToArray()
    }
    [IO.File]::WriteAllBytes($Output, $pack)
}

# --- Install the Neural Rendering ASI / Route payload ---
if ($installMochizuki) {
    $asiManifest = Join-Path $game 'dlssnr-amd-install.txt'
    $asiFiles = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::OrdinalIgnoreCase)
    $modeManifestLines = New-Object System.Collections.Generic.List[string]
    $dlssnrBackupDir = Join-Path $game 'dlssnr-amd-backup'
    $gameFullPrefix = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'

    function Find-PkgFile([string]$rel) {
        return Find-DlssnrPkgFile $rel
    }
    function Find-PkgDir([string]$rel) {
        return Find-DlssnrPkgDir $rel
    }
    function Save-ModeExisting([string]$rel) {
        $dst = Join-Path $game $rel
        if (-not (Test-Path -LiteralPath $dst)) { return }
        $keepPath = Join-Path $dlssnrBackupDir $rel
        $keepParent = Split-Path -Parent $keepPath
        if ($keepParent -and -not (Test-Path -LiteralPath $keepParent -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($keepParent)
        }
        if (Test-Path -LiteralPath $keepPath) {
            if (Test-Path -LiteralPath $keepPath -PathType Container) {
                Remove-Item -LiteralPath $keepPath -Recurse -Force
            } else {
                Remove-Item -LiteralPath $keepPath -Force
            }
        }
        Move-Item -LiteralPath $dst -Destination $keepPath -Force
        $modeManifestLines.Add("B $rel")
    }
    function Put-ModeFile([string]$src, [string]$rel) {
        if (-not $src -or -not (Test-Path -LiteralPath $src -PathType Leaf)) {
            Fail "Missing route source file for ${rel}: $src"
        }
        Save-ModeExisting $rel
        $dst = Join-Path $game $rel
        $dstParent = Split-Path -Parent $dst
        if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($dstParent)
        }
        Copy-Item -LiteralPath $src -Destination $dst -Force
        Unblock-File -LiteralPath $dst -ErrorAction SilentlyContinue
        $modeManifestLines.Add("F $rel")
    }
    function Put-ModeTree([string]$src, [string]$rel) {
        if (-not $src -or -not (Test-Path -LiteralPath $src -PathType Container)) {
            Fail "Missing route source directory for ${rel}: $src"
        }
        Save-ModeExisting $rel
        $dst = Join-Path $game $rel
        Copy-Item -LiteralPath $src -Destination $dst -Recurse -Force
        Get-ChildItem -LiteralPath $dst -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue
        $modeManifestLines.Add("D $rel")
    }
    function Record-ModeLogs([string[]]$rels) {
        foreach ($r in $rels) {
            if ($r) { $modeManifestLines.Add("L $r") }
        }
    }
    function Move-OtherAddons {
        foreach ($item in @(Get-ChildItem -LiteralPath $game -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.addon', ".addon$GameBitness" })) {
            if ($item.Name -ne $reshadeAddon) {
                Save-ModeExisting $item.Name
                Write-Host "Moved another ReShade add-on aside: $($item.Name)" -ForegroundColor Yellow
            }
        }
    }
    function Put-ReShadeMode([bool]$asLayer) {
        Move-OtherAddons
        $rsDir = Find-PkgDir 'reshade'
        if (-not $rsDir) { Fail 'Missing reshade directory in package.' }
        foreach ($item in @(Get-ChildItem -LiteralPath $rsDir -Force)) {
            if ($item.Name -in 'ReShadePreset-d3d9.ini', 'vk-override') { continue }
            if ($item.Name -in 'ReShade32.dll', 'ReShade64.dll') { continue }
            if ($item.Extension -in '.addon32', '.addon64' -and $item.Name -ne $reshadeAddon) { continue }
            if ($item.PSIsContainer) {
                Put-ModeTree $item.FullName $item.Name
            } else {
                Put-ModeFile $item.FullName $item.Name
            }
        }
        $rsDll = Find-PkgFile "reshade\$reshadeDll"
        if ($asLayer) {
            Put-ModeFile $rsDll $reshadeDll
            Save-ModeExisting 'vk-override'
            Put-ModeFile (Find-PkgFile "reshade\$reshadeLayer") $reshadeLayer
            $modeManifestLines.Add('D vk-override')
        } else {
            Put-ModeFile $rsDll 'dxgi.dll'
        }
        Record-ModeLogs @('ReShade.log')
    }

    $asiTargetDir = $null
    $asiTarget = $null
    if ($isOptiMode) {
        $asiTargetDir = Get-PluginsTargetDirectory $game $gameIni
        if (-not (Test-Path -LiteralPath $asiTargetDir -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($asiTargetDir)
        }
        $asiTarget = Join-Path $asiTargetDir 'dlssnr-amd.asi'
    }

    function Add-AsiOwned([string]$fullPath) {
        $full = [IO.Path]::GetFullPath($fullPath)
        if ($full.StartsWith($gameFullPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            [void]$asiFiles.Add($full.Substring($gameFullPrefix.Length))
        }
    }

    function Get-ExpectedSha256FromFile([string]$ShaFile) {
        if (-not $ShaFile -or -not (Test-Path -LiteralPath $ShaFile -PathType Leaf)) { return $null }
        $raw = Get-Content -LiteralPath $ShaFile -Raw -ErrorAction SilentlyContinue
        if (-not $raw) { return $null }
        $tok = (($raw.Trim() -split '\s+')[0]).Trim().ToUpperInvariant()
        if ($tok -match '^[0-9A-F]{64}$') { return $tok }
        return $null
    }
    function Test-MatchesSha256File([string]$BinPath, [string]$ShaFile, [switch]$ThrowOnError) {
        $expected = Get-ExpectedSha256FromFile $ShaFile
        if (-not $expected) { return $true }
        if (-not (Test-Path -LiteralPath $BinPath -PathType Leaf)) { return $false }
        try { return ((Get-Sha256 $BinPath).ToUpperInvariant() -eq $expected) } catch { if ($ThrowOnError) { throw }; return $false }
    }
    $expDeltaRel = if ($isDlssnrSchema3 -and $useRdna3Layout) { 'CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta' } else { 'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta' }
    $expShaRel = if ($isDlssnrSchema3 -and $useRdna3Layout) { 'CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256' } else { 'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256' }
    $optDeltaRel = if ($isDlssnrSchema3 -and $useRdna3Layout) { 'CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta' } else { 'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta' }
    $optShaRel = if ($isDlssnrSchema3 -and $useRdna3Layout) { 'CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256' } else { 'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256' }
    $expOutName = if ($isRdna4Schema3) { 'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin' } else { 'CC_SMALL_FP8_OPTIMIZED.bin' }
    $optOutName = if ($isRdna4Schema3) { 'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin' } else { 'CC_SILVER_AARDWOLD_OPTIMIZED.bin' }
    $runInt4 = -not $isRdna4Schema3

    $expShaFile = Find-PkgFile $expShaRel
    $optShaFile = Find-PkgFile $optShaRel
    $int4ShaFile = Find-PkgFile 'model-tools/CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin.sha256'
    $smallInt4ShaFile = Find-PkgFile 'model-tools/CC_SMALL_FP8_OPTIMIZED_INT4.bin.sha256'
    $smallInt4SinkShaFile = Find-PkgFile 'model-tools/CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin.sha256'

    $resourceRoot = Join-Path $mochizukiAssets ''
    $modelNames = @(
        'CC_SILVER_AARDWOLD.bin', 'CC_SMALL_FP8.bin',
        'CC_SMALL_FP8_OPTIMIZED.bin', 'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'CC_SMALL_FP8_OPTIMIZED_INT4.bin', 'CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin',
        'CC_SILVER_AARDWOLD_OPTIMIZED.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin',
        'CC_SMALL_FP8_EXPERIMENTAL.bin',
        'dlssnr.bin', 'dlssnr-small.bin', 'dlssnr-int4.bin', 'dlssnr-small-experimental.bin'
    )

    $legacyRuntime = Join-Path $game 'MochizukiNrRuntime.dll'
    if (Test-Path -LiteralPath $legacyRuntime -PathType Leaf) {
        $movedTo = Join-Path $backup 'MochizukiNrRuntime.dll.retired'
        if (-not (Test-Path -LiteralPath $backup -PathType Container)) { [void][IO.Directory]::CreateDirectory($backup) }
        try {
            Move-Item -LiteralPath $legacyRuntime -Destination $movedTo -Force -ErrorAction Stop
            Write-Host "Moved the retired built-in runtime to $movedTo" -ForegroundColor Yellow
        } catch {
            Write-Host "NOTE: could not move the retired MochizukiNrRuntime.dll aside: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }

    # Refresh shaders and caches without losing base weights or verified derived weights.
    $dlssnrDir = Join-Path $game 'dlssnr-amd'
    $preservedModelNames = New-Object System.Collections.Generic.List[string]
    if (Test-Path -LiteralPath $dlssnrDir -PathType Container) {
        $null = Assert-LmxxfUnlinkedPath $dlssnrDir
        foreach ($modelFile in $modelNames) {
            $cand = Join-Path $dlssnrDir $modelFile
            if (-not (Test-Path -LiteralPath $cand -PathType Leaf)) { continue }
            $null = Assert-LmxxfUnlinkedPath $cand
            if ((Get-Item -LiteralPath $cand -ErrorAction Stop).Length -eq 0) { continue }
            # Base weights are presence-driven. Keep both the existing destination
            # and any legacy-named source until the normal copy/backup step.
            $preserveModel = $modelFile -in @('CC_SILVER_AARDWOLD.bin', 'CC_SMALL_FP8.bin') -or
                ($mochizukiModel -and $cand -ieq [IO.Path]::GetFullPath($mochizukiModel)) -or
                ($mochizukiSmallModel -and $cand -ieq [IO.Path]::GetFullPath($mochizukiSmallModel))
            if (-not $preserveModel) {
                switch ($modelFile) {
                    'CC_SMALL_FP8_OPTIMIZED.bin' {
                        $magic = New-Object byte[] 8
                        $stream = [IO.File]::OpenRead($cand)
                        try { $read = $stream.Read($magic, 0, 8) } finally { $stream.Dispose() }
                        $preserveModel = (-not $isRdna4Schema3) -and ($read -eq 8) -and ([Text.Encoding]::ASCII.GetString($magic) -eq 'NRMODEL1') -and
                            (Test-MatchesSha256File $cand $expShaFile -ThrowOnError)
                    }
                    'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin' {
                        if ($isRdna4Schema3) {
                            $magic = New-Object byte[] 8
                            $stream = [IO.File]::OpenRead($cand)
                            try { $read = $stream.Read($magic, 0, 8) } finally { $stream.Dispose() }
                            $preserveModel = ($read -eq 8) -and ([Text.Encoding]::ASCII.GetString($magic) -eq 'NRMODEL1') -and
                                (Test-MatchesSha256File $cand $expShaFile -ThrowOnError)
                        }
                    }
                    'CC_SMALL_FP8_OPTIMIZED_INT4.bin' { $preserveModel = $runInt4 -and (Test-MatchesSha256File $cand $smallInt4ShaFile -ThrowOnError) }
                    'CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin' { $preserveModel = $runInt4 -and (Test-MatchesSha256File $cand $smallInt4SinkShaFile -ThrowOnError) }
                    'CC_SILVER_AARDWOLD_OPTIMIZED.bin' { $preserveModel = (-not $isRdna4Schema3) -and (Test-MatchesSha256File $cand $optShaFile -ThrowOnError) }
                    'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin' { if ($isRdna4Schema3) { $preserveModel = Test-MatchesSha256File $cand $optShaFile -ThrowOnError } }
                    'CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin' { $preserveModel = $runInt4 -and (Test-MatchesSha256File $cand $int4ShaFile -ThrowOnError) }
                }
            }
            if ($preserveModel) { [void]$preservedModelNames.Add($modelFile) }
        }
    }
    Reset-ModelResourceTree $dlssnrDir @($preservedModelNames)

    # Deploy route payload and shared dlssnr-amd resource folder.
    if ($isOptiMode) {
        Copy-Item -LiteralPath $mochizukiAsi -Destination $asiTarget -Force
        Add-AsiOwned $asiTarget
        $asiTargetFull = [IO.Path]::GetFullPath($asiTarget)
        if (-not $asiTargetFull.StartsWith($gameFullPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
            $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $asiTargetFull).ToLowerInvariant(), $asiTargetFull))
        }
    } elseif ($InstallMode -eq 'standalone') {
        Put-ModeFile (Find-PkgFile 'standalone\dxgi.dll') 'dxgi.dll'
        Put-ModeFile $mochizukiAsi 'dlssnr-amd.asi'
        Put-ModeFile (Find-PkgFile 'vulkan\vulkan-1.dll') 'vulkan-1.dll'
        Put-ModeTree (Find-PkgDir 'standalone\vk-override') 'vk-override'
        foreach ($licName in @('DearImGui-LICENSE.txt', 'Inter-LICENSE.txt')) {
            $licSrc = Find-PkgFile ("Licenses\$licName")
            if (-not $licSrc) { $licSrc = Find-PkgFile ("dlssnr-amd\$licName") }
            if ($licSrc) {
                $licDst = Join-Path $game (Join-Path 'dlssnr-amd' $licName)
                Copy-Item -LiteralPath $licSrc -Destination $licDst -Force
                Add-AsiOwned $licDst
            }
        }
        Record-ModeLogs @('dlssnr-amd.log', 'dlssnr-amd-crash.dmp')
        Write-Host 'Installed Standalone route (dxgi.dll + dlssnr-amd.asi + vulkan-1.dll + vk-override\).' -ForegroundColor Green
    } elseif ($InstallMode -eq 'reshade-feeder') {
        Put-ReShadeMode $false
        Record-ModeLogs @('dlssnr-amd.log', 'dlssnr-amd-crash.dmp')
        Write-Host "Installed $GameBitness-bit ReShade DX10/11/12 route." -ForegroundColor Green
    } elseif ($InstallMode -eq 'reshade-feeder-dx9') {
        Put-ModeFile (Find-PkgFile "vulkan\${reshadeArchFolder}vulkan-1.dll") 'vulkan-1.dll'
        Put-ModeFile (Find-PkgFile "dxvk\${reshadeArchFolder}d3d9.dll") 'd3d9.dll'
        Put-ModeFile (Find-PkgFile "dxvk\${reshadeArchFolder}dxgi.dll") 'dxgi.dll'
        foreach ($exeItem in @(Get-ChildItem -LiteralPath $game -Filter '*.exe' -File -ErrorAction SilentlyContinue)) {
            $stem = [IO.Path]::GetFileNameWithoutExtension($exeItem.Name)
            if ($stem) { Record-ModeLogs @("${stem}_dxgi.log", "${stem}_d3d9.log") }
        }
        Put-ReShadeMode $true
        $dx9Preset = Find-PkgFile 'reshade\ReShadePreset-d3d9.ini'
        if ($dx9Preset) {
            Copy-Item -LiteralPath $dx9Preset -Destination (Join-Path $game 'ReShadePreset.ini') -Force
        }
        Record-ModeLogs @('dlssnr-amd.log', 'dlssnr-amd-crash.dmp')
        Write-Host "Installed $GameBitness-bit ReShade DX9 (DXVK) route." -ForegroundColor Green
    } elseif ($InstallMode -eq 'reshade-feeder-vulkan') {
        Put-ModeFile (Find-PkgFile "vulkan\${reshadeArchFolder}vulkan-1.dll") 'vulkan-1.dll'
        Put-ReShadeMode $true
        Record-ModeLogs @('dlssnr-amd.log', 'dlssnr-amd-crash.dmp')
        Write-Host "Installed $GameBitness-bit ReShade Vulkan route." -ForegroundColor Green
    }

    if ($InstallMode -like 'reshade-feeder*' -and $preservedUserInis.Count -gt 0 -and -not $overwriteIni -and -not $modeSwitching) {
        foreach ($rsIni in @('ReShade.ini', 'ReShadePreset.ini')) {
            if ($preservedUserInis.ContainsKey($rsIni) -and (Test-Path -LiteralPath $preservedUserInis[$rsIni] -PathType Leaf)) {
                Copy-Item -LiteralPath $preservedUserInis[$rsIni] -Destination (Join-Path $game $rsIni) -Force
                Write-Host "Kept existing $rsIni." -ForegroundColor Cyan
            }
        }
    }

    if ($lumeniteFx -and $InstallMode -like 'reshade-feeder*') {
        $lumCount = Install-Lumenite $lumeniteFx (Join-Path $game 'reshade-shaders')
        Write-Host "LumeniteFX: $lumCount files installed into $(Join-Path $game 'reshade-shaders')" -ForegroundColor Green
        $preset = Join-Path $game 'ReShadePreset.ini'
        if (-not (Test-Path -LiteralPath $preset -PathType Leaf)) {
            Fail "ReShadePreset.ini missing for LumeniteFX setup: $preset"
        }
        $presetLines = [System.IO.File]::ReadAllLines($preset)
        for ($li = 0; $li -lt $presetLines.Count; $li++) {
            if ($presetLines[$li] -like 'PreprocessorDefinitions=*') {
                $presetLines[$li] = $presetLines[$li].Replace('DLSS5_MV_PROVIDER=2', 'DLSS5_MV_PROVIDER=3')
            } elseif ($presetLines[$li] -like 'Techniques=*') {
                $presetLines[$li] = $presetLines[$li].Replace('vort_MotionEffects@vort_Motion.fx', 'Lumenite_Kernel@lumenite_Kernel.fx')
            } elseif ($presetLines[$li] -like 'TechniqueSorting=*' -and -not $presetLines[$li].Contains('Lumenite_Kernel@lumenite_Kernel.fx')) {
                $presetLines[$li] = 'TechniqueSorting=Lumenite_Kernel@lumenite_Kernel.fx,' + $presetLines[$li].Substring(17)
            }
        }
        [System.IO.File]::WriteAllText($preset, (($presetLines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))
        $presetText = [System.IO.File]::ReadAllText($preset)
        if ($presetText -cnotmatch '(?m)^PreprocessorDefinitions=.*DLSS5_MV_PROVIDER=3' -or
            $presetText -cnotmatch '(?m)^Techniques=Lumenite_Kernel@lumenite_Kernel\.fx,DLSS5_Feed@DLSS5_Feed\.fx') {
            Fail "ReShadePreset.ini could not be switched to LumeniteFX ($preset)."
        }
    }

    if ($mochizukiProbe -and (Test-Path -LiteralPath $mochizukiProbe -PathType Leaf)) {
        $probeTarget = Join-Path $game 'dlssnr-amd/nr_present_probe.exe'
        Copy-Item -LiteralPath $mochizukiProbe -Destination $probeTarget -Force
    }

    # Shared resources: clean copy into recreated dlssnr-amd\ (outside-dir manifest excludes per-shader entries).
    foreach ($file in @(Get-LmxxfUnlinkedFiles $resourceRoot)) {
        if ($modelNames -contains $file.Name) { continue }
        $rel = $file.FullName.Substring($resourceRoot.Length).TrimStart('\', '/')
        $topSeg = ($rel -split '[\\/]')[0]
        if ($isDlssnrSchema3 -and $useRdna3Layout -and $topSeg -in @('CC_SMALL_FP8_OPTIMIZED', 'CC_SILVER_AARDWOLD_OPTIMIZED')) { continue }
        if ($isRdna4Schema3 -and $topSeg -match '^CC_(SMALL_FP8|SILVER_AARDWOLD)_OPTIMIZED-') { continue }
        if ($isRdna4Schema3 -and $rel -match '^aco[\\/]rdna3[\\/]CC_(SMALL_FP8|SILVER_AARDWOLD)_OPTIMIZED') { continue }
        $target = Join-Path $game (Join-Path 'dlssnr-amd' $rel)
        Copy-FileLongPath $file.FullName $target
    }
    if ($isRdna4Schema3) {
        $oldRdna3Aco = Join-Path $game 'dlssnr-amd\aco\rdna3'
        foreach ($staleName in @('CC_SMALL_FP8_OPTIMIZED', 'CC_SMALL_FP8_OPTIMIZED-performance', 'CC_SMALL_FP8_OPTIMIZED-ultra',
                                 'CC_SILVER_AARDWOLD_OPTIMIZED', 'CC_SILVER_AARDWOLD_OPTIMIZED-balanced',
                                 'CC_SILVER_AARDWOLD_OPTIMIZED-performance', 'CC_SILVER_AARDWOLD_OPTIMIZED-ultra')) {
            $stalePath = Join-Path $oldRdna3Aco $staleName
            if (Test-Path -LiteralPath $stalePath -PathType Container) { Remove-Item -LiteralPath $stalePath -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }

    # Models: presence-driven, no format or version gate.
    if ($wantOriginal -and (-not $mochizukiModel -or -not (Test-Path -LiteralPath $mochizukiModel -PathType Leaf)) -and $preservedGameModels.ContainsKey('CC_SILVER_AARDWOLD.bin')) {
        $mochizukiModel = $preservedGameModels['CC_SILVER_AARDWOLD.bin']
    }
    if ($wantSmall -and (-not $mochizukiSmallModel -or -not (Test-Path -LiteralPath $mochizukiSmallModel -PathType Leaf)) -and $preservedGameModels.ContainsKey('CC_SMALL_FP8.bin')) {
        $mochizukiSmallModel = $preservedGameModels['CC_SMALL_FP8.bin']
    }
    $mochizukiModelsToInstall = @()
    if ($wantOriginal -and $mochizukiModel) {
        $mochizukiModelsToInstall += @{ Src = $mochizukiModel; Rel = 'dlssnr-amd/CC_SILVER_AARDWOLD.bin' }
    }
    if ($wantSmall -and $mochizukiSmallModel) {
        $mochizukiModelsToInstall += @{ Src = $mochizukiSmallModel; Rel = 'dlssnr-amd/CC_SMALL_FP8.bin' }
    }
    foreach ($m in $mochizukiModelsToInstall) {
        $destPath = Join-Path $game $m.Rel
        if ([IO.Path]::GetFullPath($m.Src) -ieq [IO.Path]::GetFullPath($destPath)) { continue }
        $destExisted = Test-Path -LiteralPath $destPath -PathType Leaf
        if ($destExisted) {
            if (Test-FilesEqualFast $destPath $m.Src) {
                Write-Host ("Skip (model already in place): {0}" -f $m.Rel)
                continue
            }
            $backupPath = $destPath + '.bak-' + (Get-Date -Format 'yyyyMMddHHmmss')
            Move-Item -LiteralPath $destPath -Destination $backupPath -Force -ErrorAction Stop
            Write-Host "Backed up existing model: $destPath -> $backupPath" -ForegroundColor Yellow
        }
        $parentDir = Split-Path -Parent $destPath
        if ($parentDir) { [void][IO.Directory]::CreateDirectory($parentDir) }
        Copy-Item -LiteralPath $m.Src -Destination $destPath -Force
        Write-Host "Installed ASI model: $($m.Rel)" -ForegroundColor Green
    }

    # A previous game's derived files were cached in the package by
    # Save-GameModelForNextInstall. A new game gets that real cache instead of
    # regenerating (and failing when the package tools are unavailable),
    # provided the cached weights still match the packaged .sha256 pin.
    foreach ($derivedCache in @(
        @{ Flag = $generateExperimental; Name = $expOutName; Sha = $expShaFile },
        @{ Flag = ($generateExperimental -and $runInt4); Name = 'CC_SMALL_FP8_OPTIMIZED_INT4.bin'; Sha = $smallInt4ShaFile },
        @{ Flag = ($generateExperimental -and $runInt4); Name = 'CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin'; Sha = $smallInt4SinkShaFile },
        @{ Flag = $generateInt4; Name = $optOutName; Sha = $optShaFile },
        @{ Flag = ($generateInt4 -and $runInt4); Name = 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin'; Sha = $int4ShaFile }
    )) {
        if (-not $derivedCache.Flag) { continue }
        $dName = $derivedCache.Name
        $dTarget = Join-Path $game ("dlssnr-amd/$dName")
        if (Test-Path -LiteralPath $dTarget -PathType Leaf) { continue }
        $dCandidates = @()
        if ($preservedGameModels.ContainsKey($dName)) { $dCandidates += $preservedGameModels[$dName] }
        $dCandidates += @(
            (Join-Path $mochizukiAssets $dName),
            (Join-Path $Root ("components/dlssnr/dlssnr-amd/$dName")),
            (Join-Path $Root ("dlssnr-amd/$dName"))
        )
        foreach ($ld in $dlssnrLocalDataDirs) {
            $dCandidates += (Join-Path $ld $dName)
            $dCandidates += (Join-Path $ld ("dlssnr-amd/$dName"))
        }
        $cachedDerived = Find-FirstFile $dCandidates
        if ($cachedDerived -and
            [IO.Path]::GetFullPath($cachedDerived) -ne [IO.Path]::GetFullPath($dTarget) -and
            (Test-MatchesSha256File $cachedDerived $derivedCache.Sha)) {
            Copy-Item -LiteralPath $cachedDerived -Destination $dTarget -Force
            Write-Host "Copied cached $dName weights." -ForegroundColor Green
        }
    }

    # CC_SILVER_AARDWOLD_OPTIMIZED is generated from CC_SILVER_AARDWOLD.bin and
    # the active delta ($optDeltaRel -> $optOutName). On RDNA 3 / 3.5 and legacy
    # packages its INT4 layers (CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin) are then
    # generated from it using dlssnr-int4-weights.exe; RDNA 4 schema 3 skips INT4.
    $optOutFile = Join-Path $game ("dlssnr-amd/$optOutName")
    $int4Data = Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED-ultra'
    if (-not (Test-Path -LiteralPath $int4Data -PathType Container)) {
        $int4Data = Join-Path $game 'dlssnr-amd/int4-ultra'
    }
    if (-not (Test-Path -LiteralPath $int4Data -PathType Container)) {
        $int4Data = Join-Path $game 'dlssnr-amd/int4'
    }
    $int4OutFile = Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin'
    $int4Reusable = $false
    if ($generateInt4 -and (Test-Path -LiteralPath $optOutFile -PathType Leaf) -and
        ((-not $runInt4) -or (Test-Path -LiteralPath $int4OutFile -PathType Leaf))) {
        $originalPath = Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin'
        if (Test-Path -LiteralPath $originalPath -PathType Leaf) {
            $optInfo = Get-Item -LiteralPath $optOutFile
            $originalInfo = Get-Item -LiteralPath $originalPath
            $baseOptOk = $optInfo.Length -gt 0 -and
                $optInfo.LastWriteTimeUtc -ge $originalInfo.LastWriteTimeUtc -and
                (Test-MatchesSha256File $optOutFile $optShaFile)
            if ($runInt4) {
                $int4Info = Get-Item -LiteralPath $int4OutFile
                $int4Reusable = $baseOptOk -and $int4Info.Length -gt 0 -and
                    $int4Info.LastWriteTimeUtc -ge $optInfo.LastWriteTimeUtc -and
                    (Test-MatchesSha256File $int4OutFile $int4ShaFile)
            } else {
                $int4Reusable = $baseOptOk
            }
        }
    }
    if ($generateInt4 -and $int4Reusable) {
        $int4Ready = $true
        Write-Host "Reused existing $optOutName weights." -ForegroundColor Green
    } elseif ($generateInt4) {
        $optimizedDelta = Find-PkgFile $optDeltaRel
        if (-not (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin') -PathType Leaf)) {
            Fail 'CC_SILVER_AARDWOLD_OPTIMIZED needs the original model, which is not installed.'
        }
        if ($optimizedDelta) {
            $optTemp = Join-Path ([IO.Path]::GetTempPath()) ('dlssnr-optimized-' + [guid]::NewGuid().ToString('N') + '.bin')
            try {
                New-MochizukiExperimentalWeights (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin') $optimizedDelta $optTemp
                if (-not (Test-Path -LiteralPath $optTemp -PathType Leaf) -or (Get-Item -LiteralPath $optTemp).Length -le 0) {
                    Fail 'CC_SILVER_AARDWOLD_OPTIMIZED generation produced no weights.'
                }
                if (-not (Test-MatchesSha256File $optTemp $optShaFile)) {
                    Fail 'CC_SILVER_AARDWOLD_OPTIMIZED weights checksum mismatch (model or package incomplete?).'
                }
                Copy-Item -LiteralPath $optTemp -Destination $optOutFile -Force
                Write-Host "$optOutName weights generated." -ForegroundColor Green
            } catch {
                if ($_.Exception.Message -like 'CC_SILVER_AARDWOLD_OPTIMIZED*') { throw }
                Fail "CC_SILVER_AARDWOLD_OPTIMIZED generation failed: $($_.Exception.Message)"
            } finally {
                Remove-Item -LiteralPath $optTemp -Force -ErrorAction SilentlyContinue
            }
        } else {
            Copy-Item -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin') -Destination $optOutFile -Force
        }
        if ($runInt4) {
            if (-not $mochizukiInt4Tool) {
                Fail 'CC_SILVER_AARDWOLD_OPTIMIZED was requested, but model-tools/dlssnr-int4-weights.exe is missing. Re-extract the complete package.'
            }
            if (-not (Test-Path -LiteralPath $int4Data -PathType Container)) {
                Fail 'CC_SILVER_AARDWOLD_OPTIMIZED was requested, but dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED-ultra is missing. Re-extract the complete package.'
            }
            $int4Out = Join-Path ([IO.Path]::GetTempPath()) ('dlssnr-int4-' + [guid]::NewGuid().ToString('N') + '.bin')
            try {
                & $mochizukiInt4Tool --network CC_SILVER_AARDWOLD_OPTIMIZED $optOutFile $int4Data $int4Out
                if ($LASTEXITCODE -ne 0) {
                    Fail "CC_SILVER_AARDWOLD_OPTIMIZED_INT4 generation failed (exit code $LASTEXITCODE)."
                }
                if (-not (Test-Path -LiteralPath $int4Out -PathType Leaf) -or (Get-Item -LiteralPath $int4Out).Length -le 0) {
                    Fail 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4 generation produced no weights.'
                }
                if (-not (Test-MatchesSha256File $int4Out $int4ShaFile)) {
                    Fail 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4 weights checksum mismatch (model or package incomplete?).'
                }
                Copy-Item -LiteralPath $int4Out -Destination $int4OutFile -Force
                Write-Host 'CC_SILVER_AARDWOLD_OPTIMIZED_INT4 weights generated.' -ForegroundColor Green
            } catch {
                if ($_.Exception.Message -like 'CC_SILVER_AARDWOLD_OPTIMIZED*') { throw }
                Fail "CC_SILVER_AARDWOLD_OPTIMIZED_INT4 generation failed: $($_.Exception.Message)"
            } finally {
                Remove-Item -LiteralPath $int4Out -Force -ErrorAction SilentlyContinue
            }
        }
        $int4Ready = $true
    } else {
        $int4Ready = (Test-Path -LiteralPath $optOutFile -PathType Leaf) -and
            (Get-Item -LiteralPath $optOutFile).Length -gt 0
    }

    # CC_SMALL_FP8_OPTIMIZED is made from the installed small model and the
    # active delta ($expDeltaRel -> $expOutName), followed by optional INT4 and
    # INT4_SINK weight generation on RDNA 3 / 3.5 and legacy packages.
    # A requested network whose base delta fails is an install failure, never a quiet fallback.
    $experimentalOut = Join-Path $game ("dlssnr-amd/$expOutName")
    $experimentalReusable = $false
    if ($generateExperimental -and (Test-Path -LiteralPath $experimentalOut -PathType Leaf)) {
        $smallPathForTime = Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin'
        if (Test-Path -LiteralPath $smallPathForTime -PathType Leaf) {
            $expInfo = Get-Item -LiteralPath $experimentalOut
            $smallInfo = Get-Item -LiteralPath $smallPathForTime
            if ($expInfo.Length -gt 0 -and $expInfo.LastWriteTimeUtc -ge $smallInfo.LastWriteTimeUtc -and
                (Test-MatchesSha256File $experimentalOut $expShaFile)) {
                try {
                    $stream = [IO.File]::OpenRead($experimentalOut)
                    try { $magic = New-Object byte[] 8; $read = $stream.Read($magic, 0, 8) } finally { $stream.Dispose() }
                    $experimentalReusable = $read -eq 8 -and [Text.Encoding]::ASCII.GetString($magic) -eq 'NRMODEL1'
                } catch { $experimentalReusable = $false }
            }
        }
    }
    if ($generateExperimental -and $experimentalReusable) {
        $experimentalReady = $true
        Write-Host "Reused existing $expOutName weights." -ForegroundColor Green
    } elseif ($generateExperimental) {
        $experimentalDelta = Find-PkgFile $expDeltaRel
        if (-not $experimentalDelta) {
            Fail "CC_SMALL_FP8_OPTIMIZED was requested, but $expDeltaRel is missing. Re-extract the complete package."
        }
        if (-not (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin') -PathType Leaf)) {
            Fail 'CC_SMALL_FP8_OPTIMIZED needs the small model, which is not installed.'
        }
        $expOut = Join-Path ([IO.Path]::GetTempPath()) ('dlssnr-small-optimized-' + [guid]::NewGuid().ToString('N') + '.bin')
        try {
            New-MochizukiExperimentalWeights (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin') $experimentalDelta $expOut
            if (-not (Test-Path -LiteralPath $expOut -PathType Leaf) -or (Get-Item -LiteralPath $expOut).Length -le 0) {
                Fail 'CC_SMALL_FP8_OPTIMIZED generation produced no weights.'
            }
            if (-not (Test-MatchesSha256File $expOut $expShaFile)) {
                Fail 'CC_SMALL_FP8_OPTIMIZED weights checksum mismatch (model or package incomplete?).'
            }
            Copy-Item -LiteralPath $expOut -Destination $experimentalOut -Force
            $experimentalReady = $true
            Write-Host "$expOutName weights generated." -ForegroundColor Green
        } catch {
            if ($_.Exception.Message -like 'CC_SMALL_FP8_OPTIMIZED*') { throw }
            Fail "CC_SMALL_FP8_OPTIMIZED generation failed: $($_.Exception.Message)"
        } finally {
            Remove-Item -LiteralPath $expOut -Force -ErrorAction SilentlyContinue
        }
    } else {
        $experimentalReady = (Test-Path -LiteralPath $experimentalOut -PathType Leaf) -and
            (Get-Item -LiteralPath $experimentalOut).Length -gt 0
    }

    # Generate optional CC_SMALL_FP8_OPTIMIZED INT4 / INT4_SINK weights when tool & data exist (skipped on RDNA 4 schema 3).
    $smallInt4Data = Join-Path $game 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED-ultra'
    if ($runInt4 -and $generateExperimental -and $experimentalReady -and $mochizukiInt4Tool -and
        (Test-Path -LiteralPath $smallInt4Data -PathType Container)) {
        foreach ($smallInt4Spec in @(
            @{ Out = (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_INT4.bin'); Sha = $smallInt4ShaFile; Sink = $false; Label = 'CC_SMALL_FP8_OPTIMIZED_INT4' },
            @{ Out = (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin'); Sha = $smallInt4SinkShaFile; Sink = $true; Label = 'CC_SMALL_FP8_OPTIMIZED_INT4_SINK' }
        )) {
            $sReuse = $false
            if (Test-Path -LiteralPath $smallInt4Spec.Out -PathType Leaf) {
                $sInfo = Get-Item -LiteralPath $smallInt4Spec.Out
                $baseInfo = Get-Item -LiteralPath $experimentalOut
                $sReuse = ($sInfo.Length -gt 0) -and ($sInfo.LastWriteTimeUtc -ge $baseInfo.LastWriteTimeUtc) -and
                    (Test-MatchesSha256File $smallInt4Spec.Out $smallInt4Spec.Sha)
            }
            if ($sReuse) {
                Write-Host "Reused existing $($smallInt4Spec.Label) weights." -ForegroundColor Green
                continue
            }
            $sTmp = Join-Path ([IO.Path]::GetTempPath()) ('dlssnr-small-int4-' + [guid]::NewGuid().ToString('N') + '.bin')
            try {
                if ($smallInt4Spec.Sink) {
                    & $mochizukiInt4Tool --network CC_SMALL_FP8_OPTIMIZED --sink $experimentalOut $smallInt4Data $sTmp
                } else {
                    & $mochizukiInt4Tool --network CC_SMALL_FP8_OPTIMIZED $experimentalOut $smallInt4Data $sTmp
                }
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $sTmp -PathType Leaf) -or (Get-Item -LiteralPath $sTmp).Length -le 0) {
                    Write-Host "NOTE: $($smallInt4Spec.Label) generation failed (exit code $LASTEXITCODE); continuing with FP8/FP16 layers." -ForegroundColor Yellow
                } elseif (-not (Test-MatchesSha256File $sTmp $smallInt4Spec.Sha)) {
                    Write-Host "NOTE: $($smallInt4Spec.Label) weights checksum mismatch; skipped." -ForegroundColor Yellow
                } else {
                    Copy-Item -LiteralPath $sTmp -Destination $smallInt4Spec.Out -Force
                    Write-Host "$($smallInt4Spec.Label) weights generated." -ForegroundColor Green
                }
            } catch {
                Write-Host "NOTE: $($smallInt4Spec.Label) generation failed: $($_.Exception.Message)" -ForegroundColor Yellow
            } finally {
                Remove-Item -LiteralPath $sTmp -Force -ErrorAction SilentlyContinue
            }
        }
    }

    # Migrate or remove legacy 0.0.8.1 / 0.0.9 model filenames once current CC_*.bin names are in place.
    foreach ($pair in @(
        @('dlssnr-amd/dlssnr.bin', 'dlssnr-amd/CC_SILVER_AARDWOLD.bin'),
        @('dlssnr-amd/dlssnr-small.bin', 'dlssnr-amd/CC_SMALL_FP8.bin')
    )) {
        foreach ($baseDir in @($game, $Root)) {
            if (-not $baseDir) { continue }
            $oldBin = Join-Path $baseDir $pair[0]
            $newBin = Join-Path $baseDir $pair[1]
            if (Test-Path -LiteralPath $oldBin -PathType Leaf) {
                try {
                    if (-not (Test-Path -LiteralPath $newBin -PathType Leaf) -and (Get-Item -LiteralPath $oldBin).Length -gt 0) {
                        Move-Item -LiteralPath $oldBin -Destination $newBin -Force -ErrorAction Stop
                        Write-Host "Migrated legacy model $($pair[0]) -> $($pair[1])" -ForegroundColor Green
                    } else {
                        Remove-Item -LiteralPath $oldBin -Force -ErrorAction Stop
                        Write-Host "Removed retired legacy model $($pair[0])" -ForegroundColor DarkGray
                    }
                } catch { }
            }
        }
    }
    foreach ($baseDir in @($game, $Root)) {
        if (-not $baseDir) { continue }
        foreach ($retiredRel in @('dlssnr-amd/dlssnr-int4.bin', 'dlssnr-amd/dlssnr-small-experimental.bin', 'dlssnr-amd/CC_SMALL_FP8_EXPERIMENTAL.bin')) {
            $oldRetired = Join-Path $baseDir $retiredRel
            if (Test-Path -LiteralPath $oldRetired -PathType Leaf) {
                try {
                    Remove-Item -LiteralPath $oldRetired -Force -ErrorAction Stop
                    Write-Host "Removed retired legacy model $retiredRel" -ForegroundColor DarkGray
                } catch { }
            }
        }
    }
    $retiredPersonDir = Join-Path $game 'person-model'
    if ((Test-Path -LiteralPath $retiredPersonDir -PathType Container) -and
        -not ((Get-Item -LiteralPath $retiredPersonDir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        foreach ($ownedPersonFile in @(
            'onnxruntime.dll', 'yolo11n-seg.onnx', 'pphumanseg.onnx', 'yunet.onnx',
            'person-worker.exe', 'person-worker.log', 'person-worker.1.log',
            'msvcp140.dll', 'msvcp140_1.dll', 'msvcp140_2.dll',
            'msvcp140_atomic_wait.dll', 'msvcp140_codecvt_ids.dll',
            'vcruntime140.dll', 'vcruntime140_1.dll', 'vcruntime140_threads.dll',
            'concrt140.dll', 'vccorlib140.dll'
        )) {
            $p = Join-Path $retiredPersonDir $ownedPersonFile
            if (Test-Path -LiteralPath $p -PathType Leaf) {
                try { Remove-Item -LiteralPath $p -Force -ErrorAction Stop } catch { }
            }
        }
        try {
            if (@(Get-ChildItem -LiteralPath $retiredPersonDir -Force -ErrorAction Stop).Count -eq 0) {
                [IO.Directory]::Delete($retiredPersonDir, $false)
                Write-Host 'Removed retired person-model directory.' -ForegroundColor DarkGray
            }
        } catch { }
    }

    # Ownership record: upgrade and uninstall replay/delete entries in reverse order.
    $manifestLines = New-Object System.Collections.Generic.List[string]
    $manifestLines.Add("# Files installed by OptScaler(NR) ($InstallMode); models are not listed.")
    foreach ($rLine in $rtxBridgeManifestLines) { $manifestLines.Add($rLine) }
    foreach ($mLine in $modeManifestLines) { $manifestLines.Add($mLine) }
    foreach ($rel in @($asiFiles | Sort-Object)) { $manifestLines.Add('F ' + $rel) }
    [System.IO.File]::WriteAllText($asiManifest, (($manifestLines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))

    # The ASI config template is installed once; a user's later edits win.
    $asiIni = Join-Path $game 'dlssnr-amd.ini'
    $templateRelCandidates = switch ($InstallMode) {
        'standalone' { @('ini\dlssnr-amd-standalone.ini', 'dlssnr-amd-standalone.ini') }
        { $_ -like 'reshade-feeder*' } { @('ini\dlssnr-amd-addon.ini', 'dlssnr-amd-addon.ini') }
        default {
            if ($RenoDX -eq 'off') {
                @('ini\dlssnr-amd-optiscaler.ini', 'dlssnr-amd-optiscaler.ini')
            } else {
                @('ini\dlssnr-amd-optiscaler-renodx.ini', 'dlssnr-amd-optiscaler-renodx.ini', 'ini\dlssnr-amd-optiscaler.ini', 'dlssnr-amd-optiscaler.ini')
            }
        }
    }
    $asiTemplate = $null
    foreach ($relTpl in $templateRelCandidates) {
        $asiTemplate = Find-PkgFile $relTpl
        if ($asiTemplate) { break }
    }
    $asiIniExisted = Test-Path -LiteralPath $asiIni -PathType Leaf
    $asiIniFresh = (-not $asiIniExisted) -or $overwriteIni
    if ($asiIniFresh -and $asiTemplate) {
        Copy-Item -LiteralPath $asiTemplate -Destination $asiIni -Force
        if ($asiIniExisted) {
            Write-Host 'Replaced dlssnr-amd.ini with the package file.' -ForegroundColor Cyan
        }
    } elseif ($asiIniExisted) {
        Write-Host 'Keeping the existing dlssnr-amd.ini.' -ForegroundColor Cyan
    }
    if ($asiIniFresh -and ($InstallMode -like 'reshade-feeder*') -and (Test-Path -LiteralPath $asiIni -PathType Leaf)) {
        $renoVal = if ($RenoDX -eq 'off') { '0' } else { '1' }
        Set-IniSettings $asiIni 'RenoDX' ([ordered]@{ 'Enabled' = $renoVal })
        if ($lumeniteFx) {
            $iniText = [System.IO.File]::ReadAllText($asiIni)
            if ($iniText -cmatch '(?m)^MotionVectors\s*=\s*vort\r?$') {
                $iniText = [regex]::Replace($iniText, '(?m)^MotionVectors\s*=\s*vort(\r?)$', 'MotionVectors=lumenite$1')
                [System.IO.File]::WriteAllText($asiIni, $iniText, [Text.UTF8Encoding]::new($false))
            } else {
                Fail 'dlssnr-amd.ini: could not set MotionVectors=lumenite.'
            }
        }
    }
    # [NRControl] Language names a file in dlssnr-amd\lang without .txt:
    # zh-CN.txt and English.txt are the shipped values.
    # - Fresh install or overwrite install: set Language to the launcher language.
    # - Kept user ini: only fill Language if the key is completely missing.
    #   An explicit empty value ("Language =") is Mochizuki's native representation
    #   for English and must be preserved when the user chose to keep their settings.
    if ($asiMenuLanguage -and (Test-Path -LiteralPath $asiIni -PathType Leaf)) {
        if ($asiIniFresh) {
            Set-IniSettings $asiIni 'NRControl' ([ordered]@{ 'Language' = $asiMenuLanguage })
        } else {
            Set-IniSettings $asiIni 'NRControl' ([ordered]@{ 'Language' = $asiMenuLanguage }) -OnlyMissing
        }
    }
    # A fresh or overwritten ini gets this install's startup network. A kept user ini is
    # preserved except when the caller explicitly chose a startup network; that
    # choice must take effect instead of being ignored.
    $writeActiveNetwork = ($asiIniFresh -and $asiTemplate) -or
        ($asiIniExisted -and [bool]$MochizukiActiveModel)
    if ($writeActiveNetwork -and (Test-Path -LiteralPath $asiIni -PathType Leaf)) {
        $smallReady = (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin') -PathType Leaf) -and
            (Get-Item -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin')).Length -gt 0
        $originalReady = (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin') -PathType Leaf) -and
            (Get-Item -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin')).Length -gt 0
        $activeModelName = $MochizukiActiveModel
        if (-not $activeModelName -and $asiIniFresh) {
            if ($networksExplicit) {
                foreach ($candidate in @('small', 'experimental', 'original', 'int4', 'optimized')) {
                    if ($MochizukiNetworks -notcontains $candidate) { continue }
                    $ready = ($candidate -eq 'small' -and $smallReady) -or
                        ($candidate -eq 'experimental' -and $experimentalReady) -or
                        ($candidate -eq 'original' -and $originalReady) -or
                        (($candidate -in @('int4', 'optimized')) -and $int4Ready)
                    if ($ready) { $activeModelName = $candidate; break }
                }
            }
            if (-not $activeModelName -and $MochizukiModels -in @('small', 'experimental', 'original', 'int4', 'optimized')) {
                $activeModelName = $MochizukiModels
            }
            if (-not $activeModelName) {
                if ($smallReady) { $activeModelName = 'small' }
                elseif ($originalReady) { $activeModelName = 'original' }
            }
        }
        if ($activeModelName -eq 'experimental' -and -not $experimentalReady) {
            Fail 'The selected startup network CC_SMALL_FP8_OPTIMIZED is not available; generation did not complete.'
        }
        if ($activeModelName -in @('int4', 'optimized') -and -not $int4Ready) {
            Fail 'The selected startup network CC_SILVER_AARDWOLD_OPTIMIZED is not available; generation did not complete.'
        }
        if ($activeModelName -eq 'small' -and -not $smallReady) {
            Fail 'The selected startup network CC_SMALL_FP8 is not installed.'
        }
        if ($activeModelName -eq 'original' -and -not $originalReady) {
            Fail 'The selected startup network CC_SILVER_AARDWOLD is not installed.'
        }
        if ($activeModelName) {
            $networkName = switch ($activeModelName) {
                'small' { 'CC_SMALL_FP8' }
                'experimental' { 'CC_SMALL_FP8_OPTIMIZED' }
                'original' { 'CC_SILVER_AARDWOLD' }
                'int4' { 'CC_SILVER_AARDWOLD_OPTIMIZED' }
                'optimized' { 'CC_SILVER_AARDWOLD_OPTIMIZED' }
            }
            Set-IniSettings $asiIni 'Network' ([ordered]@{ 'Model' = $networkName })
            # With LayerN sections read_chain uses each layer's Network for the
            # running network; the first layer is the startup layer. Update that
            # layer too and leave the other layers untouched.
            $layerNumbers = @()
            foreach ($line in [IO.File]::ReadAllLines($asiIni)) {
                if ($line -match '^\s*\[Layer(\d+)\]\s*$') { $layerNumbers += [int]$Matches[1] }
            }
            if ($layerNumbers.Count -gt 0) {
                $firstLayer = $layerNumbers | Sort-Object | Select-Object -First 1
                Set-IniSettings $asiIni ("Layer" + $firstLayer) ([ordered]@{ 'Network' = $networkName })
            }
            $mochizukiActiveNetwork = $activeModelName
        }
    }
    # Migrate retired 0.0.9 network name CC_SMALL_FP8_EXPERIMENTAL -> CC_SMALL_FP8_OPTIMIZED in kept dlssnr-amd.ini.
    if (Test-Path -LiteralPath $asiIni -PathType Leaf) {
        $asiTextRaw = [System.IO.File]::ReadAllText($asiIni)
        if ($asiTextRaw -match '(?im)\bCC_SMALL_FP8_EXPERIMENTAL\b') {
            $asiTextMigrated = [regex]::Replace($asiTextRaw, '(?i)\bCC_SMALL_FP8_EXPERIMENTAL\b', 'CC_SMALL_FP8_OPTIMIZED')
            [System.IO.File]::WriteAllText($asiIni, $asiTextMigrated, [Text.UTF8Encoding]::new($false))
            Write-Host 'Migrated CC_SMALL_FP8_EXPERIMENTAL -> CC_SMALL_FP8_OPTIMIZED in dlssnr-amd.ini.' -ForegroundColor Cyan
        }
    }
    # On RDNA 4 schema 3, remove obsolete [CC_SMALL_FP8_OPTIMIZED] and [CC_SILVER_AARDWOLD_OPTIMIZED] sections.
    if ($isRdna4Schema3 -and (Test-Path -LiteralPath $asiIni -PathType Leaf)) {
        $asiLines = [System.IO.File]::ReadAllLines($asiIni, [System.Text.Encoding]::UTF8)
        $skipSec = $false
        $filteredLines = New-Object System.Collections.Generic.List[string]
        foreach ($ln in $asiLines) {
            if ($ln -match '^\s*\[([^\]]+)\]\s*$') {
                $skipSec = ($Matches[1].Trim() -in @('CC_SMALL_FP8_OPTIMIZED', 'CC_SILVER_AARDWOLD_OPTIMIZED'))
            }
            if (-not $skipSec) { [void]$filteredLines.Add($ln) }
        }
        [System.IO.File]::WriteAllLines($asiIni, $filteredLines, [System.Text.UTF8Encoding]::new($false))
        Write-Host 'Stripped RDNA 3 optimized-layer sections from dlssnr-amd.ini (RDNA 4).' -ForegroundColor Cyan
    }
    # Strip any UTF-8 BOM before dlssnr-amd.asi's native C++ INI parser reads it or
    # we mirror dlssnr-amd.default.ini.
    if (Test-Path -LiteralPath $asiIni -PathType Leaf) {
        $asiBytes = [System.IO.File]::ReadAllBytes($asiIni)
        if ($asiBytes.Length -ge 3 -and $asiBytes[0] -eq 0xEF -and $asiBytes[1] -eq 0xBB -and $asiBytes[2] -eq 0xBF) {
            $cleanBytes = New-Object byte[] ($asiBytes.Length - 3)
            [System.Array]::Copy($asiBytes, 3, $cleanBytes, 0, $cleanBytes.Length)
            [System.IO.File]::WriteAllBytes($asiIni, $cleanBytes)
        }
    }
    # Upstream keeps the resolved config as dlssnr-amd\dlssnr-amd.default.ini;
    # the ASI restores a deleted dlssnr-amd.ini from it. Mirror the current main
    # file so user edits and this install's choices are what gets restored.
    if ($asiTemplate -and (Test-Path -LiteralPath $asiIni -PathType Leaf)) {
        $asiDefault = Join-Path $game 'dlssnr-amd/dlssnr-amd.default.ini'
        try {
            Copy-Item -LiteralPath $asiIni -Destination $asiDefault -Force -ErrorAction Stop
        } catch {
            Write-Host "NOTE: could not write $asiDefault : $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }

    if ($wantSmall -and -not (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin'))) {
        Write-Host 'Mochizuki small model not installed. Run Mochizuki-Model.bat beside Setup.bat with your nvngx_dlssnr.dll, then run Setup again.' -ForegroundColor Yellow
    }
    if ($wantOriginal -and -not (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin'))) {
        Write-Host 'Mochizuki original model not installed. Run Mochizuki-Model.bat beside Setup.bat with your nvngx_dlssnr.dll, then run Setup again.' -ForegroundColor Yellow
    }
} elseif ($rtxBridgeManifestLines.Count -gt 0) {
    $asiManifest = Join-Path $game 'dlssnr-amd-install.txt'
    $manifestLines = New-Object System.Collections.Generic.List[string]
    $manifestLines.Add("# Files installed by OptScaler(NR) ($InstallMode); models are not listed.")
    foreach ($rLine in $rtxBridgeManifestLines) { $manifestLines.Add($rLine) }
    [System.IO.File]::WriteAllText($asiManifest, (($manifestLines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))
}

# The staged extraction is only needed until the models are installed.
if ($mochizukiModelStage -and (Test-Path -LiteralPath $mochizukiModelStage)) {
    Remove-Item -LiteralPath $mochizukiModelStage -Recurse -Force -ErrorAction SilentlyContinue
    $mochizukiModelStage = $null
}

$targetNetworkModel = if ($MochizukiModels -in @('original', 'int4') -or $MochizukiActiveModel -in @('original', 'int4')) { 0 } else { 1 }
if ($isOptiMode -and (Test-Path -LiteralPath $gameIni -PathType Leaf)) {
    if (-not $installMochizuki) {
        $asiPluginDirs = @((Join-Path $game 'OptiScaler/plugins'))
        try {
            $customPlugDir = Get-PluginsTargetDirectory $game $gameIni
            if ($customPlugDir -and $asiPluginDirs -notcontains $customPlugDir) { $asiPluginDirs += $customPlugDir }
        } catch { }
        foreach ($pDir in $asiPluginDirs) {
            $staleAsi = Join-Path $pDir 'dlssnr-amd.asi'
            if (Test-Path -LiteralPath $staleAsi -PathType Leaf) {
                if (Remove-PluginFileChecked $staleAsi) {
                    Write-Host 'Removed dlssnr-amd.asi because Neural Rendering was unchecked.' -ForegroundColor DarkGray
                }
            }
        }
    }
    Set-IniSettings $gameIni 'Plugins' ([ordered]@{ 'LoadAsiPlugins' = 'true' })
    Set-IniSettings $gameIni 'Log' ([ordered]@{ 'LogToFile' = 'true'; 'LogLevel' = '2'; 'LogAsync' = 'true'; 'LogAsyncThreads' = '1' }) -OnlyMissing
    $logToFileVal = Get-IniSetting $gameIni 'Log' 'LogToFile'
    if ($logToFileVal -and ($logToFileVal.Trim() -ieq 'true')) {
        $asyncPatch = [ordered]@{}
        $logAsyncVal = Get-IniSetting $gameIni 'Log' 'LogAsync'
        if ([string]::IsNullOrWhiteSpace($logAsyncVal) -or ($logAsyncVal.Trim() -match '^(?i)auto(?:\s*[;#].*)?$')) {
            $asyncPatch['LogAsync'] = 'true'
        }
        $logAsyncThreadsVal = Get-IniSetting $gameIni 'Log' 'LogAsyncThreads'
        if ([string]::IsNullOrWhiteSpace($logAsyncThreadsVal) -or ($logAsyncThreadsVal.Trim() -match '^(?i)auto(?:\s*[;#].*)?$')) {
            $asyncPatch['LogAsyncThreads'] = '1'
        }
        if ($asyncPatch.Count -gt 0) {
            Set-IniSettings $gameIni 'Log' $asyncPatch
        }
    }
    if ($installMochizuki) {
        $fgKey = Get-IniSetting $gameIni 'Menu' 'FGShortcutKey'
        if ([string]::IsNullOrWhiteSpace($fgKey) -or $fgKey -eq 'auto' -or $fgKey -eq '35' -or $fgKey -eq '0x23') {
            Set-IniSettings $gameIni 'Menu' ([ordered]@{ 'FGShortcutKey' = '-1' })
            Write-Host 'Set [Menu] FGShortcutKey=-1 because NR Control uses End. A custom FG key is preserved.' -ForegroundColor Green
        }
    }
    Write-Host "Updated official OptiScaler.ini ([Plugins] LoadAsiPlugins=true, [Log] LogToFile=true, LogAsync=true, LogAsyncThreads=1)" -ForegroundColor Green
}
# --- Optional OptiPatcher (DLSS Spoofing Enhancement / OptiScaler native feature) ---
# Shared installer core: fetch the latest rolling release within a deadline, validate the PE and
# install it; fall back to the bundled offline copy when the network is unavailable or the download
# is invalid. Returns $true when an OptiPatcher.asi was installed into the game.
function Install-OptiPatcherPlugin {
    param([int]$TimeoutSec)

    $optiPatcherUrl = 'https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi'
    $tempDownload = [IO.Path]::GetTempFileName()
    $downloadSucceeded = $false
    if ($env:OPTISCALER_NO_NETWORK -ne '1') {
        Write-Host "Attempting to download latest OptiPatcher.asi (timeout: ${TimeoutSec}s)..." -ForegroundColor Cyan
        try {
            $curlCmd = Get-Command 'curl.exe' -ErrorAction SilentlyContinue
            if ($curlCmd) {
                # -f / --fail ensures non-zero exit on HTTP 4xx/5xx; Test-ValidPePlugin ensures valid PE
                & curl.exe -f -s -S -L --connect-timeout 10 --max-time $TimeoutSec -o $tempDownload $optiPatcherUrl 2>$null
                if ($LASTEXITCODE -eq 0 -and (Test-ValidPePlugin $tempDownload)) {
                    $downloadSucceeded = $true
                }
            }
        } catch { }
        if (-not $downloadSucceeded) {
            try {
                [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072
                $req = [System.Net.HttpWebRequest]::Create($optiPatcherUrl)
                $req.Timeout = $TimeoutSec * 1000
                $req.ReadWriteTimeout = $TimeoutSec * 1000
                $req.UserAgent = 'OptScaler-Setup'
                $resp = $req.GetResponse()
                try {
                    $stream = $resp.GetResponseStream()
                    try {
                        $fs = [IO.File]::Create($tempDownload)
                        try { $stream.CopyTo($fs) }
                        finally { $fs.Dispose() }
                    } finally { $stream.Dispose() }
                } finally { $resp.Dispose() }
                if (Test-ValidPePlugin $tempDownload) {
                    $downloadSucceeded = $true
                }
            } catch { }
        }
    }

    # Resolve plugins destination following host [Plugins] Path resolution
    $targetPluginsDir = Get-PluginsTargetDirectory $game $gameIni
    $targetPluginFile = Join-Path $targetPluginsDir 'OptiPatcher.asi'
    $gameFullPrefix = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'
    $displayDest = if ($targetPluginFile.StartsWith($gameFullPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        $targetPluginFile.Substring($gameFullPrefix.Length)
    } else {
        $targetPluginFile
    }

    function Install-OptiPatcherFile([string]$sourcePath) {
        if ([IO.Path]::GetFullPath($targetPluginFile).StartsWith($gameFullPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            $rel = [IO.Path]::GetFullPath($targetPluginFile).Substring($gameFullPrefix.Length)
            Install-One $sourcePath $rel
        } else {
            if (-not (Test-Path -LiteralPath $targetPluginsDir -PathType Container)) {
                [void][IO.Directory]::CreateDirectory($targetPluginsDir)
            }
            Copy-Item -LiteralPath $sourcePath -Destination $targetPluginFile -Force
            $extFull = [IO.Path]::GetFullPath($targetPluginFile)
            if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
            $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $extFull).ToLowerInvariant(), $extFull))
        }
    }

    $installed = $false
    if ($downloadSucceeded) {
        Write-Host 'Downloaded latest OptiPatcher.asi successfully.' -ForegroundColor Green
        # Cache PE-validated download in the launcher updates cache (never mutate the immutable bundled copy)
        foreach ($updRoot in @(Get-LauncherUpdatesRoots)) {
            if ([string]::IsNullOrWhiteSpace($updRoot)) { continue }
            try {
                if (-not (Test-Path -LiteralPath $updRoot -PathType Container)) {
                    [void][IO.Directory]::CreateDirectory($updRoot)
                }
                $updItem = Get-Item -LiteralPath $updRoot -Force -ErrorAction SilentlyContinue
                if ($updItem -and ($updItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
                $cacheAsi = Join-Path $updRoot 'OptiPatcher.asi'
                $cacheMeta = Join-Path $updRoot 'OptiPatcher.meta.json'
                $existingAsi = if (Test-Path -LiteralPath $cacheAsi) { Get-Item -LiteralPath $cacheAsi -Force -ErrorAction SilentlyContinue } else { $null }
                if ($existingAsi -and ($existingAsi.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
                $existingMeta = if (Test-Path -LiteralPath $cacheMeta) { Get-Item -LiteralPath $cacheMeta -Force -ErrorAction SilentlyContinue } else { $null }
                if ($existingMeta -and ($existingMeta.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
                Copy-Item -LiteralPath $tempDownload -Destination $cacheAsi -Force
                $nowUtc = [DateTime]::UtcNow
                $unixNow = [long][Math]::Floor(($nowUtc - [DateTime]::SpecifyKind([DateTime]'1970-01-01', [DateTimeKind]::Utc)).TotalSeconds)
                $metaJson = ([ordered]@{
                    version = ('rolling-' + $nowUtc.ToString('yyyy-MM-dd'))
                    updated = $nowUtc.ToString('yyyy-MM-dd')
                    sha256 = (Get-Sha256 $cacheAsi).ToLowerInvariant()
                    downloadedAt = $unixNow
                } | ConvertTo-Json -Compress)
                $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
                [IO.File]::WriteAllText($cacheMeta, $metaJson, $utf8NoBom)
                Write-Host "Updated launcher OptiPatcher cache: $cacheAsi" -ForegroundColor Green
                break
            } catch { }
        }
        Install-OptiPatcherFile $tempDownload
        $installed = $true
        Write-Host "Installed latest OptiPatcher.asi to: $displayDest" -ForegroundColor Green
    } else {
        Write-Host 'Network unavailable, timed out, or invalid download; using local OptiPatcher.asi copy.' -ForegroundColor Yellow
        Write-Host "If ineffective, download from https://github.com/optiscaler/OptiPatcher/releases and replace $displayDest" -ForegroundColor Yellow
        $bundledPlugin = $null
        foreach ($cand in @(
            (Join-Path $release 'OptiScaler\plugins\OptiPatcher.asi'),
            (Join-Path $release 'plugins\OptiPatcher.asi')
        )) {
            if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Test-ValidPePlugin $cand)) {
                $bundledPlugin = $cand
                break
            }
        }
        $cachedPlugin = $bundledPlugin
        foreach ($updRoot in @(Get-LauncherUpdatesRoots)) {
            if ([string]::IsNullOrWhiteSpace($updRoot)) { continue }
            $launcherCached = Join-Path $updRoot 'OptiPatcher.asi'
            if ((Test-Path -LiteralPath $launcherCached -PathType Leaf) -and (Test-ValidPePlugin $launcherCached)) {
                $useLauncherCache = $true
                if ($bundledPlugin) {
                    try {
                        $cachedMtime = (Get-Item -LiteralPath $launcherCached).LastWriteTimeUtc
                        $bundledMtime = (Get-Item -LiteralPath $bundledPlugin).LastWriteTimeUtc
                        if ($cachedMtime.AddSeconds(60) -lt $bundledMtime) { $useLauncherCache = $false }
                    } catch { }
                }
                if ($useLauncherCache) {
                    $cachedPlugin = $launcherCached
                    break
                }
            }
        }
        if ($cachedPlugin) {
            Install-OptiPatcherFile $cachedPlugin
            $installed = $true
            Write-Host "Installed local OptiPatcher.asi to: $displayDest" -ForegroundColor Green
        } else {
            Write-Host 'WARN: Bundled offline OptiPatcher.asi not found in package.' -ForegroundColor Yellow
        }
    }

    if (Test-Path -LiteralPath $tempDownload) {
        try { Remove-Item -LiteralPath $tempDownload -Force } catch { }
    }

    return $installed
}

$installedOptiPatcher = $false
$isInteractiveUser = $isOptiMode -and (-not $isRtxRemixMc) -and (-not $NonInteractive) -and (-not [Console]::IsInputRedirected -or [Console]::In.Peek() -ge 0)
if ($isOptiMode -and -not $isRtxRemixMc) {
    if ($launcherDecisions) {
        $isInteractiveUser = $false
        if ([string]$launcherDecisions.optiPatcher -eq 'install') {
            Write-Host 'DecisionJson requested OptiPatcher; fetching latest with bundled fallback (30s deadline).' -ForegroundColor Cyan
            $installedOptiPatcher = Install-OptiPatcherPlugin 30
        }
    }
    if ($isInteractiveUser) {
        Write-Host ''
        Write-Host '===================================================' -ForegroundColor Cyan
        Write-Host 'OptiPatcher (DLSS Spoofing Enhancement / Native ASI Plugin)' -ForegroundColor Yellow
        Write-Host 'Unlocks native DLSS / DLSS-FG options in 270+ supported games without spoofing overhead.' -ForegroundColor Gray
        Write-Host 'More info: https://github.com/optiscaler/OptiPatcher' -ForegroundColor Gray
        Write-Host '---------------------------------------------------' -ForegroundColor Gray
        Write-Host 'Install OptiPatcher (DLSS Spoofing Enhancement)?' -ForegroundColor Yellow
        Write-Host '  [1] Yes (Recommended: fetch latest release or use bundled offline version)'
        Write-Host '  [2] No  (Skip)'

        $optiPatcherChoice = $false
        $maxAttempts = if ([Console]::IsInputRedirected) { 1 } else { 5 }
        $attempts = 0
        while ($attempts -lt $maxAttempts) {
            $attempts++
            $rawAns = Read-Host 'Enter choice [1/2] (Default: 1)'
            $ans = if ($null -ne $rawAns) { $rawAns.Trim() } else { '' }
            if ([string]::IsNullOrWhiteSpace($ans) -or $ans -eq '1' -or $ans -match '^(?i)y(es)?$') {
                $optiPatcherChoice = $true
                break
            } elseif ($ans -eq '2' -or $ans -match '^(?i)n(o)?$') {
                $optiPatcherChoice = $false
                break
            } else {
                Write-Host 'Invalid choice. Enter 1 or 2 (or press Enter for default [1]).' -ForegroundColor Yellow
            }
        }

        if ($optiPatcherChoice) {
            $installedOptiPatcher = Install-OptiPatcherPlugin 60
        }
    }

    # ASI plugins are on by default: an ASI component is part of this product, so the install
    # always writes true, overriding an explicit false in the game ini on purpose. Users who do
    # not want it can set false by hand afterwards; the launcher no longer exposes a toggle.
    if (Test-Path -LiteralPath $gameIni -PathType Leaf) {
        Set-IniSettings $gameIni 'Plugins' ([ordered]@{ 'LoadAsiPlugins' = 'true' })
        Write-Host 'Enabled LoadAsiPlugins=true in OptiScaler.ini.' -ForegroundColor Green
    }

    # Ensure the resolved plugins directory always exists in the game folder and copy any
    # user-supplied custom .asi / .ini files placed in the package's plugins\ directory before Setup.
    try {
        $resolvedPluginsDir = Get-PluginsTargetDirectory $game $gameIni
        if (-not (Test-Path -LiteralPath $resolvedPluginsDir -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($resolvedPluginsDir)
        }
        $gameFullPrefix = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'
        foreach ($srcPluginDir in @((Join-Path $release 'OptiScaler\plugins'), (Join-Path $release 'plugins'))) {
            if (-not (Test-Path -LiteralPath $srcPluginDir -PathType Container)) { continue }
            if ([IO.Path]::GetFullPath($srcPluginDir).TrimEnd('\', '/') -ieq [IO.Path]::GetFullPath($resolvedPluginsDir).TrimEnd('\', '/')) { continue }
            Get-ChildItem -LiteralPath $srcPluginDir -File -ErrorAction SilentlyContinue | Where-Object {
                $_.Name -notmatch '(?i)^(OptiPatcher.*|dlssnr-amd|otterrr|openrr|openrr-amd|opensr-amd|CameraFilters|AmdSpoofing)\.asi$' -and
                    $_.Name -notin @('README.txt', 'OptScaler-NR-plugins-README.txt') -and
                    $_.Extension -in @('.asi', '.ini', '.txt', '.json')
            } | ForEach-Object {
                $destFile = Join-Path $resolvedPluginsDir $_.Name
                if ($_.Extension -ine '.asi' -and (Test-Path -LiteralPath $destFile)) {
                    Write-Host "Keeping existing plugin configuration: $destFile"
                    return
                }
                if ([IO.Path]::GetFullPath($destFile).StartsWith($gameFullPrefix, [StringComparison]::OrdinalIgnoreCase)) {
                    $rel = [IO.Path]::GetFullPath($destFile).Substring($gameFullPrefix.Length)
                    Install-One $_.FullName $rel
                } else {
                    Copy-Item -LiteralPath $_.FullName -Destination $destFile -Force
                }
            }
        }
    } catch {
        Write-Host "NOTE: could not initialize plugins folder: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

# OtterRR (formerly OpenRR-ASI) plugin (OtterRR.asi + OtterRR.ini + OtterRR/{shaders,shaders-gfx11,aco,patches,lang,tools} + optional nvngx_dlssd.dll 310.9.1 / 310.9.16; legacy openrr-amd layout fallback)
$openRrPluginDir = try { Get-PluginsTargetDirectory $game $gameIni } catch { Join-Path $game 'OptiScaler\plugins' }
$gameFullPrefixForRr = [IO.Path]::GetFullPath($game).TrimEnd('\', '/') + '\'

if ($wantOpenRr) {
    $openRrAsiSrc = $null
    $openRrAsiCands = @()
    if ($openRrLayoutV2) {
        if ($hotOpenRrRoot) {
            $openRrAsiCands += @((Join-Path $hotOpenRrRoot 'OptiScaler\plugins\OtterRR.asi'), (Join-Path $hotOpenRrRoot 'OtterRR.asi'))
        }
        $openRrAsiCands += @(
            (Join-Path $release 'OptiScaler\plugins\OtterRR.asi'),
            (Join-Path $Root 'OptiScaler\plugins\OtterRR.asi'),
            (Join-Path $release 'plugins\OtterRR.asi'),
            (Join-Path $Root 'OtterRR.asi')
        )
    } else {
        if ($hotOpenRrRoot) {
            $openRrAsiCands += @(
                (Join-Path $hotOpenRrRoot 'OptiScaler\plugins\OtterRR.asi'),
                (Join-Path $hotOpenRrRoot 'OtterRR.asi'),
                (Join-Path $hotOpenRrRoot 'OptiScaler\plugins\openrr-amd.asi'),
                (Join-Path $hotOpenRrRoot 'openrr-amd.asi')
            )
        }
        $openRrAsiCands += @(
            (Join-Path $release 'OptiScaler\plugins\OtterRR.asi'),
            (Join-Path $Root 'OptiScaler\plugins\OtterRR.asi'),
            (Join-Path $release 'OptiScaler\plugins\openrr-amd.asi'),
            (Join-Path $Root 'OptiScaler\plugins\openrr-amd.asi'),
            (Join-Path $release 'plugins\openrr-amd.asi'),
            (Join-Path $Root 'openrr-amd.asi'),
            (Join-Path $release 'OptiScaler\plugins\openrr.asi'),
            (Join-Path $Root 'OptiScaler\plugins\openrr.asi'),
            (Join-Path $release 'plugins\openrr.asi'),
            (Join-Path $Root 'openrr.asi')
        )
    }
    foreach ($cand in $openRrAsiCands) {
        if (Test-Path -LiteralPath $cand -PathType Leaf) { $openRrAsiSrc = $cand; break }
    }
    if ($openRrAsiSrc -and ([IO.Path]::GetFileName($openRrAsiSrc) -ieq 'OtterRR.asi')) {
        $openRrLayoutV2 = $true
    }
    $openRrAsiName = if ($openRrLayoutV2) { 'OtterRR.asi' } else { 'openrr-amd.asi' }
    if (-not (Test-Path -LiteralPath $openRrPluginDir -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($openRrPluginDir)
    }
    $openRrTargetFull = [IO.Path]::GetFullPath((Join-Path $openRrPluginDir $openRrAsiName))
    $openRrTargetRel = if ($openRrTargetFull.StartsWith($gameFullPrefixForRr, [StringComparison]::OrdinalIgnoreCase)) {
        $openRrTargetFull.Substring($gameFullPrefixForRr.Length)
    } else { $null }
    # Remove any stale/legacy ASI copies (including openrr-amd.asi when upgrading to OtterRR.asi)
    # to prevent OptiScaler from dual-loading both plugins.
    foreach ($staleAsiPath in @(
        (Join-Path $openRrPluginDir 'OtterRR.asi'),
        (Join-Path $openRrPluginDir 'openrr-amd.asi'),
        (Join-Path $openRrPluginDir 'openrr.asi'),
        (Join-Path $game 'OptiScaler\plugins\OtterRR.asi'),
        (Join-Path $game 'OptiScaler\plugins\openrr-amd.asi'),
        (Join-Path $game 'OptiScaler\plugins\openrr.asi'),
        (Join-Path $game 'plugins\OtterRR.asi'),
        (Join-Path $game 'plugins\openrr-amd.asi'),
        (Join-Path $game 'plugins\openrr.asi')
    )) {
        if ([IO.Path]::GetFullPath($staleAsiPath) -ine $openRrTargetFull -and (Test-Path -LiteralPath $staleAsiPath -PathType Leaf)) {
            if (Remove-PluginFileChecked $staleAsiPath) {
                Write-Host "Removed stale/legacy RR plugin ($staleAsiPath)." -ForegroundColor Cyan
            }
        }
    }
    if ($openRrAsiSrc) {
        if (Test-ValidPePlugin $openRrAsiSrc) {
            if ($openRrTargetRel) {
                Install-One $openRrAsiSrc $openRrTargetRel
                Write-Host "Installed OtterRR ASI plugin ($openRrTargetRel)." -ForegroundColor Green
            } else {
                Copy-Item -LiteralPath $openRrAsiSrc -Destination $openRrTargetFull -Force
                if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
                $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $openRrTargetFull).ToLowerInvariant(), $openRrTargetFull))
                Write-Host "Installed OtterRR ASI plugin ($openRrTargetFull)." -ForegroundColor Green
            }
        } else {
            if (Test-Path -LiteralPath $openRrTargetFull -PathType Leaf) {
                [void](Remove-PluginFileChecked $openRrTargetFull)
            }
            Write-Host "NOTE: $openRrAsiName is currently a 0-byte placeholder; skipped copying empty .asi into plugins directory." -ForegroundColor Cyan
        }
    }
    # OtterRR / OpenRR v0.1.7.1plus+ registers natively via OptiScaler Plugin API v3 and no longer uses openrr-ngx-host.dll.
    # Proactively remove any legacy openrr-ngx-host.dll left over from <= v0.1.7plus6 upgrades.
    foreach ($staleHostPath in @(
        (Join-Path $openRrPluginDir 'openrr-ngx-host.dll'),
        (Join-Path $game 'OptiScaler\plugins\openrr-ngx-host.dll'),
        (Join-Path $game 'plugins\openrr-ngx-host.dll'),
        (Join-Path $game 'openrr-ngx-host.dll')
    )) {
        if (Test-Path -LiteralPath $staleHostPath -PathType Leaf) {
            if (Remove-PluginFileChecked $staleHostPath) {
                Write-Host "Removed legacy openrr-ngx-host.dll ($staleHostPath)." -ForegroundColor Cyan
            }
        }
    }
    $openRrIniCands = @()
    if ($openRrLayoutV2) {
        if ($hotOpenRrRoot) { $openRrIniCands += @((Join-Path $hotOpenRrRoot 'OtterRR.ini'), (Join-Path $hotOpenRrRoot 'OptiScaler\OtterRR.ini')) }
        $openRrIniCands += @((Join-Path $release 'OtterRR.ini'), (Join-Path $Root 'OtterRR.ini'))
    } else {
        if ($hotOpenRrRoot) { $openRrIniCands += @((Join-Path $hotOpenRrRoot 'openrr-amd.ini'), (Join-Path $hotOpenRrRoot 'OptiScaler\openrr-amd.ini')) }
        $openRrIniCands += @((Join-Path $release 'openrr-amd.ini'), (Join-Path $Root 'openrr-amd.ini'))
    }
    $openRrIniSrc = Find-FirstFile $openRrIniCands
    $gameOtterRrIni = Join-Path $game 'OtterRR.ini'
    $gameLegacyRrIni = Join-Path $game 'openrr-amd.ini'
    $stripUtf8Bom = {
        param([string]$iniFilePath)
        $rrIniBytes = [IO.File]::ReadAllBytes($iniFilePath)
        if ($rrIniBytes.Length -ge 3 -and $rrIniBytes[0] -eq 0xEF -and $rrIniBytes[1] -eq 0xBB -and $rrIniBytes[2] -eq 0xBF) {
            $cleanRrBytes = New-Object byte[] ($rrIniBytes.Length - 3)
            [Array]::Copy($rrIniBytes, 3, $cleanRrBytes, 0, $cleanRrBytes.Length)
            [IO.File]::WriteAllBytes($iniFilePath, $cleanRrBytes)
        }
    }
    if ($openRrLayoutV2) {
        $otterIniExisted = Test-Path -LiteralPath $gameOtterRrIni -PathType Leaf
        $legacyIniExisted = Test-Path -LiteralPath $gameLegacyRrIni -PathType Leaf
        $otterIniFresh = $overwriteIni -or ((-not $otterIniExisted) -and (-not $legacyIniExisted))
        if ($otterIniFresh -and $openRrIniSrc) {
            Copy-Item -LiteralPath $openRrIniSrc -Destination $gameOtterRrIni -Force
            if ($overwriteIni -and $legacyIniExisted) {
                Remove-Item -LiteralPath $gameLegacyRrIni -Force -ErrorAction SilentlyContinue
            }
            Write-Host $(if ($otterIniExisted) { 'Replaced OtterRR.ini with the package file.' } else { 'Installed OtterRR.ini.' }) -ForegroundColor Green
            if ($asiMenuLanguage -eq 'zh-CN') {
                Set-IniSettings $gameOtterRrIni 'OtterRR' ([ordered]@{ 'Language' = 'zh-CN' })
            }
        } elseif ($otterIniExisted) {
            & $stripUtf8Bom $gameOtterRrIni
            if ($asiMenuLanguage -eq 'zh-CN') {
                Set-IniSettings $gameOtterRrIni 'OtterRR' ([ordered]@{ 'Language' = 'zh-CN' }) -OnlyMissing
            }
        } elseif ($legacyIniExisted) {
            # Preserve legacy openrr-amd.ini without shadowing it with a fresh OtterRR.ini; OtterRR falls back to reading it.
            & $stripUtf8Bom $gameLegacyRrIni
            if ($asiMenuLanguage -eq 'zh-CN') {
                Set-IniSettings $gameLegacyRrIni 'OpenRR' ([ordered]@{ 'Language' = 'zh-CN' }) -OnlyMissing
            }
            Write-Host 'Preserved existing legacy openrr-amd.ini (OtterRR reads it automatically).' -ForegroundColor Cyan
        }
    } else {
        $openRrIniExisted = Test-Path -LiteralPath $gameLegacyRrIni -PathType Leaf
        $openRrIniFresh = (-not $openRrIniExisted) -or $overwriteIni
        if ($openRrIniFresh -and $openRrIniSrc) {
            Copy-Item -LiteralPath $openRrIniSrc -Destination $gameLegacyRrIni -Force
            Write-Host $(if ($openRrIniExisted) { 'Replaced openrr-amd.ini with the package file.' } else { 'Installed openrr-amd.ini.' }) -ForegroundColor Green
        } elseif ($openRrIniExisted) {
            & $stripUtf8Bom $gameLegacyRrIni
        }
        if ($asiMenuLanguage -eq 'zh-CN' -and (Test-Path -LiteralPath $gameLegacyRrIni -PathType Leaf)) {
            if ($openRrIniFresh) {
                Set-IniSettings $gameLegacyRrIni 'OpenRR' ([ordered]@{ 'Language' = 'zh-CN' })
            } else {
                Set-IniSettings $gameLegacyRrIni 'OpenRR' ([ordered]@{ 'Language' = 'zh-CN' }) -OnlyMissing
            }
        }
    }
    Set-OpenRrSpoof $gameIni $(if ($OpenRrSpoof -eq 'full') { 'full' } else { 'auto' }) $game
    $rrDirName = if ($openRrLayoutV2) { 'OtterRR' } else { 'openrr-amd' }
    $rrDir = Join-Path $game $rrDirName
    if ($openRrAssetsSrc -or $openRrShadersSrc) {
        if (-not $userDlssd) {
            foreach ($cand in @((Join-Path $Root 'nvngx_dlssd.dll'), (Join-Path $release 'nvngx_dlssd.dll'), (Join-Path $Root 'OtterRR\nvngx_dlssd.dll'), (Join-Path $Root 'openrr-amd\nvngx_dlssd.dll'), (Join-Path $Root 'opennr-rr\nvngx_dlssd.dll'), (Join-Path $game 'OtterRR\nvngx_dlssd.dll'), (Join-Path $game 'openrr-amd\nvngx_dlssd.dll'), (Join-Path $game 'opennr-rr\nvngx_dlssd.dll'), (Join-Path $game 'nvngx_dlssd.dll'))) {
                if (Test-SupportedOpenRrDlssdVersion $cand) {
                    $userDlssd = $cand
                    break
                }
            }
        }
        $gameRootDlssd = Join-Path $game 'nvngx_dlssd.dll'
        $staleRrDlssd = $false
        $rrDlssdStage = $null
        foreach ($existingRrDlssd in @(
            (Join-Path $game 'OtterRR\nvngx_dlssd.dll'),
            (Join-Path $game 'openrr-amd\nvngx_dlssd.dll')
        )) {
            if (Test-Path -LiteralPath $existingRrDlssd -PathType Leaf) {
                if (Test-SupportedOpenRrDlssdVersion $existingRrDlssd) {
                    try {
                        $rrDlssdStage = Join-Path $game ('.openrr-dlssd-' + [guid]::NewGuid().ToString('N') + '.dll')
                        Move-Item -LiteralPath $existingRrDlssd -Destination $rrDlssdStage -Force -ErrorAction Stop
                        $staleRrDlssd = $false
                        if ($userDlssd -and ([IO.Path]::GetFullPath($userDlssd) -ieq [IO.Path]::GetFullPath($existingRrDlssd))) {
                            $userDlssd = $rrDlssdStage
                        }
                        break
                    } catch {
                        $rrDlssdStage = $null
                    }
                } elseif (-not $rrDlssdStage) {
                    $staleRrDlssd = $true
                }
            }
        }
        $gameHasRootDlssd31091 = $false
        if ((-not $staleRrDlssd) -and (-not (Test-Path -LiteralPath (Join-Path $game '_storage_') -PathType Container)) -and (Test-SupportedOpenRrDlssdVersion $gameRootDlssd)) {
            $gameHasRootDlssd31091 = $true
        }
        $legacyOpenRrManifest = Join-Path $game 'openrr-shaders-install.txt'
        try {
            Remove-OwnedTreeSafe (Join-Path $game 'OtterRR')
            Remove-OwnedTreeSafe (Join-Path $game 'openrr-amd')
            Remove-OwnedTreeSafe (Join-Path $game 'opennr-rr')
            if (Test-Path -LiteralPath $legacyOpenRrManifest -PathType Leaf) {
                Remove-Item -LiteralPath $legacyOpenRrManifest -Force -ErrorAction SilentlyContinue
            }
            [void][IO.Directory]::CreateDirectory($rrDir)
            if ($openRrAssetsSrc -and (Test-Path -LiteralPath $openRrAssetsSrc -PathType Container)) {
                $assetsPrefix = [IO.Path]::GetFullPath($openRrAssetsSrc).TrimEnd('\', '/')
                foreach ($file in @(Get-LmxxfUnlinkedFiles $openRrAssetsSrc)) {
                    if ($file.Name -ieq 'nvngx_dlssd.dll') { continue }
                    if ($keep.ContainsKey($file.Name)) { continue }
                    $subRel = $file.FullName.Substring($assetsPrefix.Length).TrimStart('\', '/')
                    $dst = Join-Path $rrDir $subRel
                    $dstParent = Split-Path -Parent $dst
                    if ($dstParent) { [void][IO.Directory]::CreateDirectory($dstParent) }
                    Copy-Item -LiteralPath $file.FullName -Destination $dst -Force
                }
            } else {
                foreach ($source in @(@{ Path = $openRrShadersSrc; Name = 'shaders' }, @{ Path = $openRrShadersGfx11Src; Name = 'shaders-gfx11' })) {
                    if (-not $source.Path) { continue }
                    $dstDir = Join-Path $rrDir $source.Name
                    [void][IO.Directory]::CreateDirectory($dstDir)
                    foreach ($file in Get-ChildItem -LiteralPath $source.Path -Filter '*.spv' -File) {
                        if ($keep.ContainsKey($file.Name)) { continue }
                        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $dstDir $file.Name) -Force
                    }
                }
            }
            $rrCjkFontDst = Join-Path $rrDir 'lang\fonts\NotoSansCJKsc-Regular.ttf'
            if (-not (Test-Path -LiteralPath $rrCjkFontDst -PathType Leaf)) {
                $sharedCjkFontSrc = Find-DlssnrPkgFile 'dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'
                if (-not $sharedCjkFontSrc) {
                    $sharedCjkFontSrc = Find-FirstFile @((Join-Path $game 'dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'))
                }
                if ($sharedCjkFontSrc) {
                    $rrCjkFontDir = Split-Path -Parent $rrCjkFontDst
                    if ($rrCjkFontDir) { [void][IO.Directory]::CreateDirectory($rrCjkFontDir) }
                    Copy-Item -LiteralPath $sharedCjkFontSrc -Destination $rrCjkFontDst -Force
                }
            }
            if ($gameHasRootDlssd31091) {
                Write-Host "Using game-bundled nvngx_dlssd.dll (310.9.1 / 310.9.16) beside OptiScaler; skipped redundant copy into $rrDirName\." -ForegroundColor Green
            } elseif ($rrDlssdStage -and (Test-Path -LiteralPath $rrDlssdStage -PathType Leaf)) {
                Move-Item -LiteralPath $rrDlssdStage -Destination (Join-Path $rrDir 'nvngx_dlssd.dll') -Force -ErrorAction Stop
                $rrDlssdStage = $null
                Write-Host "Reused existing $rrDirName\nvngx_dlssd.dll (310.9.1 / 310.9.16)." -ForegroundColor Green
            } elseif ($userDlssd) {
                Install-One $userDlssd "$rrDirName\nvngx_dlssd.dll"
                Write-Host "Installed user-supplied nvngx_dlssd.dll (310.9.1 / 310.9.16) into $rrDirName\nvngx_dlssd.dll." -ForegroundColor Green
            }
            Write-Host "Installed OtterRR resources ($rrDirName\shaders, shaders-gfx11, aco, lang$(if ($openRrLayoutV2) { ', patches, tools' } else { '' }))." -ForegroundColor Green
        } finally {
            if ($rrDlssdStage -and (Test-Path -LiteralPath $rrDlssdStage -PathType Leaf)) {
                Remove-Item -LiteralPath $rrDlssdStage -Force -ErrorAction SilentlyContinue
            }
        }
    }
} else {
    if ($isOptiMode -and $priorOpenRrInstalled) { Set-OpenRrSpoof $gameIni 'reset' } # OtterRR was installed before: hand spoofing back.
    foreach ($stalePluginAsi in @(
        (Join-Path $openRrPluginDir 'OtterRR.asi'),
        (Join-Path $openRrPluginDir 'openrr-amd.asi'),
        (Join-Path $openRrPluginDir 'openrr.asi'),
        (Join-Path $openRrPluginDir 'openrr-ngx-host.dll')
    )) {
        if (Test-Path -LiteralPath $stalePluginAsi -PathType Leaf) {
            [void](Remove-PluginFileChecked $stalePluginAsi)
        }
    }
    foreach ($staleRr in @('OptiScaler\plugins\OtterRR.asi', 'OptiScaler\plugins\openrr.asi', 'OptiScaler\plugins\openrr-amd.asi', 'OptiScaler\plugins\openrr-ngx-host.dll', 'plugins\OtterRR.asi', 'plugins\openrr.asi', 'plugins\openrr-amd.asi', 'plugins\openrr-ngx-host.dll', 'openrr-ngx-host.dll', 'OtterRR.ini', 'OtterRR.log', 'OtterRR.dred', 'OtterRR-crash.dmp', 'openrr-amd.ini', 'openrr-amd.log', 'openrr-amd.dred', 'openrr-amd-crash.dmp', 'openrr-control.bin', 'opennr_rr.log', 'OpenNrRrRuntime.dll', 'opennr_rr.dll', 'OptiScaler\OpenNrRrRuntime.dll', 'OptiScaler\opennr_rr.dll', 'openrr-shaders-install.txt')) {
        $stalePath = Join-Path $game $staleRr
        if (Test-Path -LiteralPath $stalePath -PathType Leaf) {
            Remove-Item -LiteralPath $stalePath -Force -ErrorAction SilentlyContinue
        }
    }
    Remove-OwnedTreeSafe (Join-Path $game 'OtterRR')
    Remove-OwnedTreeSafe (Join-Path $game 'openrr-amd')
    Remove-OwnedTreeSafe (Join-Path $game 'opennr-rr')

    Write-Host 'Removed/skipped OtterRR ASI plugin (unchecked).' -ForegroundColor Cyan
}

# OpenSR ASI plugin (opensr-amd.asi + opensr-amd/{shaders,shaders-gfx11,lang} + [Upscalers] Dx12Upscaler=OpenSR)
if ($wantOpenSr) {
    $openSrAsiSrc = $null
    $openSrAsiCands = @()
    if ($hotOpenSrRoot) {
        $openSrAsiCands += @((Join-Path $hotOpenSrRoot 'OptiScaler\plugins\opensr-amd.asi'), (Join-Path $hotOpenSrRoot 'opensr-amd.asi'))
    }
    $openSrAsiCands += @(
        (Join-Path $release 'OptiScaler\plugins\opensr-amd.asi'),
        (Join-Path $Root 'OptiScaler\plugins\opensr-amd.asi'),
        (Join-Path $release 'plugins\opensr-amd.asi'),
        (Join-Path $Root 'opensr-amd.asi')
    )
    foreach ($cand in $openSrAsiCands) {
        if (Test-Path -LiteralPath $cand -PathType Leaf) { $openSrAsiSrc = $cand; break }
    }
    if (-not (Test-Path -LiteralPath $openRrPluginDir -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($openRrPluginDir)
    }
    $openSrTargetFull = [IO.Path]::GetFullPath((Join-Path $openRrPluginDir 'opensr-amd.asi'))
    $openSrTargetRel = if ($openSrTargetFull.StartsWith($gameFullPrefixForRr, [StringComparison]::OrdinalIgnoreCase)) {
        $openSrTargetFull.Substring($gameFullPrefixForRr.Length)
    } else { $null }
    foreach ($staleSrAsi in @(
        (Join-Path $game 'OptiScaler\plugins\opensr-amd.asi'),
        (Join-Path $game 'plugins\opensr-amd.asi')
    )) {
        if ([IO.Path]::GetFullPath($staleSrAsi) -ine $openSrTargetFull -and (Test-Path -LiteralPath $staleSrAsi -PathType Leaf)) {
            [void](Remove-PluginFileChecked $staleSrAsi)
        }
    }
    if ($openSrAsiSrc -and (Test-ValidPePlugin $openSrAsiSrc)) {
        if ($openSrTargetRel) {
            Install-One $openSrAsiSrc $openSrTargetRel
            Write-Host "Installed OpenSR ASI plugin ($openSrTargetRel)." -ForegroundColor Green
        } else {
            Copy-Item -LiteralPath $openSrAsiSrc -Destination $openSrTargetFull -Force
            if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
            $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $openSrTargetFull).ToLowerInvariant(), $openSrTargetFull))
            Write-Host "Installed OpenSR ASI plugin ($openSrTargetFull)." -ForegroundColor Green
        }
    } else {
        Fail 'OpenSR ASI payload (opensr-amd.asi) is missing or invalid in this package.'
    }
    $openSrAssetsSrc = $null
    $srAssetCands = @()
    if ($hotOpenSrRoot) { $srAssetCands += (Join-Path $hotOpenSrRoot 'opensr-amd') }
    $srAssetCands += @((Join-Path $release 'opensr-amd'), (Join-Path $Root 'opensr-amd'))
    foreach ($cand in $srAssetCands) {
        if (Test-Path -LiteralPath (Join-Path $cand 'shaders') -PathType Container) { $openSrAssetsSrc = $cand; break }
    }
    if ($openSrAssetsSrc) {
        $srDir = Join-Path $game 'opensr-amd'
        $srDlssStage = $null
        $existingSrDlss = Join-Path $srDir 'nvngx_dlss.dll'
        try {
            if (Test-Path -LiteralPath $existingSrDlss -PathType Leaf) {
                $srDlssStage = Join-Path ([IO.Path]::GetTempPath()) ("opensr-dlss-" + [guid]::NewGuid().ToString('N') + '.dll')
                Copy-Item -LiteralPath $existingSrDlss -Destination $srDlssStage -Force -ErrorAction Stop
            }
            Remove-OwnedTreeSafe $srDir
            [void][IO.Directory]::CreateDirectory($srDir)
            Copy-Item -Path (Join-Path $openSrAssetsSrc '*') -Destination $srDir -Recurse -Force
            # Populate deduplicated CJK font into opensr-amd\lang\fonts\ so OpenSR menu renders CJK cleanly
            $srFontDst = Join-Path $srDir 'lang\fonts\NotoSansCJKsc-Regular.ttf'
            if (-not (Test-Path -LiteralPath $srFontDst -PathType Leaf)) {
                $sharedFontSrc = Find-DlssnrPkgFile 'dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'
                if ($sharedFontSrc) {
                    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $srFontDst))
                    Copy-Item -LiteralPath $sharedFontSrc -Destination $srFontDst -Force
                }
            }
            if ($srDlssStage -and (Test-Path -LiteralPath $srDlssStage -PathType Leaf)) {
                Move-Item -LiteralPath $srDlssStage -Destination (Join-Path $srDir 'nvngx_dlss.dll') -Force -ErrorAction Stop
                $srDlssStage = $null
                Write-Host 'Preserved existing opensr-amd\nvngx_dlss.dll.' -ForegroundColor Green
            }
            Write-Host 'Installed OpenSR resources (opensr-amd\shaders, shaders-gfx11, lang).' -ForegroundColor Green
        } finally {
            if ($srDlssStage -and (Test-Path -LiteralPath $srDlssStage -PathType Leaf)) {
                Remove-Item -LiteralPath $srDlssStage -Force -ErrorAction SilentlyContinue
            }
        }
    }
    if (Test-Path -LiteralPath $gameIni -PathType Leaf) {
        Set-IniSettings $gameIni 'Plugins' ([ordered]@{ 'LoadAsiPlugins' = 'true' })
        Set-IniSettings $gameIni 'Upscalers' ([ordered]@{ 'Dx12Upscaler' = 'OpenSR' })
        if ($asiMenuLanguage -eq 'zh-CN') {
            Set-IniSettings $gameIni 'Plugin.opensr-amd' ([ordered]@{ 'Language' = 'zh-CN' }) -OnlyMissing
        }
        Write-Host 'Configured OptiScaler.ini for OpenSR ([Plugins] LoadAsiPlugins=true, [Upscalers] Dx12Upscaler=OpenSR).' -ForegroundColor Green
    }
} else {
    foreach ($staleSrPlugin in @(
        (Join-Path $openRrPluginDir 'opensr-amd.asi'),
        (Join-Path $game 'OptiScaler\plugins\opensr-amd.asi'),
        (Join-Path $game 'plugins\opensr-amd.asi'),
        (Join-Path $game 'opensr-amd.log')
    )) {
        if (Test-Path -LiteralPath $staleSrPlugin -PathType Leaf) {
            [void](Remove-PluginFileChecked $staleSrPlugin)
        }
    }
    Remove-OwnedTreeSafe (Join-Path $game 'opensr-amd')
    if ($isOptiMode -and $priorOpenSrInstalled -and (Test-Path -LiteralPath $gameIni -PathType Leaf)) {
        $curDx12Up = Get-IniSetting $gameIni 'Upscalers' 'Dx12Upscaler'
        if ($curDx12Up -and $curDx12Up.Trim() -ieq 'OpenSR') {
            Set-IniSettings $gameIni 'Upscalers' ([ordered]@{ 'Dx12Upscaler' = 'auto' })
            Write-Host 'Reset [Upscalers] Dx12Upscaler from OpenSR back to auto in OptiScaler.ini.' -ForegroundColor Cyan
        }
    }
}

function Test-CameraFiltersUserStateFile([string]$fileName) {
    if ([string]::IsNullOrEmpty($fileName)) { return $false }
    if ($fileName -match '(?i)\.flag$') { return $true }
    if ($fileName -match '(?i)\.ini$' -and $fileName -notin @('catalog.ini', 'native50.ini')) { return $true }
    return $false
}

# Copy only the selected release's companion files. Never mirror/delete user settings.
function Copy-CameraFiltersData(
    [string]$source,
    [string]$target,
    [string]$relPrefix,
    [System.Collections.Generic.List[string]]$recordedRel,
    [bool]$recordExternalSha,
    [System.Collections.Generic.List[string]]$recordedExt
) {
    if (-not (Test-Path -LiteralPath $source -PathType Container)) { return }
    foreach ($dir in @($source, $target)) {
        if ([IO.Directory]::Exists($dir) -and ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing linked CameraFilters directory: $dir"
        }
    }
    if ([IO.Path]::GetFullPath($source) -ieq [IO.Path]::GetFullPath($target)) { return }
    [void][IO.Directory]::CreateDirectory($target)
    foreach ($entry in Get-ChildItem -LiteralPath $source -Force -ErrorAction Stop) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked CameraFilters entry: $entry" }
        $dest = Join-Path $target $entry.Name
        $childRel = if ($relPrefix) { $relPrefix + '/' + $entry.Name } else { $entry.Name }
        if ($entry.PSIsContainer) {
            Copy-CameraFiltersData $entry.FullName $dest $childRel $recordedRel $recordExternalSha $recordedExt
            continue
        }
        if ($entry.Name -match '(?i)\.(flag|log|dat|asi|exe|dmp)$' -or
            ($entry.Extension -ieq '.ini' -and $entry.Name -notin @('catalog.ini', 'native50.ini'))) { continue }
        if ([IO.File]::Exists($dest)) {
            $destAttrs = [IO.File]::GetAttributes($dest)
            if ($destAttrs -band [IO.FileAttributes]::ReparsePoint) { throw "Linked CameraFilters file: $dest" }
            if (-not (Test-FilesEqualFast $entry.FullName $dest)) {
                if ($destAttrs -band [IO.FileAttributes]::ReadOnly) {
                    [IO.File]::SetAttributes($dest, ($destAttrs -band (-bnot [IO.FileAttributes]::ReadOnly)))
                }
                # Replace the directory entry, not the contents of a potentially hard-linked runtime.
                $temp = Join-Path $target ([IO.Path]::GetRandomFileName())
                [IO.File]::Copy($entry.FullName, $temp)
                try { [IO.File]::Replace($temp, $dest, [NullString]::Value) }
                finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
            }
        } else {
            [IO.File]::Copy($entry.FullName, $dest)
        }
        if ($null -ne $recordedRel) { $recordedRel.Add($childRel) }
        if ($recordExternalSha -and $null -ne $recordedExt) {
            $recordedExt.Add(("{0}|{1}" -f (Get-Sha256 $dest).ToLowerInvariant(), [IO.Path]::GetFullPath($dest)))
        }
    }
}

function Prune-EmptyDirectoriesSafe([string]$dir, [string]$stopAt) {
    if (-not $dir -or -not (Test-Path -LiteralPath $dir -PathType Container)) { return }
    try {
        $dirFull = [IO.Path]::GetFullPath($dir).TrimEnd('\', '/')
        $stopFull = if ($stopAt) { [IO.Path]::GetFullPath($stopAt).TrimEnd('\', '/') } else { $null }
        $item = Get-Item -LiteralPath $dirFull -Force -ErrorAction SilentlyContinue
        if (-not $item -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return }
        foreach ($sub in Get-ChildItem -LiteralPath $dirFull -Directory -Force -ErrorAction SilentlyContinue) {
            if ($sub.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            Prune-EmptyDirectoriesSafe $sub.FullName $null
        }
        if (@(Get-ChildItem -LiteralPath $dirFull -Force -ErrorAction SilentlyContinue).Count -eq 0) {
            [IO.Directory]::Delete($dirFull, $false)
        }
        if ($stopFull -and $dirFull -ine $stopFull) {
            $cur = [IO.Path]::GetDirectoryName($dirFull)
            while ($cur -and $cur.TrimEnd('\', '/') -ine $stopFull) {
                $curItem = Get-Item -LiteralPath $cur -Force -ErrorAction SilentlyContinue
                if (-not $curItem -or ($curItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { break }
                if (@(Get-ChildItem -LiteralPath $cur -Force -ErrorAction SilentlyContinue).Count -ne 0) { break }
                [IO.Directory]::Delete($cur, $false)
                $cur = [IO.Path]::GetDirectoryName($cur)
            }
        }
    } catch { }
}

# Remove bundled CameraFilters/ companion data on toggle-off while preserving user .ini and .flag files.
# Strictly ownership-based: without an explicit receipt list, never delete files.
function Remove-CameraFiltersDataOnToggleOff([string]$targetDir, [string[]]$recordedRel) {
    if (-not $targetDir -or -not (Test-Path -LiteralPath $targetDir -PathType Container)) { return }
    if (-not $recordedRel -or $recordedRel.Count -eq 0) { return }
    $fullTarget = [IO.Path]::GetFullPath($targetDir).TrimEnd('\', '/')
    if (-not $fullTarget.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) { return }
    try {
        $safeTarget = Assert-LmxxfUnlinkedPath $fullTarget
        $targetPrefix = $safeTarget.TrimEnd('\', '/') + '\'
        foreach ($rel in $recordedRel) {
            if (-not $rel) { continue }
            $normRel = $rel.Replace('/', '\').TrimStart('\')
            if (-not $normRel -or [IO.Path]::IsPathRooted($normRel) -or $normRel -match '(^|\\)\.\.(\\|$)' -or $normRel -match '[:]') { continue }
            $cand = [IO.Path]::GetFullPath((Join-Path $safeTarget $normRel))
            if (-not $cand.StartsWith($targetPrefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
            if (Test-CameraFiltersUserStateFile ([IO.Path]::GetFileName($cand))) { continue }
            if (Test-Path -LiteralPath $cand -PathType Leaf) {
                $fi = Get-Item -LiteralPath $cand -Force -ErrorAction SilentlyContinue
                if ($fi -and -not ($fi.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                    if ($fi.IsReadOnly) { $fi.IsReadOnly = $false }
                    Remove-Item -LiteralPath $cand -Force -ErrorAction SilentlyContinue
                }
            }
        }
        Prune-EmptyDirectoriesSafe $safeTarget $null
    } catch { }
}

$script:installedCameraFiltersDataDir = $null
$script:installedCameraFiltersDataFiles = New-Object System.Collections.Generic.List[string]
$script:installedCameraFiltersExtFiles = New-Object System.Collections.Generic.List[string]

# CameraFilters ASI plugin (CameraFilters.asi + optional v5 CameraFilters/ data; preserves user .ini/.flag on toggle-off)
if ($wantCameraFilters) {
    $camFiltersAsiSrc = $null
    $camFiltersAsiCands = @()
    if ($hotCameraFiltersRoot) {
        $camFiltersAsiCands += @((Join-Path $hotCameraFiltersRoot 'OptiScaler\plugins\CameraFilters.asi'), (Join-Path $hotCameraFiltersRoot 'CameraFilters.asi'))
    }
    $camFiltersAsiCands += @(
        (Join-Path $release 'OptiScaler\plugins\CameraFilters.asi'),
        (Join-Path $Root 'OptiScaler\plugins\CameraFilters.asi'),
        (Join-Path $release 'plugins\CameraFilters.asi'),
        (Join-Path $Root 'CameraFilters.asi')
    )
    foreach ($cand in $camFiltersAsiCands) {
        if (Test-Path -LiteralPath $cand -PathType Leaf) { $camFiltersAsiSrc = $cand; break }
    }
    if (-not (Test-Path -LiteralPath $openRrPluginDir -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($openRrPluginDir)
    }
    $camFiltersTargetFull = [IO.Path]::GetFullPath((Join-Path $openRrPluginDir 'CameraFilters.asi'))
    $camFiltersDataTargetFull = [IO.Path]::GetFullPath((Join-Path $openRrPluginDir 'CameraFilters'))
    $camFiltersTargetRel = if ($camFiltersTargetFull.StartsWith($gameFullPrefixForRr, [StringComparison]::OrdinalIgnoreCase)) {
        $camFiltersTargetFull.Substring($gameFullPrefixForRr.Length)
    } else { $null }
    foreach ($staleCfAsi in @(
        (Join-Path $game 'OptiScaler\plugins\CameraFilters.asi'),
        (Join-Path $game 'plugins\CameraFilters.asi')
    )) {
        if ([IO.Path]::GetFullPath($staleCfAsi) -ine $camFiltersTargetFull -and (Test-Path -LiteralPath $staleCfAsi -PathType Leaf)) {
            [void](Remove-PluginFileChecked $staleCfAsi)
        }
    }
    $staleCfDataDirs = New-Object System.Collections.Generic.List[string]
    foreach ($staleCand in @(
        (Join-Path $game 'OptiScaler\plugins\CameraFilters'),
        (Join-Path $game 'plugins\CameraFilters')
    )) {
        $staleNorm = [IO.Path]::GetFullPath($staleCand).TrimEnd('\', '/')
        if ($staleCfDataDirs -notcontains $staleNorm) { $staleCfDataDirs.Add($staleNorm) }
    }
    if ($priorCameraFiltersDataDir) {
        $priorNorm = $priorCameraFiltersDataDir.TrimEnd('\', '/')
        if ($staleCfDataDirs -notcontains $priorNorm) { $staleCfDataDirs.Add($priorNorm) }
    }
    $targetDataNorm = $camFiltersDataTargetFull.TrimEnd('\', '/')
    foreach ($staleCfDataDir in $staleCfDataDirs) {
        if ($staleCfDataDir -ine $targetDataNorm -and (Test-Path -LiteralPath $staleCfDataDir -PathType Container)) {
            $staleRec = if ($priorCameraFiltersDataDir -and $staleCfDataDir -ieq $priorCameraFiltersDataDir.TrimEnd('\', '/') -and $priorCameraFiltersDataFiles.Count -gt 0) {
                $priorCameraFiltersDataFiles.ToArray()
            } else { $null }
            Remove-CameraFiltersDataOnToggleOff $staleCfDataDir $staleRec
        }
    }
    if ($priorCameraFiltersExtFiles.Count -gt 0 -and $priorCameraFiltersDataDir -and
        $priorCameraFiltersDataDir.TrimEnd('\', '/') -ine $targetDataNorm -and
        -not $priorCameraFiltersDataDir.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) {
        foreach ($extCfPath in @($priorCameraFiltersExtFiles.Keys)) {
            if (Test-CameraFiltersUserStateFile ([IO.Path]::GetFileName($extCfPath))) { continue }
            if (-not (Test-Path -LiteralPath $extCfPath -PathType Leaf)) { continue }
            try {
                $safeExtCf = Assert-LmxxfUnlinkedPath $extCfPath
                if ((Get-Sha256 $safeExtCf).ToLowerInvariant() -eq $priorCameraFiltersExtFiles[$extCfPath]) {
                    $fi = Get-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                    if ($fi -and $fi.IsReadOnly) { $fi.IsReadOnly = $false }
                    Remove-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                }
            } catch { }
        }
        Prune-EmptyDirectoriesSafe $priorCameraFiltersDataDir $null
    }
    if ($camFiltersAsiSrc -and (Test-ValidPePlugin $camFiltersAsiSrc)) {
        $cfData = Join-Path (Split-Path -Parent $camFiltersAsiSrc) 'CameraFilters'
        # Hot updates normalize the ASI path but older caches may retain the archive's original data layout.
        if ($hotCameraFiltersRoot -and $camFiltersAsiSrc -eq $camFiltersAsiCands[0] -and
            -not (Test-Path -LiteralPath $cfData -PathType Container)) {
            foreach ($layout in @('plugins', '')) {
                $folder = if ($layout) { Join-Path $hotCameraFiltersRoot $layout } else { $hotCameraFiltersRoot }
                $data = Join-Path $folder 'CameraFilters'
                $original = Join-Path $folder 'CameraFilters.asi'
                if ((Test-Path -LiteralPath $data -PathType Container) -and
                    (Test-Path -LiteralPath $original -PathType Leaf) -and
                    (Get-Sha256 $original) -eq (Get-Sha256 $camFiltersAsiSrc)) {
                    $cfData = $data
                    break
                }
            }
        }
        $cfTargetIsExternal = -not $camFiltersDataTargetFull.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)
        if (Test-Path -LiteralPath $cfData -PathType Container) {
            Copy-CameraFiltersData $cfData $camFiltersDataTargetFull '' $script:installedCameraFiltersDataFiles $cfTargetIsExternal $script:installedCameraFiltersExtFiles
            if ($script:installedCameraFiltersDataFiles.Count -gt 0) {
                $script:installedCameraFiltersDataDir = $camFiltersDataTargetFull
            }
        }
        if ($priorCameraFiltersDataDir -and $priorCameraFiltersDataDir.TrimEnd('\', '/') -ieq $targetDataNorm) {
            if (-not $cfTargetIsExternal -and $priorCameraFiltersDataFiles.Count -gt 0) {
                $newRelSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                foreach ($relItem in $script:installedCameraFiltersDataFiles) {
                    if ($relItem) { [void]$newRelSet.Add($relItem.Replace('/', '\').TrimStart('\')) }
                }
                $obsoleteRel = @($priorCameraFiltersDataFiles | Where-Object { $_ -and -not $newRelSet.Contains($_.Replace('/', '\').TrimStart('\')) })
                if ($obsoleteRel.Count -gt 0) {
                    Remove-CameraFiltersDataOnToggleOff $camFiltersDataTargetFull $obsoleteRel
                }
            } elseif ($cfTargetIsExternal -and $priorCameraFiltersExtFiles.Count -gt 0) {
                $newExtSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                foreach ($extRec in $script:installedCameraFiltersExtFiles) {
                    $bar = $extRec.IndexOf('|')
                    if ($bar -ge 0 -and ($bar + 1) -lt $extRec.Length) {
                        [void]$newExtSet.Add([IO.Path]::GetFullPath($extRec.Substring($bar + 1)))
                    }
                }
                foreach ($extCfPath in @($priorCameraFiltersExtFiles.Keys)) {
                    if ($newExtSet.Contains([IO.Path]::GetFullPath($extCfPath))) { continue }
                    if (Test-CameraFiltersUserStateFile ([IO.Path]::GetFileName($extCfPath))) { continue }
                    if (-not (Test-Path -LiteralPath $extCfPath -PathType Leaf)) { continue }
                    try {
                        $safeExtCf = Assert-LmxxfUnlinkedPath $extCfPath
                        if ((Get-Sha256 $safeExtCf).ToLowerInvariant() -eq $priorCameraFiltersExtFiles[$extCfPath]) {
                            $fi = Get-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                            if ($fi -and $fi.IsReadOnly) { $fi.IsReadOnly = $false }
                            Remove-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                        }
                    } catch { }
                }
                Prune-EmptyDirectoriesSafe $camFiltersDataTargetFull $null
            }
        }
        if ($camFiltersTargetRel) {
            Install-One $camFiltersAsiSrc $camFiltersTargetRel
            Write-Host "Installed CameraFilters ASI plugin ($camFiltersTargetRel)." -ForegroundColor Green
        } else {
            Copy-Item -LiteralPath $camFiltersAsiSrc -Destination $camFiltersTargetFull -Force
            if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
            $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $camFiltersTargetFull).ToLowerInvariant(), $camFiltersTargetFull))
            Write-Host "Installed CameraFilters ASI plugin ($camFiltersTargetFull)." -ForegroundColor Green
        }
    } else {
        Fail 'CameraFilters ASI payload (CameraFilters.asi) is missing or invalid in this package.'
    }
    if (Test-Path -LiteralPath $gameIni -PathType Leaf) {
        Set-IniSettings $gameIni 'Plugins' ([ordered]@{ 'LoadAsiPlugins' = 'true' })
        Write-Host 'Configured OptiScaler.ini for CameraFilters ([Plugins] LoadAsiPlugins=true).' -ForegroundColor Green
    }
} else {
    foreach ($staleCfPlugin in @(
        (Join-Path $openRrPluginDir 'CameraFilters.asi'),
        (Join-Path $game 'OptiScaler\plugins\CameraFilters.asi'),
        (Join-Path $game 'plugins\CameraFilters.asi'),
        (Join-Path $game 'CameraFilters.log')
    )) {
        if (Test-Path -LiteralPath $staleCfPlugin -PathType Leaf) {
            [void](Remove-PluginFileChecked $staleCfPlugin)
        }
    }
    $cfDirsToClean = New-Object System.Collections.Generic.List[string]
    foreach ($candDir in @(
        (Join-Path $openRrPluginDir 'CameraFilters'),
        (Join-Path $game 'OptiScaler\plugins\CameraFilters'),
        (Join-Path $game 'plugins\CameraFilters')
    )) {
        $fullCand = [IO.Path]::GetFullPath($candDir)
        if ($cfDirsToClean -notcontains $fullCand) { $cfDirsToClean.Add($fullCand) }
    }
    if ($priorCameraFiltersDataDir -and ($cfDirsToClean -notcontains $priorCameraFiltersDataDir)) {
        $cfDirsToClean.Add($priorCameraFiltersDataDir)
    }
    foreach ($cleanDir in $cfDirsToClean) {
        $recList = if ($priorCameraFiltersDataDir -and $cleanDir.TrimEnd('\', '/') -ieq $priorCameraFiltersDataDir.TrimEnd('\', '/') -and $priorCameraFiltersDataFiles.Count -gt 0) {
            $priorCameraFiltersDataFiles.ToArray()
        } else { $null }
        Remove-CameraFiltersDataOnToggleOff $cleanDir $recList
    }
    if ($priorCameraFiltersExtFiles.Count -gt 0) {
        foreach ($extCfPath in @($priorCameraFiltersExtFiles.Keys)) {
            if (Test-CameraFiltersUserStateFile ([IO.Path]::GetFileName($extCfPath))) { continue }
            if (-not (Test-Path -LiteralPath $extCfPath -PathType Leaf)) { continue }
            try {
                $safeExtCf = Assert-LmxxfUnlinkedPath $extCfPath
                if ((Get-Sha256 $safeExtCf).ToLowerInvariant() -eq $priorCameraFiltersExtFiles[$extCfPath]) {
                    $fi = Get-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                    if ($fi -and $fi.IsReadOnly) { $fi.IsReadOnly = $false }
                    Remove-Item -LiteralPath $safeExtCf -Force -ErrorAction SilentlyContinue
                }
            } catch { }
        }
        if ($priorCameraFiltersDataDir -and -not $priorCameraFiltersDataDir.StartsWith($gameRootPrefixForExt, [StringComparison]::OrdinalIgnoreCase)) {
            Prune-EmptyDirectoriesSafe $priorCameraFiltersDataDir $null
        }
    }
}
if ($wantAmdSpoofing) {
    $amdSpoofingAsiSrc = $null
    foreach ($cand in @(
        (Join-Path $release 'OptiScaler\plugins\AmdSpoofing.asi'),
        (Join-Path $Root 'OptiScaler\plugins\AmdSpoofing.asi'),
        (Join-Path $release 'plugins\AmdSpoofing.asi'),
        (Join-Path $Root 'AmdSpoofing.asi')
    )) {
        if (Test-Path -LiteralPath $cand -PathType Leaf) { $amdSpoofingAsiSrc = $cand; break }
    }
    if (-not (Test-Path -LiteralPath $openRrPluginDir -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($openRrPluginDir)
    }
    $amdSpoofingTargetFull = [IO.Path]::GetFullPath((Join-Path $openRrPluginDir 'AmdSpoofing.asi'))
    $amdSpoofingTargetRel = if ($amdSpoofingTargetFull.StartsWith($gameFullPrefixForRr, [StringComparison]::OrdinalIgnoreCase)) {
        $amdSpoofingTargetFull.Substring($gameFullPrefixForRr.Length)
    } else { $null }
    if ($amdSpoofingAsiSrc -and (Test-ValidPePlugin $amdSpoofingAsiSrc)) {
        if ($amdSpoofingTargetRel) {
            Install-One $amdSpoofingAsiSrc $amdSpoofingTargetRel
            Write-Host "Installed AmdSpoofing.asi ($amdSpoofingTargetRel)." -ForegroundColor Green
        } else {
            Copy-Item -LiteralPath $amdSpoofingAsiSrc -Destination $amdSpoofingTargetFull -Force
            if (-not $script:installedExternalPlugins) { $script:installedExternalPlugins = New-Object System.Collections.Generic.List[string] }
            $script:installedExternalPlugins.Add(("{0}|{1}" -f (Get-Sha256 $amdSpoofingTargetFull).ToLowerInvariant(), $amdSpoofingTargetFull))
            Write-Host "Installed AmdSpoofing.asi ($amdSpoofingTargetFull)." -ForegroundColor Green
        }
        if (Test-Path -LiteralPath $gameIni -PathType Leaf) {
            Set-IniSettings $gameIni 'Plugins' ([ordered]@{ 'LoadAsiPlugins' = 'true' })
        }
    } else {
        Write-Host 'NOTE: AmdSpoofing.asi is missing or invalid in this package; skipped.' -ForegroundColor Yellow
    }
}
if ($isOptiMode -and (Test-Path -LiteralPath $gameIni -PathType Leaf)) {
    # Reconcile OptiScaler.ini [Menu] TTFFontPath in one place after all plugins are installed/removed:
    # - Preserve any existing font file on disk (including custom user fonts).
    # - When a CJK-capable plugin (OtterRR / OpenSR / CameraFilters) is active and TTFFontPath is unset/auto
    #   or points to a deleted file (e.g. removed openrr-amd/OtterRR/opensr-amd/OptiScaler\fonts), point it to
    #   a verified on-disk NotoSansCJKsc-Regular.ttf so ImGui AddFontFromFileTTF never asserts.
    # - When no CJK plugin is active and TTFFontPath points to a missing file, reset it back to auto.
    $curTtfFont = Get-IniSetting $gameIni 'Menu' 'TTFFontPath'
    $curTtfTrim = if ($curTtfFont) { $curTtfFont.Trim().Trim('"', "'") } else { '' }
    $isTtfUnset = (-not $curTtfTrim) -or ($curTtfTrim -match '^(?i)auto(?:\s*[;#].*)?$')
    $ttfExists = $false
    if (-not $isTtfUnset) {
        foreach ($ttfCand in @($curTtfTrim, (($curTtfTrim -replace '\s+[;#].*$', '').Trim().Trim('"', "'")))) {
            if (-not $ttfCand) { continue }
            try {
                $checkPath = if ([IO.Path]::IsPathRooted($ttfCand)) { $ttfCand } else { Join-Path $game $ttfCand }
                if (Test-Path -LiteralPath $checkPath -PathType Leaf) { $ttfExists = $true; break }
            } catch { }
        }
    }
    $wantCjkMenuFont = $wantOpenRr -or $wantOpenSr -or $wantCameraFilters
    if ($wantCjkMenuFont -and ($isTtfUnset -or -not $ttfExists)) {
        $resolvedCjkFont = Find-FirstFile @(
            (Join-Path $game 'OtterRR\lang\fonts\NotoSansCJKsc-Regular.ttf'),
            (Join-Path $game 'openrr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'),
            (Join-Path $game 'opensr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'),
            (Join-Path $game 'dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'),
            (Join-Path $game 'OptiScaler\fonts\NotoSansCJKsc-Regular.ttf')
        )
        if (-not $resolvedCjkFont) {
            $sharedCjkSrc = Find-DlssnrPkgFile 'dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf'
            if ($sharedCjkSrc) {
                Install-One $sharedCjkSrc 'OptiScaler\fonts\NotoSansCJKsc-Regular.ttf'
                $resolvedCjkFont = Join-Path $game 'OptiScaler\fonts\NotoSansCJKsc-Regular.ttf'
            }
        }
        if ($resolvedCjkFont -and (Test-Path -LiteralPath $resolvedCjkFont -PathType Leaf)) {
            $resolvedCjkFull = [IO.Path]::GetFullPath($resolvedCjkFont)
            $menuFontPatch = [ordered]@{ 'UseHQFont' = 'true'; 'TTFFontPath' = $resolvedCjkFull }
            $curFontSize = Get-IniSetting $gameIni 'Menu' 'FontSize'
            $curFontSizeTrim = if ($curFontSize) { $curFontSize.Trim().Trim('"', "'") } else { '' }
            if (-not $curFontSizeTrim -or $curFontSizeTrim -match '^(?i)auto(?:\s*[;#].*)?$') {
                $menuFontPatch['FontSize'] = '16'
            }
            Set-IniSettings $gameIni 'Menu' $menuFontPatch
            if (-not $isTtfUnset) {
                Write-Host "Repaired dangling [Menu] TTFFontPath in OptiScaler.ini -> $resolvedCjkFull." -ForegroundColor Green
            } else {
                Write-Host "Configured menu CJK font in OptiScaler.ini ([Menu] UseHQFont=true, TTFFontPath=$resolvedCjkFull$(if ($menuFontPatch.Contains('FontSize')) { ', FontSize=16' } else { '' }))." -ForegroundColor Green
            }
        } elseif (-not $isTtfUnset) {
            Set-IniSettings $gameIni 'Menu' ([ordered]@{ 'TTFFontPath' = 'auto' })
            Write-Host "Reset missing [Menu] TTFFontPath ($curTtfTrim) to auto in OptiScaler.ini." -ForegroundColor Yellow
        }
    } elseif ((-not $wantCjkMenuFont) -and (-not $isTtfUnset) -and (-not $ttfExists)) {
        Set-IniSettings $gameIni 'Menu' ([ordered]@{ 'TTFFontPath' = 'auto' })
        Write-Host "Reset dangling [Menu] TTFFontPath ($curTtfTrim) to auto in OptiScaler.ini." -ForegroundColor Yellow
    }

    $curNvngxPath = Get-IniSetting $gameIni 'Libraries' 'NvngxPath'
    if ($curNvngxPath -and $curNvngxPath -match '(?i)openrr-ngx-host') {
        Set-IniSettings $gameIni 'Libraries' ([ordered]@{ 'NvngxPath' = 'auto' })
        Write-Host 'Reset legacy [Libraries] NvngxPath referencing openrr-ngx-host to auto in OptiScaler.ini.' -ForegroundColor Green
    }
}
if ($isRtxRemixMc -and (Test-Path -LiteralPath $gameIni -PathType Leaf)) {
    Set-IniSettings $gameIni 'Spoofing' ([ordered]@{ 'VulkanExtensionSpoofing' = 'true' })
    Write-Host 'Set [Spoofing] VulkanExtensionSpoofing=true in OptiScaler.ini (RTX Remix Minecraft).' -ForegroundColor Green
}
# Uninstaller is copied into the game folder. Double-click it there; it
# targets that directory (no folder picker). Sources were resolved before install
# and preserved if the automatic uninstall could remove them.
Install-One $ps1Src 'Uninstall_OptiScaler_NR.ps1'
if ($xessCompatSrc) {
    Install-One $xessCompatSrc 'xess-compat.ps1'
}
$staleOwnedPin = Join-Path $game 'mochizuki-owned.txt'
if (Test-Path -LiteralPath $staleOwnedPin -PathType Leaf) {
    Remove-Item -LiteralPath $staleOwnedPin -Force -ErrorAction SilentlyContinue
}
if ($batSrc) {
    Install-One $batSrc 'Uninstall_OptiScaler_NR.bat'
} else {
    $batDest = Join-Path $game 'Uninstall_OptiScaler_NR.bat'
    (@'
@echo off
setlocal
title @PRODUCT_TITLE@ - Uninstall
rem Double-click in the game folder. Optional: Uninstall_OptiScaler_NR.bat "D:\GameFolder"
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0Uninstall_OptiScaler_NR.ps1" -NoPause
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0Uninstall_OptiScaler_NR.ps1" -GameDir "%~1" -NoPause
)
set "EC=%ERRORLEVEL%"
if not "%EC%"=="0" echo Uninstall failed ^(exit code %EC%^). See the error above.
pause
exit /b %EC%
'@).Replace('@PRODUCT_TITLE@', $productTitle) | Set-Content -LiteralPath $batDest -Encoding ASCII
    Write-Host "Wrote uninstaller: $batDest" -ForegroundColor Green
}

# Small install record so Uninstall knows which proxy name this install used.
# Uninstall still verifies OptiScaler by VersionInfo; this is a hint, not a trust root.
$installMark = Join-Path $game 'amd-presr-install.txt'
try {
    $resolvedPluginDirRecord = if ($isOptiMode) { try { Get-PluginsTargetDirectory $game $gameIni } catch { '' } } else { '' }
    $markLines = @(
        'project=OptScaler(NR)',
        ('installMode=' + $InstallMode),
        ('renoDX=' + $RenoDX),
        ('lumenite=' + $Lumenite),
        ('proxy=' + $(if ($isOptiMode) { $effectiveProxy } else { 'none' })),
        ('backend=' + $selectedActiveBackend),
        ('pluginDir=' + $resolvedPluginDirRecord),
        ('uninstallFirst=' + $uninstallFirst.ToString().ToLowerInvariant()),
        ('installed=' + (Get-Date -Format 'yyyy-MM-ddTHH:mm:ssK')),
        ('game=' + $game)
    )
    if ($remixBridgePrePatched) {
        $markLines += 'remixBridgePrePatched=true'
    }
    if ($wantOpenRr) {
        $markLines += ('openRrSpoof=' + $(if ($OpenRrSpoof -eq 'full') { 'full' } else { 'auto' }))
    }
    $finalExternalPlugins = @{}
    foreach ($priorPath in $priorExternalPlugins.Keys) {
        $priorSha = $priorExternalPlugins[$priorPath]
        if (Test-Path -LiteralPath $priorPath -PathType Leaf) {
            try {
                if ((Get-Sha256 $priorPath).ToLowerInvariant() -eq $priorSha) {
                    $finalExternalPlugins[$priorPath] = $priorSha
                }
            } catch { }
        }
    }
    if ($script:installedExternalPlugins) {
        foreach ($extEntry in $script:installedExternalPlugins) {
            if ($extEntry -match '^([a-f0-9]{64})\|(.+)$') {
                $finalExternalPlugins[[IO.Path]::GetFullPath($Matches[2])] = $Matches[1].ToLowerInvariant()
            }
        }
    }
    foreach ($extPath in ($finalExternalPlugins.Keys | Sort-Object)) {
        $markLines += ("extPlugin={0}|{1}" -f $finalExternalPlugins[$extPath], $extPath)
    }
    if ($script:installedCameraFiltersDataDir) {
        $markLines += ('cameraFiltersDataDir=' + $script:installedCameraFiltersDataDir)
        foreach ($cfRel in ($script:installedCameraFiltersDataFiles | Sort-Object -Unique)) {
            $markLines += ('cameraFiltersDataFile=' + $cfRel)
        }
        foreach ($cfExtEntry in ($script:installedCameraFiltersExtFiles | Sort-Object -Unique)) {
            $markLines += ('cameraFiltersExtFile=' + $cfExtEntry)
        }
    }
    [IO.File]::WriteAllText($installMark, (($markLines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($true))
    Write-Host "Wrote install record: $installMark" -ForegroundColor Green
} catch {
    Write-Host "NOTE: could not write install record: $($_.Exception.Message)" -ForegroundColor Yellow
}

# Cache game models even when their backend was not selected for this install.
# Publish only complete copies; never merge into or replace an existing package model.
function Save-GameModelForNextInstall([ValidateSet('mochizuki', 'mochizuki-small',
        'mochizuki-experimental', 'mochizuki-experimental-rdna4', 'mochizuki-small-int4', 'mochizuki-small-int4-sink',
        'mochizuki-optimized', 'mochizuki-optimized-rdna4', 'mochizuki-int4')][string]$Kind) {
    $stage = $null
    $cacheBaseRoot = $null
    try {
        $packageRoot = [IO.Path]::GetFullPath($Root)
        $gameRoot = [IO.Path]::GetFullPath($game)
        if ($packageRoot.TrimEnd('\', '/') -ieq $gameRoot.TrimEnd('\', '/')) { return }
        $relative = switch ($Kind) {
            'mochizuki-small' { 'dlssnr-amd/CC_SMALL_FP8.bin' }
            'mochizuki-experimental' { 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED.bin' }
            'mochizuki-experimental-rdna4' { 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_RDNA4.bin' }
            'mochizuki-small-int4' { 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_INT4.bin' }
            'mochizuki-small-int4-sink' { 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin' }
            'mochizuki-optimized' { 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED.bin' }
            'mochizuki-optimized-rdna4' { 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin' }
            'mochizuki-int4' { 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin' }
            default { 'dlssnr-amd/CC_SILVER_AARDWOLD.bin' }
        }
        $needsHeader = $Kind -in @('mochizuki', 'mochizuki-small')
        $entries = if ($Kind -eq 'mochizuki-small') { 255 } else { 599 }
        $pkgModelBase = if (Test-Path -LiteralPath (Join-Path $packageRoot 'components\dlssnr') -PathType Container) {
            Join-Path $packageRoot 'components\dlssnr'
        } else {
            $packageRoot
        }
        $destination = Join-Path $pkgModelBase $relative
        if (Test-Path -LiteralPath $destination) { return }
        $source = Join-Path $gameRoot $relative
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { return }
        $source = Assert-LmxxfUnlinkedPath $source
        $packageRoot = Assert-LmxxfUnlinkedPath $packageRoot
        $cacheBaseRoot = $packageRoot
        try {
            $probeFile = Join-Path $packageRoot ('.nr-save-probe-' + [guid]::NewGuid().ToString('N'))
            [IO.File]::WriteAllText($probeFile, 'ok')
            Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue
        } catch {
            $localApp = $null
            try { $localApp = [Environment]::GetFolderPath('LocalApplicationData') } catch { }
            if (-not $localApp) { return }
            $cacheBaseRoot = Join-Path $localApp 'DLSSNR-AMD'
            [void][IO.Directory]::CreateDirectory((Join-Path $cacheBaseRoot 'models'))
            $destination = Join-Path (Join-Path $cacheBaseRoot 'models') ([IO.Path]::GetFileName($relative))
            if (Test-Path -LiteralPath $destination) { return }
        }
        $destination = Assert-LmxxfUnlinkedPath $destination
        if ($needsHeader -and -not (Test-MochizukiModelHeader $source $entries)) { return }
        $files = @(Get-Item -LiteralPath $source -ErrorAction Stop)
        $stage = Join-Path $cacheBaseRoot ('.amd-presr-model-' + [guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($stage)
        $payload = Join-Path $stage 'model'
        foreach ($file in $files) {
            $copy = $payload
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy))
            $hash = Get-Sha256 $file.FullName
            Copy-Item -LiteralPath $file.FullName -Destination $copy -ErrorAction Stop
            if ((Get-Sha256 $copy) -ne $hash) { throw "Model copy checksum mismatch: $($file.FullName)" }
        }
        if ($needsHeader -and -not (Test-MochizukiModelHeader $payload $entries)) {
            throw 'Copied Mochizuki model has an invalid header.'
        }
        if (-not (Get-Item -LiteralPath $payload).Length) { throw 'Copied model is empty.' }
        $destination = Assert-LmxxfUnlinkedPath $destination
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
        # The two-argument Move APIs fail if the destination appeared during copying.
        [IO.File]::Move($payload, $destination)
        Write-Host "Saved $relative for the next install: $destination" -ForegroundColor Green
    } catch {
        Write-Host "NOTE: could not save $Kind game model for the next install: $($_.Exception.Message)" -ForegroundColor Yellow
    } finally {
        if ($stage -and (Test-Path -LiteralPath $stage)) {
            try {
                $safeStage = Assert-LmxxfUnlinkedPath $stage
                if (-not $cacheBaseRoot -or [IO.Path]::GetDirectoryName($safeStage) -ine $cacheBaseRoot -or
                    [IO.Path]::GetFileName($safeStage) -notmatch '^\.amd-presr-model-[0-9a-f]{32}$') {
                    throw "Unexpected model staging path: $safeStage"
                }
                $null = @(Get-LmxxfUnlinkedFiles $safeStage)
                Remove-Item -LiteralPath $safeStage -Recurse -Force -ErrorAction Stop
            } catch {
                Write-Host "NOTE: model staging cleanup failed: $($_.Exception.Message)" -ForegroundColor Yellow
            }
        }
    }
}
Save-GameModelForNextInstall 'mochizuki'
Save-GameModelForNextInstall 'mochizuki-small'
Save-GameModelForNextInstall 'mochizuki-experimental'
Save-GameModelForNextInstall 'mochizuki-experimental-rdna4'
Save-GameModelForNextInstall 'mochizuki-small-int4'
Save-GameModelForNextInstall 'mochizuki-small-int4-sink'
Save-GameModelForNextInstall 'mochizuki-optimized'
Save-GameModelForNextInstall 'mochizuki-optimized-rdna4'
Save-GameModelForNextInstall 'mochizuki-int4'

Write-Host ''
foreach ($path in $legacyCleanupFiles) {
    $safePath = Assert-LmxxfUnlinkedPath $path
    if (Test-Path -LiteralPath $safePath -PathType Leaf) {
        Remove-Item -LiteralPath $safePath -Force -ErrorAction Stop
        Write-Host "Removed legacy NR artifact: $safePath"
    }
}
Write-Host 'Done.' -ForegroundColor Green
Write-Host "  Game:           $game"
Write-Host "  Mode:           $InstallMode"
if ($isOptiMode) {
    Write-Host "  Proxy:          $effectiveProxy"
}
if (Test-Path -LiteralPath $backup) {
    Write-Host "  Backup:         $backup"
}
if (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd-backup')) {
    Write-Host "  Mode backup:    $(Join-Path $game 'dlssnr-amd-backup')"
}
if ($installMochizuki) {
    $routeDesc = switch ($InstallMode) {
        'rtx-remix-mc' { 'RTX Remix Minecraft (OptiScaler.dll + remixbridge.dll patch + dlssnr-amd.asi)' }
        'standalone' { 'Standalone (dxgi.dll + dlssnr-amd.asi + vulkan-1.dll + vk-override\)' }
        'reshade-feeder' { "$GameBitness-bit ReShade DX10/11/12" }
        'reshade-feeder-dx9' { "$GameBitness-bit ReShade DX9 / DXVK" }
        'reshade-feeder-vulkan' { "$GameBitness-bit ReShade Vulkan" }
        default { 'OptiScaler + dlssnr-amd.asi (OptiScaler/plugins/dlssnr-amd.asi, resources)' }
    }
    Write-Host "  Installed:      $routeDesc" -ForegroundColor Green
    $activeModelStr = if ($targetNetworkModel -eq 1) { 'Small' } else { 'Original' }
    Write-Host "  Mochizuki model: $MochizukiModels (active: $activeModelStr)" -ForegroundColor Green
}
if ($wantOpenRr) {
    $rrSummaryAsi = if ($openRrLayoutV2) { 'OptiScaler/plugins/OtterRR.asi + OtterRR/{shaders,aco,patches,lang,tools}' } else { 'OptiScaler/plugins/openrr-amd.asi + openrr-amd/{shaders,aco,lang}' }
    Write-Host "  OtterRR ASI:    Installed ($rrSummaryAsi)" -ForegroundColor Green
}
if ($wantOpenSr) {
    Write-Host "  OpenSR ASI:     Installed (OptiScaler/plugins/opensr-amd.asi + opensr-amd/{shaders,shaders-gfx11,lang}, Dx12Upscaler=OpenSR)" -ForegroundColor Green
}
if ($wantCameraFilters) {
    $cfSummary = if ($script:installedCameraFiltersDataDir) { 'OptiScaler/plugins/CameraFilters.asi + CameraFilters/, LoadAsiPlugins=true' } else { 'OptiScaler/plugins/CameraFilters.asi, LoadAsiPlugins=true' }
    Write-Host "  CameraFilters:  Installed ($cfSummary)" -ForegroundColor Green
}
if ($installedOptiPatcher) {
    Write-Host "  OptiPatcher:    Installed (DLSS spoofing enhancement, LoadAsiPlugins=true)" -ForegroundColor Green
}
if ($InstallMode -like 'reshade-feeder*') {
    Write-Host ("  ReShade style:  {0}; LumeniteFX: {1}" -f $(if ($RenoDX -eq 'off') { 'wilsjo2' } else { 'RenoDX' }), $(if ($lumeniteFx) { 'on' } else { 'off' })) -ForegroundColor Cyan
}
Write-Host ''
$activeNeedsSmall = if ($mochizukiActiveNetwork) { $mochizukiActiveNetwork -in @('small', 'experimental') } else { $targetNetworkModel -eq 1 }
$mochizukiActiveValid = if ($activeNeedsSmall) { (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SMALL_FP8.bin') -PathType Leaf) } else { (Test-Path -LiteralPath (Join-Path $game 'dlssnr-amd/CC_SILVER_AARDWOLD.bin') -PathType Leaf) }
$activeModelPending = ($selectedActiveBackend -eq 'mochizuki' -and -not $mochizukiActiveValid)
if ($activeModelPending) {
    Write-Host "Installation completed, but DLSSNR-AMD cannot run yet: MODEL SETUP REQUIRED. Follow the model instructions above, then restart the game." -ForegroundColor Yellow
} else { Write-Host 'Install SUCCEEDED.' -ForegroundColor Green }
Pause-Exit 0
