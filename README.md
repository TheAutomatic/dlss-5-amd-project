<div align="center">
  <img src="assets/branding/redotter-logo.png" alt="RedOtter" width="128" />
  <h1>RedOtter</h1>
  <p><strong>原 OptiScalerNR（dlss-5-amd-project）</strong></p>
  <p>AMD Radeon 水獭图形工具箱</p>
  <p>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/v/release/TheAutomatic/dlss-5-amd-project?include_prereleases&label=Release&color=007ec6" alt="Release" /></a>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/downloads/TheAutomatic/dlss-5-amd-project/total?label=Downloads&color=4c1" alt="Downloads" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20Linux-555555" alt="Platform: Windows x64 | Linux" />
    <img src="https://img.shields.io/badge/GPU-AMD%20RDNA%204%20%2F%203.5%20%2F%203-ED1C24" alt="GPU: AMD RDNA 4 / 3.5 / 3" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-PolyForm%20Noncommercial-007ec6" alt="License: PolyForm Noncommercial" /></a>
  </p>
  <p><strong>中文</strong> · <a href="README.en.md">English</a> · <a href="README.es.md">Español</a></p>
</div>

> [!IMPORTANT]
> **源码公开 · 完全免费 · 严禁倒卖与抹除署名**：本项目启动器与脚本基于 **[PolyForm Noncommercial License 1.0.0](LICENSE)** 开源，仅限个人非商业使用，严禁有偿售卖、收费整合包/网盘/群分发及收费代安装。**二次修改/衍生分发须严格遵守 [NOTICE](NOTICE)**：允许署二改作者名，但必须完整保留原始作者（`TheAutomatic`）与全部上游作者署名、官方仓库链接及 `Required Notice:` 声明，严禁移除署名或篡改二进制信息/版本号冒充原创。如付费购买请立即申请退款并举报卖家！详见[第 6 节：免费声明、署名与非商业许可](#6-免费声明署名与非商业许可)。
>
> **📌 分支与版本说明**：早期历史开发记录保留在 **`main`** 分支；自 **`v2.0`** 起，本项目重构为更轻量的图形化启动器，方便日常使用与后续开发。旧版 `1.x` 文档见 **[Legacy README](docs/legacy-readme/README.md)**。
> 
> **🔀 非官方分支 / Unofficial Fork**：本仓库是 **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** 的非官方非商业合并修改版（分支 `rdna3-linux`），**不是原创项目**，也不代表原作者。**本人只是个搬运工**：全程由 **DeepSeek Flash 1214** 完成，本人只是出于玩游戏的需要发起并测试。本分支相对上游保留/新增 **Linux x86_64 的 OpenSR 集成**（采用上游 TheAutomatic/OpenSR-ACO v0.1.7：RDNA4 离线 ACO、RDNA3/RDNA3.5 `shaders-gfx11`，插件页内置 Preset K/L/M；Linux 包跳过 Windows-only `opensr-amd/aco`）、**默认超分设为 AMD FSR 4.1.2**、**DLSSNR-AMD 同步上游 v0.1.2m6 并自行移植 RDNA3/RDNA3.5（gfx11 FP16）支持到 Linux**（`dlssnr-amd/rdna3/` 着色器 + RDNA3 权重差分，安装时生成）、**XeFG 2X–6X 多倍帧生成解锁**（`XeFGUnlock.asi`，GPL-3.0）与 **RedRT 0.2.1-rdna3-local（Vulkan 光追加速层 RDNA3 + Mesa RADV 适配，x86_64 Linux 随包附带）**；移除了早期测试版的 HelixSR 自定义提供者功能。全部上游、插件链接/署名/许可说明见 **[FORK_NOTICE.md](FORK_NOTICE.md)** 与下方第 6 节；`LICENSE`、`NOTICE` 与所有 `Required Notice:` 行保持原样，仅限个人非商业使用，禁止售卖/付费分发/付费安装及抹除署名。

**特别感谢**：各位用户的测试与反馈，以及 Bilibili 数十位热心网友共同参与设计水獭图标！

**上游项目主页 / Upstream：[github.com/TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)**  
**本分支仓库 / This fork：[github.com/mochuan-dev/dlss-5-amd-project](https://github.com/mochuan-dev/dlss-5-amd-project)**

---

## 目录
- [1. 核心架构与上游致谢](#1-核心架构与上游致谢)
- [2. ⚡ 极速安装指南 (Windows & Linux)](#2--极速安装指南-windows--linux)
  - ├─► [Windows 图形化启动器安装（推荐）](#windows-图形化启动器安装推荐)
  - └─► [Linux / SteamOS (Proton) 图形启动器（实验性）](#linux--steamos-proton-图形启动器实验性)
- [3. 核心插件与组件能力说明](#3-核心插件与组件能力说明)
- [4. 游戏内快捷键与菜单控制](#4-游戏内快捷键与菜单控制)
- [5. 兼容修复、反馈问题日志与卸载](#5-兼容修复反馈问题日志与卸载)
- [6. 免费声明、署名与非商业许可](#6-免费声明署名与非商业许可)

---

## 1. 核心架构与上游致谢

`2.x` 系列不再维护定制修改版 `OptiScaler.dll`，全面转向**官方原版 OptiScaler 桥接层 + 独立 `.asi` 插件按需挂载 + 多兼容路线**的解耦设计：

| 核心组件 | 上游与来源 | 作用与特性 |
|---|---|---|
| **[OptiScaler](https://github.com/optiscaler/OptiScaler)** + **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)**<br>（官方桥接框架与 DLSS 解锁） | 上游官方 Nightly / Rolling 构建（校验 SHA-256，支持自行替换其他第三方构建） | 负责通用超分辨率转换（DLSS/XeSS/FSR → FSR 3.1 / FSR 4 / XeSS）与帧生成（DLSSG → FSR3 FG / XeFG），通过内置 ASI Loader 加载 `OptiScaler\plugins\*.asi`；搭配 `OptiPatcher.asi` 解锁 270+ 款游戏原生 DLSS 选项 |
| **`dlssnr-amd.asi`**<br>（DLSSNR-AMD · 神经渲染插件） | **[mochizuki0323 / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**<br>**[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** | 在 AMD **RX 9000 (RDNA4)** 与 **RX 7000 / 700M / 800M / 8000S (RDNA3 / 3.5)** 上运行 DLSS 神经渲染；支持 **D3D12 Direct-ELF**、**D3D11→D3D12 桥接** 与 **Vulkan**（Windows 的 RDNA3 使用预编译 ACO 机器码；Linux 的 RDNA3 / RDNA3.5 使用经 Mesa RADV 运行的 SPIR-V 着色器，实验性），提供 OptiScaler / Standalone / 32 & 64 位 ReShade 路线及 RenoDX / wilsjo2 双风格 |
| **`OtterRR.asi`**<br>（OtterRR · DLSS 光线重建插件，原 OpenRR-ASI） | **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)**<br>**[TheAutomatic / OtterRR](https://github.com/TheAutomatic/OtterRR)** | 在 AMD **RDNA4（已实测）** 与 **RDNA3 / RDNA3.5（实验性）** 上原生运行 NVIDIA **DLSS 光线重建（Ray Reconstruction / DLSS-RR）** 网络；支持 **D3D12 Direct-ELF** 与 **Vulkan**，可与 `dlssnr-amd.asi` 及 ReShade / RenoDX 共存 |
| **[RedRT](https://github.com/TheAutomatic/RedRT)**<br>（Vulkan 光追层加速与诊断，Windows + Linux x86_64） | **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)**（本分支 `0.2.1-rdna3-local` 适配 RDNA 3 / Mesa RADV） | 面向 AMD RDNA 2/3/3.5/4 的 Vulkan 光追加速层（Wave32 稀疏光追解锁 + Mipgen 修复）；Linux x86_64 随包附带 `redrt/`，启动器「设置 → 系统集成」一键安装/卸载用户级隐式层，并与 OtterRR / RTX Remix 协同工作 |
| **[rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)**<br>（RTX Remix for Minecraft 兼容补丁） | **[NVIDIAGameWorks / rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft)**（上游 Apache-2.0）<br>**[TheAutomatic / rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** | 自动扫描 PrismLauncher / `.minecraft\remix-sdk` 实例；原名部署 `OptiScaler.dll`、自动备份并应用解锁 AMD 硬件 **Wave32 稀疏光追（~2.5× 路径光追提速）** 的 `remixbridge.dll`（卸载可无损还原），并自动启用 `VulkanExtensionSpoofing = true` |
| **`CameraFilters.asi`**<br>（CameraFilters · 相机滤镜与后期） | **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)**<br>**[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** | 游戏内相机色彩、胶片滤镜与实时后期调色 ASI 插件；安装后按 `Insert` 打开 OptiScaler 菜单 → `PLUGINS` → `Camera Filters` 实时调节 |
| **`opensr-amd.asi`**<br>（OpenSR · DLSS 超分插件） | **[TheAutomatic / OpenSR-ACO](https://github.com/TheAutomatic/OpenSR-ACO)**（上游 0.1.7；衍生自 Storm (Matheus) / OpenSR） | 在 AMD 显卡上通过 OptiScaler（`Dx12Upscaler=OpenSR`）运行 DLSS 超分辨率：RDNA4 使用离线 ACO 缓存（Linux 包不部署 `aco/`），RDNA3/RDNA3.5 走 `shaders-gfx11/`；插件页 `PLUGINS → OpenSR` 提供 Preset K/L/M；运行时自动加载游戏或 `opensr-amd/` 内的 `nvngx_dlss.dll`（K/L/M 需 `310.5.3+`） |
| **`AmdSpoofing.asi`**<br>（AmdSpoofing · GPU 伪装插件，Linux 重写版） | 原版 Windows 插件作者 **[Overclockers](https://github.com/Overclockers)**（[Overclockers/OptiScaler-Releases — amd_spoofing_enhance_0.0.2](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2)，原版二进制不随包分发）；本分支独立 MIT Linux/Proton 重写版（普适化，源码见 [`tools/linux/amdspoof/`](tools/linux/amdspoof/README.md)） | 把任意 AMD 显卡（`VEN_1002` + 任意 `DEV_xxxx`）与 AMD/Radeon/ATI 名称伪装为 NVIDIA 身份（默认 `NVIDIA GeForce RTX 4090` / `10DE:2684` / `nvwgf2umx.dll` / 驱动版本 `32.0.15.9155`，与 OptiScaler 内置 `[Spoofing]` 默认值一致；可用 `OptiScaler.ini [Spoofing]` 的 `SpoofedVendorId`/`SpoofedDeviceId`/`SpoofedGPUName`/`SpoofedDriverVersion` 或插件旁 `AmdSpoofing.ini` 覆盖，只改 ID 或名称时会自动从内置配置补齐配对）；10 个 SetupAPI/D3DKMT/User32/注册表 hook（含 `SetupDiGetDevicePropertyW` 的 DriverVersion/DriverDesc/DriverProvider/MatchingDeviceId 与驱动键路径、`RegQueryValueExW/A` 的驱动值），让只认 N 卡的游戏暴露 DLSS 选项 |
| **[ReShade](https://github.com/crosire/reshade) / [DXVK](https://github.com/doitsujin/dxvk) / [Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)**<br>（兼容模式运行库） | 随 `DLSSNR-AMD` 聚合分发（保留各自开源协议，见 `Licenses/`） | 为没有原生 DLSS / FSR / XeSS 的 D3D9 / D3D10 / D3D11 / D3D12 / Vulkan（含 32 位与 64 位）老游戏提供 ReShade Feeder 运动矢量喂入与兼容层支持 |

---

## 2. ⚡ 极速安装指南 (Windows & Linux)

### Windows 图形化启动器安装（推荐）

1. **下载解压**：从 [Release 页](https://github.com/TheAutomatic/dlss-5-amd-project/releases) 下载 `RedOtter-Windows-<版本>.zip` 并完整解压。
2. **启动安装器**：双击运行解压目录下的 **`RedOtter.exe`**，自动打开 **`RedOtter` 图形化启动器**。
3. **选择游戏与部署模式**：
   - 在左侧游戏库中选择目标游戏（也可点击右上角 **`+`** 手动添加游戏渲染 `.exe` 或 RTX Remix MC 实例；注意虚幻引擎游戏通常位于 `<Game>\Binaries\Win64\*-Shipping.exe`）；
   - 启动器会自动结合 PE 位数/导入表与 OptiScaler Wiki 推荐最合适的部署模式（**OptiScaler** / **独立直通 Standalone** / **ReShade 兼容［支持 32 位与 64 位］** / **RTX Remix for Minecraft**）与注入代理 DLL（通常为 `dxgi.dll` 或 `winmm.dll`）。
4. **按需勾选要安装的 `.asi` 插件与配套组件**：
   - **[☑] `dlssnr-amd.asi`（DLSS 神经渲染 · Mochizuki）**：
     - 首次使用时，若提示缺少模型源，点击 **“导入模型源文件…”** 选择自备的 `nvngx_dlssnr.dll`（支持 `310.9.16`［含新旧双模型］或 `310.8.0`［含原版模型］）。启动器会将其保存至启动器目录，并在安装时自动提取与合成模型权重，后续给其他游戏安装直接复用。
   - **[☑] `OtterRR.asi`（OtterRR 光线重建）**：
     - 仅支持原生包含 NVIDIA 光线重建的游戏。若本机游戏目录中已含 `310.9.1.0` 或 `310.9.16.0` 版 `nvngx_dlssd.dll` 会自动识别复用；若提示缺少模型源，点击卡片右侧 **“导入 nvngx_dlssd.dll…”** 选择一次 **`310.9.1.0` 或 `310.9.16.0`** 版 `nvngx_dlssd.dll` 即可全局复用。
   - **RedRT Vulkan 光追层（Windows 可选 / Linux x86_64 随包附带）**：Linux 包内置已适配 RDNA 3 + Mesa RADV 的 RedRT `0.2.1-rdna3-local`（`redrt/`），可在启动器「设置 → 系统集成 → RedRT 光追加速层」一键安装/卸载用户级 Vulkan 隐式层（`REDRT_DISABLE=1` 可绕过）；Windows 启动器支持 RedRT 状态检测、运行诊断配置与热更同步。
   - **[☐] `CameraFilters.asi`（CameraFilters 相机滤镜）**：部署实时调色/胶片滤镜插件，游戏内按 `Insert` → `PLUGINS` → `Camera Filters` 调节。
   - **[☐] `opensr-amd.asi`（OpenSR 超分辨率，Windows）**：自动配置 `Dx12Upscaler=OpenSR`，运行时自动加载游戏或 `opensr-amd/` 内的 `nvngx_dlss.dll`（Preset K/L/M 需 `310.5.3+`）。
   - **[☐] 安装 OptiPatcher（可选）**：按 Wiki 与内置支持表自动预选，用于解锁 270+ 款游戏的原生 DLSS 选项。
5. **一键安装**：点击右上角的 **“安装 RedOtter”**（或 **“更新 RedOtter”**）按钮即可完成部署。

#### Windows 调色工坊

官方更新清单启用社区功能后，在 **mochizuki** 卡片内、**预设库** 下方打开 **调色工坊** 即可浏览社区玩家分享的画风参数（与内置预设库相互独立）。选中已有 `dlssnr-amd` 配置的游戏后，点击 **分享当前参数**，确认预览中的游戏名、RedOtter 和组件版本、CPU／GPU 型号及内存容量，并选择最多三个标签。启动器从当前配置生成 MZ5 分享码，经 HTTPS 投稿后，预设会在下次成功归档时进入公开列表。

预设按最新发布排列，可以按当前游戏筛选。应用前可查看参数差异，写入时启动器会备份原配置。投稿服务暂停时，仍可浏览和应用公开预设。

---

### Linux / SteamOS (Proton) 图形启动器（实验性）

从 [Release 页](https://github.com/TheAutomatic/dlss-5-amd-project/releases) 下载 Linux 包（基于 [TheAutomatic / DLSSNR-AMD Linux 版](https://github.com/TheAutomatic/DLSSNR-AMD/releases) 构建，衍生自 Mochizuki 上游，与上游一样分为两个架构版本）：

| 包 | 适用 | 安装路线 |
| --- | --- | --- |
| `RedOtter-Linux-x86_64-<版本>.tar.gz` | 64 位游戏 | OptiScaler（含 DLSSNR-AMD + OtterRR + CameraFilters + OptiPatcher）+ 三条 ReShade Feeder 路线 + 实验性 RTX Remix MC |
| `RedOtter-Linux-i686-<版本>.tar.gz` | 32 位游戏 | 仅 ReShade Feeder 路线（OptiScaler 与 OtterRR 只有 64 位） |

```bash
tar -xzf RedOtter-Linux-x86_64-<版本>.tar.gz && cd RedOtter-Linux-x86_64-<版本>
./OptiScalerNR-Launcher.sh                 # 图形启动器（需要 python3 ≥ 3.8；自动扫描 Steam / Heroic / Lutris）
./OptiScalerNR-Launcher.sh --install-desktop   # 添加到应用菜单
bash uninstall.sh "/path/to/game/folder"   # 卸载（--all 卸载启动器记录的全部游戏）
```
上游 `install.sh` 原样保留，也可不经启动器直接使用（见包内 `README-Linux.md` / `README.txt`）。安装完成后，把启动器显示的**启动选项**复制到 Steam › 游戏属性 › 通用 › 启动选项，例如：
```text
WINEDLLOVERRIDES="dxgi=n,b" %command%
```

---

## 3. 核心插件与组件能力说明

### 一、`dlssnr-amd.asi`（DLSSNR-AMD · DLSS 神经渲染）
- **支持显卡**：
  - **AMD Radeon RX 9000 系列 (RDNA4)**：支持全部 4 套网络（`CC_SMALL_FP8`、`CC_SMALL_FP8_OPTIMIZED`、`CC_SILVER_AARDWOLD`、`CC_SILVER_AARDWOLD_OPTIMIZED` 含 INT4 加速层）。
  - **AMD Radeon RX 7000 系列 & Radeon 700M / 800M / 8000S (RDNA3 / RDNA3.5)**：同样支持全部 4 套网络（Windows 通过预编译 RDNA3 ACO 机器码运行；Linux 通过 `linux/shaders/rdna3` 构建的 SPIR-V 着色器经 Mesa RADV 运行，实验性）。Linux 版默认按 PCI ID 自动识别 RDNA3；如未识别，可在 `dlssnr-amd.ini` 的 `[GPU]` 节把 `Architecture` 设为 `rdna3` 后重启游戏。
- **多渲染后端与兼容路线**：支持 **D3D12 Direct-ELF**（零跨设备拷贝原生命令列表执行）、**D3D11 → D3D12 桥接** 与 **Vulkan 桥接/原生路径**，覆盖 OptiScaler / Standalone / 32 & 64 位 ReShade Feeder 路线。
- **双后处理风格**：支持 **RenoDX 风格**（默认，还原 RenoDX 色调映射）与 **wilsjo2 风格**（原版 OptiScaler-NR 风格），支持在启动器中一键导入/导出 **`MZ5` 画风分享码**。

### 二、`OtterRR.asi`（OtterRR · DLSS 光线重建）
- **支持显卡**：**AMD Radeon RX 9000 系列（RDNA4，已实测）** 与 **RX 7000 / 700M / 800M / 8000S 系列（RDNA3 / RDNA3.5，实验性）**，需搭配 `nvngx_dlssd.dll`（`310.9.1.0` 或 `310.9.16.0`）。
- **核心功能**：接管游戏的 `NVSDK_NGX_Feature_RayReconstruction`（DLSS 光线重建）调用，在原生支持路径追踪 / 光线重建的游戏（如《赛博朋克 2077》《心灵杀手 2》《夺宝奇兵：古老之圈》《Minecraft RTX Remix》等）中运行神经网络光线重建降噪。
- **双后端与无缝共存**：支持 **D3D12 Direct-ELF** 与 **Vulkan**；与 `dlssnr-amd.asi`、ReShade / RenoDX 良好共存，并兼容 Linux / Proton（`vkd3d-proton`，需 Mesa RADV ≥ 26.3）。
- **显卡伪装（Spoofing）策略**：Linux 默认只保留 **`AmdSpoofing.asi`（系统层 10 个 hook）+ `OptiScaler.ini` 的 `Dxgi = true`**；`DxgiFactoryWrapping`、`Vulkan`、`VulkanExtensionSpoofing`、`StreamlineSpoofing`、`SpoofHAGS`、`Registry`、`User32`、`D3DFeatureLevel`、`UEIntelAtomics` 全部设为 `false`。原因：`Vulkan/VulkanExtensionSpoofing` 会把 Vulkan 物理设备伪造成 NVIDIA，导致 DLSSNR 无法识别 RDNA3/RDNA4 架构、NR 网络不可用；`DxgiFactoryWrapping/StreamlineSpoofing/SpoofHAGS` 会在部分游戏（实测《燕云十六声》《影之刃零》）导致高配光追失效。该组合在 RX 7600 XT 上实测 DLSS 选项、DLSSNR、光追低/中/高切换均正常。旧的 OtterRR 卡片 `openrr-spoof` 开关已不再改变这些伪装键。

### 三、`RedRT` 与 `RTX Remix for Minecraft`（光追加速与诊断）
- **RedRT（Linux x86_64 随包附带 + Windows）**：RedRT `0.2.1-rdna3-local` 新增 Mesa RADV 26.3.3–26.99.99 的 RTX Remix profile，并按探测到的驱动家族在 Adrenalin / RADV profile 间自动选择；Linux 侧补齐 `/proc/self/maps` 模块扫描与 `d3d9.dll` PE `.rsrc` 指纹提取，兼容 Proton/DXVK-Remix。已在 RX 7600 XT（RDNA 3）+ Mesa RADV 26.3.3 验证 `subgroupSize` 64→32 与 `vkCreateDevice` 成功。启动器可一键安装/卸载用户级隐式层，帮助 AMD 用户在 Vulkan 光追路径（如 RTX Remix 等）中启用与排查 Wave32 稀疏光追加速；普通 DX12 游戏不经匹配时保持纯透传。
- **RTX Remix for Minecraft AMD 补丁**：自动扫描 PrismLauncher / `.minecraft\remix-sdk`，部署 `OptiScaler.dll` 与 AMD 兼容版 `remixbridge.dll`（卸载自动无损还原原版）。

### 四、`CameraFilters.asi`（CameraFilters · 相机滤镜与后期）
- **核心功能**：部署 `OptiScaler\plugins\CameraFilters.asi` 并启用 ASI 插件加载，在游戏内通过 `Insert` 打开 OptiScaler 菜单 → `PLUGINS` → `Camera Filters`，实时开关与微调相机色彩及后期滤镜。

### 五、`opensr-amd.asi`（OpenSR · DLSS 超分辨率，Windows）
- **核心功能**：部署 `OptiScaler\plugins\opensr-amd.asi` 并自动启用 `Dx12Upscaler=OpenSR`，在 AMD 显卡上原生运行 DLSS Super Resolution，运行时自动从 `opensr-amd/` 或游戏目录读取 `nvngx_dlss.dll`（Preset K / L / M 需 `310.5.3+`）。

---

## 4. 游戏内快捷键与菜单控制

进入游戏并在画面设置中开启 **DLSS**（或 FSR / XeSS）及 **光线重建（Ray Reconstruction，若游戏支持）** 后，默认快捷键如下（Windows 启动器已内置 **Mochizuki 快捷键自定义菜单**，且会在主界面插件行内联提示当前快捷键）：

| 快捷键 | 呼出的菜单 / 功能 | 说明 |
|---|---|---|
| **`Insert (Ins)`** | **OptiScaler 主菜单** + **OtterRR 侧边栏** | 调节超分辨率（FSR / XeSS）与帧生成；若安装了 `OtterRR.asi`，**OtterRR 设置面板会跟随 `Insert` 键同步在右侧弹出/收起** |
| **`End`** | **NR Control（Mochizuki 神经渲染控制面板）** | 调节 `dlssnr-amd.asi` 的全部参数：实时切换 4 套神经网络、切换 RenoDX / wilsjo2 风格、配置多渲染层（NR 链）与 Pass 次数、开启 HUD 修复与显存/性能诊断 |
| **`Ctrl + F11`** | 快捷循环切换 NR 网络 | 在已安装的神经渲染模型之间一键切换 |
| **`F5`** | NR 前后对比截图 | 同时保存同一帧开启/关闭 NR 的对比截图至游戏目录 `NR Screenshots\` |

---

## 5. 兼容修复、反馈问题日志与卸载

1. **配套运行库兼容修复（XeSS / FidelityFX）**：
   - 若游戏自带的旧版 `libxess.dll` / `libxell.dll` / `amd_fidelityfx_*.dll` 导致超分或帧生成异常，可在启动器中选中游戏后点击 **“兼容修复”**，一键备份原文件并替换为包内新版；随时可点 **“恢复原文件”** 无损还原。
2. **一键反馈问题日志**：
   - 遇到任何问题时，点击主界面顶部的 **“反馈问题日志”** 按钮，启动器会自动收集游戏目录下的 `OptiScaler.log`、`dlssnr-amd.log`、`OtterRR.log`、配置文件、系统硬件/驱动信息与最近两天的驱动崩溃事件，打包成 `.zip` 生成到桌面。
3. **干净卸载**：
   - 在启动器中选中游戏点击 **“卸载”**（或双击游戏目录中的 `Uninstall_OptiScaler_NR.bat`），即可完整移除所有注入代理、`.asi` 插件、着色器、日志与历史残留文件（RTX Remix MC 模式会自动还原原始 `remixbridge.dll`），恢复游戏原始状态（启动器目录中已提取的模型仍保留，方便下次给任意游戏秒装）。

---

## 6. 免费声明、署名与非商业许可

### 免费、禁止倒卖与二次开发署名要求
本项目**永久免费分发**。启动器与安装脚本中的“**本软件免费，如付费购买请立即退款！**”是保留的防倒卖声明；**严禁任何人在闲鱼、淘宝、QQ 群、付费网盘、收费整合包中售卖本工具，或以“付费远程代安装 / 付费调试 / 付费优化包”名义向他人收费提供。如果您是付费买到的，请立即申请退款并举报卖家！**

基于本项目的**非商业二次修改、重打包与衍生作品必须遵守 [NOTICE](NOTICE)**：二改作者可以署上自己的名字，但必须完整保留原始作者（`TheAutomatic`）署名、所有上游开源项目作者的版权声明、官方仓库链接以及全部 `Required Notice:` 行，**严禁抹除署名或仅修改二进制信息/版本号冒充原创**。

本项目**不欢迎且不授权** Anthropic, PBC 及其关联方、员工、爬虫（含 ClaudeBot）与模型/服务使用、抓取或训练，详见 [NOTICE](NOTICE)。

### 署名与许可协议 (Attributions & Licenses)
发布包内已随包附带全部上游与第三方组件的完整许可文本（见包内 `Licenses/` 目录与根目录 [NOTICE](NOTICE)）：

#### 核心项目与插件
- **[本项目 (TheAutomatic / dlss-5-amd-project)](https://github.com/TheAutomatic/dlss-5-amd-project)** — **[PolyForm Noncommercial License 1.0.0](LICENSE)**（见 [NOTICE](NOTICE)）：图形化启动器、PE 导入表探测、多模式部署与安装/卸载/打包脚本（**仅限个人、科研、非商业用途，禁止任何商业倒卖与收费代安装**）；
- **[RTX Remix for Minecraft AMD Patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** (`remixbridge.dll`) — **PolyForm Noncommercial License 1.0.0**：衍生自 [NVIDIAGameWorks/rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft)（**Apache License 2.0**；含 NVIDIA Remix C API 头文件 **MIT License**）；
- **[OptiScaler](https://github.com/optiscaler/OptiScaler)** — **GPL-3.0 License**：官方原版超分辨率与帧生成桥接框架（作为独立聚合分发，DLL 本体未做修改，不施加额外限制；对应源码与版本说明见 `Licenses/OptiScaler_SOURCE.txt`，支持自行替换其他第三方构建）；
- **[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** (`dlssnr-amd.asi`) — **PolyForm Noncommercial License 1.0.0**（本分支修改与发行构建），衍生自 **[Mochizuki / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**（**MIT License**，© mochizuki0323）：AMD RDNA4 / RDNA3 神经网络渲染核心、D3D12 Direct-ELF / D3D11 桥接路径、ACO 机器码记录、Linux RDNA3 / RDNA3.5 SPIR-V 着色器（`linux/shaders/rdna3`）与 NR Control 插件；
- **[TheAutomatic / OtterRR（原 OpenRR-ASI）](https://github.com/TheAutomatic/OtterRR)** (`OtterRR.asi`) — **PolyForm Noncommercial License 1.0.0**（本分支插件修改与发行构建），衍生自 **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)**（**MIT License**，© 2026 OpenNR）：AMD RDNA4 / RDNA3 开源 DLSS 光线重建（Ray Reconstruction）运行时与独立 ASI 插件；
- **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)** — Apache 2.0-NC（`licenses/RedRT_LICENSE.txt` / `licenses/RedRT_NOTICE.txt`，原 `LICENSE`/`NOTICE` 原样保留）：AMD RDNA 2/3/3.5/4 Vulkan 光追加速层（本分支 `0.2.1-rdna3-local` 新增 RDNA 3 / Mesa RADV 适配与 Linux 模块扫描）；
- **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)** / **[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** (`CameraFilters.asi`) — 随包附带原许可文本（见 `Licenses/CameraFilters_LICENSE.txt`）：游戏内相机与后期滤镜 ASI 插件；
- **[TheAutomatic / OpenSR-ACO](https://github.com/TheAutomatic/OpenSR-ACO)** (`opensr-amd.asi` + `opensr-amd/`，上游 v0.1.7；衍生自 **[Storm (Matheus) / OpenSR](https://github.com/OpenNeuralRendering/OpenSR)**) — 随包附带许可与第三方声明（见 `Licenses/OpenSR_LICENSE.txt`、`Licenses/OpenSR_NOTICE.txt`、`Licenses/OpenSR_THIRD_PARTY.md` 等）：AMD 平台 OpenSR DLSS 超级分辨率 ASI 插件（RDNA4 离线 ACO；RDNA3/RDNA3.5 `shaders-gfx11` 非 ACO）；运行时需用户自备 `nvngx_dlss.dll`（310.5.3+ 供 Preset K/L/M）；
- **[RenoDX / clshortfuse](https://github.com/clshortfuse/renodx)** — **MIT License**：RenoDX 风格色调映射与色彩处理算法（`Licenses/RenoDX_MIT.txt`）；
- **[AmdSpoofing.asi](tools/linux/amdspoof/README.md)** — **MIT License**（Copyright (c) 2026 DLSS5-AMD Linux Toolkit contributors）：本分支独立 Linux/Proton 重写版（普适化新插件），原版 Windows `AmdSpoofing.asi` 由 **Overclockers** 制作并发布于 [Overclockers/OptiScaler-Releases `amd_spoofing_enhance_0.0.2`](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2)（原版二进制不随包分发）；新版把任意 AMD 显卡伪装为 NVIDIA（可在 `OptiScaler.ini [Spoofing]` 配置目标），源码见 `tools/linux/amdspoof/`，随包说明见 `optiscaler/asi/AmdSpoofing_SOURCE.txt`；
- **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)** — **GPL-3.0 License**：原生 DLSS 选项解锁 ASI 插件（作为独立聚合未经修改分发，对应源码说明见 `Licenses/OptiPatcher_SOURCE.txt`）。
- **[XeFGUnlock.asi](tools/linux/xefg-unlock/README.md)** — **GPL-3.0 License**：本分支新增的独立 ASI 插件，移植自 [OptiScaler](https://github.com/optiscaler/OptiScaler) commit [`bb1619ec`](https://github.com/optiscaler/OptiScaler/commit/bb1619ec) 的 `XeFGUnlock.h` + `XeFGPacing.h`，用于把 A 卡 XeFG 倍率解锁到 2X–6X（源码见 `tools/linux/xefg-unlock/`，对应源码声明见包内 `licenses/XeFGUnlock_SOURCE.txt`）；
- **[DLSS Enabler](https://www.nexusmods.com/site/mods/757)**（作者 Artur Graniszewski，**可选、用户自备、不随包分发**）— 启动器支持导入其 `dlss-enabler-headless.dll` 以在游戏内使用 `Artur's DLSSG` / `Combo` 多倍帧生成；

#### 兼容模式与随包第三方开源组件（作为独立聚合按各自原协议分发）
- **[ReShade](https://github.com/crosire/reshade)** (`ReShade64.dll` / `ReShade32.dll` 及标准着色器头文件) — **BSD-3-Clause License**（`Licenses/ReShade-LICENSE.md`）；
- **[DXVK](https://github.com/doitsujin/dxvk)**（GE-Proton 构建，用于 DX9 兼容路线）— **zlib License**（`Licenses/DXVK-LICENSE.txt`）；
- **[Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)**（`vulkan-1.dll`，含补丁说明 `vulkan/Vulkan-Loader-PATCHES.diff`）— **Apache License 2.0**（`Licenses/Vulkan-Loader-LICENSE.txt`）；
- **[DLSS5-Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)**（`DLSS5_Feed.fx` 与 ReShade Add-on 参考）— **MIT License**（`Licenses/DLSS5_Feed-LICENSE.txt`）；
- **[vort_Shaders](https://github.com/vortigern11/vort_Shaders)**（ReShade 路线运动矢量着色器）— **MIT License**（`Licenses/vort-LICENSE.txt`）；
- **[Dear ImGui](https://github.com/ocornut/imgui)**（游戏内 NR Control 菜单界面）— **MIT License**（`Licenses/DearImGui-LICENSE.txt`）；
- **[Inter Font](https://github.com/rsms/inter)**（菜单字体）— **SIL Open Font License 1.1**（`Licenses/Inter-LICENSE.txt`）；
- **[AMD FidelityFX SDK / FSR](https://github.com/GPUOpen-Effects/FidelityFX-FSR)**、**[Intel XeSS](https://github.com/intel/xess)** 与 **DirectX Agility SDK** — 随 OptiScaler / DLSSNR-AMD 保留原许可文本（见 `Licenses/FidelityFX_*`、`Licenses/XeSS_LICENSE.txt`、`Licenses/DirectX_LICENSE.txt`）。

> 本仓库与发布包**不包含**任何 NVIDIA 专有二进制文件（`nvngx_dlssnr.dll` / `nvngx_dlssd.dll` / `nvngx_dlss.dll` 等）、DLSS Enabler DLL 或从 NVIDIA 文件中提取的模型权重文件（`*.bin`）。所有模型权重均由用户在本地通过自身合法持有的文件离线生成；OpenSR 运行时需要用户自备 `nvngx_dlss.dll`（310.5.3+ 以支持 Preset K/L/M）。
