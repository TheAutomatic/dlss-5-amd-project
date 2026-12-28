# RedOtter Linux (AMD Radeon 水獭图形工具箱 / Graphics Toolkit)

**本工具完全免费，如果你是付费购买的，请立即退款并举报。**
**This tool is free. If you paid for it, request a refund and report the seller.**

> **非官方分支 / Unofficial fork**：本包是 **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** 的非官方非商业合并修改版（[mochuan-dev/dlss-5-amd-project](https://github.com/mochuan-dev/dlss-5-amd-project)，分支 `rdna3-linux`）。**本人只是个搬运工**：修改/文档/打包/测试全程由 **DeepSeek Flash 1214** 完成，本人只是出于玩游戏的需要发起并测试。全部上游、插件链接与署名见包内 `licenses/FORK_NOTICE.md`（根目录亦有 `FORK_NOTICE.md`）及根目录 `NOTICE`；`LICENSE`、`NOTICE` 原样保留，仅限个人非商业使用。

## 中文

本包 = TheAutomatic / DLSSNR-AMD `v0.1.2m1` Linux 版（基于 Mochizuki 上游；本分支将 **RDNA3 / RDNA3.5（gfx11 FP16）支持重新移植回 Linux**：`dlssnr-amd/rdna3/` 着色器与 `CC_*_OPTIMIZED/rdna3/` 权重差分，安装时生成 RDNA3 权重） + 中日韩语言包 + **官方原版 OptiScaler + OpenSR-ACO `v0.1.7-alpha`（`opensr-amd.asi` + `opensr-amd/`：RDNA4 离线 ACO 缓存不随 Linux 包部署，RDNA3/RDNA3.5 走 `shaders-gfx11/`；插件页 `PLUGINS → OpenSR` 提供 Preset K/L/M） + OtterRR `2.1.1`（光线重建）+ 实验性 RTX Remix MC 补丁 + CameraFilters `5.1.0`（相机滤镜）+ OptiPatcher v0.45 + AmdSpoofing（MIT Linux 重写版，随 OptiScaler 路线自动安装/卸载）** + XeFGUnlock 2X–6X 多倍帧生成解锁 + RedOtter 图形启动器（均仅 x86_64）。

- 适用于 Linux + Proton：AMD RX 9000（RDNA4）显卡；**RX 7000 / RDNA3、RDNA3.5 为实验性支持**（DLSSNR 走 `dlssnr-amd/rdna3/` 的 SPIR-V；OpenSR 走 `opensr-amd/shaders-gfx11/`；OtterRR 需 Mesa RADV ≥ 26.3）；Mesa 26.2+（RADV）。DLSSNR 默认按 PCI ID 自动识别架构，如未识别可在 `dlssnr-amd.ini` 的 `[GPU]` 节设 `Architecture = rdna3` 后重启游戏。
- **x86_64 包**：64 位游戏；支持 OptiScaler 路线（含 DLSSNR-AMD、OtterRR 光线重建、OpenSR 超分、CameraFilters、OptiPatcher 与 AmdSpoofing 插件）、三条 ReShade Feeder 路线及实验性 RTX Remix MC 路线。
- **i686 包**：32 位游戏；只有 ReShade Feeder 路线（OptiScaler、OtterRR、OpenSR 与 CameraFilters 只有 64 位）。
- **与上游 0.1.2m1 一致**：Linux 包不再提供 `int4/` 与优化层（RDNA4/RDNA3 的 `CC_*_OPTIMIZED` 均为单预设 Quality 级网络；Windows 的 ACO RDNA3 int4 层级不在本次 Linux 移植范围）。

**使用**

1. 从 [Releases](https://github.com/mochuan-dev/dlss-5-amd-project/releases) 下载 `RedOtter-Linux-x86_64-<版本>.tar.gz` 并解压，运行 `./OptiScalerNR-Launcher.sh`。
2. 左侧选择游戏（自动扫描 Steam、Heroic、Lutris，也可点 `+` 手动添加），选择安装路线、ASI 插件（NR / OtterRR / OptiPatcher 等）、启动网络与处理风格。
3. 首次安装 NR 需要选择 NVIDIA 的 `nvngx_dlssnr.dll`（推荐 310.9.16，或 310.8.0）或包含它的 zip；模型会被提取并保存在本包中，之后无需再选。使用 OtterRR 光线重建时，可导入或自备 `nvngx_dlssd.dll`（310.9.1.0 或 310.9.16.0）。
4. 安装完成后，把显示的 **Steam 启动选项** 复制到：Steam › 游戏属性 › 通用 › 启动选项。
5. **统一 OptiScaler + OpenSR（x86_64）**：包内只有**一个** OptiScaler —— 官方上游 v10 nightly（GPL-3.0，原版菜单界面，Plugin API v3），与 OpenSR-ACO、NR、OtterRR 2.x（原生 `PLUGINS → OtterRR` 标签页）、CameraFilters、OptiPatcher、AmdSpoofing 插件共存。默认超分已设为 AMD FSR 4.1.2；游戏内按 **Insert** 打开 OptiScaler 菜单，在 Upscaler 列表里切换 `OpenSR` / AMD 原生 FSR（4.1.2 / 3.1.6 / 2.3.4，在 `FFX Upscaler` 子下拉里选）/ Intel XeSS；`PLUGINS → OpenSR` 里选 Preset K / L / M，`PLUGINS → OtterRR` 里设置光线重建，`Frame Generation` 选择 XeFG 等；按 **End** 打开 NR Control 调 NR 参数。
   - **OpenSR-ACO（DLSS 超级分辨率，实验性）**：随包附带 `opensr-amd.asi` + `opensr-amd/`（上游 `v0.1.7-alpha` + 本分支 Linux 补丁 `linux1`（K 模型 `AccessTracker`/缓冲缓存/`hl_input` 优化；保留 RDNA3/Proton 家族探测回退），schema 2）：RDNA4 着色器 `shaders/`、RDNA3/RDNA3.5 着色器 `shaders-gfx11/`、语言包与许可。Linux 打包/启动器跳过仅 Windows RDNA4 使用的 `opensr-amd/aco/` 缓存；RDNA3/RDNA3.5 自动走 `shaders-gfx11/`（非 ACO）。包内**不含** NVIDIA 文件，运行时读取游戏目录或 `opensr-amd/` 中的 `nvngx_dlss.dll`（Preset K/L/M 需 310.5.3+），需自行提供。仅支持 D3D12 游戏。
   - **DLSSNR-AMD（NR，`0.1.2m1-rdna3-local`）**：同步上游 0.1.2m1 新内核，并由本分支把 RDNA3/RDNA3.5（gfx11 FP16）支持移植回 Linux：`dlssnr-amd/rdna3/` 着色器、安装时由 `CC_*_OPTIMIZED/rdna3/` 差分生成 RDNA3 权重、`[GPU] Architecture = auto|rdna4|rdna3`。默认关闭 NR（模板 `[RenoDX] NeuralUplift=0`），玩家可在 NR Control 或 `NRToggleKey` 自行开启；默认 `OSD = off`（规避 D3D12 覆盖层 fence 死等）。
   - **GPU 伪装（AmdSpoofing.asi，x86_64）**：随包附带本分支的 Linux/Proton 重写版（MIT，源码与说明见 `tools/linux/amdspoof/`）。原版 Windows 插件 `AmdSpoofing.asi` 作者为 **[Overclockers](https://github.com/Overclockers)**；新版本分支已普适化并统一身份，安装脚本与启动器固定 OptiScaler `Dxgi=true`、其余 9 个 `[Spoofing]` 键为 `false`。日志 `OptiScaler/plugins/AmdSpoofing.log` 的 `identity: ...` 行可确认生效。
   - **光线重建（OtterRR 2.x）**：包内为 OtterRR `2.1.1`（`OtterRR.asi` + `OtterRR/` + `OtterRR.ini`，OptiScaler Plugin API v3），启动器勾选 OtterRR 即安装，`nvngx_dlssd.dll` 自动缓存/复制到 `OtterRR/`；游戏内 Insert → `PLUGINS → OtterRR` 设置。
   - **多倍帧生成 — XeFG（内置解锁，2X–6X）**：包内附带 `XeFGUnlock.asi`（GPL-3.0，源码 `tools/linux/xefg-unlock/`），运行时在内存里给 `OptiScaler/libxess_fg.dll` 打补丁并接管 present 节流；游戏内 Insert → Frame Generation，FG Output 选 XeFG 后倍率可选 2X–6X（`[XeFG] UnlockMFG=true / MaxInterpolatedFrames=5 / ExtraPacing=true`）。默认开启并固定 2X（`InterpolationCount=1`），可在游戏内手动改 2X–6X。XeFG 不支持独占全屏（可在菜单打开 ForceBorderless）。
   - **多倍帧生成 — DLSS Enabler（可选，备选路径）**：把 DLSS Enabler 4.x 的 `version.dll` 改名为 `dlss-enabler-headless.dll`，在启动器导入（缓存到本包并部署到 `OptiScaler/`）；游戏内 Insert → Frame Generation：FG Input 选 `DLSSG via Nvngx`，FG Nvngx 选 `Artur's DLSSG` 或 `Combo`，倍率 2X–6X。

- 内置预设：安装 NR 后，可在启动器“内置画面预设（dlssnr-amd.ini）”中一键应用或导出特调/通用预设（自动备份原 INI 并保留快捷键与语言设置）。
- 添加到应用菜单：`./OptiScalerNR-Launcher.sh --install-desktop`（或在启动器设置中添加）。
- 卸载：启动器中点“卸载”，或 `bash uninstall.sh "<游戏文件夹>"`；`--all` 卸载启动器记录的所有游戏，`--purge-settings` 删除启动器设置，`--desktop` 删除菜单项。
- 命令行安装（不使用启动器）：见 `README.txt`，例如 `bash install.sh "<游戏 exe 所在文件夹>" optiscaler --dll ~/Downloads/nvngx_dlssnr.dll`。

## English

This package = TheAutomatic / DLSSNR-AMD `v0.1.2m1` for Linux (derived from Mochizuki's upstream; this fork ports **RDNA3 / RDNA3.5 (gfx11 FP16) support back to Linux**: `dlssnr-amd/rdna3/` shaders and `CC_*_OPTIMIZED/rdna3/` weight deltas, generating RDNA3 weights at install)
+ the CJK language pack + **official OptiScaler + OpenSR-ACO `v0.1.7-alpha` (`opensr-amd.asi` + `opensr-amd/`: RDNA4 offline ACO caches are not deployed on Linux, RDNA3/RDNA3.5 use `shaders-gfx11/`; `PLUGINS → OpenSR` offers Preset K/L/M) + OtterRR `2.1.1` (Ray Reconstruction) + experimental RTX Remix MC patch + CameraFilters `5.1.0` + OptiPatcher v0.45 + AmdSpoofing (MIT Linux rewrite, installed/removed automatically with the OptiScaler route)** + XeFGUnlock 2X–6X multi-frame unlock
+ the RedOtter graphical launcher (x86_64 only for OptiScaler/OpenSR/OtterRR/CameraFilters/AmdSpoofing).

- For Linux + Proton: AMD RX 9000 (RDNA4); **RX 7000 / RDNA3, RDNA3.5 experimental** (DLSSNR uses `dlssnr-amd/rdna3/` SPIR-V; OpenSR uses `opensr-amd/shaders-gfx11/`; OtterRR requires Mesa RADV ≥ 26.3); Mesa 26.2+ (RADV). DLSSNR detects the architecture from PCI IDs; if detection fails set `[GPU] Architecture = rdna3` in `dlssnr-amd.ini` and restart the game.
- **x86_64 package**: 64-bit games; OptiScaler route (with DLSSNR-AMD, OtterRR Ray Reconstruction, OpenSR upscaling, CameraFilters, OptiPatcher, and AmdSpoofing), three ReShade Feeder routes, and experimental RTX Remix MC route.
- **i686 package**: 32-bit games; ReShade Feeder routes only.
- **Like upstream 0.1.2m1**, the Linux package no longer ships `int4/` or optimized layers (RDNA4/RDNA3 `CC_*_OPTIMIZED` are single-preset Quality networks; Windows ACO RDNA3 int4 levels are outside this Linux port).

**Usage**

1. Download `RedOtter-Linux-x86_64-<version>.tar.gz` from [Releases](https://github.com/mochuan-dev/dlss-5-amd-project/releases), extract it and run `./OptiScalerNR-Launcher.sh`.
2. Pick a game on the left, choose the route, ASI plugins (NR / OtterRR / OptiPatcher etc.), starting network and processing style.
3. The first NR install needs NVIDIA's `nvngx_dlssnr.dll` (310.9.16 recommended, or 310.8.0) or a zip containing it. The model is extracted and kept in this package. For OtterRR Ray Reconstruction, import or supply `nvngx_dlssd.dll` (310.9.1.0 or 310.9.16.0).
4. Copy the shown **Steam launch options** into Steam › game Properties › General › Launch options.
5. **Unified OptiScaler + OpenSR (x86_64)**: the package has **one** OptiScaler — the official upstream v10 nightly (GPL-3.0, stock menu, Plugin API v3), sitting next to OpenSR-ACO, NR, OtterRR 2.x (native `PLUGINS → OtterRR` tab), CameraFilters, OptiPatcher and AmdSpoofing plugins. The default upscaler is AMD FSR 4.1.2. In game press **Insert**: pick `OpenSR` / stock AMD FSR (4.1.2 / 3.1.6 / 2.3.4 under `FFX Upscaler`) / Intel XeSS in the Upscaler list, choose Preset K/L/M under `PLUGINS → OpenSR`, configure `PLUGINS → OtterRR`, and pick frame generation under `Frame Generation`; press **End** to open NR Control.
   - **OpenSR-ACO (DLSS Super Resolution, experimental)**: bundles upstream `v0.1.7-alpha` (ModelK AccessTracker/caching, hl_input optimization, unreal_states) with this fork's `linux1` OpenSR plugin fix (`opensr-amd.asi` + `opensr-amd/`, schema 2): RDNA4 `shaders/`, RDNA3/RDNA3.5 `shaders-gfx11/`, language packs and licences. Linux packaging/launcher skips the Windows-only RDNA4 `opensr-amd/aco/` caches; RDNA3/RDNA3.5 automatically use `shaders-gfx11/` (non-ACO). **No NVIDIA files are bundled**; supply your own `nvngx_dlss.dll` in the game folder or `opensr-amd/` (K/L/M need 310.5.3+). D3D12 only.
   - **DLSSNR-AMD (NR, `0.1.2m1-rdna3-local`)**: upstream 0.1.2m1 kernel with this fork's RDNA3/RDNA3.5 (gfx11 FP16) Linux port: `dlssnr-amd/rdna3/` shaders, RDNA3 weights generated at install from `CC_*_OPTIMIZED/rdna3/` deltas, `[GPU] Architecture = auto|rdna4|rdna3`. NR is off by default (`[RenoDX] NeuralUplift=0` in the templates); enable it in NR Control or with `NRToggleKey`. `OSD = off` by default (avoids the D3D12 overlay fence stall).
   - **GPU spoofing (AmdSpoofing.asi, x86_64)**: this fork's generic MIT Linux/Proton rewrite (`tools/linux/amdspoof/`); original Windows plugin by **[Overclockers](https://github.com/Overclockers)**. The installer and launcher pin OptiScaler `Dxgi=true` and the other 9 `[Spoofing]` keys to `false`. Confirm via the `identity: ...` line in `OptiScaler/plugins/AmdSpoofing.log`.
   - **Ray Reconstruction (OtterRR 2.x)**: ships OtterRR `2.1.1` (`OtterRR.asi` + `OtterRR/` + `OtterRR.ini`, Plugin API v3); tick OtterRR in the launcher; `nvngx_dlssd.dll` is cached/copied into `OtterRR/`. In game: Insert → `PLUGINS → OtterRR`.
   - **Multi-frame generation — XeFG (built-in unlock, 2X–6X)**: `XeFGUnlock.asi` (GPL-3.0, source `tools/linux/xefg-unlock/`) patches the mapped `OptiScaler/libxess_fg.dll` at runtime and paces generated frames; Insert → Frame Generation, FG Output = XeFG, multiplier 2X–6X (`[XeFG] UnlockMFG=true / MaxInterpolatedFrames=5 / ExtraPacing=true`). Defaults to 2X (`InterpolationCount=1`), changeable in game. No exclusive fullscreen (enable ForceBorderless if needed).
   - **Multi-frame generation — DLSS Enabler (optional)**: rename DLSS Enabler 4.x `version.dll` to `dlss-enabler-headless.dll`, import it in the launcher; in game: FG Input = `DLSSG via Nvngx`, FG Nvngx = `Artur's DLSSG` or `Combo`, 2X–6X.

- Built-in presets: apply/export curated `dlssnr-amd.ini` presets from the launcher (backs up the existing INI, keeps hotkeys and language).
- App menu entry: `./OptiScalerNR-Launcher.sh --install-desktop`.
- Uninstall: the launcher's Uninstall button, or `bash uninstall.sh "<game folder>"` (`--all`, `--purge-settings`, `--desktop`).
- Command line without the launcher: see `README.txt`, e.g. `bash install.sh "<folder with the game's exe>" optiscaler --dll ~/Downloads/nvngx_dlssnr.dll`.

Licences: `LICENSE`, `NOTICE`, `licenses/Mochizuki_MIT.txt`; third-party licences ship next to their components
(see `README.txt`). OptiScaler (`optiscaler/release/`, GPL-3.0) keeps its `Licenses/` and `optiscaler/OptiScaler_SOURCE.txt`;
`XeFGUnlock.asi` (GPL-3.0) is documented in `licenses/XeFGUnlock_SOURCE.txt`;
OpenSR-ACO (`opensr-amd.asi` + `opensr-amd/`, v0.1.7-alpha) ships its licences inside `opensr-amd/` and under `licenses/OpenSR_*.txt` / `licenses/OpenSR_*.md`.
NVIDIA DLLs and model weights are not included and must never be redistributed.
