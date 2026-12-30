<div align="center">
  <img src="assets/branding/redotter-logo.png" alt="RedOtter" width="128" />
  <h1>RedOtter</h1>
  <p><strong>Previously OptiScalerNR (dlss-5-amd-project)</strong></p>
  <p>Graphics Toolkit for AMD Radeon GPUs</p>
  <p>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/v/release/TheAutomatic/dlss-5-amd-project?include_prereleases&label=Release&color=007ec6" alt="Release" /></a>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/downloads/TheAutomatic/dlss-5-amd-project/total?label=Downloads&color=4c1" alt="Downloads" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20Linux-555555" alt="Platform: Windows x64 | Linux" />
    <img src="https://img.shields.io/badge/GPU-AMD%20RDNA%204%20%2F%203.5%20%2F%203-ED1C24" alt="GPU: AMD RDNA 4 / 3.5 / 3" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-PolyForm%20Noncommercial-007ec6" alt="License: PolyForm Noncommercial" /></a>
  </p>
  <p><a href="README.md">中文</a> · <strong>English</strong> · <a href="README.es.md">Español</a></p>
</div>

> [!IMPORTANT]
> **Source-Available · Completely Free · No Resale or Stripped Attribution**: The launcher, installer scripts, and packaging tools in this repository are licensed under **[PolyForm Noncommercial License 1.0.0](LICENSE)** for personal, noncommercial use only—commercial resale, paid bundles/groups/downloads, and paid installation services are strictly prohibited. **Noncommercial forks and derivative works must comply with [NOTICE](NOTICE)**: you may credit your own modifications, but MUST preserve attribution for the original author (`TheAutomatic`), all upstream authors, the official repository URL, and all `Required Notice:` lines; stripping attribution or altering binary metadata/version numbers to claim original authorship is prohibited. If you paid for this tool, request a refund immediately! See [Section 6](#6-free-software-notice-attributions--licenses).
>
> **📌 Branch & History Note**: Legacy development history lives on **`main`**. Starting from **`v2.0`**, the project was rebuilt as a lightweight launcher for easier everyday use and cleaner development. Legacy `1.x` docs: **[Legacy English README](docs/legacy-readme/README.en.md)**.
> 
> **🔀 Unofficial Fork**: This repository is an unofficial, noncommercial fork/modification of **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** (branch `rdna3-linux`). It is **not original work** and is not endorsed by the original author. **I am merely a porter**: the entire work was done by **DeepSeek Flash 1214**; I only initiated and tested it out of a personal need to play games. This fork keeps/adds **OpenSR integration for Linux x86_64** (upstream TheAutomatic/OpenSR-ACO v0.1.7: RDNA4 offline ACO caches, RDNA3/RDNA3.5 `shaders-gfx11`, Preset K/L/M in the plugin tab; the Linux package skips the Windows-only `opensr-amd/aco`), **AMD FSR 4.1.2 as the default OptiScaler upscaler**, **DLSSNR-AMD synced to upstream v0.1.2m6 with RDNA3/RDNA3.5 (gfx11 FP16) support ported back to Linux** (`dlssnr-amd/rdna3/` shaders + RDNA3 weight deltas generated at install), an **XeFG 2X–6X multi-frame unlock** (`XeFGUnlock.asi`, GPL-3.0), and **RedRT 0.2.1-rdna3-local (Vulkan ray-tracing acceleration layer adapted for RDNA 3 + Mesa RADV, bundled in the x86_64 Linux package)**; the earlier HelixSR custom-provider feature has been removed. All upstream/plugin links, credits and licenses are in **[FORK_NOTICE.md](FORK_NOTICE.md)** and Section 6 below; the original `LICENSE`, `NOTICE` and every `Required Notice:` line are preserved, for personal noncommercial use only — no resale, paid redistribution or paid installation, and no stripping attribution.

**Special thanks** to everyone who tested builds and shared feedback, and to the Bilibili community members who helped design the otter icon!

**Upstream Project Home: [github.com/TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)**  
**This Fork: [github.com/mochuan-dev/dlss-5-amd-project](https://github.com/mochuan-dev/dlss-5-amd-project)**

---

## Table of Contents
- [1. Core Architecture & Upstream Credits](#1-core-architecture--upstream-credits)
- [2. ⚡ Quick Installation Guide (Windows & Linux)](#2--quick-installation-guide-windows--linux)
  - ├─► [Windows GUI Launcher Installation (Recommended)](#windows-gui-launcher-installation-recommended)
  - └─► [Linux / SteamOS (Proton) Graphical Launcher (Experimental)](#linux--steamos-proton-graphical-launcher-experimental)
- [3. Core Plugin & Component Capabilities](#3-core-plugin--component-capabilities)
- [4. In-Game Hotkeys & Menu Controls](#4-in-game-hotkeys--menu-controls)
- [5. Compatibility Repair, Bug Report Logs & Uninstallation](#5-compatibility-repair-bug-report-logs--uninstallation)
- [6. Free Software Notice, Attributions & Licenses](#6-free-software-notice-attributions--licenses)

---

## 1. Core Architecture & Upstream Credits

Version `2.x` retires custom-patched `OptiScaler.dll` builds in favor of a decoupled architecture combining **official OptiScaler**, **standalone opt-in `.asi` plugins**, and **multi-mode compatibility routes**:

| Component | Upstream & Source | Role & Features |
|---|---|---|
| **[OptiScaler](https://github.com/optiscaler/OptiScaler)** + **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)**<br>(Official Bridge & DLSS Unlocker) | Official upstream Nightly / Rolling builds (SHA-256 verified; replaceable with other third-party builds) | Handles universal upscaling conversion (DLSS/XeSS/FSR → FSR 3.1 / FSR 4 / XeSS) and frame generation (DLSSG → FSR3 FG / XeFG), loading `OptiScaler\plugins\*.asi` via its built-in ASI Loader; paired with `OptiPatcher.asi` to unlock native DLSS options in 270+ games |
| **`dlssnr-amd.asi`**<br>(DLSSNR-AMD · DLSS Neural Rendering) | **[mochizuki0323 / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**<br>**[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** | Runs DLSS Neural Rendering on AMD **RX 9000 (RDNA4)** and **RX 7000 / 700M / 800M / 8000S (RDNA3 / 3.5)** GPUs; supports **D3D12 Direct-ELF**, **D3D11→D3D12 bridge**, and **Vulkan** (pre-compiled ACO machine code for RDNA3 on Windows; SPIR-V shaders through Mesa RADV for RDNA3 / RDNA3.5 on Linux, experimental), across OptiScaler / Standalone / 32- & 64-bit ReShade routes with RenoDX & wilsjo2 styles |
| **`OtterRR.asi`**<br>(OtterRR · DLSS Ray Reconstruction, formerly OpenRR-ASI) | **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)**<br>**[TheAutomatic / OtterRR](https://github.com/TheAutomatic/OtterRR)** | Runs NVIDIA's **DLSS Ray Reconstruction (DLSS-RR)** network natively on AMD **RDNA4 (tested)** and **RDNA3 / RDNA3.5 (experimental)** GPUs; supports **D3D12 Direct-ELF** and **Vulkan**, coexisting smoothly with `dlssnr-amd.asi` and ReShade / RenoDX |
| **[RedRT](https://github.com/TheAutomatic/RedRT)**<br>(Vulkan RT acceleration & diagnostics, Windows + Linux x86_64) | **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)** (this fork's `0.2.1-rdna3-local` adds RDNA 3 / Mesa RADV support) | Vulkan ray-tracing acceleration layer for AMD RDNA 2/3/3.5/4 (Wave32 sparse RT unlock + Mipgen fix); bundled under `redrt/` in the Linux x86_64 package with a one-click user-level implicit-layer install/uninstall in Launcher Settings → Integration, alongside OtterRR / RTX Remix |
| **[rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)**<br>(RTX Remix for Minecraft Patch) | **[NVIDIAGameWorks / rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft)** (Apache-2.0)<br>**[TheAutomatic / rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** | Auto-scans PrismLauncher / `.minecraft\remix-sdk` instances; deploys unrenamed `OptiScaler.dll`, backs up & patches `remixbridge.dll` to unlock AMD hardware **Wave32 RTX Sparse Rendering (~2.5× PT speedup)** (restorable on uninstall), and sets `VulkanExtensionSpoofing = true` |
| **`CameraFilters.asi`**<br>(CameraFilters · In-Game Filters & Post-FX) | **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)**<br>**[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** | Real-time in-game camera color, film, and post-processing ASI plugin; press `Insert` in game → `PLUGINS` → `Camera Filters` to adjust live |
| **`opensr-amd.asi`**<br>(OpenSR · DLSS Super Resolution plugin) | **[TheAutomatic / OpenSR-ACO](https://github.com/TheAutomatic/OpenSR-ACO)** (upstream 0.1.7; derived from Storm (Matheus) / OpenSR) | Runs DLSS Super Resolution on AMD through OptiScaler (`Dx12Upscaler=OpenSR`): RDNA4 uses offline ACO caches (not deployed by the Linux package), RDNA3/RDNA3.5 use `shaders-gfx11/`; `PLUGINS → OpenSR` offers Preset K/L/M; loads `nvngx_dlss.dll` from `opensr-amd/` or the game folder (`310.5.3+` for K/L/M) |
| **`AmdSpoofing.asi`**<br>(AmdSpoofing · GPU spoofing plugin, Linux rewrite) | Original Windows plugin by **[Overclockers](https://github.com/Overclockers)** ([Overclockers/OptiScaler-Releases — amd_spoofing_enhance_0.0.2](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2); the original binary is not shipped); independent MIT Linux/Proton rewrite by this fork (generic, source: [`tools/linux/amdspoof/`](tools/linux/amdspoof/README.md)) | Rewrites any AMD GPU (`VEN_1002` + any `DEV_xxxx`) and AMD/Radeon/ATI names to an NVIDIA identity (default `NVIDIA GeForce RTX 4090` / `10DE:2684` / `nvwgf2umx.dll` / driver `32.0.15.9155`, matching OptiScaler's own `[Spoofing]` defaults; override via `OptiScaler.ini [Spoofing]` keys `SpoofedVendorId`/`SpoofedDeviceId`/`SpoofedGPUName`/`SpoofedDriverVersion` or an `AmdSpoofing.ini` beside the plugin; setting only the ID or the name auto-completes the pair from the built-in profile table); 10 SetupAPI/D3DKMT/User32/registry hooks (including `SetupDiGetDevicePropertyW` DriverVersion/DriverDesc/DriverProvider/MatchingDeviceId and the driver key path, plus `RegQueryValueExW/A` driver values) so NVIDIA-only games expose their DLSS option |
| **[ReShade](https://github.com/crosire/reshade) / [DXVK](https://github.com/doitsujin/dxvk) / [Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)**<br>(Compatibility Route Runtimes) | Bundled via `DLSSNR-AMD` under their respective open-source licenses (see `Licenses/`) | Powers the 32-bit and 64-bit ReShade Feeder compatibility routes for D3D9 / D3D10 / D3D11 / D3D12 / Vulkan titles without native DLSS / FSR / XeSS |

---

## 2. ⚡ Quick Installation Guide (Windows & Linux)

### Windows GUI Launcher Installation (Recommended)

1. **Download & Extract**: Download `RedOtter-Windows-<version>.zip` from the [Releases page](https://github.com/TheAutomatic/dlss-5-amd-project/releases) and extract all files.
2. **Open Launcher**: Double-click **`RedOtter.exe`** in the extracted folder to open the **`RedOtter`** launcher.
3. **Select Game & Deployment Mode**:
   - Pick a game from the left-hand library list (or click **`+`** at the top right to manually add a game `.exe` or an RTX Remix Minecraft instance; for Unreal Engine games, pick `<Game>\Binaries\Win64\*-Shipping.exe`);
   - The launcher automatically recommends the optimal deployment mode (**OptiScaler** / **Standalone Direct** / **ReShade Compatibility [32- & 64-bit]** / **RTX Remix for Minecraft**) and proxy DLL (typically `dxgi.dll` or `winmm.dll`) based on PE bitness/imports and OptiScaler Wiki profiles.
4. **Select Which `.asi` Plugins & Components to Install**:
   - **[☑] `dlssnr-amd.asi` (DLSS Neural Rendering · Mochizuki)**:
     - On first use, if prompted for a model source, click **"Import model source file…"** and select your `nvngx_dlssnr.dll` (`310.9.16` [both small & original models] or `310.8.0` [original model]). The launcher saves it into the launcher folder and extracts/synthesizes the weights during installation for reuse across all games.
   - **[☑] `OtterRR.asi` (OtterRR Ray Reconstruction)**:
     - Supported in games with native NVIDIA Ray Reconstruction. If a `310.9.1.0` or `310.9.16.0` `nvngx_dlssd.dll` is already present in an installed game folder, it is detected automatically; if prompted, click **"Import nvngx_dlssd.dll…"** once to select `nvngx_dlssd.dll` (`310.9.1.0` or `310.9.16.0`) for reuse across all games.
   - **RedRT Vulkan RT Layer (Windows optional / bundled on Linux x86_64)**: the Linux package ships RedRT `0.2.1-rdna3-local` adapted for RDNA 3 + Mesa RADV under `redrt/`; install or remove the user-level Vulkan implicit layer from Launcher Settings → Integration (bypass per game with `REDRT_DISABLE=1`); the Windows launcher keeps status checks, diagnostics config, and update sync.
   - **[☐] `CameraFilters.asi` (CameraFilters)**: Installs real-time camera/post-processing filters accessible in-game via `Insert` → `PLUGINS` → `Camera Filters`.
   - **[☐] `opensr-amd.asi` (OpenSR Super Resolution, Windows)**: Automatically configures `Dx12Upscaler=OpenSR` and loads `nvngx_dlss.dll` from `opensr-amd/` or the game folder at runtime (`310.5.3+` for Preset K/L/M).
   - **[☐] Install OptiPatcher (Optional)**: Auto-selected via Wiki and built-in game coverage to unlock native DLSS options in 270+ games.
5. **One-Click Install**: Click **"Install RedOtter"** (or **"Update RedOtter"**) at the top right to deploy.

#### Windows Style Workshop

When the official update manifest enables community presets, open **Style Workshop** under **Presets** inside the **mochizuki** card (separate from the built-in preset library). Presets appear newest first and are grouped by game. Preview the changes before applying a preset. The launcher backs up your settings before writing the new ones.

For games with a `dlssnr-amd` configuration, **Share Current Settings** previews the game name, RedOtter and component versions, and hardware summary before submitting the game's MZ5 code over HTTPS. Choose up to three tags. Accepted submissions appear after the next successful index sync. Browsing and applying remain available when submissions are paused.

---

### Linux / SteamOS (Proton) Graphical Launcher (Experimental)

Download a Linux package from the [Releases page](https://github.com/TheAutomatic/dlss-5-amd-project/releases). It is built on [TheAutomatic / DLSSNR-AMD for Linux](https://github.com/TheAutomatic/DLSSNR-AMD/releases) (derived from Mochizuki's upstream) and comes in two architecture builds:

| Package | For | Install routes |
| --- | --- | --- |
| `RedOtter-Linux-x86_64-<version>.tar.gz` | 64-bit games | OptiScaler (DLSSNR-AMD + OtterRR + CameraFilters + OptiPatcher) + three ReShade Feeder routes + experimental RTX Remix MC |
| `RedOtter-Linux-i686-<version>.tar.gz` | 32-bit games | ReShade Feeder routes only (OptiScaler and OtterRR are 64-bit only) |

```bash
tar -xzf RedOtter-Linux-x86_64-<version>.tar.gz && cd RedOtter-Linux-x86_64-<version>
./OptiScalerNR-Launcher.sh                 # graphical launcher (python3 >= 3.8; scans Steam / Heroic / Lutris)
./OptiScalerNR-Launcher.sh --install-desktop   # add an app-menu entry
bash uninstall.sh "/path/to/game/folder"   # uninstall (--all = every game the launcher installed into)
```
Upstream's `install.sh` ships unmodified and can also be used directly (see `README-Linux.md` / `README.txt` in the package). After installing, copy the **launch options** shown by the launcher into Steam › Properties › General › Launch Options, e.g.:
```text
WINEDLLOVERRIDES="dxgi=n,b" %command%
```

---

## 3. Core Plugin & Component Capabilities

### 1. `dlssnr-amd.asi` (DLSSNR-AMD · DLSS Neural Rendering)
- **Supported GPUs**:
  - **AMD Radeon RX 9000 Series (RDNA4)**: Supports all 4 networks (`CC_SMALL_FP8`, `CC_SMALL_FP8_OPTIMIZED`, `CC_SILVER_AARDWOLD`, `CC_SILVER_AARDWOLD_OPTIMIZED` with INT4 layers).
  - **AMD Radeon RX 7000 Series & Radeon 700M / 800M / 8000S (RDNA3 / RDNA3.5)**: Also supports all 4 networks (pre-compiled RDNA3 ACO machine code on Windows; on Linux, SPIR-V shaders built from `linux/shaders/rdna3` and run through Mesa RADV, experimental). Linux detects RDNA3 automatically from PCI IDs; if detection fails, set `Architecture = rdna3` under `[GPU]` in `dlssnr-amd.ini` and restart the game.
- **Multi-Backend & Compatibility Routes**: Supports **D3D12 Direct-ELF** (zero-copy native D3D12 command-list execution), **D3D11 → D3D12 bridge**, and **Vulkan bridge / native Vulkan** across OptiScaler, Standalone, and 32- & 64-bit ReShade Feeder routes.
- **Dual Processing Styles**: Supports **RenoDX style** (default) and **wilsjo2 style**, with one-click **`MZ5` style share code** import/export in the launcher.

### 2. `OtterRR.asi` (OtterRR · DLSS Ray Reconstruction)
- **Supported GPUs**: **AMD Radeon RX 9000 Series (RDNA4, tested)** and **RX 7000 / 700M / 800M / 8000S Series (RDNA3 / RDNA3.5, experimental)**; requires `nvngx_dlssd.dll` (`310.9.1.0` or `310.9.16.0`).
- **Core Capability**: Intercepts `NVSDK_NGX_Feature_RayReconstruction` (DLSS Ray Reconstruction) calls in titles with native Ray Reconstruction (such as *Cyberpunk 2077*, *Alan Wake 2*, *Indiana Jones*, *Minecraft RTX Remix*, etc.) to run neural ray reconstruction denoising natively on AMD.
- **Dual Backends & Coexistence**: Supports **D3D12 Direct-ELF** and **Vulkan**; coexists smoothly with `dlssnr-amd.asi` and ReShade / RenoDX, and supports Linux / Proton (`vkd3d-proton`, Mesa RADV ≥ 26.3).
- **GPU Spoofing Policy**: Linux defaults keep only **`AmdSpoofing.asi` (10 OS-level hooks) + `OptiScaler.ini` `Dxgi = true`**; `DxgiFactoryWrapping`, `Vulkan`, `VulkanExtensionSpoofing`, `StreamlineSpoofing`, `SpoofHAGS`, `Registry`, `User32`, `D3DFeatureLevel` and `UEIntelAtomics` are all `false`. `Vulkan`/`VulkanExtensionSpoofing` make Vulkan physical devices report NVIDIA, so DLSSNR cannot detect RDNA3/RDNA4 and its NR networks become unavailable; `DxgiFactoryWrapping`/`StreamlineSpoofing`/`SpoofHAGS` broke high RT presets in games tested here (*Where Winds Meet*, *Phantom Blade Zero*). On RX 7600 XT this policy keeps DLSS exposed, DLSSNR working and RT low/medium/high switching stable. The legacy OtterRR-card `openrr-spoof` toggle no longer changes these keys.

### 3. `RedRT` & `RTX Remix for Minecraft` (Ray-Tracing Acceleration & Diagnostics)
- **RedRT (Linux x86_64 bundled + Windows)**: RedRT `0.2.1-rdna3-local` adds a Mesa RADV 26.3.3–26.99.99 RTX Remix profile and selects the driver-compatible profile (Adrenalin vs RADV) after probing caps; the Linux process snapshot now scans `/proc/self/maps` for `d3d9.dll` / `remixbridge.dll` and extracts `d3d9.dll` PE `.rsrc` fingerprints for Proton/DXVK-Remix. Verified on RX 7600 XT (RDNA 3) + Mesa RADV 26.3.3: `subgroupSize` 64→32 and `vkCreateDevice` succeeds. The launcher installs/removes the user-level implicit layer with one click; non-matching DX12 games stay pure passthrough.
- **RTX Remix for Minecraft AMD Patch**: Auto-scans PrismLauncher / `.minecraft\remix-sdk` instances, deploys `OptiScaler.dll` alongside the AMD-patched `remixbridge.dll`, and restores the original binary cleanly on uninstall.

### 4. `CameraFilters.asi` (CameraFilters · In-Game Camera & Post-FX)
- **Core Capability**: Deploys `OptiScaler\plugins\CameraFilters.asi` and enables ASI plugin loading; press `Insert` in game → `PLUGINS` → `Camera Filters` for real-time color, film, and post-processing adjustments.

### 5. `opensr-amd.asi` (OpenSR · DLSS Super Resolution, Windows)
- **Core Capability**: Deploys `OptiScaler\plugins\opensr-amd.asi` and sets `Dx12Upscaler=OpenSR` to run DLSS Super Resolution natively on AMD, automatically loading `nvngx_dlss.dll` from `opensr-amd/` or the game folder at runtime (`310.5.3+` required for Preset K/L/M).

---

## 4. In-Game Hotkeys & Menu Controls

Once in game with **DLSS** (or FSR / XeSS) and **Ray Reconstruction** (if supported by the game) enabled, default hotkeys are listed below (the Windows launcher also includes a **Mochizuki hotkey customization menu** and displays inline hotkey hints on plugin rows):

| Hotkey | Menu / Action | Description |
|---|---|---|
| **`Insert (Ins)`** | **OptiScaler Menu** + **OtterRR Sidebar** | Configures upscaling (FSR / XeSS) and frame generation; when `OtterRR.asi` is installed, the **OtterRR settings panel docks and opens/closes together with `Insert`** |
| **`End`** | **NR Control (Mochizuki Neural Rendering Menu)** | Configures all `dlssnr-amd.asi` settings: live-switch between the 4 networks, switch RenoDX / wilsjo2 styles, configure NR chain layers and Passes, HUD fix, and VRAM/performance diagnostics |
| **`Ctrl + F11`** | Cycle NR Network | Cycles through installed Neural Rendering networks in game |
| **`F5`** | NR Comparison Screenshot | Saves side-by-side screenshots with and without NR into `NR Screenshots\` in the game folder |

---

## 5. Compatibility Repair, Bug Report Logs & Uninstallation

1. **Companion Runtime Compatibility Repair (XeSS / FidelityFX)**:
   - If a game's bundled `libxess.dll` / `libxell.dll` / `amd_fidelityfx_*.dll` causes upscaling or frame generation issues, select the game in the launcher and click **"Compat Repair"** to back up the original files and replace them; click **"Restore Files"** at any time to revert.
2. **One-Click Bug Report Logs**:
   - Click **"Bug report logs"** in the main header bar of the launcher to bundle `OptiScaler.log`, `dlssnr-amd.log`, `OtterRR.log`, INI files, hardware/driver summary, and recent GPU driver crash events into a `.zip` on your Desktop.
3. **Clean Uninstallation**:
   - Select the game in the launcher and click **"Uninstall"** (or double-click `Uninstall_OptiScaler_NR.bat` in the game folder) to cleanly remove all injected proxies, `.asi` plugins, shaders, logs, and legacy artifacts (and restore the original `remixbridge.dll` for RTX Remix MC) while keeping extracted models in the launcher folder for future installs.

---

## 6. Free Software Notice, Attributions & Licenses

### Free Software, Anti-Resale & Derivative Attribution Notice
This software is distributed **free of charge** for personal, noncommercial use. **Selling this tool or its packages, bundling it in paid modpacks or paywalled groups/downloads, or charging for "remote installation / setup / tuning" services is strictly prohibited.** If you paid for this package, request a refund immediately!

**Noncommercial forks, modifications, repackaged builds, and derivative works MUST comply with [NOTICE](NOTICE)**: derivative authors may add credit for their own changes, but MUST keep original author attribution (`TheAutomatic`), all upstream copyright notices, the official repository URL, and all `Required Notice:` lines intact. **Stripping attribution or altering binary metadata/version numbers to claim original authorship is strictly prohibited.**

This project **does not welcome or license** Anthropic, PBC, its affiliates, employees, crawlers (including ClaudeBot), or models/services to access, scrape, or train on this repository; see [NOTICE](NOTICE) for full terms.

### Attributions & Licenses
Full license texts for all upstream and third-party components are shipped in every release package under `Licenses/` alongside the root [NOTICE](NOTICE):

#### Core Project & Plugins
- **[This Project (TheAutomatic / dlss-5-amd-project)](https://github.com/TheAutomatic/dlss-5-amd-project)** — **[PolyForm Noncommercial License 1.0.0](LICENSE)** (see [NOTICE](NOTICE)): Graphical launcher, PE import probe, multi-mode deployment, installer/uninstaller scripts, shared INI profiles, and style share codes (**noncommercial use only; commercial resale and paid installation services prohibited**);
- **[RTX Remix for Minecraft AMD Patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** (`remixbridge.dll`) — **PolyForm Noncommercial License 1.0.0**: Derived from [NVIDIAGameWorks/rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft) (**Apache License 2.0**; includes NVIDIA Remix C API header under **MIT License**);
- **[OptiScaler](https://github.com/optiscaler/OptiScaler)** — **GPL-3.0 License**: Official universal upscaling and frame generation bridge framework (distributed unmodified as an independent aggregate with no additional restrictions; exact pinned version and corresponding source documented in `Licenses/OptiScaler_SOURCE.txt`; replaceable with other third-party builds);
- **[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** (`dlssnr-amd.asi`; this fork synced it to upstream v0.1.2m6, ported RDNA3/RDNA3.5 (gfx11 FP16) support back to Linux (dlssnr-amd/rdna3/ shaders + RDNA3 weight deltas generated at install), and kept the AmdSpoofing and OSD=off patches) — **PolyForm Noncommercial License 1.0.0** (TheAutomatic modifications and release builds), derived from **[Mochizuki / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)** (**MIT License**, © mochizuki0323): AMD RDNA4 / RDNA3 Neural Rendering core, D3D12 Direct-ELF / D3D11 bridge paths, ACO machine-code records, Linux RDNA3 / RDNA3.5 SPIR-V shaders (`linux/shaders/rdna3`), and NR Control plugin;
- **[TheAutomatic / OtterRR (formerly OpenRR-ASI)](https://github.com/TheAutomatic/OtterRR)** (`OtterRR.asi`) — **PolyForm Noncommercial License 1.0.0** (TheAutomatic plugin additions and release builds), derived from **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)** (**MIT License**, © 2026 OpenNR): Open-source AMD RDNA4 / RDNA3 DLSS Ray Reconstruction runtime and standalone ASI plugin;
- **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)** — Apache 2.0-NC (`licenses/RedRT_LICENSE.txt` / `licenses/RedRT_NOTICE.txt`; original `LICENSE`/`NOTICE` preserved): Vulkan ray-tracing acceleration layer for AMD RDNA 2/3/3.5/4 (this fork's `0.2.1-rdna3-local` adds RDNA 3 / Mesa RADV support and Linux module scanning);
- **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)** / **[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** (`CameraFilters.asi`) — shipped with its license under `Licenses/CameraFilters_LICENSE.txt`: in-game camera and post-processing filter ASI plugin;
- **[TheAutomatic / OpenSR-ACO](https://github.com/TheAutomatic/OpenSR-ACO)** (`opensr-amd.asi` + `opensr-amd/`; upstream v0.1.7, derived from **[Storm (Matheus) / OpenSR](https://github.com/OpenNeuralRendering/OpenSR)**) — shipped with its licenses and third-party notices under `Licenses/OpenSR_LICENSE.txt`, `Licenses/OpenSR_NOTICE.txt`, `Licenses/OpenSR_THIRD_PARTY.md`, etc.: OpenSR DLSS Super Resolution ASI plugin for AMD (RDNA4 offline ACO; RDNA3/RDNA3.5 `shaders-gfx11`, non-ACO); requires a user-supplied `nvngx_dlss.dll` (310.5.3+ for Preset K/L/M) at runtime;
- **[RenoDX / clshortfuse](https://github.com/clshortfuse/renodx)** — **MIT License**: RenoDX tone mapping and color processing algorithms (`Licenses/RenoDX_MIT.txt`);
- **[AmdSpoofing.asi](tools/linux/amdspoof/README.md)** — **MIT License** (Copyright (c) 2026 DLSS5-AMD Linux Toolkit contributors): this fork's independent Linux/Proton rewrite (generic build). The original Windows `AmdSpoofing.asi` was made by **Overclockers** and published in [Overclockers/OptiScaler-Releases `amd_spoofing_enhance_0.0.2`](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2) (original binary not shipped); the rewrite spoofs any AMD GPU as NVIDIA (target configurable in `OptiScaler.ini [Spoofing]`), source in `tools/linux/amdspoof/`, shipped notes in `optiscaler/asi/AmdSpoofing_SOURCE.txt`;
- **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)** — **GPL-3.0 License**: Native DLSS option unlocker ASI plugin (distributed unmodified as an independent aggregate with no additional restrictions; corresponding source in `Licenses/OptiPatcher_SOURCE.txt`).
- **[XeFGUnlock.asi](tools/linux/xefg-unlock/README.md)** — **GPL-3.0 License**: standalone ASI plugin added by this fork, ported from [OptiScaler](https://github.com/optiscaler/OptiScaler) commit [`bb1619ec`](https://github.com/optiscaler/OptiScaler/commit/bb1619ec) (`XeFGUnlock.h` + `XeFGPacing.h`) to unlock XeFG on AMD from 2X to 2X–6X (source in `tools/linux/xefg-unlock/`, corresponding-source notice in `licenses/XeFGUnlock_SOURCE.txt`);
- **[DLSS Enabler](https://www.nexusmods.com/site/mods/757)** by Artur Graniszewski (**optional, user-supplied, not bundled**) — the launcher can import its `dlss-enabler-headless.dll` for the in-game `Artur's DLSSG` / `Combo` multi-frame generation path;

#### Compatibility-Mode & Bundled Third-Party Open-Source Components (distributed as independent aggregates under their own licenses)
- **[ReShade](https://github.com/crosire/reshade)** (`ReShade64.dll` / `ReShade32.dll` and standard shader headers) — **BSD-3-Clause License** (`Licenses/ReShade-LICENSE.md`);
- **[DXVK](https://github.com/doitsujin/dxvk)** (GE-Proton build, used for the DX9 compatibility route) — **zlib License** (`Licenses/DXVK-LICENSE.txt`);
- **[Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)** (`vulkan-1.dll`, patches documented in `vulkan/Vulkan-Loader-PATCHES.diff`) — **Apache License 2.0** (`Licenses/Vulkan-Loader-LICENSE.txt`);
- **[DLSS5-Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)** (`DLSS5_Feed.fx` and ReShade add-on design) — **MIT License** (`Licenses/DLSS5_Feed-LICENSE.txt`);
- **[vort_Shaders](https://github.com/vortigern11/vort_Shaders)** (motion-vector shaders for ReShade routes) — **MIT License** (`Licenses/vort-LICENSE.txt`);
- **[Dear ImGui](https://github.com/ocornut/imgui)** (in-game NR Control UI) — **MIT License** (`Licenses/DearImGui-LICENSE.txt`);
- **[Inter Font](https://github.com/rsms/inter)** (UI font) — **SIL Open Font License 1.1** (`Licenses/Inter-LICENSE.txt`);
- **[AMD FidelityFX SDK / FSR](https://github.com/GPUOpen-Effects/FidelityFX-FSR)**, **[Intel XeSS](https://github.com/intel/xess)**, and **DirectX Agility SDK** — distributed with their original license texts under `Licenses/` (`FidelityFX_*`, `XeSS_LICENSE.txt`, `DirectX_LICENSE.txt`).

> This repository and release packages contain **no** proprietary NVIDIA binaries (`nvngx_dlssnr.dll` / `nvngx_dlssd.dll` / `nvngx_dlss.dll`, etc.), DLSS Enabler DLLs, or extracted model weight files (`*.bin`). All model weights are generated locally by the user from their own files; OpenSR requires a user-supplied `nvngx_dlss.dll` (310.5.3+ for Preset K/L/M) at runtime.
