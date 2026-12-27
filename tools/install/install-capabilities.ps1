# Common ASI plugin capability and weight checking for OptScaler NR Launcher.
# Shared between launcher-worker.ps1 and install.ps1.

function Test-MochizukiModelHeaderFile([string]$Path, [uint32]$Entries = 599) {
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $stream = $null
    try {
        $stream = [IO.File]::OpenRead($Path)
        $header = New-Object byte[] 16
        if ($stream.Read($header, 0, 16) -ne 16) { return $false }
        return ([Text.Encoding]::ASCII.GetString($header, 0, 8) -ceq 'NRMODEL1' -and
            [BitConverter]::ToUInt32($header, 8) -eq $Entries -and $stream.Length -gt 16)
    } catch { return $false } finally { if ($stream) { $stream.Dispose() } }
}

function Get-OptScalerFileSha256([string]$Path) {
    $stream = $null
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    } finally {
        if ($stream) { $stream.Dispose() }
        $sha.Dispose()
    }
}

function Get-DlssnrLocalDataModelDirs {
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

function Get-DlssnrSearchRoots([string]$PkgRoot, [string]$HotDlssnrRoot = '', [string]$ReleaseRoot = '') {
    $roots = New-Object System.Collections.Generic.List[string]
    foreach ($cand in @(
        $HotDlssnrRoot,
        $(if ($ReleaseRoot) { Join-Path $ReleaseRoot 'components\dlssnr' } else { '' }),
        $(if ($PkgRoot) { Join-Path $PkgRoot 'components\dlssnr' } else { '' }),
        $ReleaseRoot,
        $PkgRoot
    )) {
        if (-not $cand) { continue }
        if (Test-Path -LiteralPath $cand -PathType Container) {
            if (-not $roots.Contains($cand)) { [void]$roots.Add($cand) }
        }
    }
    return @($roots)
}

function Resolve-DlssnrPkgFile([string]$PkgRoot, [string]$RelPath, [string]$HotDlssnrRoot = '', [string]$ReleaseRoot = '') {
    if (-not $RelPath) { return $null }
    $norm = $RelPath.Trim().TrimStart('\', '/')
    if ($norm -match '^(?i)components[\\/]dlssnr[\\/](.+)$') { $norm = $Matches[1] }
    foreach ($root in @(Get-DlssnrSearchRoots $PkgRoot $HotDlssnrRoot $ReleaseRoot)) {
        $cand = Join-Path $root $norm
        if (Test-Path -LiteralPath $cand -PathType Leaf) { return $cand }
    }
    return $null
}

function Resolve-DlssnrPkgDir([string]$PkgRoot, [string]$RelPath, [string]$HotDlssnrRoot = '', [string]$ReleaseRoot = '') {
    if (-not $RelPath) { return $null }
    $norm = $RelPath.Trim().TrimStart('\', '/')
    if ($norm -match '^(?i)components[\\/]dlssnr[\\/](.+)$') { $norm = $Matches[1] }
    foreach ($root in @(Get-DlssnrSearchRoots $PkgRoot $HotDlssnrRoot $ReleaseRoot)) {
        $cand = Join-Path $root $norm
        if (Test-Path -LiteralPath $cand -PathType Container) { return $cand }
    }
    return $null
}

function Test-DlssnrSchema3([string]$PkgRoot, [string]$HotDlssnrRoot = '', [string]$ReleaseRoot = '') {
    if (Resolve-DlssnrPkgFile $PkgRoot 'model-tools\gpu-ids.txt' $HotDlssnrRoot $ReleaseRoot) { return $true }
    if (Resolve-DlssnrPkgFile $PkgRoot 'CC_SMALL_FP8_OPTIMIZED\rdna3\CC_SMALL_FP8_OPTIMIZED.delta' $HotDlssnrRoot $ReleaseRoot) { return $true }
    $compatPath = Resolve-DlssnrPkgFile $PkgRoot 'compat.json' $HotDlssnrRoot $ReleaseRoot
    if ($compatPath) {
        try {
            $meta = Get-Content -LiteralPath $compatPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($meta -and $meta.layoutSchema -and [int]$meta.layoutSchema -ge 3) { return $true }
        } catch { }
    }
    return $false
}

function Test-IntegratedAmdAdapterName([string]$Name) {
    if (-not $Name) { return $false }
    if ($Name -match '(?i)\bVega\b' -and $Name -notmatch '(?i)\bRX\s+Vega\b') { return $true }
    if ($Name -match '(?i)Radeon\(TM\)\s+Graphics|Radeon\s+Graphics|\bRyzen\b') { return $true }
    if ($Name -match '(?i)\b(?:610M|660M|680M|740M|760M|780M|820M|840M|860M|880M|890M|8040S|8050S|8060S)\b') { return $true }
    return $false
}

function Resolve-DlssnrGameGpuFromAdapters($Adapters, [hashtable]$IdMap) {
    if (-not $Adapters -or -not $IdMap -or $IdMap.Count -eq 0) { return '' }
    $matched = @()
    $anyStarted = $false
    foreach ($a in @($Adapters)) {
        if ($null -eq $a) { continue }
        $pnp = [string]$a.PNPDeviceID
        if ($pnp -notmatch '(?i)VEN_1002.*DEV_([0-9a-f]{4})') { continue }
        $dev = $Matches[1].ToLowerInvariant()
        if (-not $IdMap.ContainsKey($dev)) { continue }
        $gen = [string]$IdMap[$dev]
        if ($gen -notin @('rdna4', 'rdna3')) { continue }
        $started = $true
        $cmCode = $null
        if ($a -is [System.Collections.IDictionary]) {
            if ($a.Contains('ConfigManagerErrorCode')) { $cmCode = $a['ConfigManagerErrorCode'] }
            $statusStr = if ($a.Contains('Status')) { [string]$a['Status'] } else { '' }
        } else {
            if ($a.PSObject.Properties['ConfigManagerErrorCode']) { $cmCode = $a.ConfigManagerErrorCode }
            $statusStr = if ($a.PSObject.Properties['Status']) { [string]$a.Status } else { '' }
        }
        if ($null -ne $cmCode -and [string]$cmCode -ne '') {
            try { if ([int]$cmCode -ne 0) { $started = $false } } catch { }
        }
        if ($statusStr -and $statusStr -match '^(?i)(?:error|degraded)$') { $started = $false }
        if ($started) { $anyStarted = $true }
        $nameStr = [string]$a.Name
        $isDiscrete = (-not $dev.StartsWith('1')) -and (-not (Test-IntegratedAmdAdapterName $nameStr))
        $matched += [pscustomobject]@{ Gen = $gen; Started = $started; IsDiscrete = $isDiscrete }
    }
    if ($matched.Count -eq 0) { return '' }
    $discreteArches = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::OrdinalIgnoreCase)
    $allArches = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::OrdinalIgnoreCase)
    foreach ($m in $matched) {
        if ($anyStarted -and -not $m.Started) { continue }
        [void]$allArches.Add($m.Gen)
        if ($m.IsDiscrete) { [void]$discreteArches.Add($m.Gen) }
    }
    if ($discreteArches.Count -eq 1) {
        foreach ($g in $discreteArches) { return $g }
    }
    if ($discreteArches.Count -eq 0 -and $allArches.Count -eq 1) {
        foreach ($g in $allArches) { return $g }
    }
    return ''
}

function Get-DlssnrGameGpu([string]$PkgRoot, [string]$HotDlssnrRoot = '', [string]$ReleaseRoot = '') {
    $idsFile = Resolve-DlssnrPkgFile $PkgRoot 'model-tools\gpu-ids.txt' $HotDlssnrRoot $ReleaseRoot
    if (-not $idsFile) { return '' }
    try {
        $ids = @{}
        foreach ($raw in [IO.File]::ReadAllLines($idsFile)) {
            $line = $raw.Trim()
            if ($line -match '^([0-9a-fA-F]{4})\s+(rdna[1-4])$') {
                $ids[$Matches[1].ToLowerInvariant()] = $Matches[2].ToLowerInvariant()
            }
        }
        if ($ids.Count -eq 0) { return '' }
        $adapters = $null
        try {
            $adapters = @(Get-CimInstance -ClassName Win32_VideoController -ErrorAction Stop)
        } catch {
            try { $adapters = @(Get-WmiObject -Class Win32_VideoController -ErrorAction Stop) } catch { $adapters = @() }
        }
        return (Resolve-DlssnrGameGpuFromAdapters $adapters $ids)
    } catch { }
    return ''
}

function Get-OptScalerBackendCapabilities([string]$pkgRoot, [string]$gameDir, [string]$ModelSourceDll = '', [string]$HotDlssnrRoot = '') {
    $backends = @()
    $sourceDlls = @()
    if ($ModelSourceDll) { $sourceDlls += $ModelSourceDll }
    foreach ($root in @($pkgRoot, $gameDir)) {
        if ($root) { $sourceDlls += Join-Path $root 'nvngx_dlssnr.dll' }
    }
    $localDataDirs = @(Get-DlssnrLocalDataModelDirs)
    foreach ($ld in $localDataDirs) {
        $sourceDlls += Join-Path $ld 'nvngx_dlssnr.dll'
    }

    $isSchema3 = Test-DlssnrSchema3 $pkgRoot $HotDlssnrRoot
    $gpuArch = if ($isSchema3) { Get-DlssnrGameGpu $pkgRoot $HotDlssnrRoot } else { '' }
    $isRdna4Schema3 = $isSchema3 -and ($gpuArch -eq 'rdna4')
    $isRdna3Schema3 = $isSchema3 -and ($gpuArch -eq 'rdna3')

    # --- mochizuki: the official ASI plugin (dlssnr-amd.asi) ---
    $mochiAsi = $null
    $mochiModel = $null
    $mochiSmall = $null
    $mochiExperimental = $null
    $mochiInt4 = $null
    $mochiNv = $null
    if ($HotDlssnrRoot) {
        foreach ($cand in @((Join-Path $HotDlssnrRoot 'OptiScaler\plugins\dlssnr-amd.asi'), (Join-Path $HotDlssnrRoot 'optiscaler\asi\dlssnr-amd.asi'), (Join-Path $HotDlssnrRoot 'dlssnr-amd.asi'))) {
            if (Test-Path -LiteralPath $cand -PathType Leaf) { $mochiAsi = $cand; break }
        }
    }
    if ($pkgRoot) {
        if (-not $mochiAsi) {
            foreach ($cand in @((Join-Path $pkgRoot 'OptiScaler\plugins\dlssnr-amd.asi'), (Join-Path $pkgRoot 'components\dlssnr\optiscaler\asi\dlssnr-amd.asi'), (Join-Path $pkgRoot 'dlssnr-amd.asi'))) {
                if (Test-Path -LiteralPath $cand -PathType Leaf) { $mochiAsi = $cand; break }
            }
        }
        foreach ($rel in @('components\dlssnr\dlssnr-amd\CC_SILVER_AARDWOLD.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD.bin', 'dlssnr-amd\dlssnr.bin')) {
            $cand = Join-Path $pkgRoot $rel
            if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiModel = $cand; break }
        }
        foreach ($rel in @('components\dlssnr\dlssnr-amd\CC_SMALL_FP8.bin', 'dlssnr-amd\CC_SMALL_FP8.bin', 'dlssnr-amd\dlssnr-small.bin')) {
            $cand = Join-Path $pkgRoot $rel
            if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiSmall = $cand; break }
        }
        $expRels = if ($isRdna4Schema3) {
            @('components\dlssnr\dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin')
        } elseif ($isRdna3Schema3) {
            @('components\dlssnr\dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin')
        } else {
            @('components\dlssnr\dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin', 'components\dlssnr\dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin')
        }
        foreach ($rel in $expRels) {
            $cand = Join-Path $pkgRoot $rel
            if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiExperimental = $cand; break }
        }
        $int4Rels = if ($isRdna4Schema3) {
            @('components\dlssnr\dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin')
        } elseif ($isRdna3Schema3) {
            @('components\dlssnr\dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\dlssnr-int4.bin')
        } else {
            @('components\dlssnr\dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'components\dlssnr\dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\dlssnr-int4.bin')
        }
        foreach ($rel in $int4Rels) {
            $cand = Join-Path $pkgRoot $rel
            if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiInt4 = $cand; break }
        }
        $cand = Join-Path $pkgRoot 'nvngx_dlssnr.dll'
        if (Test-Path -LiteralPath $cand -PathType Leaf) { $mochiNv = $cand }
    }
    if ($gameDir) {
        if (-not $mochiModel) {
            foreach ($rel in @('dlssnr-amd\CC_SILVER_AARDWOLD.bin', 'dlssnr-amd\dlssnr.bin')) {
                $cand = Join-Path $gameDir $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiModel = $cand; break }
            }
        }
        if (-not $mochiSmall) {
            foreach ($rel in @('dlssnr-amd\CC_SMALL_FP8.bin', 'dlssnr-amd\dlssnr-small.bin')) {
                $cand = Join-Path $gameDir $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiSmall = $cand; break }
            }
        }
        if (-not $mochiExperimental) {
            $gExpRels = if ($isRdna4Schema3) { @('dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin') } elseif ($isRdna3Schema3) { @('dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin') } else { @('dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin') }
            foreach ($rel in $gExpRels) {
                $cand = Join-Path $gameDir $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiExperimental = $cand; break }
            }
        }
        if (-not $mochiInt4) {
            $gInt4Rels = if ($isRdna4Schema3) { @('dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin') } elseif ($isRdna3Schema3) { @('dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\dlssnr-int4.bin') } else { @('dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\dlssnr-int4.bin') }
            foreach ($rel in $gInt4Rels) {
                $cand = Join-Path $gameDir $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiInt4 = $cand; break }
            }
        }
        if (-not $mochiNv) {
            $cand = Join-Path $gameDir 'nvngx_dlssnr.dll'
            if (Test-Path -LiteralPath $cand -PathType Leaf) { $mochiNv = $cand }
        }
    }
    foreach ($ld in $localDataDirs) {
        if (-not $mochiModel) {
            foreach ($rel in @('CC_SILVER_AARDWOLD.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD.bin', 'dlssnr.bin', 'dlssnr-amd\dlssnr.bin')) {
                $cand = Join-Path $ld $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiModel = $cand; break }
            }
        }
        if (-not $mochiSmall) {
            foreach ($rel in @('CC_SMALL_FP8.bin', 'dlssnr-amd\CC_SMALL_FP8.bin', 'dlssnr-small.bin', 'dlssnr-amd\dlssnr-small.bin')) {
                $cand = Join-Path $ld $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiSmall = $cand; break }
            }
        }
        if (-not $mochiExperimental) {
            $ldExpRels = if ($isRdna4Schema3) { @('CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin') } elseif ($isRdna3Schema3) { @('CC_SMALL_FP8_OPTIMIZED.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin') } else { @('CC_SMALL_FP8_OPTIMIZED.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED.bin', 'CC_SMALL_FP8_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SMALL_FP8_OPTIMIZED_RDNA4.bin') }
            foreach ($rel in $ldExpRels) {
                $cand = Join-Path $ld $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiExperimental = $cand; break }
            }
        }
        if (-not $mochiInt4) {
            $ldInt4Rels = if ($isRdna4Schema3) { @('CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin') } elseif ($isRdna3Schema3) { @('CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-int4.bin') } else { @('CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin', 'CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-amd\CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin', 'dlssnr-int4.bin') }
            foreach ($rel in $ldInt4Rels) {
                $cand = Join-Path $ld $rel
                if ((Test-Path -LiteralPath $cand -PathType Leaf) -and (Get-Item -LiteralPath $cand).Length -gt 0) { $mochiInt4 = $cand; break }
            }
        }
    }
    if (-not $mochiNv) {
        foreach ($dll in $sourceDlls) {
            if (Test-Path -LiteralPath $dll -PathType Leaf) { $mochiNv = $dll; break }
        }
    }
    $missingMochiPackage = @()
    if (-not $mochiAsi) { $missingMochiPackage += 'OptiScaler/plugins/dlssnr-amd.asi' }
    if ($mochiAsi) {
        foreach ($relative in @('dlssnr-amd/shaders', 'dlssnr-amd/aco')) {
            if (-not (Resolve-DlssnrPkgDir $pkgRoot $relative $HotDlssnrRoot)) { $missingMochiPackage += $relative }
        }
        foreach ($relative in @('dlssnr-amd/aco/rdna3/d3d12_outer.nra', 'model-tools/dlssnr_extract_model.exe')) {
            if (-not (Resolve-DlssnrPkgFile $pkgRoot $relative $HotDlssnrRoot)) { $missingMochiPackage += $relative }
        }
        $hasRdna4Outer = [bool](Resolve-DlssnrPkgFile $pkgRoot 'dlssnr-amd/aco/rdna4/d3d12_outer.nra' $HotDlssnrRoot) -or
            [bool](Resolve-DlssnrPkgFile $pkgRoot 'dlssnr-amd/aco/d3d12_outer.nra' $HotDlssnrRoot)
        if (-not $hasRdna4Outer) { $missingMochiPackage += 'dlssnr-amd/aco/rdna4/d3d12_outer.nra' }
    }
    $canMochiRuntime = $missingMochiPackage.Count -eq 0
    $hasMochiModel = [bool]($mochiModel -or $mochiSmall)
    $mochiPreparable = (-not $hasMochiModel) -and [bool]$mochiNv
    $mochiOriginalReady = [bool]$mochiModel
    $mochiSmallReady = [bool]$mochiSmall
    $mochiExperimentalReady = [bool]$mochiExperimental
    $mochiInt4Ready = [bool]$mochiInt4
    $mochiSourceProvidesOriginal = [bool]$mochiNv
    $mochiSourceProvidesSmall = [bool]$mochiNv
    $mochiDelta = if ($isRdna4Schema3) {
        [bool](Resolve-DlssnrPkgFile $pkgRoot 'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta' $HotDlssnrRoot)
    } elseif ($isRdna3Schema3) {
        [bool](Resolve-DlssnrPkgFile $pkgRoot 'CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta' $HotDlssnrRoot)
    } else {
        [bool](Resolve-DlssnrPkgFile $pkgRoot 'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta' $HotDlssnrRoot) -or
        [bool](Resolve-DlssnrPkgFile $pkgRoot 'CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta' $HotDlssnrRoot) -or
        [bool](Resolve-DlssnrPkgFile $pkgRoot 'experimental/dlssnr-small-experimental.delta' $HotDlssnrRoot)
    }
    $mochiSilverDelta = [bool](Resolve-DlssnrPkgFile $pkgRoot 'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta' $HotDlssnrRoot)
    $mochiInt4Data = [bool](Resolve-DlssnrPkgDir $pkgRoot 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED-ultra' $HotDlssnrRoot) -or
        [bool](Resolve-DlssnrPkgDir $pkgRoot 'dlssnr-amd/CC_SILVER_AARDWOLD_OPTIMIZED-balanced' $HotDlssnrRoot) -or
        [bool](Resolve-DlssnrPkgDir $pkgRoot 'dlssnr-amd/int4-ultra' $HotDlssnrRoot) -or
        [bool](Resolve-DlssnrPkgDir $pkgRoot 'dlssnr-amd/int4' $HotDlssnrRoot)
    $mochiInt4Tool = [bool](Resolve-DlssnrPkgFile $pkgRoot 'model-tools/dlssnr-int4-weights.exe' $HotDlssnrRoot)
    $mochiExperimentalPreparable = (-not $mochiExperimentalReady) -and
        ($mochiSmallReady -or $mochiSourceProvidesSmall) -and $mochiDelta
    $mochiInt4Preparable = (-not $mochiInt4Ready) -and
        ($mochiOriginalReady -or $mochiSourceProvidesOriginal) -and $(if ($isRdna4Schema3) { $mochiSilverDelta } else { $mochiInt4Data -and $mochiInt4Tool })
    $mochiPreparation = if (-not $canMochiRuntime) { 'missing-runtime' } elseif ($hasMochiModel) { 'ready' } elseif ($mochiNv) { 'preparable' } else { 'missing-helper' }
    $mochiEnabled = $canMochiRuntime -and $hasMochiModel
    $mochiReason = if (-not $canMochiRuntime) { 'Runtime missing' } elseif ($hasMochiModel) { 'Ready' } elseif ($mochiPreparable) { 'Model preparation required' } else { 'Model missing' }
    $backends += @{
        id = 'mochizuki'
        originalState = if ($mochiOriginalReady) { 'ready' } elseif ($mochiSourceProvidesOriginal) { 'preparable' } else { 'missing' }
        smallState = if ($mochiSmallReady) { 'ready' } elseif ($mochiSourceProvidesSmall) { 'preparable' } else { 'missing' }
        experimentalState = if ($mochiExperimentalReady) { 'ready' } elseif ($mochiExperimentalPreparable) { 'preparable' } else { 'missing' }
        int4State = if ($mochiInt4Ready) { 'ready' } elseif ($mochiInt4Preparable) { 'preparable' } else { 'missing' }
        preparationState = $mochiPreparation
        runtimeState = if ($canMochiRuntime) { 'ready' } else { 'missing' }
        modelState = if ($hasMochiModel) { 'ready' } elseif ($mochiPreparable) { 'preparable' } else { 'missing' }
        enabled = $mochiEnabled
        reasonCode = if (-not $canMochiRuntime) { 'missing-runtime' } elseif ($hasMochiModel) { 'ready' } elseif ($mochiPreparable) { 'preparable' } else { 'missing-model' }
        reason = $mochiReason
        hints = @(
            if (-not $hasMochiModel) {
                if ($mochiPreparable) { 'mochi-preparable' }
                else { 'mochi-source' }
                if (-not $mochiPreparable) { 'mochi-versions' }
            }
        )
        missingPackageFiles = $missingMochiPackage
    }

    return @($backends)
}
