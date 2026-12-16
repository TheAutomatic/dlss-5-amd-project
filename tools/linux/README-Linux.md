# RedOtter — Linux

**原 OptiScalerNR（dlss-5-amd-project） / Previously OptiScalerNR (dlss-5-amd-project)**
AMD Radeon 水獭图形工具箱 / Graphics Toolkit for AMD Radeon GPUs

**本工具完全免费，如果你是付费购买的，请立即退款并举报。**
**This tool is free. If you paid for it, request a refund and report the seller.**

## 中文

本包 = TheAutomatic / DLSSNR-AMD Linux 版（基于 Mochizuki 上游，`install.sh` 原样保留，为权威安装程序）+ 中日韩语言包 + **官方原版 OptiScaler + OtterRR（光线重建）+ 实验性 OpenSR + 实验性 RTX Remix MC 补丁 + CameraFilters（相机滤镜）+ OptiPatcher（均仅 x86_64）** + RedOtter 图形启动器。
适用于 Linux + Proton，AMD RX 9000（RDNA4）显卡（OtterRR 与 DLSSNR-AMD 亦支持 RX 7000 / RDNA3），Mesa 26.2+（RADV；OtterRR 需 Mesa RADV ≥ 26.3）。

- **x86_64 包**：64 位游戏；支持 OptiScaler 路线（含 DLSSNR-AMD、OtterRR 光线重建、实验性 OpenSR、CameraFilters 与 OptiPatcher 插件）、三条 ReShade Feeder 路线及实验性 RTX Remix MC 路线。
- **i686 包**：32 位游戏；只有 ReShade Feeder 路线。
- **OpenSR（实验性）**：仅支持 Proton 下的 D3D12 游戏，不支持原生 Vulkan 游戏。若游戏没有合适的 DLSS DLL，请自行准备并放到游戏目录下的 `opensr-amd/nvngx_dlss.dll`。

**使用**

1. 解压到任意位置（例如 `~/Games/OptiScaler-NR`），运行 `./OptiScalerNR-Launcher.sh`。需要 `python3`（3.8+）。
   启动器会以应用窗口打开（优先 Chromium / Chrome / Edge / Brave，否则用默认浏览器），只监听 127.0.0.1，关闭窗口后自动退出。
2. 左侧选择游戏（自动扫描 Steam、Heroic、Lutris，也可点 `+` 手动添加），选择安装路线、ASI 插件（NR / OtterRR / OptiPatcher）、启动网络与处理风格。
3. 首次安装 NR 需要选择 NVIDIA 的 `nvngx_dlssnr.dll`（推荐 310.9.16，或 310.8.0）或包含它的 zip；模型会被提取并保存在本包中，之后无需再选。使用 OtterRR 光线重建时，可导入或自备 `nvngx_dlssd.dll`（310.9.1.0 或 310.9.16.0），同样会缓存在本包中。
4. 安装完成后，把显示的 **Steam 启动选项** 复制到：Steam › 游戏属性 › 通用 › 启动选项。

- 内置预设：安装 NR 后，可在启动器“内置画面预设（dlssnr-amd.ini）”中一键应用或导出 `Al菲比` 的 4 套特调/通用预设（自动备份原 INI 并保留快捷键与语言设置）。
- 添加到应用菜单：`./OptiScalerNR-Launcher.sh --install-desktop`（或在启动器设置中添加）。
- 卸载：启动器中点“卸载”，或 `bash uninstall.sh "<游戏文件夹>"`；`--all` 卸载启动器记录的所有游戏，`--purge-settings` 删除启动器设置，`--desktop` 删除菜单项。
- 命令行安装（不使用启动器）：见 `README.txt`，例如 `bash install.sh "<游戏 exe 所在文件夹>" reshade-feeder --dll ~/Downloads/nvngx_dlssnr.dll`。

## English

This package = TheAutomatic / DLSSNR-AMD for Linux (derived from Mochizuki's upstream; its `install.sh` shipped unmodified — the authoritative installer)
+ the CJK language pack + **official OptiScaler + OtterRR (Ray Reconstruction) + experimental OpenSR + experimental RTX Remix MC patch + CameraFilters + OptiPatcher (x86_64 only)**
+ the RedOtter graphical launcher. For Linux + Proton on AMD RX 9000 (RDNA4; DLSSNR-AMD & OtterRR also support RX 7000 / RDNA3), Mesa 26.2+ (RADV; OtterRR requires Mesa RADV >= 26.3).

- **x86_64 package**: 64-bit games; OptiScaler route (with DLSSNR-AMD, OtterRR Ray Reconstruction, experimental OpenSR, CameraFilters, and OptiPatcher), three ReShade Feeder routes, and experimental RTX Remix MC route.
- **i686 package**: 32-bit games; ReShade Feeder routes only.
- **OpenSR (Experimental)**: D3D12 games under Proton only, not native Vulkan games. If the game does not provide a compatible DLSS DLL, supply your own at `opensr-amd/nvngx_dlss.dll` in the game folder.

**Usage**

1. Extract anywhere (e.g. `~/Games/OptiScaler-NR`) and run `./OptiScalerNR-Launcher.sh`. Needs `python3` (3.8+).
   It opens as an app window (Chromium / Chrome / Edge / Brave if present, else your default browser), listens on
   127.0.0.1 only and exits when the window is closed. `--no-browser` prints the address instead.
2. Pick a game on the left (Steam, Heroic and Lutris are scanned; `+` adds any folder), then choose the route, ASI plugins (NR / OtterRR / OptiPatcher), starting network and processing style.
3. The first NR install needs NVIDIA's `nvngx_dlssnr.dll` (310.9.16 recommended, or 310.8.0) or a zip containing it. The model is extracted and kept in this package, so later installs need nothing. For OtterRR Ray Reconstruction, import or supply `nvngx_dlssd.dll` (310.9.1.0 or 310.9.16.0), which is also cached in this package.
4. Copy the shown **Steam launch options** into Steam › game Properties › General › Launch options.

- Built-in presets: after installing NR, apply or export the 4 curated `Al菲比` presets directly from **Built-in presets (dlssnr-amd.ini)** in the launcher (automatically backs up the existing INI while preserving hotkeys and language).
- App menu entry: `./OptiScalerNR-Launcher.sh --install-desktop` (or from the launcher's settings).
- Uninstall: the launcher's Uninstall button, or `bash uninstall.sh "<game folder>"`; `--all` removes it from every game the
  launcher installed into, `--purge-settings` deletes the launcher settings, `--desktop` removes the menu entry.
- Command line without the launcher: see `README.txt`, e.g.
  `bash install.sh "<folder with the game's exe>" reshade-feeder --dll ~/Downloads/nvngx_dlssnr.dll`.

Licences: `LICENSE`, `NOTICE`, `licenses/Mochizuki_MIT.txt`; third-party licences ship next to their components
(see `README.txt`). NVIDIA DLLs and model weights are not included and must never be redistributed.
