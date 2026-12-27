# 非官方分支说明 / Unofficial Fork Notice

> [!IMPORTANT]
> **本人只是个搬运工。** 本项目是 **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** 的**非官方非商业合并修改版**，不是原创项目，也不代表原作者。全程由 **DeepSeek Flash 1214** 完成，本人只是出于玩游戏的需要发起并测试。
>
> **I am merely a porter.** This is an **unofficial, noncommercial fork/modification** of **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)**. It is not original work and is not endorsed by the original author. The entire work was done by **DeepSeek Flash 1214**; I only initiated and tested it out of a personal need to play games.

- 上游项目 / Upstream base: **[TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)**
- 本分支仓库 / This fork: **[mochuan-dev/dlss-5-amd-project](https://github.com/mochuan-dev/dlss-5-amd-project)**（分支 / branch: `rdna3-linux`）
- 许可证 / License: **[PolyForm Noncommercial License 1.0.0](LICENSE)**（保留上游 `LICENSE`、`NOTICE` 与全部 `Required Notice:` 行，仅限个人非商业使用；禁止售卖、付费分发、付费整合包/网盘/群、付费安装调优，禁止去除署名或篡改二进制信息/版本号冒充原创）。
- 上游作者 / Original author: **TheAutomatic**; all upstream authors and copyright notices are retained below and in the package's `licenses/` / root `NOTICE`.

## 本分支改了什么（仅 Linux x86_64）

基于上游 `v2.0` 分支（已合并上游 **v2.3.7**，`8fa087dc`；早期基线 `d28a2f48`）：

1. **OpenSR 集成（基于 **[TheAutomatic / OpenSR](https://github.com/TheAutomatic/OpenSR)** `asi-plugin`（v0.1.5m2），采用上游 0.1.5m2 官方 Vulkan/vkd3d-proton executor，并叠加本分支修改）**
   - 随包附带基于 `v0.1.5m2` 修改构建的 `opensr-amd.asi` + `opensr-amd/`（RDNA4 `shaders/`、实验性 RDNA3/RDNA3.5 `shaders-gfx11/`、语言包与许可，仅 x86_64），安装时由启动器自动部署到游戏目录的 `OptiScaler/plugins/opensr-amd.asi` 与游戏根目录的 `opensr-amd/`，并把 `OptiScaler.ini` 的默认超分设为 AMD FSR 4.1.2（`Dx12Upscaler=ffx`、`[FSR] UpscalerIndex=0`；若你在游戏内明确选了其他超分则保留你的选择）。
   - **源码修改（本仓库 `opensr-linux/`）**：上游 0.1.5m2（`runtime/src/vkexec.cpp` + `split.cpp`）提供 Vulkan/vkd3d-proton executor：通过 `ID3D12DXVKInteropDevice1` 在游戏自身的 vkd3d-proton VkDevice 上执行 OpenSR SPIR-V 着色器与拷贝路径，并支持 RX 6000/7000/9000 内核集、R9G9B9E5 输出、HistoryTexture 等。本分支不再保留早期自写的 `vk_d3d12.cpp` 后端，改为迁移到上游 0.1.5m2；并额外加入通用 RDNA 家族回退：当 ELF 的 `EF_AMDGPU_MACH` 缺失或为 `0`（Proton/Wine + RADV，或没有 pipeline ELF）时，按 Vulkan `fp8`/`coopmat` 能力判定 RDNA4（`fp8`）/ RDNA3（`coopmat`）/ RDNA2（否则），不再要求设备名包含 `RADV`，也不做特定机型白名单；上游 0.1.5m2（`b0ee728`）已并入本分支此前提交的 Windows 注册表真实 AMD 身份回退、GCC 16 ABI 修复与 `GetProc` 日志去重；本分支继续保留插件层注册 `OpenSR K/L/M` 三个模型提供者（并移除与 K 重复的通用 `OpenSR` 项）以及随包构建脚本/文档修改。`opensr.log` 的每帧 GPU 耗时由上游 Vulkan executor 的时间戳提供。因此无论 AmdSpoofing 是否把显卡伪装为 NVIDIA，OpenSR 都能识别真实 AMD 显卡并使用 DLSS 模型。另在 OptiScaler 的 DX12 Upscaler 列表中注册了 `OpenSR K` / `OpenSR L` / `OpenSR M` 三个模型提供者（也可写 `Dx12Upscaler=OpenSR L`），选对应条目即可直接切换 DLSS 模型（不再提供会与 K 模型重复的通用 `OpenSR` 项）；安装后 OptiScaler 默认超分设为 AMD FSR 4.1.2（`Dx12Upscaler=ffx`、`[FSR] UpscalerIndex=0`）；`opensr.log` 的每帧 GPU 耗时由上游 Vulkan executor 的时间戳查询输出。`AmdSpoofing.asi` 保持原版伪装逻辑，不为 OpenSR 做任何特判。
   - 移除了测试版 HelixSR 自定义提供者功能（`OptiScaler/custom/HLX DLSS*`、`HLX FSR 4*` 等）；从旧版升级安装时会自动清理这些残留目录与清单记录。
   - 启动器面板改为显示内置 OpenSR 状态、XeFG 解锁状态与可选的 DLSS Enabler DLL 导入（不再需要选择本机 HelixSR 目录或配置 `helixsr.ini`）。
   - 运行时 OpenSR 会读取游戏目录或 `opensr-amd/` 内的 `nvngx_dlss.dll`（Preset K/L/M 需 310.5.3+）；包内**不包含** NVIDIA 文件，需用户自行提供。
2. **XeFG 多倍帧生成解锁（2X–6X）**
   - 新增独立 ASI 插件 `XeFGUnlock.asi`（GPL-3.0，源码在 `tools/linux/xefg-unlock/`），移植自上游 OptiScaler commit `bb1619ec` 的 `XeFGUnlock.h` + `XeFGPacing.h`：运行时在内存中修补 `libxess_fg.dll` 并接管 >2X 帧节流，不修改磁盘上的 Intel DLL；字节不匹配时整体回滚，保持 2X。
   - 上限刻意固定在 6X（`[XeFG] UnlockMFG=true / MaxInterpolatedFrames=5 / ExtraPacing=true`），游戏内 XeFG 倍率可选 2X / 3X / 4X / 5X / 6X。
   - 启动器同时支持可选的 DLSS Enabler DLL 导入（`dlss-enabler-headless.dll`，用户自备、不随包分发）。
3. **DLSSNR-AMD（NR）同步上游 v0.1.1sp10**
   - 基于 **[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** v0.1.1sp10（上游 **[mochizuki0323 / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**），已合入 sp8/sp9（含上游并入的本分支 Linux RDNA3/RDNA3.5 SPIR-V 移植 `d3c384ee`、ReShade 菜单/设备生命周期修复、1 KiB descriptor table/静态表缓存、RenoDX 编码修复、D3D11/D3D12 谓词保护等），并保留本分支 AmdSpoofing（MIT）插件与默认 `OSD = off`（规避 NR Control D3D12 覆盖层 fence 死等）补丁。
3. **AmdSpoofing.asi 普适化统一身份版**
   - 随包 `optiscaler/asi/AmdSpoofing.asi` 为本分支独立 MIT Linux/Proton 重写版的**普适化统一身份版**：任意 AMD 显卡（`VEN_1002` + 任意 `DEV_xxxx`）与 AMD/Radeon/ATI 名称统一改写为目标 NVIDIA 身份（默认 `NVIDIA GeForce RTX 4090` / `VEN_10DE` / `DEV_2684` / `nvwgf2umx.dll` / 驱动 `32.0.15.9155`，与 OptiScaler 内置 `[Spoofing]` 默认值一致），不再只认 RX 7600 XT（旧版硬编码 `DEV_7480`）；10 个 hook（SetupAPI 设备属性/接口路径与驱动属性 DriverVersion/DriverDesc/DriverProvider/MatchingDeviceId、驱动键路径、`D3DKMTQueryAdapterInfo`、`EnumDisplayDevicesW/A`、`RegQueryValueExW/A` 驱动值）；支持 `OptiScaler.ini [Spoofing]` 的 `SpoofedVendorId` / `SpoofedDeviceId` / `SpoofedGPUName` / `SpoofedDriverVersion`（或插件旁 `AmdSpoofing.ini`）覆盖目标，仅指定 ID 或名称时自动补齐配对，名称与 ID 不再不一致；日志新增 `identity: ...` 行。安装脚本与启动器同时把 OptiScaler 的 `Registry`/`User32`/`D3DFeatureLevel` 固定为 `false`，全程只保留一条系统层 hook 链，避免重复 hook。
   - **来源与原版作者**：原版 Windows 插件 `AmdSpoofing.asi` 由 **[Overclockers](https://github.com/Overclockers)** 制作，发布于 [Overclockers/OptiScaler-Releases — amd_spoofing_enhance_0.0.2](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2)（原版二进制不随包分发；原版在 Proton 下报 `inactive: no matching AMD display adapter` 且无公开源码）。本包插件是同功能的独立重写（非原版源码衍生），源码见 `tools/linux/amdspoof/amdspoof.c` 与 `optiscaler/asi/AmdSpoofing_SOURCE.txt`（中文说明/来源/许可），许可证为 MIT（`AmdSpoofing_LICENSE.txt`）。
5. **包与启动器保持上游其余能力**
   - 唯一 OptiScaler 为**未修改的官方上游 OptiScaler v10 nightly**（pin `7e008081`，Plugin API v3，原版菜单），包内保留 OtterRR 2.1.0、DLSSNR-AMD（NR，仍为 v0.1.1sp10：上游 v0.1.2m1 移除了 Linux RDNA3 支持与 int4 打包，暂不跟进）、OpenSR（仍为 0.1.5m2：0.1.6-preview 为预发布且仅 RDNA4 离線 ACO 路径有变化）、CameraFilters 4.1.2、OptiPatcher、AmdSpoofing 及三条 ReShade Feeder 路线；上游 v2.3.7 的精选预设库/社区预设/分享码与启动器修复一并合入。
   - 包内**不包含**任何 HelixSR 二进制/构建网络、NVIDIA DLL 或模型权重。OpenSR 运行时需要用户自备 `nvngx_dlss.dll`（310.5.3+ 以支持 Preset K/L/M）。

## 上游、插件与组件署名 / Upstream, Plugins & Attributions

发布包内保留了上游全部 `Licenses/` 与许可文本；完整上游列表（含兼容模式第三方组件）见 [README.md 第 6 节](README.md#6-免费声明署名与非商业许可) / [README.en.md Section 6](README.en.md#6-free-software-notice-attributions--licenses) 与包内 `licenses/`。这里特别列出本分支直接使用或新增的组件：

| 组件 / Component | 作者与上游 / Author & Upstream | 许可证 / License | 用途 / Purpose |
|---|---|---|---|
| **RedOtter 启动器、安装/卸载与打包脚本（上游基线）** | **[TheAutomatic / dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** | [PolyForm Noncommercial 1.0.0](LICENSE)（见 [NOTICE](NOTICE)） | 本分支合并修改的基础项目；原始署名、仓库链接与 `Required Notice:` 完整保留 |
| **OptiScaler（官方 v10 nightly，pin `20261227` / `7e008081`）** | **[optiscaler / OptiScaler](https://github.com/optiscaler/OptiScaler)** | GPL-3.0 | 唯一的超分/帧生成桥接运行时；加载 OpenSR 等 ASI 插件，包内二进制未修改 |
| **XeFGUnlock.asi** | 移植自 **[optiscaler / OptiScaler](https://github.com/optiscaler/OptiScaler)** commit [`bb1619ec`](https://github.com/optiscaler/OptiScaler/commit/bb1619ec)（`XeFGUnlock.h` + `XeFGPacing.h`），本分支独立 ASI 实现；源码见 `tools/linux/xefg-unlock/` | GPL-3.0（源码随库提供） | 解除 A 卡 XeFG 被限制为 2X 的上限，提供 2X–6X 多倍帧生成与 >2X 帧节流 |
| **OpenSR 0.1.5m2（`asi-plugin`（v0.1.5m2） + 插件/身份检测修改，`opensr-amd.asi` + `opensr-amd/`）** | **[TheAutomatic / OpenSR](https://github.com/TheAutomatic/OpenSR)**（上游 0.1.5m2 官方 Vulkan/vkd3d-proton executor；本分支保留 K/L/M 模型提供者修改，注册表回退/GCC 16 ABI/GetProc 去重已并入上游；修改后的源码随本仓库 `opensr-linux/` 提供；同时保留 THEAUTOMATIC-PERMISSION/许可证） | 见包内 `licenses/OpenSR_LICENSE.txt`、`licenses/OpenSR_NOTICE.txt`、`licenses/OpenSR_THIRD_PARTY.md`、`licenses/OpenSR_MIT-PERMISSION.md`、`licenses/OpenSR_THEAUTOMATIC_PERMISSION.md` | 在 AMD 显卡上运行 DLSS 超级分辨率（RDNA4；实验性 RDNA3/RDNA3.5），随包分发；运行时需用户自备 `nvngx_dlss.dll` |
| **OtterRR 2.1.0（`OtterRR.asi` + `OtterRR/`）** | **[TheAutomatic / OtterRR](https://github.com/TheAutomatic/OtterRR)**；上游 **[OpenNeuralRendering / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)**（MIT） | PolyForm Noncommercial 1.0.0（TheAutomatic 构建）；上游 MIT | DLSS 光线重建（Ray Reconstruction）插件；`nvngx_dlssd.dll` 由用户自备，不随包分发 |
| **DLSSNR-AMD 0.1.1sp10（`dlssnr-amd.asi`）** | **[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)**（本分支已同步 v0.1.1sp10；Linux RDNA3/RDNA3.5 支持已并入上游，本分支保留 AmdSpoofing 与默认 OSD=off 补丁）；上游 **[mochizuki0323 / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**（MIT） | PolyForm Noncommercial 1.0.0（TheAutomatic 构建）；上游 MIT | AMD RDNA3/RDNA4 上的 DLSS 神经渲染（NR）插件；`nvngx_dlssnr.dll` 与模型由用户自备 |
| **OptiPatcher** | **[optiscaler / OptiPatcher](https://github.com/optiscaler/OptiPatcher)** | GPL-3.0（独立聚合、未修改分发） | 解锁游戏内原生 DLSS 选项 |
| **CameraFilters** | **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)**、**[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** | 见包内 `licenses/CameraFilters_LICENSE.txt` 与第三方声明 | 游戏内相机与后期滤镜 ASI 插件 |
| **AmdSpoofing.asi（Linux 普适化重写版）** | 原版 Windows 插件作者 **[Overclockers](https://github.com/Overclockers)**（[Overclockers/OptiScaler-Releases — amd_spoofing_enhance_0.0.2](https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.2)，原版二进制不随包分发）；本分支独立重写（源码见 `tools/linux/amdspoof/`，说明见 `optiscaler/asi/AmdSpoofing_SOURCE.txt`） | MIT（`AmdSpoofing_LICENSE.txt`）；原版插件创意/实现归功于 Overclockers | 将任意 AMD 显卡（`VEN_1002`/任意 `DEV_xxxx`）与 AMD/Radeon/ATI 名称伪装为 NVIDIA（默认 `NVIDIA GeForce RTX 4090` `10DE:2684` / 驱动 `32.0.15.9155`，可用 `OptiScaler.ini [Spoofing]` 或 `AmdSpoofing.ini` 覆盖），让只认 N 卡的游戏提供 DLSS 选项 |
| **RTX Remix Minecraft AMD Patch** | **[TheAutomatic / rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)**；上游 **[NVIDIAGameWorks / rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft)**（Apache-2.0 / MIT） | PolyForm Noncommercial 1.0.0 / Apache-2.0 / MIT | 实验性 RTX Remix MC 路线 |
| **RedRT / RenoDX** | **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)**、**[clshortfuse / renodx](https://github.com/clshortfuse/renodx)**（MIT） | 见包内各自许可文本 | 上游 Windows 启动器已有的可选组件 |
| **ReShade / DXVK / Vulkan Loader** | **[crosire / reshade](https://github.com/crosire/reshade)**（BSD-3-Clause）、**[doitsujin / dxvk](https://github.com/doitsujin/dxvk)**（zlib）、**[KhronosGroup / Vulkan-Loader](https://github.com/KhronosGroup/Vulkan-Loader)**（Apache-2.0，Linux 含补丁说明） | 各自原许可（包内 `licenses/`） | ReShade Feeder 与 Vulkan 兼容路线运行库 |
| **DLSS5-Feeder / vort_Shaders / Dear ImGui / Inter Font** | **[jlrouzies-fr / DLSS5-Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)**、**[vortigern11 / vort_Shaders](https://github.com/vortigern11/vort_Shaders)**、**[ocornut / imgui](https://github.com/ocornut/imgui)**、**[rsms / inter](https://github.com/rsms/inter)** | MIT / MIT / MIT / OFL-1.1 | 上游已包含的着色器、NR Control 界面与字体 |
| **AMD FidelityFX SDK / FSR、Intel XeSS、DirectX Agility SDK** | **[GPUOpen-Effects / FidelityFX-FSR](https://github.com/GPUOpen-Effects/FidelityFX-FSR)**、**[intel / xess](https://github.com/intel/xess)**、Microsoft DirectX | 各自原许可（包内 `licenses/`） | 超分/帧生成底层运行库（随上游组件分发） |
| **DLSS Enabler（可选，用户自备）** | **[DLSS Enabler (NexusMods mod 757)](https://www.nexusmods.com/site/mods/757)**，作者 Artur Graniszewski | 见其自身许可（**不随包分发**） | 可选的 `dlss-enabler-headless.dll` 导入路径，游戏内用于 `Artur's DLSSG` / `Combo` 多倍帧生成 |
| **NVIDIA DLSS / DLSS-RR / DLSS-NR 二进制与模型** | NVIDIA Corporation | NVIDIA 许可（**不随包分发**） | 由用户从自身合法持有的文件提供（`nvngx_dlssd.dll`、`nvngx_dlssnr.dll`、`nvngx_dlss.dll` 及提取的模型）；不得再分发 |

> 本仓库与发布包**不包含**任何 HelixSR 二进制/构建网络、NVIDIA 专有 DLL（`nvngx_dlssd.dll`、`nvngx_dlssnr.dll`、`nvngx_dlss.dll` 等）或 `CC_*.bin` 模型权重，也不包含 DLSS Enabler DLL；这些都必须由用户在本机自行获取/构建。OpenSR 运行时同样需要用户自备 `nvngx_dlss.dll`（310.5.3+ 以支持 Preset K/L/M）。

## 致谢 / Acknowledgements

- 首先感谢 **[TheAutomatic](https://github.com/TheAutomatic)** 及 **[dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** 的所有贡献者：本项目的启动器、Linux 打包与安装框架都来自他们的作品。
- 感谢 **[optiscaler / OptiScaler](https://github.com/optiscaler/OptiScaler)**（含 XeFG 解锁补丁的 `bb1619ec` 提交）、**[TheAutomatic / OpenSR](https://github.com/TheAutomatic/OpenSR)**、**[TheAutomatic / OtterRR](https://github.com/TheAutomatic/OtterRR)**、**[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)**、**mochizuki0323 / DLSSNR-AMD**、**[optiscaler / OptiPatcher](https://github.com/optiscaler/OptiPatcher)**、**[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)** 等所有上游作者与插件作者。
- 特别感谢 **DeepSeek Flash 1214**：本分支的代码修改、文档、打包、测试与发布均由 DeepSeek Flash 1214 全程完成；本人只是出于玩游戏的需要提出需求并做了实机测试。
- 感谢所有测试、反馈与分享过相关信息的社区用户。
