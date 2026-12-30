# Windows PowerShell 5.1. Uses only disposable fixtures, not installed games.
$ErrorActionPreference = 'Stop'
$install = Join-Path $PSScriptRoot '..\install'
$work = Join-Path ([IO.Path]::GetTempPath()) ('nr-regression-' + [guid]::NewGuid().ToString('N'))
$local = $env:LOCALAPPDATA
function Assert($condition, $description) { if (-not $condition) { throw $description } }
function Put([string]$path, [string]$text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::WriteAllText($path, $text)
}
function Game($id, $exe, $root, $source = 'XBOX') {
    $g = New-Object OptScalerNR.Launcher.GameInfo
    $g.Id = $id; $g.Exe = $exe; $g.Root = $root; $g.Source = $source; $g.Name = $id
    return $g
}
try {
    $env:LOCALAPPDATA = Join-Path $work 'local'
    & (Join-Path $PSScriptRoot 'build-launcher.ps1')
    $builtExe = (Resolve-Path (Join-Path $PSScriptRoot '..\..\exports\launcher\RedOtter.exe')).Path
    $vi = [Diagnostics.FileVersionInfo]::GetVersionInfo($builtExe)
    Assert ($vi.CompanyName -eq 'TheAutomatic' -and $vi.LegalCopyright -like '*TheAutomatic*' -and $vi.LegalCopyright -like '*dlss-5-amd-project*' -and $vi.ProductName -eq 'RedOtter' -and -not [string]::IsNullOrWhiteSpace($vi.ProductVersion)) "Missing EXE FileVersionInfo metadata: $($vi | Out-String)"
    & (Join-Path $PSScriptRoot 'build-launcher.ps1') -OutDir (Join-Path $work 'ver-override') -Version 'v9.8.7-alpha1'
    $viOverride = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $work 'ver-override\RedOtter.exe'))
    Assert ($viOverride.ProductVersion -eq '9.8.7-alpha1' -and $viOverride.FileVersion -eq '9.8.7.0') "build-launcher.ps1 -Version override failed: $($viOverride | Out-String)"
    Assert ((Get-Content -LiteralPath (Join-Path $work 'ver-override\build.json') -Raw | ConvertFrom-Json).version -eq '9.8.7-alpha1') 'build.json missing version override'
    Add-Type -AssemblyName PresentationFramework
    $asm = [Reflection.Assembly]::LoadFrom($builtExe)
    $type = $asm.GetType('OptScalerNR.Launcher.MainController', $true)
    $paths = $asm.GetType('OptScalerNR.Launcher.GamePaths', $true)
    $data = $asm.GetType('OptScalerNR.Launcher.DlssnrLocalData', $true)
    $static = [Reflection.BindingFlags]'Static,NonPublic'
    $instance = [Reflection.BindingFlags]'Instance,NonPublic'
    . (Join-Path $install 'library-scan.ps1')
    $games = @(
        foreach ($package in 'One','Two') {
            $content = Join-Path $work "XboxGames\$package\Content"
            $path = Join-Path $content 'bin\Game.exe'
            Put $path $package
            Put (Join-Path $content 'MicrosoftGame.Config') '<Game><ExecutableList><Executable Name="bin\Game.exe" TargetDeviceFamily="PC"/></ExecutableList></Game>'
            $hits = @(Get-OptScalerXboxExes $content)
            Assert ($hits.Count -eq 1 -and $hits[0].path -eq $path) "Wrong Xbox target: $package"
            Assert ($paths::Normalize($path) -eq $path) "Remapped direct path: $path"
            Game "xbox:$package" $path $content
        }
    )
    # Xbox Cyberpunk 2077 layout: MicrosoftGame.Config names cpLauncher.exe while OtterRR/dlssnr-amd helpers exist.
    $cpContent = Join-Path $work 'XboxGames\Cyberpunk 2077\Content'
    $cpExe = Join-Path $cpContent 'cpLauncher.exe'
    Put $cpExe ('x' * 4096)
    Put (Join-Path $cpContent 'gamelaunchhelper.exe') ('g' * 256)
    Put (Join-Path $cpContent 'nvngx_dlss.dll') 'dlss'
    Put (Join-Path $cpContent 'OtterRR\tools\otterrr-cap-check.exe') ('o' * 8192)
    Put (Join-Path $cpContent 'dlssnr-amd\nr_present_probe.exe') ('p' * 8192)
    Put (Join-Path $cpContent 'mods\tool.exe') ('t' * 8192)
    Put (Join-Path $cpContent 'MicrosoftGame.Config') '<Game><ExecutableList><Executable Name="cpLauncher.exe" TargetDeviceFamily="PC"/></ExecutableList></Game>'
    $cpHits = @(Get-OptScalerXboxExes $cpContent)
    Assert ($cpHits.Count -eq 1 -and $cpHits[0].path -eq $cpExe) "Xbox Cyberpunk 2077 picked wrong target: $($cpHits | ConvertTo-Json -Compress)"
    # Xbox UE layout: MicrosoftGame.Config points at a root stub launcher without upscaler DLLs, while WinGDK-Shipping.exe lives deeper.
    $ueContent = Join-Path $work 'XboxGames\UeSample\Content'
    $ueStub = Join-Path $ueContent 'GameLauncher.exe'
    $ueShip = Join-Path $ueContent 'Proj\Binaries\WinGDK\Proj-WinGDK-Shipping.exe'
    Put $ueStub ('s' * 1024)
    Put $ueShip ('w' * 2048)
    Put (Join-Path $ueContent 'MicrosoftGame.Config') '<Game><ExecutableList><Executable Name="GameLauncher.exe" TargetDeviceFamily="PC"/></ExecutableList></Game>'
    $ueHits = @(Get-OptScalerXboxExes $ueContent)
    Assert ($ueHits.Count -eq 1 -and $ueHits[0].path -eq $ueShip) "Xbox UE layout did not prefer WinGDK-Shipping.exe: $($ueHits | ConvertTo-Json -Compress)"
    # Xbox non-upscaler launcher tie-breaker: manifest *launcher.exe must never beat a real exe on equal rank.
    $tieContent = Join-Path $work 'XboxGames\LauncherTie\Content'
    $tieLauncher = Join-Path $tieContent 'SkyrimSELauncher.exe'
    $tieGame = Join-Path $tieContent 'SkyrimSE.exe'
    Put $tieLauncher ('l' * 4096)
    Put $tieGame ('g' * 4096)
    Put (Join-Path $tieContent 'MicrosoftGame.Config') '<Game><ExecutableList><Executable Name="SkyrimSELauncher.exe" TargetDeviceFamily="PC"/></ExecutableList></Game>'
    $tieHits = @(Get-OptScalerXboxExes $tieContent)
    Assert ($tieHits.Count -eq 1 -and $tieHits[0].path -eq $tieGame) "Xbox launcher tie-breaker picked launcher over game exe: $($tieHits | ConvertTo-Json -Compress)"
    $win = Join-Path $work 'WindowsApps\One\Game.exe'
    Put $win 'protected fixture'
    Assert ($null -eq $paths::Normalize($win)) 'WindowsApps accepted by launcher'
    foreach ($action in 'inspect','update','uninstall') {
        $req = Join-Path $work 'request.json'
        $res = Join-Path $work 'result.json'
        # An explicitly empty package prevents real setup/uninstall even on a broken resolver.
        Put $req (@{schema=1;requestId='test';action=$action;gameExe=$win;packageRoot=$work} | ConvertTo-Json)
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
        $result = Get-Content -LiteralPath $res -Raw | ConvertFrom-Json
        Assert ($LASTEXITCODE -eq 1 -and $result.error -like '*XboxGames*' -and -not $result.effectiveGameDir) "$action used WindowsApps"
    }

    $probePath = Join-Path $install 'proxy-probe.ps1'
    . $probePath
    $bitnessDir = Join-Path $work 'ReShadeBitness'
    [void][IO.Directory]::CreateDirectory($bitnessDir)
    $peProbe = $asm.GetType('OptScalerNR.Launcher.PeProbe', $true)
    foreach ($bits in 32,64) {
        $systemDir = if ($bits -eq 32) { [Environment]::GetFolderPath('SystemX86') } else { [Environment]::SystemDirectory }
        $exe = Join-Path $bitnessDir "Game$bits.exe"
        Copy-Item -LiteralPath (Join-Path $systemDir 'where.exe') -Destination $exe
        $pe = Get-ProxyRecommendation $exe
        Assert ($pe.pe.bitness -eq $bits -and $pe.pe.ok -and !$pe.blockInstall -and @($pe.pe.imports).Count -gt 0) "Incorrect ${bits}-bit PE probe: $($pe.pe | ConvertTo-Json -Compress)"
        Assert ($peProbe::ReadGameBitness($exe) -eq $bits) "Launcher did not detect $bits-bit PE"
    }
    $x86 = Join-Path $bitnessDir 'Game32.exe'
    $pkgFixture = Join-Path $work 'ReShadePackage'
    Put (Join-Path $pkgFixture 'OptiScaler.dll') 'test package'
    Copy-Item -LiteralPath (Join-Path $install 'install.ps1'), (Join-Path $install 'uninstall.ps1'), (Join-Path $install 'install-capabilities.ps1') -Destination $pkgFixture
    Assert ($peProbe::ReadGameBitness((Join-Path $pkgFixture 'OptiScaler.dll')) -eq 0) 'Invalid PE was not reported as unknown'
    foreach ($mode in 'optiscaler','standalone') {
        Put $req (@{schema=1;requestId='test';action='install';gameExe=$x86;packageRoot=$pkgFixture;installMode=$mode} | ConvertTo-Json)
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
        $result = Get-Content -LiteralPath $res -Raw | ConvertFrom-Json
        Assert ($LASTEXITCODE -eq 1 -and $result.error -eq '32-bit games support ReShade mode only.') "x86 worker did not guard ${mode}: $($result.error)"
    }
    Put (Join-Path $bitnessDir 'dlssnr_amd.addon32') 'test add-on'
    Put (Join-Path $bitnessDir 'ReShade32.dll') 'test Vulkan layer'
    Assert ((Get-ProxyRecommendation $x86).installedMode -eq 'reshade-feeder-vulkan') 'x86 ReShade Vulkan install was not detected'
    Assert ($peProbe::DetectInstalledMode($bitnessDir) -eq 'reshade-feeder-vulkan') 'Launcher did not identify the x86 ReShade Vulkan install'
    Write-Host '32-bit and 64-bit PE probing, x86 mode restrictions, and x86 ReShade installation detection passed.'

    foreach ($rel in 'OptiScaler/plugins/dlssnr-amd.asi','model-tools/dlssnr_extract_model.exe',
            'dlssnr-amd/shaders/fixture','dlssnr-amd/aco/d3d12_outer.nra','dlssnr-amd/aco/rdna3/d3d12_outer.nra',
            'dlssnr-amd/CC_SMALL_FP8.bin','reshade/reshade-shaders/Shaders/DLSS5_Feed.fx',
            'reshade/ReShade32.dll','reshade/ReShade64.dll','reshade/dlssnr_amd.addon32','reshade/dlssnr_amd.addon64',
            'reshade/vk-override/implicit_layer/ReShade32.json','reshade/vk-override/implicit_layer/ReShade64.json',
            'dxvk/x86/d3d9.dll','dxvk/x86/dxgi.dll','vulkan/x86/vulkan-1.dll','vulkan/vulkan-1.dll') {
        Put (Join-Path $pkgFixture $rel) $rel
    }
    foreach ($bits in 32,64) {
        foreach ($mode in 'reshade-feeder','reshade-feeder-dx9','reshade-feeder-vulkan') {
            if ($bits -eq 64 -and $mode -eq 'reshade-feeder-dx9') { continue }
            $updating = $bits -eq 64 -and $mode -eq 'reshade-feeder-vulkan'
            $target = Join-Path $work $(if ($updating) { "$mode-32" } else { "$mode-$bits" })
            [void][IO.Directory]::CreateDirectory($target)
            $targetExe = Join-Path $target 'Game.exe'
            $fixtureBits = if ($mode -eq 'reshade-feeder-vulkan') { 64 } else { 32 }
            Copy-Item -LiteralPath (Join-Path $bitnessDir "Game$fixtureBits.exe") -Destination $targetExe
            $request = @{schema=1;requestId='test';action=$(if ($updating) { 'update' } else { 'install' });gameExe=$targetExe;packageRoot=$pkgFixture;installMode=$mode;
                explicitDecisions=@{mochizukiNetworks=@('small')}}
            if ($bits -ne $fixtureBits) { $request.gameBitness = $bits }
            Put $req ($request | ConvertTo-Json -Depth 5)
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
            $code = $LASTEXITCODE
            if ($code -ne 0) {
                Get-Content -LiteralPath (Join-Path $work 'setup.stdout.log'), (Join-Path $work 'setup.stderr.log') -ErrorAction SilentlyContinue | Write-Host
                throw "$mode $bits-bit failed: $(Get-Content -LiteralPath $res -Raw)"
            }
            $addon = "dlssnr_amd.addon$bits"
            $otherBits = if ($bits -eq 32) { 64 } else { 32 }
            $component = "ReShade$bits.dll"
            $targetDll = if ($mode -eq 'reshade-feeder') { 'dxgi.dll' } else { $component }
            Assert ((Get-Content -LiteralPath (Join-Path $target $addon) -Raw) -eq "reshade/$addon") "$mode installed wrong add-on"
            Assert ((Get-Content -LiteralPath (Join-Path $target $targetDll) -Raw) -eq "reshade/$component") "$mode installed wrong ReShade DLL"
            Assert (!(Test-Path -LiteralPath (Join-Path $target "dlssnr_amd.addon$otherBits"))) "$mode installed the other architecture's add-on"
            Assert (!(Test-Path -LiteralPath (Join-Path $target "ReShade$otherBits.dll"))) "$mode kept the other architecture's ReShade DLL"
            if ($mode -ne 'reshade-feeder') {
                $loader = if ($bits -eq 32) { 'vulkan/x86/vulkan-1.dll' } else { 'vulkan/vulkan-1.dll' }
                $layer = "vk-override/implicit_layer/ReShade$bits.json"
                Assert ((Get-Content -LiteralPath (Join-Path $target 'vulkan-1.dll') -Raw) -eq $loader) "$mode installed wrong Vulkan loader"
                Assert ((Get-Content -LiteralPath (Join-Path $target $layer) -Raw) -eq "reshade/$layer") "$mode installed wrong layer"
                Assert (!(Test-Path -LiteralPath (Join-Path $target "vk-override/implicit_layer/ReShade$otherBits.json"))) "$mode installed the other architecture's layer"
            }
            if ($mode -eq 'reshade-feeder-dx9') {
                foreach ($dll in 'd3d9.dll','dxgi.dll') {
                    Assert ((Get-Content -LiteralPath (Join-Path $target $dll) -Raw) -eq "dxvk/x86/$dll") "DX9 installed wrong DXVK $dll"
                }
            }
            Assert ((Get-ProxyRecommendation $targetExe).installedMode -eq $mode) "Could not identify installed $mode"
            Write-Host "Installed and verified ${bits}-bit payload for $mode."
        }
    }

    # Verify install-capabilities.ps1 accepts both layoutSchema 1 (aco/d3d12_outer.nra) and
    # layoutSchema 2 (aco/rdna4/d3d12_outer.nra), rejects packages missing both, and an in-place
    # schema-1 -> schema-2 game upgrade removes stale aco/d3d12_outer.nra while preserving CC_SMALL_FP8.bin.
    . (Join-Path $install 'install-capabilities.ps1')
    $capV1 = @(Get-OptScalerBackendCapabilities $pkgFixture $work | Where-Object { $_.id -eq 'mochizuki' })[0]
    Assert ($capV1.runtimeState -eq 'ready' -and @($capV1.missingPackageFiles).Count -eq 0) "Schema-1 package failed capabilities check: $($capV1 | ConvertTo-Json -Compress)"

    $pkgFixtureV2 = Join-Path $work 'ReShadePackageV2'
    Put (Join-Path $pkgFixtureV2 'OptiScaler.dll') 'test package v2'
    Copy-Item -LiteralPath (Join-Path $install 'install.ps1'), (Join-Path $install 'uninstall.ps1'), (Join-Path $install 'install-capabilities.ps1') -Destination $pkgFixtureV2
    foreach ($rel in 'OptiScaler/plugins/dlssnr-amd.asi','model-tools/dlssnr_extract_model.exe',
            'dlssnr-amd/shaders/fixture','dlssnr-amd/aco/rdna4/d3d12_outer.nra','dlssnr-amd/aco/rdna3/d3d12_outer.nra',
            'reshade/reshade-shaders/Shaders/DLSS5_Feed.fx',
            'reshade/ReShade32.dll','reshade/ReShade64.dll','reshade/dlssnr_amd.addon32','reshade/dlssnr_amd.addon64',
            'reshade/vk-override/implicit_layer/ReShade32.json','reshade/vk-override/implicit_layer/ReShade64.json',
            'dxvk/x86/d3d9.dll','dxvk/x86/dxgi.dll','vulkan/x86/vulkan-1.dll','vulkan/vulkan-1.dll') {
        Put (Join-Path $pkgFixtureV2 $rel) "v2:$rel"
    }
    $capV2 = @(Get-OptScalerBackendCapabilities $pkgFixtureV2 $work | Where-Object { $_.id -eq 'mochizuki' })[0]
    Assert ($capV2.runtimeState -eq 'ready' -and @($capV2.missingPackageFiles).Count -eq 0) "Schema-2 package failed capabilities check: $($capV2 | ConvertTo-Json -Compress)"

    $pkgFixtureMissingRdna4 = Join-Path $work 'ReShadePackageMissingRdna4'
    foreach ($rel in 'OptiScaler/plugins/dlssnr-amd.asi','model-tools/dlssnr_extract_model.exe',
            'dlssnr-amd/shaders/fixture','dlssnr-amd/aco/rdna3/d3d12_outer.nra') {
        Put (Join-Path $pkgFixtureMissingRdna4 $rel) $rel
    }
    $capMissing = @(Get-OptScalerBackendCapabilities $pkgFixtureMissingRdna4 $work | Where-Object { $_.id -eq 'mochizuki' })[0]
    Assert ($capMissing.runtimeState -eq 'missing' -and ($capMissing.missingPackageFiles -contains 'dlssnr-amd/aco/rdna4/d3d12_outer.nra')) "Missing RDNA4 archive was not reported: $($capMissing | ConvertTo-Json -Compress)"

    $upgradeTarget = Join-Path $work 'reshade-feeder-64'
    $upgradeExe = Join-Path $upgradeTarget 'Game.exe'
    Assert (Test-Path -LiteralPath (Join-Path $upgradeTarget 'dlssnr-amd/aco/d3d12_outer.nra') -PathType Leaf) 'Pre-upgrade schema-1 aco/d3d12_outer.nra missing'
    Put (Join-Path $upgradeTarget 'dlssnr-amd/CC_SMALL_FP8.bin') 'preserved-small-model'
    $upgradeReq = @{schema=1;requestId='test-schema2-upgrade';action='update';gameExe=$upgradeExe;packageRoot=$pkgFixtureV2;installMode='reshade-feeder';
        explicitDecisions=@{mochizukiNetworks=@('small')}}
    Put $req ($upgradeReq | ConvertTo-Json -Depth 5)
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath (Join-Path $work 'setup.stdout.log'), (Join-Path $work 'setup.stderr.log') -ErrorAction SilentlyContinue | Write-Host
        throw "Schema-1 -> Schema-2 upgrade failed: $(Get-Content -LiteralPath $res -Raw)"
    }
    Assert (!(Test-Path -LiteralPath (Join-Path $upgradeTarget 'dlssnr-amd/aco/d3d12_outer.nra'))) 'Stale schema-1 aco/d3d12_outer.nra survived schema-2 upgrade'
    Assert ((Get-Content -LiteralPath (Join-Path $upgradeTarget 'dlssnr-amd/aco/rdna4/d3d12_outer.nra') -Raw) -eq 'v2:dlssnr-amd/aco/rdna4/d3d12_outer.nra') 'Schema-2 aco/rdna4/d3d12_outer.nra missing after upgrade'
    Assert ((Get-Content -LiteralPath (Join-Path $upgradeTarget 'dlssnr-amd/aco/rdna3/d3d12_outer.nra') -Raw) -eq 'v2:dlssnr-amd/aco/rdna3/d3d12_outer.nra') 'Schema-2 aco/rdna3/d3d12_outer.nra missing after upgrade'
    Assert ((Get-Content -LiteralPath (Join-Path $upgradeTarget 'dlssnr-amd/CC_SMALL_FP8.bin') -Raw) -eq 'preserved-small-model') 'CC_SMALL_FP8.bin was not preserved across schema-1 -> schema-2 upgrade'
    Write-Host 'PASS schema-1 & schema-2 capabilities and in-place schema-1 -> schema-2 game upgrade.'

    # Verify Scheme A (components/dlssnr/) + schema-3 RDNA4 vs RDNA3 weight/INI split and legacy root model migration.
    $pkgFixtureV3 = Join-Path $work 'ReShadePackageV3'
    Put (Join-Path $pkgFixtureV3 'OptiScaler.dll') 'test package v3'
    Copy-Item -LiteralPath (Join-Path $install 'install.ps1'), (Join-Path $install 'uninstall.ps1'), (Join-Path $install 'install-capabilities.ps1') -Destination $pkgFixtureV3
    Put (Join-Path $pkgFixtureV3 'OptiScaler/plugins/dlssnr-amd.asi') 'v3:asi'
    foreach ($rel in 'model-tools/dlssnr_extract_model.exe','model-tools/gpu-ids.txt',
            'dlssnr-amd/shaders/fixture','dlssnr-amd/aco/rdna4/d3d12_outer.nra','dlssnr-amd/aco/rdna3/d3d12_outer.nra',
            'dlssnr-amd/aco/rdna3/CC_SMALL_FP8_OPTIMIZED-performance/dummy',
            'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED-ultra/dummy',
            'reshade/reshade-shaders/Shaders/DLSS5_Feed.fx',
            'reshade/ReShade32.dll','reshade/ReShade64.dll','reshade/dlssnr_amd.addon32','reshade/dlssnr_amd.addon64',
            'reshade/vk-override/implicit_layer/ReShade32.json','reshade/vk-override/implicit_layer/ReShade64.json',
            'dxvk/x86/d3d9.dll','dxvk/x86/dxgi.dll','vulkan/x86/vulkan-1.dll','vulkan/vulkan-1.dll') {
        Put (Join-Path $pkgFixtureV3 "components/dlssnr/$rel") "v3:$rel"
    }
    Put (Join-Path $pkgFixtureV3 'components/dlssnr/compat.json') '{"component":"dlssnr","layoutSchema":3,"minLauncherVersion":"2.3.8-alpha1"}'
    Put (Join-Path $pkgFixtureV3 'components/dlssnr/ini/dlssnr-amd-addon.ini') "[Network]`r`nModel = CC_SMALL_FP8`r`n[RenoDX]`r`nEnabled = 0`r`n[CC_SMALL_FP8_OPTIMIZED]`r`nLayers = 2`r`n[CC_SILVER_AARDWOLD_OPTIMIZED]`r`nLayers = 3`r`n"
    # Build minimal valid NRMODEL1 base pack + identity NRXDIFF1 delta for both root (RDNA4) and rdna3/
    function New-DummyNrModel([string]$p, [byte]$tag) {
        $nameBytes = [Text.Encoding]::UTF8.GetBytes('w')
        $data = [byte[]]@($tag, 2, 3, 4)
        $off = [uint64](16 + 4 + $nameBytes.Length + 16)
        $ms = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter($ms)
        $bw.Write([Text.Encoding]::ASCII.GetBytes('NRMODEL1')); $bw.Write([uint32]1); $bw.Write([uint32]0)
        $bw.Write([uint32]$nameBytes.Length); $bw.Write($nameBytes); $bw.Write($off); $bw.Write([uint64]$data.Length); $bw.Write($data)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))
        $bw.Flush(); [IO.File]::WriteAllBytes($p, $ms.ToArray())
    }
    function New-DummyDelta([string]$p, [byte]$mask) {
        $nameBytes = [Text.Encoding]::UTF8.GetBytes('w')
        $diff = [byte[]]@($mask, 0, 0, 0)
        $ms = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter($ms)
        $bw.Write([Text.Encoding]::ASCII.GetBytes('NRXDIFF1')); $bw.Write([uint32]1)
        $bw.Write([uint32]$nameBytes.Length); $bw.Write($nameBytes); $bw.Write([uint64]$diff.Length); $bw.Write($diff)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))
        $bw.Flush(); [IO.File]::WriteAllBytes($p, $ms.ToArray())
    }
    New-DummyNrModel (Join-Path $pkgFixtureV3 'dlssnr-amd/CC_SMALL_FP8.bin') 0x10
    New-DummyDelta (Join-Path $pkgFixtureV3 'components/dlssnr/CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta') 0x04
    New-DummyDelta (Join-Path $pkgFixtureV3 'components/dlssnr/CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta') 0x03
    $capV3 = @(Get-OptScalerBackendCapabilities $pkgFixtureV3 $work | Where-Object { $_.id -eq 'mochizuki' })[0]
    Assert ($capV3.runtimeState -eq 'ready' -and @($capV3.missingPackageFiles).Count -eq 0) "Scheme A schema-3 package failed capabilities check: $($capV3 | ConvertTo-Json -Compress)"

    # Verify schema-3 AMD GPU disambiguation (discrete RDNA4 vs APU RDNA3 iGPU).
    $gpuIdMap = @{ '7550' = 'rdna4'; '744c' = 'rdna3'; '1900' = 'rdna3' }
    Assert ((Resolve-DlssnrGameGpuFromAdapters @(
        [pscustomobject]@{ Name = 'AMD Radeon RX 9070 XT'; PNPDeviceID = 'PCI\VEN_1002&DEV_7550&REV_C0'; ConfigManagerErrorCode = 0; Status = 'OK' },
        [pscustomobject]@{ Name = 'AMD Radeon 780M Graphics'; PNPDeviceID = 'PCI\VEN_1002&DEV_1900&SUBSYS_B0161F4C&REV_B3'; ConfigManagerErrorCode = 0; Status = 'OK' }
    ) $gpuIdMap) -eq 'rdna4') 'Discrete RX 9070 XT should win over integrated 780M'
    Assert ((Resolve-DlssnrGameGpuFromAdapters @(
        [pscustomobject]@{ Name = 'AMD Radeon 780M Graphics'; PNPDeviceID = 'PCI\VEN_1002&DEV_1900&SUBSYS_B0161F4C&REV_B3'; ConfigManagerErrorCode = 0; Status = 'OK' }
    ) $gpuIdMap) -eq 'rdna3') 'Standalone 780M should resolve to rdna3'
    Assert ((Resolve-DlssnrGameGpuFromAdapters @(
        [pscustomobject]@{ Name = 'AMD Radeon RX 9070 XT'; PNPDeviceID = 'PCI\VEN_1002&DEV_7550&REV_C0'; ConfigManagerErrorCode = 0; Status = 'OK' },
        [pscustomobject]@{ Name = 'AMD Radeon RX 7900 XTX'; PNPDeviceID = 'PCI\VEN_1002&DEV_744C&REV_C8'; ConfigManagerErrorCode = 0; Status = 'OK' }
    ) $gpuIdMap) -eq '') 'Two active discrete AMD generations must stay ambiguous'
    Assert ((Resolve-DlssnrGameGpuFromAdapters @(
        [pscustomobject]@{ Name = 'AMD Radeon RX 7900 XTX'; PNPDeviceID = 'PCI\VEN_1002&DEV_744C&REV_C8'; ConfigManagerErrorCode = 22; Status = 'Error' },
        [pscustomobject]@{ Name = 'AMD Radeon RX 9070 XT'; PNPDeviceID = 'PCI\VEN_1002&DEV_7550&REV_C0'; ConfigManagerErrorCode = 0; Status = 'OK' }
    ) $gpuIdMap) -eq 'rdna4') 'Started RX 9070 XT should beat disabled RX 7900 XTX'
    Write-Host 'PASS schema-3 AMD GPU disambiguation (discrete vs APU iGPU).'

    # Empty/unknown GPU IDs must fail before any install, uninstall, or source migration.
    foreach ($existing in @($false, $true)) {
        $target = Join-Path $work "schema3-unknown-$existing"
        [void][IO.Directory]::CreateDirectory($target)
        if ($existing) {
            Put (Join-Path $target 'amd-presr-install.txt') "project=OptScaler(NR)"
            Put (Join-Path $target 'OptiScaler.ini') 'previous install settings'
            Put (Join-Path $target 'dxgi.dll') 'previous proxy'
        }
        $before = @(Get-ChildItem -LiteralPath $target -File -Recurse | Get-FileHash | Sort-Object Path | ForEach-Object { "$($_.Path)=$($_.Hash)" }) -join ";"
        $failure = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $pkgFixtureV3 'install.ps1') -Root $pkgFixtureV3 -GameDir $target -NonInteractive -UninstallExisting -NoPause
        Assert ($LASTEXITCODE -eq 1 -and ($failure -join " ") -like '*Could not uniquely determine AMD GPU architecture*') "Unexpected Schema-3 preflight result: $failure"
        $after = @(Get-ChildItem -LiteralPath $target -File -Recurse | Get-FileHash | Sort-Object Path | ForEach-Object { "$($_.Path)=$($_.Hash)" }) -join ";"
        Assert ($after -ceq $before -and @(Get-ChildItem -LiteralPath $target -Directory).Count -eq 0) "Unknown GPU modified game files (existing=$existing)"
        Assert (Test-Path -LiteralPath (Join-Path $pkgFixtureV3 'dlssnr-amd/CC_SMALL_FP8.bin')) 'Unknown GPU migrated the source package model'
    }
    Write-Host 'PASS Unknown schema-3 GPU left fresh and existing installations unchanged.'

    $custom = Join-Path $work 'custom-plugin-uninstall'
    Put (Join-Path $custom 'OptiScaler.ini') "[Plugins]`r`nPath=custom-plugins`r`n"
    foreach ($name in 'CameraFilters.asi','AmdSpoofing.asi','unrelated.asi') { Put (Join-Path $custom "custom-plugins/$name") $name }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'uninstall.ps1') -GameDir $custom -NonInteractive -NoPause
    Assert ($LASTEXITCODE -eq 0) 'Custom plugin directory uninstall failed'
    Assert (!(Test-Path (Join-Path $custom 'custom-plugins/AmdSpoofing.asi')) -and !(Test-Path (Join-Path $custom 'custom-plugins/CameraFilters.asi'))) 'Owned plugin left behind'
    Assert ((Get-Content (Join-Path $custom 'custom-plugins/unrelated.asi') -Raw) -ceq 'unrelated.asi') 'Uninstall touched foreign plugin'
    Write-Host 'PASS Custom plugin removal preserved unrelated sibling.'

    $optiCustomKeep = Join-Path $work 'optiscaler-custom-keep-uninstall'
    Put (Join-Path $optiCustomKeep 'dlssnr-amd-install.txt') "# format=v2-per-file`r`nD OptiScaler`r`nD OptiScaler/custom`r`n"
    Put (Join-Path $optiCustomKeep 'OptiScaler/amd_fidelityfx_upscaler_dx12.dll') 'ffx'
    Put (Join-Path $optiCustomKeep 'OptiScaler/D3D12_OptiScaler/D3D12Core.dll') 'd3d12'
    Put (Join-Path $optiCustomKeep 'OptiScaler/plugins/OtterRR.asi') 'otterrr'
    Put (Join-Path $optiCustomKeep 'OptiScaler/custom/Custom Plugins README.txt') 'bundled readme'
    Put (Join-Path $optiCustomKeep 'OptiScaler/custom/MyRR/dlssd/nvngx_dlssd.dll') 'user-custom-rr'
    Put (Join-Path $optiCustomKeep 'OptiScaler/custom/user_note.txt') 'keep-me'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'uninstall.ps1') -GameDir $optiCustomKeep -NonInteractive -NoPause
    Assert ($LASTEXITCODE -eq 0) 'OptiScaler\custom preserve uninstall failed'
    Assert (!(Test-Path -LiteralPath (Join-Path $optiCustomKeep 'OptiScaler/amd_fidelityfx_upscaler_dx12.dll'))) 'Owned OptiScaler DLL survived uninstall'
    Assert (!(Test-Path -LiteralPath (Join-Path $optiCustomKeep 'OptiScaler/D3D12_OptiScaler'))) 'Owned D3D12_OptiScaler dir survived uninstall'
    Assert (!(Test-Path -LiteralPath (Join-Path $optiCustomKeep 'OptiScaler/plugins'))) 'Owned OptiScaler\plugins dir survived uninstall'
    Assert (!(Test-Path -LiteralPath (Join-Path $optiCustomKeep 'OptiScaler/custom/Custom Plugins README.txt'))) 'Bundled Custom Plugins README.txt survived uninstall'
    Assert ([IO.File]::ReadAllText((Join-Path $optiCustomKeep 'OptiScaler/custom/MyRR/dlssd/nvngx_dlssd.dll')) -ceq 'user-custom-rr') 'Uninstall wiped user OptiScaler\custom provider'
    Assert ([IO.File]::ReadAllText((Join-Path $optiCustomKeep 'OptiScaler/custom/user_note.txt')) -ceq 'keep-me') 'Uninstall wiped user OptiScaler\custom file'

    $optiCustomEmpty = Join-Path $work 'optiscaler-custom-readme-only-uninstall'
    Put (Join-Path $optiCustomEmpty 'OptiScaler/amd_fidelityfx_upscaler_dx12.dll') 'ffx'
    Put (Join-Path $optiCustomEmpty 'OptiScaler/custom/Custom Plugins README.txt') 'bundled readme'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'uninstall.ps1') -GameDir $optiCustomEmpty -NonInteractive -NoPause
    Assert ($LASTEXITCODE -eq 0) 'OptiScaler README-only custom uninstall failed'
    Assert (!(Test-Path -LiteralPath (Join-Path $optiCustomEmpty 'OptiScaler'))) 'README-only OptiScaler dir was not fully removed on uninstall'
    Write-Host 'PASS Full uninstall preserves user OptiScaler\custom and removes README-only OptiScaler.'

    $v3Rdna4Target = Join-Path $work 'schema3-rdna4'
    [void][IO.Directory]::CreateDirectory($v3Rdna4Target)
    Copy-Item -LiteralPath (Join-Path $bitnessDir 'Game64.exe') -Destination (Join-Path $v3Rdna4Target 'Game.exe')
    $v3Req4 = @{schema=1;requestId='test-s3-r4';action='install';gameExe=(Join-Path $v3Rdna4Target 'Game.exe');packageRoot=$pkgFixtureV3;installMode='reshade-feeder';
        explicitDecisions=@{mochizukiNetworks=@('small','experimental');dlssnrGpu='rdna4'}}
    Put $req ($v3Req4 | ConvertTo-Json -Depth 5)
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
    if ($LASTEXITCODE -ne 0) { throw "Schema-3 RDNA4 install failed: $(Get-Content -LiteralPath $res -Raw)" }
    Assert (Test-Path -LiteralPath (Join-Path $pkgFixtureV3 'components/dlssnr/dlssnr-amd/CC_SMALL_FP8.bin') -PathType Leaf) 'Legacy root CC_SMALL_FP8.bin did not migrate into components/dlssnr/dlssnr-amd/'
    Assert (Test-Path -LiteralPath (Join-Path $v3Rdna4Target 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_RDNA4.bin') -PathType Leaf) 'Schema-3 RDNA4 did not produce CC_SMALL_FP8_OPTIMIZED_RDNA4.bin'
    Assert (!(Test-Path -LiteralPath (Join-Path $v3Rdna4Target 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_INT4.bin'))) 'Schema-3 RDNA4 unexpectedly produced INT4 weights'
    Assert (!(Test-Path -LiteralPath (Join-Path $v3Rdna4Target 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED-ultra'))) 'Schema-3 RDNA4 unexpectedly copied INT4 dir'
    Assert (!(Test-Path -LiteralPath (Join-Path $v3Rdna4Target 'dlssnr-amd/aco/rdna3/CC_SMALL_FP8_OPTIMIZED-performance'))) 'Schema-3 RDNA4 did not prune aco/rdna3 optimized dir'
    $r4Ini = Get-Content -LiteralPath (Join-Path $v3Rdna4Target 'dlssnr-amd.ini') -Raw
    Assert ($r4Ini -notmatch '\[CC_SMALL_FP8_OPTIMIZED\]' -and $r4Ini -notmatch '\[CC_SILVER_AARDWOLD_OPTIMIZED\]') 'Schema-3 RDNA4 did not strip optimized INI sections'

    $v3Rdna3Target = Join-Path $work 'schema3-rdna3'
    [void][IO.Directory]::CreateDirectory($v3Rdna3Target)
    Copy-Item -LiteralPath (Join-Path $bitnessDir 'Game64.exe') -Destination (Join-Path $v3Rdna3Target 'Game.exe')
    $v3Req3 = @{schema=1;requestId='test-s3-r3';action='install';gameExe=(Join-Path $v3Rdna3Target 'Game.exe');packageRoot=$pkgFixtureV3;installMode='reshade-feeder';
        explicitDecisions=@{mochizukiNetworks=@('small','experimental');dlssnrGpu='rdna3'}}
    Put $req ($v3Req3 | ConvertTo-Json -Depth 5)
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work 'events.jsonl')
    if ($LASTEXITCODE -ne 0) { throw "Schema-3 RDNA3 install failed: $(Get-Content -LiteralPath $res -Raw)" }
    Assert (Test-Path -LiteralPath (Join-Path $v3Rdna3Target 'dlssnr-amd/CC_SMALL_FP8_OPTIMIZED.bin') -PathType Leaf) 'Schema-3 RDNA3 did not produce CC_SMALL_FP8_OPTIMIZED.bin'
    $r3Ini = Get-Content -LiteralPath (Join-Path $v3Rdna3Target 'dlssnr-amd.ini') -Raw
    Assert ($r3Ini -match '\[CC_SMALL_FP8_OPTIMIZED\]' -and $r3Ini -match '\[CC_SILVER_AARDWOLD_OPTIMIZED\]') 'Schema-3 RDNA3 stripped optimized INI sections'
    Write-Host 'PASS Scheme A schema-3 RDNA4 vs RDNA3 split and legacy root model migration.'

    # Exercise cache migration and selection without launching background workers.
    $ctrl = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
    $gamesField = $type.GetField('_allGames', $instance)
    $list = [Activator]::CreateInstance($gamesField.FieldType)
    $gamesField.SetValue($ctrl, $list)
    $hidden = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    $type.GetField('_hiddenGames', $instance).SetValue($ctrl, $hidden)
    $library = Join-Path $work 'library.json'
    $type.GetField('_settingsDir', $instance).SetValue($ctrl, $work)
    $type.GetField('_libraryPath', $instance).SetValue($ctrl, $library)
    Put $library (@{Games=@(@{id='stale';source='Manual';exe=$win})} | ConvertTo-Json -Depth 4)
    $type.GetMethod('LoadLibraryCache', $instance).Invoke($ctrl, $null)
    Assert ($list.Count -eq 0 -and (Get-Content $library -Raw) -notlike '*stale*') 'Old WindowsApps cache survived'
    $auto = Game $games[0].Id $games[0].Exe $games[0].Root
    $auto.ExeOverride = $false; $auto.CustomName = 'Custom'
    $manual = Game 'custom:1' $games[0].Exe $games[0].Root 'Manual'
    $manual.CustomCover = 'saved.png'
    $list.Add($auto); $list.Add($manual)
    $selection = $type.GetField('_selectedGame', $instance)
    $selection.SetValue($ctrl, $auto)
    $merge = $type.GetMethod('MergeScannedGames', $instance)
    $null = $merge.Invoke($ctrl, (,([OptScalerNR.Launcher.GameInfo[]]$games)))
    Assert ($list.Count -eq 2 -and $selection.GetValue($ctrl) -eq $manual -and $manual.CustomName -eq 'Custom' -and $manual.CustomCover -eq 'saved.png') 'Lost duplicate, overrides or selection'
    $earlier = Game 'folder' '' $games[0].Root 'Manual'
    $list.Clear(); $list.Add($earlier); $list.Add($games[1])
    $incoming = Game $games[1].Id $games[0].Exe $games[0].Root
    $null = $merge.Invoke($ctrl, (,([OptScalerNR.Launcher.GameInfo[]]@($incoming))))
    Assert ($list.Count -eq 2 -and $earlier.Exe -eq $games[0].Exe -and $games[1].Exe -ne $earlier.Exe) 'Did not retain earliest ID/EXE/root match'
    # Equal folder and EXE names on separate drives must not collapse. Simulate
    # a legacy first-drive row with a real explicit override outside its root.
    $legacy = Game 'xbox:Shared' $games[0].Exe 'C:\XboxGames\Shared\Content'
    $legacy.ExeOverride = $true
    $list.Clear(); $list.Add($legacy)
    $both = [OptScalerNR.Launcher.GameInfo[]]@(
        foreach ($drive in 'C','D') {
            $folder = $drive + ':\XboxGames\Shared'
            Game "xbox:$folder" "$folder\Content\Game.exe" "$folder\Content"
        }
    )
    $null = $merge.Invoke($ctrl, (,$both))
    Assert ($list.Count -eq 2 -and $list[0].Exe -eq $games[0].Exe -and $list[1].Id -eq $both[1].Id) 'Lost cross-volume Xbox game or explicit override'
    $hidden.Add('xbox:Shared', 'C:\XboxGames\Shared\Content\Old.exe')
    $list.Clear()
    $null = $merge.Invoke($ctrl, (,$both))
    Assert ($list.Count -eq 1 -and $list[0].Id -eq $both[1].Id) 'Legacy hide leaked across drives'
    # Stale cached OtterRR\tools\otterrr-cap-check.exe must self-heal both Exe and Root
    # for both explicit ExeOverride=$false and legacy ExeOverride=$null entries.
    $isAux = $type.GetMethod('IsAuxiliaryExe', $static)
    $badCpExe = Join-Path $cpContent 'OtterRR\tools\otterrr-cap-check.exe'
    Assert ($isAux.Invoke($null, @([string]$badCpExe))) 'IsAuxiliaryExe did not flag OtterRR\tools\otterrr-cap-check.exe'
    foreach ($ov in @($false, $null)) {
        $staleCp = Game 'xbox:c:\xboxgames\cyberpunk 2077' $badCpExe (Join-Path $cpContent 'OtterRR\tools') 'XBOX'
        $staleCp.ExeOverride = $ov
        $list.Clear()
        $list.Add($staleCp)
        $freshCp = Game 'xbox:c:\xboxgames\cyberpunk 2077' $cpExe '' 'XBOX'
        $null = $merge.Invoke($ctrl, (,([OptScalerNR.Launcher.GameInfo[]]@($freshCp))))
        Assert ($list.Count -eq 1 -and $list[0].Exe -eq $cpExe -and $list[0].Root -eq $cpContent) "MergeScannedGames failed to heal Exe/Root for ExeOverride=${ov}: exe=$($list[0].Exe) root=$($list[0].Root)"
    }
    # A hidden entry pointing at a RedOtter-owned artifact must not block a newly scanned real game exe,
    # while a user-hidden real game exe stays hidden.
    $hidden.Clear()
    $hidden.Add('xbox:c:\xboxgames\cyberpunk 2077', $badCpExe)
    $hidden.Add('xbox:Shared', 'C:\XboxGames\Shared\Content\Old.exe')
    $list.Clear()
    $freshCpFull = Game 'xbox:c:\xboxgames\cyberpunk 2077' $cpExe $cpContent 'XBOX'
    $sharedGame = Game 'xbox:C:\XboxGames\Shared' 'C:\XboxGames\Shared\Content\Game.exe' 'C:\XboxGames\Shared\Content' 'XBOX'
    $null = $merge.Invoke($ctrl, (,([OptScalerNR.Launcher.GameInfo[]]@($freshCpFull, $sharedGame))))
    Assert ($list.Count -eq 1 -and $list[0].Exe -eq $cpExe) "MergeScannedGames allowed stale OtterRR hidden entry to hide cpLauncher.exe or failed to hide real game exe: count=$($list.Count)"
    # UnhideGame clears the block without immediately re-adding the game, so a later scan finds it.
    $hiddenNames = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    $type.GetField('_hiddenGameNames', $instance).SetValue($ctrl, $hiddenNames)
    $hidden.Clear(); $hiddenNames.Clear(); $list.Clear()
    $hidden.Add('xbox:c:\xboxgames\cyberpunk 2077', $cpExe)
    $hiddenNames.Add('xbox:c:\xboxgames\cyberpunk 2077', 'Cyberpunk 2077')
    $unhide = $type.GetMethod('UnhideGame', $instance)
    Assert ($unhide.Invoke($ctrl, @('xbox:c:\xboxgames\cyberpunk 2077'))) 'UnhideGame returned false'
    Assert ($list.Count -eq 0 -and -not $hidden.ContainsKey('xbox:c:\xboxgames\cyberpunk 2077') -and -not $hiddenNames.ContainsKey('xbox:c:\xboxgames\cyberpunk 2077')) 'UnhideGame should remove block without adding to _allGames'
    $null = $merge.Invoke($ctrl, (,([OptScalerNR.Launcher.GameInfo[]]@($freshCpFull))))
    Assert ($list.Count -eq 1 -and $list[0].Exe -eq $cpExe) 'MergeScannedGames did not re-add game after UnhideGame'
    # TryRestoreHiddenEntry restores a valid hidden game without spawning UI/workers, rejects WindowsApps,
    # and malformed paths never throw in IsOwnedArtifactPath / IsAuxiliaryExe.
    $isOwned = $type.GetMethod('IsOwnedArtifactPath', $static)
    Assert (-not $isOwned.Invoke($null, @('C:\Bad<Path>\foo*.exe'))) 'IsOwnedArtifactPath threw or misclassified malformed path'
    Assert (-not $isAux.Invoke($null, @('C:\Bad<Path>\foo*.exe'))) 'IsAuxiliaryExe threw or misclassified malformed path'
    $hidden.Clear(); $hiddenNames.Clear(); $list.Clear()
    $hidden.Add('xbox:c:\xboxgames\cyberpunk 2077', $cpExe)
    $hiddenNames.Add('xbox:c:\xboxgames\cyberpunk 2077', 'Cyberpunk 2077')
    $hidden.Add('xbox:winapps', $win)
    $tryRestore = $type.GetMethod('TryRestoreHiddenEntry', $instance)
    Assert ($null -eq $tryRestore.Invoke($ctrl, @('xbox:winapps')) -and $hidden.ContainsKey('xbox:winapps') -and $list.Count -eq 0) 'TryRestoreHiddenEntry allowed WindowsApps path'
    $restored = $tryRestore.Invoke($ctrl, @('xbox:c:\xboxgames\cyberpunk 2077'))
    Assert ($null -ne $restored -and $list.Count -eq 1 -and $list[0].Id -eq 'xbox:c:\xboxgames\cyberpunk 2077' -and $list[0].Exe -eq $cpExe -and $list[0].Source -eq 'XBOX' -and $list[0].Name -eq 'Cyberpunk 2077' -and -not $hidden.ContainsKey('xbox:c:\xboxgames\cyberpunk 2077') -and -not $hiddenNames.ContainsKey('xbox:c:\xboxgames\cyberpunk 2077')) 'TryRestoreHiddenEntry did not restore valid game'
    Assert ($unhide.Invoke($ctrl, @('xbox:winapps')) -and -not $hidden.ContainsKey('xbox:winapps')) 'UnhideGame could not clear WindowsApps block'
    Write-Host 'PASS direct XboxGames, WindowsApps worker/cache rejection, indexed merge and selection'

    # Verify OptiScaler proxy fallback, conflict blocking, Wiki match, and manual override classification.
    $resolveProxy = $type.GetMethod('ResolveOptiScalerProxy', $static)
    Assert ($null -ne $resolveProxy) 'ResolveOptiScalerProxy method missing'
    $rFallback = $resolveProxy.Invoke($null, @($null, $null, $false, $null, [string[]]@(), $false))
    Assert ($rFallback.SelectedProxy -ceq 'dxgi.dll' -and $rFallback.Kind.ToString() -eq 'DefaultFallback') "Expected DefaultFallback dxgi.dll: $($rFallback.SelectedProxy) / $($rFallback.Kind)"
    $rForeign = $resolveProxy.Invoke($null, @($null, $null, $false, $null, [string[]]@(), $true))
    Assert ($rForeign.SelectedProxy -ceq '' -and $rForeign.Kind.ToString() -eq 'ConflictBlocked' -and $rForeign.BlockReason.ToString() -eq 'ForeignDxgiConflict') 'Foreign dxgi.dll should block default fallback'
    $rMulti = $resolveProxy.Invoke($null, @($null, 'dxgi.dll', $false, 'dxgi.dll', [string[]]@('dxgi.dll', 'winmm.dll'), $false))
    Assert ($rMulti.SelectedProxy -ceq '' -and $rMulti.Kind.ToString() -eq 'ConflictBlocked' -and $rMulti.BlockReason.ToString() -eq 'MultipleOwnedProxies') 'Multiple owned proxies should block auto selection'
    $rMultiManual = $resolveProxy.Invoke($null, @('winmm.dll', $null, $false, $null, [string[]]@('dxgi.dll', 'winmm.dll'), $true))
    Assert ($rMultiManual.SelectedProxy -ceq 'winmm.dll' -and $rMultiManual.Kind.ToString() -eq 'Manual' -and $rMultiManual.IsManual) 'Manual choice must resolve multi-proxy/conflict block'
    $rWiki = $resolveProxy.Invoke($null, @($null, 'winmm.dll', $false, 'dxgi.dll', [string[]]@(), $true))
    Assert ($rWiki.SelectedProxy -ceq 'winmm.dll' -and $rWiki.Kind.ToString() -eq 'WikiMatch' -and -not $rWiki.IsManual) 'Wiki recommendation should classify as WikiMatch'
    $rManualSame = $resolveProxy.Invoke($null, @('winmm.dll', 'winmm.dll', $true, $null, [string[]]@(), $false))
    Assert ($rManualSame.SelectedProxy -ceq 'winmm.dll' -and $rManualSame.Kind.ToString() -eq 'WikiMatch' -and $rManualSame.IsManual -and $rManualSame.IsOverrideProfile) 'Manual selection matching recommendation should classify as WikiMatch'
    $rManualDiff = $resolveProxy.Invoke($null, @('version.dll', 'dxgi.dll', $false, $null, [string[]]@(), $false))
    Assert ($rManualDiff.SelectedProxy -ceq 'version.dll' -and $rManualDiff.Kind.ToString() -eq 'ManualOverride' -and $rManualDiff.RecommendedProxy -ceq 'dxgi.dll') 'Manual selection differing from Wiki should classify as ManualOverride'
    $rDetected = $resolveProxy.Invoke($null, @($null, $null, $false, 'd3d12.dll', [string[]]@(), $true))
    Assert ($rDetected.SelectedProxy -ceq 'd3d12.dll' -and $rDetected.Kind.ToString() -eq 'LocalDetected') 'Local import candidate should classify as LocalDetected'
    $peProbeType = $asm.GetType('OptScalerNR.Launcher.PeProbe', $true)
    $foreignDir = Join-Path $work 'proxy-conflict-dir'
    Put (Join-Path $foreignDir 'dxgi.dll') 'foreign-reshade-dll'
    Assert ($peProbeType::HasForeignProxyFile($foreignDir, 'dxgi.dll')) 'HasForeignProxyFile did not detect non-OptiScaler dxgi.dll'
    Assert (-not $peProbeType::HasForeignProxyFile($foreignDir, 'winmm.dll')) 'HasForeignProxyFile false-positived on missing winmm.dll'
    Assert (@($peProbeType::GetOwnedOptiScalerProxies($foreignDir)).Count -eq 0) 'GetOwnedOptiScalerProxies misclassified foreign dxgi.dll'
    Write-Host 'PASS OptiScaler proxy resolution fallback, conflict blocking, Wiki match and manual override.'

    $exe = Join-Path $games[0].Root 'bin\星.exe'
    Put $exe 'game'
    $g = Game 'logs' $exe $games[0].Root
    Assert ($data::ComputeAppStorageTag($exe, 'D:/Games/Example/BIN/') -ceq '____1e097cb3') 'Native host tag differs'
    Assert ($data::ComputeAppStorageTag($exe, 'D:\Games\Example\BIN\dlssnr-amd') -ceq '____f0ab12b4') 'Native resource tag differs'
    $dirs = $type.GetMethod('LogDirectories', $static).Invoke($null, @($g.psobject.BaseObject))
    $dest = Join-Path $work 'collection'
    $expected = @{}
    foreach ($dir in $dirs) {
        $group = if ($dir -eq $g.Root) { 'game-root' } else { 'game-exe' }
        $resource = Join-Path $dir 'dlssnr-amd'
        $hostFb = $data::ResolveAppDir($dir, $exe)
        $reportFb = $data::ResolveAppDir($resource, $exe)
        foreach ($file in @{
            "$dir\nr-report-series.txt" = "$group\nr-report-series.txt"
            "$resource\nr-report.txt" = "$group\dlssnr-amd\nr-report.txt"
            "$hostFb\nr-report-series.txt" = "localappdata\$(Split-Path $hostFb -Leaf)\nr-report-series.txt"
            "$reportFb\nr-report.txt" = "localappdata\$(Split-Path $reportFb -Leaf)\nr-report.txt"
        }.GetEnumerator()) {
            Put $file.Key $file.Key
            $expected[(Join-Path $dest $file.Value)] = $file.Key
        }
    }
    $foreign = $games[1].Root
    Put (Join-Path $foreign 'nr-report.txt') 'not selected'
    Put ($data::ResolveAppDir($foreign, $exe) + '\nr-report.txt') 'not selected'
    $copied = $type.GetMethod('CopyGameLogs', $static).Invoke($null, @($dirs.psobject.BaseObject, [string]$exe, [string]$dest))
    Assert ($copied -eq 8 -and $expected.Count -eq 8) 'Reports missing or unexpected sources collected'
    foreach ($file in $expected.Keys) { Assert ([IO.File]::ReadAllText($file) -ceq $expected[$file]) "Wrong source: $file" }
    $g.Root = $foreign
    $dirs = $type.GetMethod('LogDirectories', $static).Invoke($null, @($g.psobject.BaseObject))
    Assert ($dirs.Count -eq 1 -and $dirs[0] -eq [IO.Path]::GetDirectoryName($exe)) 'Unrelated root collected'
    Write-Host 'PASS host/resource tags, eight distinct report sources, foreign root excluded'

    # Import only the production functions; do not run installer startup or cleanup.
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Resolve-Path "$install\install.ps1"), [ref]$null, [ref]$errors)
    Assert (-not $errors) "Installer parse failure: $errors"
    foreach ($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $n.Name -in 'Reset-ModelResourceTree','Remove-OwnedTreeSafe','Clear-OptiScalerOwnedDeps','Assert-LmxxfUnlinkedPath','ConvertTo-LongPath','Copy-FileLongPath','Get-LmxxfUnlinkedFiles'}, $false)) {
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    # Overwrite pre-clean must remove only OptiScaler-owned deps, preserving custom/streamline/plugins and user files.
    $optiGame = Join-Path $work 'optiscaler-preclean\game\OptiScaler'
    $optiPkg  = Join-Path $work 'optiscaler-preclean\pkg\OptiScaler'
    Put "$optiPkg\amd_fidelityfx_upscaler_dx12.dll" 'pkg-ffx'
    Put "$optiPkg\D3D12_OptiScaler\D3D12Core.dll" 'pkg-d3d12'
    Put "$optiPkg\custom\Custom Plugins README.txt" 'pkg-readme'
    Put "$optiPkg\plugins\OtterRR.asi" 'pkg-otterrr'
    Put "$optiGame\amd_fidelityfx_dx12.dll" 'stale-ffx'
    Put "$optiGame\amd_fidelityfx_upscaler_dx12.dll" 'old-ffx'
    Put "$optiGame\libxess.dll" 'kept-xess'
    Put "$optiGame\D3D12_OptiScaler\stale.dll" 'stale-d3d12'
    Put "$optiGame\Licenses\old.txt" 'old-license'
    Put "$optiGame\custom\Custom Plugins README.txt" 'old-readme'
    Put "$optiGame\custom\MyRR\dlssd\nvngx_dlssd.dll" 'user-custom-rr'
    Put "$optiGame\custom\user_note.txt" 'user-note'
    Put "$optiGame\streamline\sl.interposer.dll" 'user-streamline'
    Put "$optiGame\plugins\UserMod.asi" 'user-mod'
    Put "$optiGame\amdxc64.dll" 'user-amdxc'
    Clear-OptiScalerOwnedDeps $optiGame $optiPkg @{ 'libxess.dll' = $true }
    Assert (!(Test-Path -LiteralPath "$optiGame\amd_fidelityfx_dx12.dll")) 'Stale owned FFX DLL survived pre-clean'
    Assert (!(Test-Path -LiteralPath "$optiGame\amd_fidelityfx_upscaler_dx12.dll")) 'Incoming owned FFX DLL survived pre-clean'
    Assert ([IO.File]::ReadAllText("$optiGame\libxess.dll") -ceq 'kept-xess') 'Pre-clean deleted file listed in keepFiles'
    Assert (!(Test-Path -LiteralPath "$optiGame\D3D12_OptiScaler")) 'Owned D3D12_OptiScaler dir survived pre-clean'
    Assert (!(Test-Path -LiteralPath "$optiGame\Licenses")) 'Owned Licenses dir survived pre-clean'
    Assert ([IO.File]::ReadAllText("$optiGame\custom\MyRR\dlssd\nvngx_dlssd.dll") -ceq 'user-custom-rr') 'Pre-clean wiped user OptiScaler\custom provider'
    Assert ([IO.File]::ReadAllText("$optiGame\custom\user_note.txt") -ceq 'user-note') 'Pre-clean wiped user OptiScaler\custom file'
    Assert ([IO.File]::ReadAllText("$optiGame\custom\Custom Plugins README.txt") -ceq 'old-readme') 'Pre-clean unexpectedly touched OptiScaler\custom README'
    Assert ([IO.File]::ReadAllText("$optiGame\streamline\sl.interposer.dll") -ceq 'user-streamline') 'Pre-clean wiped OptiScaler\streamline'
    Assert ([IO.File]::ReadAllText("$optiGame\plugins\UserMod.asi") -ceq 'user-mod') 'Pre-clean wiped OptiScaler\plugins'
    Assert ([IO.File]::ReadAllText("$optiGame\amdxc64.dll") -ceq 'user-amdxc') 'Pre-clean wiped user root DLL inside OptiScaler'
    Write-Host 'PASS Clear-OptiScalerOwnedDeps preserves custom, streamline, plugins and user files.'

    # Verify OtterRR long-path asset enumeration and Copy-FileLongPath (>260 chars source & destination).
    $lpBase = Join-Path $work 'otterrr-lp'
    $lpSrcRoot = Join-Path $lpBase ('s\' + ('a' * 55) + '\' + ('b' * 55) + '\OtterRR')
    $lpSubRel = 'aco\gfx1100\' + ('c' * 55) + '\' + ('d' * 55) + '\shader_long_name.spv'
    $lpSrcFile = Join-Path $lpSrcRoot $lpSubRel
    $lpSrcLong = ConvertTo-LongPath $lpSrcFile
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($lpSrcLong))
    [IO.File]::WriteAllText($lpSrcLong, 'otterrr-lp-payload')
    Assert ($lpSrcFile.Length -gt 260) "Expected >260 char OtterRR source path, got $($lpSrcFile.Length)"
    $lpDstShort = Join-Path $lpBase 'dst-short'
    $lpDstLong = Join-Path $lpBase ('dst-long\' + ('e' * 55) + '\' + ('f' * 55) + '\OtterRR')
    $lpPrefix = [IO.Path]::GetFullPath($lpSrcRoot).TrimEnd('\', '/')
    $lpEnumerated = @(Get-LmxxfUnlinkedFiles $lpSrcRoot)
    Assert ($lpEnumerated.Count -eq 1) "Expected 1 enumerated OtterRR long-path file, got $($lpEnumerated.Count)"
    foreach ($file in $lpEnumerated) {
        $subRel = $file.FullName.Substring($lpPrefix.Length).TrimStart('\', '/')
        $dstS = Join-Path $lpDstShort $subRel
        $dstL = Join-Path $lpDstLong $subRel
        Copy-FileLongPath $file.FullName $dstS
        Copy-FileLongPath $file.FullName $dstL
        Assert ($dstL.Length -gt 265) "Expected >265 char OtterRR destination path, got $($dstL.Length)"
        Assert ([IO.File]::ReadAllText((ConvertTo-LongPath $dstS)) -ceq 'otterrr-lp-payload') 'Short-dest OtterRR long-path copy mismatch'
        Assert ([IO.File]::ReadAllText((ConvertTo-LongPath $dstL)) -ceq 'otterrr-lp-payload') 'Long-dest OtterRR long-path copy mismatch'
    }
    Remove-OwnedTreeSafe $lpBase
    $installText = [IO.File]::ReadAllText((Resolve-Path "$install\install.ps1"))
    Assert ($installText -match '(?s)foreach\s*\(\$file\s+in\s+@\(Get-LmxxfUnlinkedFiles\s+\$openRrAssetsSrc\)\)\s*\{(.*?)\}\s*else\s*\{') 'Could not locate OtterRR asset copy block in install.ps1'
    $rrCopyBlock = $Matches[1]
    Assert ($rrCopyBlock -match 'Copy-FileLongPath\s+\$file\.FullName\s+\$dst') 'install.ps1 OtterRR asset copy does not call Copy-FileLongPath'
    Assert ($rrCopyBlock -notmatch '\bCopy-Item\b') 'install.ps1 OtterRR asset copy still invokes Copy-Item'
    Write-Host 'PASS OtterRR long-path asset copy regression.'
    foreach ($locked in 'second.bin','stale.dat') {
        $parent = Join-Path $work $locked
        $tree = Join-Path $parent 'dlssnr-amd'
        foreach ($file in 'first.bin','second.bin','stale.dat') { Put "$tree\$file" $file }
        $handle = [IO.File]::OpenRead("$tree\$locked")
        $failure = $null
        try { Reset-ModelResourceTree $tree @('first.bin','second.bin') } catch { $failure = $_.Exception.Message } finally { $handle.Dispose() }
        $stage = @(Get-ChildItem -LiteralPath $parent -Filter '.dlssnr-models-stage-*' -Directory)
        Assert ($stage.Count -eq 1 -and $failure.Contains($stage[0].FullName)) "Missing recovery path after locking $locked"
        foreach ($file in 'first.bin','second.bin') {
            $copies = @(@("$tree\$file", "$($stage[0].FullName)\$file") | Where-Object { [IO.File]::Exists($_) })
            Assert ($copies.Count -eq 1 -and [IO.File]::ReadAllText($copies[0]) -ceq $file) "Lost $file after locking $locked"
        }
    }
    $tree = Join-Path $work 'success\dlssnr-amd'
    Put "$tree\model.bin" 'only copy'; Put "$tree\stale.dat" 'stale'
    Reset-ModelResourceTree $tree @('model.bin')
    Assert ([IO.File]::ReadAllText("$tree\model.bin") -ceq 'only copy' -and !(Test-Path "$tree\stale.dat")) 'Invalid successful refresh'
    # Simulate a competing writer after cleanup: the first restore completes,
    # the next must not overwrite the new file or lose the remaining model.
    $removeTree = (Get-Command Remove-OwnedTreeSafe).ScriptBlock
    function Remove-OwnedTreeSafe([string]$dir) {
        & $removeTree $dir
        Put "$dir\second.bin" 'new writer'
    }
    $tree = Join-Path $work 'collision\dlssnr-amd'
    Put "$tree\first.bin" 'first'; Put "$tree\second.bin" 'second'
    $failure = $null
    try { Reset-ModelResourceTree $tree @('first.bin','second.bin') } catch { $failure = $_.Exception.Message }
    $stage = @(Get-ChildItem (Split-Path $tree -Parent) -Directory -Filter '.dlssnr-models-stage-*')
    Assert ($stage.Count -eq 1 -and $failure.Contains($stage[0].FullName) -and
        [IO.File]::ReadAllText("$tree\first.bin") -ceq 'first' -and [IO.File]::ReadAllText("$tree\second.bin") -ceq 'new writer' -and
        [IO.File]::ReadAllText("$($stage[0].FullName)\second.bin") -ceq 'second') 'Partial restore lost or replaced a file'
    Write-Host 'PASS partial move, locked cleanup, partial restore and successful model restore'

    # Verify write-probe failure surfaces ERROR lines + ACL diagnostics through launcher-worker.ps1.
    $denyDir = Join-Path $work 'AclDeniedGame'
    [void][IO.Directory]::CreateDirectory($denyDir)
    $denyExe = Join-Path $denyDir 'Game.exe'
    Copy-Item -LiteralPath (Join-Path $bitnessDir 'Game64.exe') -Destination $denyExe
    $isAdminNow = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $denyUser = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $denyRule = New-Object Security.AccessControl.FileSystemAccessRule($denyUser, 'CreateFiles,WriteData', 'None', 'None', 'Deny')
    $origAcl = Get-Acl -LiteralPath $denyDir
    $lockedAcl = Get-Acl -LiteralPath $denyDir
    $lockedAcl.AddAccessRule($denyRule)
    Set-Acl -LiteralPath $denyDir -AclObject $lockedAcl
    try {
        foreach ($denyAction in 'install','uninstall') {
            $denyReq = @{ schema = 1; requestId = "deny-$denyAction"; action = $denyAction; gameExe = $denyExe; packageRoot = $pkgFixture; installMode = 'optiscaler'; proxyChoice = 'dxgi.dll'; explicitDecisions = @{ mochizukiNetworks = @('small') } }
            Put $req ($denyReq | ConvertTo-Json -Depth 5)
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $install 'launcher-worker.ps1') -RequestJson $req -ResultJson $res -EventsJsonl (Join-Path $work "events-deny-$denyAction.jsonl")
            $denyResult = Get-Content -LiteralPath $res -Raw | ConvertFrom-Json
            Assert ($LASTEXITCODE -eq 1 -and $denyResult.status -eq 'failed') "ACL-denied $denyAction unexpectedly succeeded"
            if ($isAdminNow) {
                Assert ($denyResult.error -like '*ELEVATED_WRITE_DENIED:*' -and $denyResult.error -like '*owner=*' -and $denyResult.error -like '*deny=*') "Missing elevated ACL diagnostic on ${denyAction}: $($denyResult.error)"
            } else {
                Assert ($denyResult.error -like '*ADMIN_REQUIRED:*') "Missing ADMIN_REQUIRED on ${denyAction}: $($denyResult.error)"
            }
        }
        Write-Host 'PASS write-denied ACL diagnostic surfaced for install and uninstall'
    } finally {
        Set-Acl -LiteralPath $denyDir -AclObject $origAcl
    }
} finally {
    $env:LOCALAPPDATA = $local
    if ([IO.Directory]::Exists($work)) { [IO.Directory]::Delete($work, $true) }
}
