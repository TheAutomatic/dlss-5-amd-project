/* RedOtter - Linux launcher UI (no framework, no external resources).
 * Talks to the local launcher server: every /api/ call carries the per-session token. */
'use strict';

const QS = new URLSearchParams(location.search);
const TOKEN = QS.get('t') || '';
const OPT = {
  lang: QS.get('lang'),            // zh | en (overrides the saved setting, for screenshots/tests)
  theme: QS.get('theme'),          // light | dark | system
  select: QS.get('select'),        // game id to select at start
  noevents: QS.get('noevents') === '1',  // no event stream / heartbeat (headless screenshots)
  dialog: QS.get('dialog'),        // settings | confirm | browse  (open at start, for screenshots)
};

/* ------------------------------------------------------------------------------------------ i18n */
const STR = {
  en: {
    search: 'Search games', library: 'Library', addGame: 'Add a game folder', rescan: 'Rescan library',
    language: 'Language', theme: 'Theme', settings: 'Settings',
    src_steam: 'Steam', src_heroic: 'Heroic', src_lutris: 'Lutris', src_wine: 'Wine / Bottles', src_manual: 'Manual',
    st_installed: 'Installed', st_not: 'Not installed', st_foreign: 'Other mod found', st_noexe: 'No Windows exe',
    st_missing: 'Folder missing',
    r_optiscaler: 'OptiScaler', r_rtxmc: 'RTX Remix for Minecraft (Java)', r_reshade: 'ReShade Feeder', r_vulkan: 'ReShade Feeder · Vulkan', r_dx9: 'ReShade Feeder · D3D9 depth',
    rs_optiscaler: 'OptiScaler', rs_rtxmc: 'RTX Remix MC', rs_reshade: 'ReShade D3D10–12', rs_vulkan: 'ReShade Vulkan/D3D9', rs_dx9: 'ReShade D3D9 depth',
    rd_optiscaler: 'Games with a DLSS, FSR or XeSS option. OptiScaler upscales, NR / OtterRR / CameraFilters run as plugins. Best quality.',
    rd_rtxmc: 'Experimental on Linux (Wine / Proton / Bottles + Windows PrismLauncher & Windows Java): deploys OptiScaler.dll + AMD-patched remixbridge.dll (backs up original for clean uninstall) and enables VulkanExtensionSpoofing = true. OtterRR recommended; Mochizuki NR off by default.',
    rtxmc_tag: 'Experimental · Wine / Proton',
    rd_reshade: 'D3D10 / 11 / 12 games without a usable upscaler. ReShade with VORT motion vectors.',
    rd_vulkan: 'Vulkan games, or D3D9 games (DXVK turns D3D9 into Vulkan under Proton).',
    rd_dx9: 'Same as Vulkan / D3D9, plus the depth direction that old D3D9 games need.',
    only64: 'x86_64 package only — OptiScaler is 64-bit. Use the 64-bit package for this route.',
    current: 'Installed',
    sec_route: 'Install route', sec_plugins: 'ASI plugins (OptiScaler)', sec_options: 'Options', sec_model: 'Model', sec_launch: 'Steam launch options',
    sec_output: 'Installer output',
    p_nr: 'Mochizuki NR {ver} (Neural Rendering)', p_nr_d: 'DLSS 5 Neural Rendering plugin (dlssnr-amd.asi). Requires nvngx_dlssnr.dll on first install.',
    p_openrr: 'OtterRR {ver} (Ray Reconstruction)',
    p_opensr: 'OpenSR {ver} (DLSS Super Resolution)',
    p_opensr_d: 'Experimental super resolution for D3D12 games under Proton. Requires a compatible AMD Vulkan driver and a user-supplied nvngx_dlss.dll if the game does not provide one.',
    opensr_tag: 'Experimental',
    opensr_cf_title: 'Install OpenSR (Experimental)?',
    opensr_cf_text: 'OpenSR is currently an experimental super-resolution plugin (D3D12 only). If you encounter visual artifacts or poor performance, try FSR 4.1.2 or another mature upscaler in OptiScaler. Continue installing OpenSR?',
    p_openrr_d: 'DLSS Ray Reconstruction on AMD RX 9000 (RDNA4) & experimental RX 7000 (RDNA3), Mesa RADV ≥ 26.3.',
    p_cf: 'CameraFilters {ver} (Post-Processing Filters)',
    p_cf_d: 'Post-processing filter plugin · Grading / Sharpen / HDR.',
    p_dlssd_yes: 'Native DLSSD detected', p_dlssd_no: 'No native DLSSD detected',
    p_spoof: 'Force global GPU spoofing (Dxgi=true, Vulkan=true)',
    p_spoof_d: 'Off by default (recommended): sets Dxgi=auto and Vulkan=true (idTech RT titles like TheGreatCircle / DOOMTheDarkAges auto-exempt to Vulkan=auto for CheckQuirks; VulkanExtensionSpoofing stays on).',
    p_optipatcher: 'OptiPatcher', p_optipatcher_d: 'Optional DLSS spoofing enhancement plugin (OptiPatcher.asi).',
    dlssd_ok: 'nvngx_dlssd.dll cached in this package', dlssd_ok_d: 'Copied into OtterRR/ automatically during install.',
    dlssd_game: 'Game folder already has nvngx_dlssd.dll', dlssd_game_d: 'Used automatically, or pick a 310.9.1.0 / 310.9.16.0 nvngx_dlssd.dll below to cache in this package.',
    dlssd_need: 'nvngx_dlssd.dll (310.9.1.0 / 310.9.16.0) not cached yet',
    dlssd_need_d: 'Optional now, required in game for OtterRR. Pick nvngx_dlssd.dll (310.9.1.0 or 310.9.16.0) or a zip containing it to cache in this package.',
    dlssd_ph: '/path/to/nvngx_dlssd.dll or .zip', other_dlssd: 'Use another DLL',
    o_model: 'Starting network',
    o_model_d: 'All four networks are installed and switchable in game (Ctrl+F11). This sets the one the game starts with.',
    m_CC_SMALL_FP8: 'Small Standard — CC_SMALL_FP8', m_CC_SMALL_FP8_OPTIMIZED: 'Small Optimized — CC_SMALL_FP8_OPTIMIZED (Recommended)',
    m_CC_SILVER_AARDWOLD: 'Silver Standard — CC_SILVER_AARDWOLD', m_CC_SILVER_AARDWOLD_OPTIMIZED: 'Silver Optimized — CC_SILVER_AARDWOLD_OPTIMIZED (Recommended)',
    sec_presets: 'Curated presets (dlssnr-amd.ini)',
    preset_row_t: 'Curated Presets (Al菲比)',
    preset_row_d: 'Browse {n} curated presets by game category (unified Optimized Ultra Performance tier; auto-fallback on RX 7000).',
    preset_need_ini: 'Install Mochizuki NR first to generate dlssnr-amd.ini before applying; you can still browse or export INI.',
    preset_lib_btn: 'Curated Presets ({n})…',
    preset_lib_btn_m: 'Curated Presets ({n} · {cat})…',
    preset_apply: 'Apply to game', preset_export: 'Export INI…', preset_export_zip: 'Export ZIP…',
    preset_dlg_t: 'Curated Presets',
    preset_universal: 'Universal Parameters',
    preset_universal_notice: 'Community-contributed presets are for quick-start reference only. Visual results vary across games and do not represent final image quality.',
    preset_tier: 'Performance tier',
    preset_choose_tier: 'Choose a performance tier',
    preset_choose_tier_first: 'Choose a performance tier first',
    preset_effect: 'Visual Effect',
    preset_choose_effect: 'Choose a visual effect',
    preset_lib_sub: '{n} curated preset entries by Al菲比. Switch categories freely at any time.',
    preset_author: 'Preset author: {author}',
    preset_missing_t: 'Missing model files',
    preset_missing_d: '{files} not found in dlssnr-amd/ (applying does not replace the network; install or extract the model first).',
    preset_keep_note: 'Your existing hotkeys and language settings are preserved, and the current dlssnr-amd.ini is backed up automatically (restart the game to take effect).',
    preset_ok_btn: 'Apply to game',
    preset_applied: 'Preset applied',
    preset_applied_d: 'Applied "{title}". Restart the game to take effect. Original backup: {backup}',
    preset_applied_cf: 'Applied "{title}" (+ CameraFilters.ini). Restart the game to take effect. Original backup: {backup}',
    preset_cf_badge: '+ CameraFilters',
    preset_cf_missing: 'This preset is tuned with CameraFilters. Enable CameraFilters on the main page and reinstall for full effect.',
    preset_exported: 'Exported dlssnr-amd.ini',
    preset_exported_zip: 'Exported preset bundle (.zip)',
    e_no_dlssnr_ini: 'dlssnr-amd.ini was not found in this game folder. Install Mochizuki NR first.',
    e_bad_preset: 'Unknown built-in preset.',
    o_style: 'Processing style', o_style_d: 'How the picture is prepared for NR and put back. The network itself is the same.',
    o_lum: 'LumeniteFX motion vectors', o_lum_d: 'ReShade routes. Downloaded once from its author’s GitHub (AGNYA licence); VORT otherwise.',
    o_lum_opti: 'Not used on the OptiScaler route — it uses the game’s own motion vectors.',
    on: 'On', off: 'Off',
    mdl_ok: 'Model cached in this package', mdl_ok_d: 'CC_SMALL_FP8 and CC_SILVER_AARDWOLD verified by SHA-256 — no DLL needed.',
    mdl_part: 'CC_SILVER_AARDWOLD cached, CC_SMALL_FP8 missing',
    mdl_part_d: 'Installs work; the CC_SMALL_FP8 networks fall back. Pick the 310.9.16 DLL once to add it (optional).',
    mdl_need: 'Model needed — first install only',
    mdl_need_d: 'Pick NVIDIA’s nvngx_dlssnr.dll (310.9.16 recommended, or 310.8.0) or a zip with it. The model is extracted and kept in this package.',
    mdl_bad: 'The cached model is damaged', mdl_bad_d: 'Pick nvngx_dlssnr.dll again to re-extract it.',
    dll_ph: '/path/to/nvngx_dlssnr.dll or .zip', browse: 'Browse…', other_dll: 'Use another DLL', hide: 'Hide',
    install: 'Install', reinstall: 'Reinstall', uninstall: 'Uninstall', packLogs: 'Pack logs', openFolder: 'Open folder',
    change: 'Change…', reset: 'Use detected', remove_entry: 'Remove from list', copy: 'Copy', copied: 'Copied to clipboard',
    launch_hint: 'Steam › game › Properties › General › Launch options — paste the whole line.',
    launch_main: 'Launch options', launch_alt: 'For CC_SILVER_AARDWOLD_OPTIMIZED with int4 layers', launch_guess: 'Inferred from the installed files',
    out_idle: 'Nothing yet. The installer’s output appears here.', clear: 'Clear',
    j_install: 'Installing', j_remove: 'Uninstalling', j_logs: 'Packing logs', j_done: 'Finished', j_failed: 'Failed',
    sum_install: 'Will install <b>{route}</b> into this folder', sum_re: 'Installed: <b>{route}</b> — reinstall replaces it',
    sum_need_model: 'Choose the model file first', sum_need_plugin: 'Enable Mochizuki NR, OtterRR, OpenSR, or CameraFilters first', sum_busy: 'Working…',
    w_bits: '{exe} is {b}-bit, but this is the {pb}-bit package. Its DLLs will not load — use the RedOtter Linux {other} package.',
    w_bits_t: 'Bitness mismatch', w_foreign_t: 'Another mod', w_foreign: '{file} is in the game folder but was not installed by RedOtter. Installing replaces it.',
    w_ac_t: 'Anti-cheat detected', w_ac: 'Found {names}. Injecting proxy DLLs into anti-cheat protected online games may prevent launch or risk an account ban.',
    w_noexe_t: 'No game exe', w_noexe: 'No Windows .exe was found here. Use “Change…” to pick the folder that holds the game’s exe (for Unreal games: <project>/Binaries/Win64).',
    w_missing: 'This folder does not exist any more.', w_nopkg_t: 'Package not found', w_nopkg: 'install.sh was not found next to the launcher. Run OptiScalerNR-Launcher.sh from the extracted package.',
    ok_install: 'Installed {route}', ok_remove: 'Uninstalled', ok_logs: 'Logs packed', failed_t: 'Failed',
    ok_install_d: 'Add the Steam launch options below, then start the game.', ok_remove_d: 'Every file recorded in dlssnr-amd-install.txt was removed.',
    open_logs: 'Show file',
    cf_title: 'Uninstall from {name}?', cf_text: 'Every file listed in dlssnr-amd-install.txt is deleted, including INI files and logs. Backed-up original files (such as remixbridge.dll) are restored automatically.',
    cancel: 'Cancel', close: 'Close',
    set_appearance: 'Appearance', set_lang: 'Language', set_theme: 'Theme', light: 'Light', dark: 'Dark', system: 'System',
    set_author: 'Author: TheAutomatic', set_prev: 'Previously OptiScalerNR', set_license: 'Free · Noncommercial (PolyForm 1.0.0)',
    set_pkg: 'Package', set_ver: 'Version', set_arch: 'Architecture', set_up: 'DLSSNR-AMD', set_openrr: 'OtterRR', set_cf: 'CameraFilters', set_rtx_mc: 'RTX Remix MC', set_path: 'Folder', set_model: 'Model cache',
    set_int: 'Integration', set_desktop: 'App menu entry', set_desktop_d: 'Adds “RedOtter” to your application menu (~/.local/share/applications).',
    add: 'Add', remove: 'Remove', set_quit: 'Quit launcher', set_quit_d: 'Stops the local server. Closing this window does the same after a moment.',
    quit: 'Quit', open: 'Open',
    mc_ok: 'cached', mc_missing: 'missing', mc_bad: 'damaged',
    fb_dir: 'Choose the game folder', fb_model: 'Choose nvngx_dlssnr.dll or a zip', fb_dlssd: 'Choose nvngx_dlssd.dll (310.9.1.0 / 310.9.16.0) or a zip', fb_selDir: 'Use this folder', fb_select: 'Select',
    fb_up: 'Up', fb_go: 'Go', fb_hidden: 'Show hidden', fb_empty: 'This folder is empty.', fb_noitems: 'No .dll or .zip files here.',
    pl_home: 'Home', pl_downloads: 'Downloads', pl_desktop: 'Desktop', pl_documents: 'Documents', pl_steam: 'Steam library', pl_drive: 'Drive',
    lib_empty: 'No games found', lib_empty_d: 'Steam, Heroic and Lutris libraries are scanned automatically. You can add any game folder by hand.',
    no_match: 'No games match “{q}”.', select_game: 'Select a game', select_game_d: 'Pick a game on the left to install RedOtter into it.',
    ready: 'Ready', games_n: '{n} games', inst_n: '{n} installed', scanning: 'Scanning libraries…',
    notice: 'This tool is free. If you paid for it, request a refund and report the seller.',
    stopped: 'The launcher has stopped', stopped_d: 'You can close this window.', lost: 'Connection to the launcher lost — retrying…',
    e_model_required: 'Choose nvngx_dlssnr.dll (or its zip) first — the package has no model yet.',
    e_plugin_required: 'Enable at least one plugin (Mochizuki NR, OtterRR, OpenSR, or CameraFilters).',
    e_opensr_unavailable: 'OpenSR is only available on the x86_64 OptiScaler route (D3D12 under Proton).',
    e_openrr_unavailable: 'OtterRR is only available on the x86_64 OptiScaler route.',
    e_camerafilters_unavailable: 'CameraFilters is only available on the x86_64 OptiScaler route.',
    e_optipatcher_unavailable: 'OptiPatcher is only available on the x86_64 OptiScaler route.',
    e_rtx_mc_unavailable: 'RTX Remix Minecraft patch is only available on the x86_64 package.',
    e_dlssd_invalid: 'That is not an nvngx_dlssd.dll or .zip file.',
    e_route_unavailable: 'This route is only in the x86_64 package.', e_busy: 'Another operation is still running.',
    e_dll_invalid: 'That is not an nvngx_dlssnr.dll or .zip file.', e_folder_missing: 'The game folder does not exist.',
    bits: '{b}-bit', exe: 'exe', manualAdded: 'Game added', desktopAdded: 'Menu entry added', desktopRemoved: 'Menu entry removed',
    override_on: 'custom folder',
    upd_pill_tip: 'Update v{ver} · Click to view',
    upd_sec: 'Updates & Online Data',
    upd_ver_lbl: 'Launcher',
    upd_st_ok: 'Up to date', upd_st_avail: 'v{ver}',
    upd_st_checking: 'Checking…', upd_st_offline: 'Offline', upd_st_err: 'Check failed',
    upd_checked: 'Last checked: {time}', upd_never: 'Not checked yet',
    upd_just_now: 'just now', upd_mins_ago: '{n}m ago', upd_hours_ago: '{n}h ago', upd_days_ago: '{n}d ago',
    upd_check: 'Check', upd_recheck: 'Check for updates', upd_now: 'Update now', upd_download: 'Download',
    upd_restarting: 'Updated! Restarting launcher…',
    upd_auto: 'Check for updates on startup', upd_pre: 'Include pre-releases',
    upd_hot_head: 'Components & online data', upd_all: 'Update all',
    upd_dnr_title: 'mochizuki',
    upd_orr_title: 'OtterRR',
    upd_cf_title: 'CameraFilters',
    upd_opensr_title: 'OpenSR',
    upd_rtx_mc_title: 'RTX Remix Minecraft',
    upd_comp_bundled: 'Bundled {ver}', upd_comp_override: 'Hot-updated {ver}',
    upd_comp_avail: '{cur} → {remote}',
    upd_op_title: 'OptiPatcher',
    upd_op_only64: 'x86_64 only',
    upd_op_bundled: 'Bundled · {sha}', upd_op_override: 'Hot-updated ({date}) · {sha}',
    upd_op_avail: 'Update · {ver}',
    upd_pr_title: 'Curated Presets (Al菲比)',
    upd_pr_meta: '{n} presets · rev {rev}', upd_pr_override: 'Hot-updated · {n} presets · rev {rev}',
    upd_pr_avail: 'Update · rev {rev}',
    upd_btn: 'Update', upd_btn_idle: 'Check', upd_updating: 'Updating…', upd_reset: 'Reset', upd_cancelled: 'Update download cancelled.',
    upd_inline_upd: 'Update', upd_inline_preset: 'New', upd_inline_tip: 'Update available · Open Settings',
    upd_alerts_lbl: 'Update alerts', upd_alerts_all: 'All on', upd_alerts_part: '{n}/{total} on', upd_alerts_off: 'Off',
    upd_al_launcher: 'Launcher', upd_al_data: 'Presets & online data', upd_al_dlssnr: 'mochizuki', upd_al_openrr: 'OtterRR', upd_al_cf: 'CameraFilters',
    upd_alerts_hint: 'Launcher alerts appear in the top bar; component hints appear inline beside each item.',
    upd_net_lbl: 'Proxy & mirror (optional)',
    upd_net_system: 'System', upd_net_direct: 'Direct', upd_net_mirror: 'Mirror',
    upd_proxy_lbl: 'Proxy protocol', upd_proxy_system: 'System', upd_proxy_direct: 'Direct',
    upd_proxy_save: 'Save', upd_proxy_saved: 'Proxy settings saved',
    upd_mirror_lbl: 'GitHub mirror (optional)',
    upd_mirror_ph: 'https://mirror.example.com/ (blank = direct)',
    upd_mirror_save: 'Save', upd_mirror_clear: 'Clear',
    upd_net_hint: 'Update manifests come from the source. The mirror is used only for files with SHA-256 hashes from the manifest.',
    upd_mirror_saved: 'GitHub mirror updated',
    upd_src_lbl: 'Update sources (advanced)',
    upd_src_def: 'Default', upd_src_cust: 'Custom ({n})',
    upd_src_manifest_lbl: 'Custom manifest.json URL (blank for official)',
    upd_src_manifest_ph: 'https://.../manifest.json',
    upd_src_dnr_lbl: 'mochizuki source (prefers slim, falls back to full)',
    upd_src_cf_lbl: 'CameraFilters source',
    upd_src_opt_def: 'Default (Manifest / RedOtter)',
    upd_src_opt_cf_def: 'Default (D-PhoebeFOX)',
    upd_src_opt_gitlab: 'Upstream GitLab (mochizuki0323)',
    upd_src_opt_up: 'Upstream D-PhoebeFOX',
    upd_src_opt_cust: 'Custom repo URL',
    upd_src_save: 'Save & check', upd_src_reset: 'Reset default',
    upd_src_hint: 'Override mochizuki / CameraFilters with a GitHub or GitLab repo, or provide a community manifest.json (disables in-app launcher self-update).',
    upd_src_manifest_invalid: 'The saved manifest URL is invalid. Using the default manifest until you correct or clear it.',
    upd_src_saved: 'Update sources updated',
    upd_src_reset_ok: 'Restored default update sources',
    upd_src_err: 'Source error',
    upd_src_empty_custom: 'Enter a valid GitHub or GitLab repository https:// URL.',
    upd_src_confirm: 'Only use third-party repositories or manifests you trust. Component updates can install executable plugins and run shell scripts as your user. A custom manifest disables launcher self-updates, not component updates.\n\nSave and check for updates now?',
    upd_toast_n: 'Updated {n} item(s)', upd_toast_none: 'All components & data are up to date',
    upd_toast_reset: 'Restored bundled copy',
    upd_toast_avail: 'New version available: v{ver}', upd_toast_ok: 'Launcher is up to date',
    e_bad_mirror: 'Mirror must be a valid public https:// URL.',
    e_bad_proxy: 'Enter a valid proxy host and port (1–65535).',
    e_readonly_dir: 'Package folder is read-only; please download the release manually.',
  },
  zh: {
    search: '搜索游戏', library: '游戏库', addGame: '添加游戏文件夹', rescan: '重新扫描游戏库',
    language: '语言', theme: '主题', settings: '设置',
    src_steam: 'Steam', src_heroic: 'Heroic', src_lutris: 'Lutris', src_wine: 'Wine / Bottles', src_manual: '手动',
    st_installed: '已安装', st_not: '未安装', st_foreign: '检测到其他模组', st_noexe: '未找到 Windows exe', st_missing: '文件夹不存在',
    r_optiscaler: 'OptiScaler', r_rtxmc: 'RTX Remix for Minecraft（Java 版）', r_reshade: 'ReShade Feeder', r_vulkan: 'ReShade Feeder · Vulkan', r_dx9: 'ReShade Feeder · D3D9 深度',
    rs_optiscaler: 'OptiScaler', rs_rtxmc: 'RTX Remix MC', rs_reshade: 'ReShade D3D10–12', rs_vulkan: 'ReShade Vulkan/D3D9', rs_dx9: 'ReShade D3D9 深度',
    rd_optiscaler: '适用于有 DLSS、FSR 或 XeSS 选项的游戏。OptiScaler 负责超分，NR / OtterRR / CameraFilters 作为其插件运行，画质最佳。',
    rd_rtxmc: 'Linux 实验性支持（需在 Wine / Proton / Bottles 中运行 Windows 版 PrismLauncher 与 Windows Java）：自动向 remix-sdk/ 原名部署 OptiScaler.dll 与 AMD 兼容版 remixbridge.dll（自动备份原版，卸载无损还原），并启用 VulkanExtensionSpoofing = true。推荐开启 OtterRR；Mochizuki 默认关闭。',
    rtxmc_tag: '实验性 · Wine / Proton',
    rd_reshade: '适用于没有可用超分选项的 D3D10 / 11 / 12 游戏。ReShade + VORT 运动矢量。',
    rd_vulkan: '适用于 Vulkan 游戏，或 D3D9 游戏（Proton 下 DXVK 会把 D3D9 转为 Vulkan）。',
    rd_dx9: '与 Vulkan / D3D9 相同，并加入老 D3D9 游戏所需的深度方向设置。',
    only64: '仅 x86_64 包提供 —— OptiScaler 只有 64 位。此路线请使用 64 位包。',
    current: '已安装',
    sec_route: '安装路线', sec_plugins: 'ASI 插件选择（画质 & 滤镜 & 光线重建）', sec_options: '选项', sec_model: '模型', sec_launch: 'Steam 启动选项', sec_output: '安装程序输出',
    p_nr: 'Mochizuki NR {ver}（神经渲染）', p_nr_d: 'DLSS 5 神经渲染插件（dlssnr-amd.asi），首次安装需要 nvngx_dlssnr.dll。',
    p_openrr: 'OtterRR {ver}（光线重建）',
    p_opensr: 'OpenSR {ver}（DLSS 超分辨率）',
    p_opensr_d: '面向 Proton 下 D3D12 游戏的实验性超分辨率。需要兼容的 AMD Vulkan 驱动；如果游戏未自带合适的 nvngx_dlss.dll，请自行提供。',
    opensr_tag: '实验性',
    opensr_cf_title: '确认安装 OpenSR（实验性）？',
    opensr_cf_text: 'OpenSR 当前为实验性超分辨率插件（仅限 D3D12）。如遇到画面伪影或性能不佳，建议在 OptiScaler 中切换至 FSR 4.1.2 等成熟超分方案。是否继续安装 OpenSR？',
    p_openrr_d: '适用于 RX 9000（RDNA4）及实验性 RX 7000（RDNA3），需 Mesa RADV ≥ 26.3（仅限光线重建游戏）。',
    p_cf: 'CameraFilters {ver}（相机滤镜）',
    p_cf_d: '画质滤镜插件 · 调色 / 锐化 / HDR 等。',
    p_dlssd_yes: '已检测到原生 DLSSD', p_dlssd_no: '未检测到原生 DLSSD',
    p_spoof: '强制全局显卡伪装（Dxgi=true、Vulkan=true）',
    p_spoof_d: '默认关闭（推荐）：Dxgi=auto，Vulkan 默认 true（《夺宝奇兵》《DOOM：黑暗时代》等 idTech 游戏自动豁免为 Vulkan=auto 交由 CheckQuirks 处理，Vulkan 扩展伪装保持开启）。',
    p_optipatcher: 'OptiPatcher', p_optipatcher_d: '可选的 DLSS 伪装增强插件（OptiPatcher.asi）。',
    dlssd_ok: 'nvngx_dlssd.dll 已缓存在此包中', dlssd_ok_d: '安装 OtterRR 时会自动复制到游戏 OtterRR/ 目录。',
    dlssd_game: '游戏目录中已有 nvngx_dlssd.dll', dlssd_game_d: '安装时会自动复制，也可在下方选择 310.9.1.0 或 310.9.16.0 版缓存到此包中。',
    dlssd_need: '尚未缓存 nvngx_dlssd.dll（310.9.1.0 / 310.9.16.0）',
    dlssd_need_d: '现在可选，但游戏内启用 OtterRR 需要它。选择 nvngx_dlssd.dll（310.9.1.0 或 310.9.16.0）或包含它的 zip 即可缓存到此包。',
    dlssd_ph: '/路径/nvngx_dlssd.dll 或 .zip', other_dlssd: '使用其他 DLL',
    o_model: '启动网络', o_model_d: '四个网络都会安装，游戏中可随时切换（Ctrl+F11）。此处仅设置游戏启动时使用的网络。',
    m_CC_SMALL_FP8: 'Small 原版 — CC_SMALL_FP8', m_CC_SMALL_FP8_OPTIMIZED: 'Small 优化版 — CC_SMALL_FP8_OPTIMIZED（推荐）',
    m_CC_SILVER_AARDWOLD: 'Silver 原版 — CC_SILVER_AARDWOLD', m_CC_SILVER_AARDWOLD_OPTIMIZED: 'Silver 优化版 — CC_SILVER_AARDWOLD_OPTIMIZED（推荐）',
    sec_presets: '推荐画面预设（dlssnr-amd.ini）',
    preset_row_t: '推荐预设（Al菲比）',
    preset_row_d: '按游戏分类浏览并一键应用 {n} 套精选预设（统一优化版超级性能档，RX 7000 自动安全回退）。',
    preset_need_ini: '尚未生成 dlssnr-amd.ini，请先安装 Mochizuki NR 后再应用；现在也可打开浏览或导出 INI。',
    preset_lib_btn: '推荐预设 ({n})…',
    preset_lib_btn_m: '推荐预设 ({n} · 含{cat}特调)…',
    preset_apply: '应用到当前游戏', preset_export: '导出为 INI…', preset_export_zip: '导出预设包 (.zip)…',
    preset_dlg_t: '推荐预设',
    preset_universal: '通用参数',
    preset_universal_notice: '预设参数为热心社区作者提供，仅作快速上手参考，因各游戏画面差异较大，不代表画质水准',
    preset_tier: '性能档位',
    preset_choose_tier: '请选择性能档位',
    preset_choose_tier_first: '请先选择性能档位',
    preset_effect: '画面效果',
    preset_choose_effect: '请选择画面效果',
    preset_lib_sub: '收录 {n} 个 Al菲比 调校预设条目；可随时按顶部分类自由切换。',
    preset_author: '预设作者：{author}',
    preset_missing_t: '缺少模型文件',
    preset_missing_d: '游戏 dlssnr-amd/ 中未找到 {files}（应用预设不会自动替换网络；请先安装或提取对应模型）。',
    preset_keep_note: '应用后将保留你原有的快捷键与语言设置，并自动备份当前 dlssnr-amd.ini（重启游戏后生效）。',
    preset_ok_btn: '应用到当前游戏',
    preset_applied: '已应用推荐预设',
    preset_applied_d: '已应用「{title}」，重启游戏后生效。原文件备份：{backup}',
    preset_applied_cf: '已应用「{title}」（含 CameraFilters.ini），重启游戏后生效。原文件备份：{backup}',
    preset_cf_badge: '+ 滤镜',
    preset_cf_missing: '此预设配合 CameraFilters 滤镜插件调校；应用后会同步写入 CameraFilters.ini，请在主界面勾选 CameraFilters 并重新安装后生效。',
    preset_exported: '已导出 dlssnr-amd.ini',
    preset_exported_zip: '已导出预设包 (.zip)',
    e_no_dlssnr_ini: '当前游戏文件夹中没有 dlssnr-amd.ini，请先安装 Mochizuki NR。',
    e_bad_preset: '未知的内置预设。',
    o_style: '处理风格', o_style_d: 'NR 前后的画面处理方式，NR 网络本身相同。',
    o_lum: 'LumeniteFX 运动矢量', o_lum_d: '仅 ReShade 路线。首次会从作者 GitHub 下载（AGNYA 许可）；关闭时使用 VORT。',
    o_lum_opti: 'OptiScaler 路线不使用 —— 它直接使用游戏自身的运动矢量。',
    on: '开', off: '关',
    mdl_ok: '模型已缓存在此包中', mdl_ok_d: 'CC_SMALL_FP8 与 CC_SILVER_AARDWOLD 已通过 SHA-256 校验，无需 DLL。',
    mdl_part: '已缓存 CC_SILVER_AARDWOLD，缺少 CC_SMALL_FP8', mdl_part_d: '可以正常安装，CC_SMALL_FP8 系列会回退。选择一次 310.9.16 的 DLL 即可补齐（可选）。',
    mdl_need: '需要模型 —— 仅首次安装', mdl_need_d: '请选择 NVIDIA 的 nvngx_dlssnr.dll（推荐 310.9.16，或 310.8.0）或包含它的 zip。模型会被提取并保存在此包中。',
    mdl_bad: '缓存的模型已损坏', mdl_bad_d: '请重新选择 nvngx_dlssnr.dll 以重新提取。',
    dll_ph: '/路径/nvngx_dlssnr.dll 或 .zip', browse: '浏览…', other_dll: '使用其他 DLL', hide: '收起',
    install: '安装', reinstall: '重新安装', uninstall: '卸载', packLogs: '打包日志', openFolder: '打开文件夹',
    change: '更改…', reset: '使用自动检测', remove_entry: '从列表移除', copy: '复制', copied: '已复制到剪贴板',
    launch_hint: 'Steam › 游戏 › 属性 › 通用 › 启动选项 —— 粘贴整行。',
    launch_main: '启动选项', launch_alt: '使用 CC_SILVER_AARDWOLD_OPTIMIZED 的 int4 层时', launch_guess: '根据已安装文件推断',
    out_idle: '暂无输出。安装程序的输出会显示在这里。', clear: '清空',
    j_install: '正在安装', j_remove: '正在卸载', j_logs: '正在打包日志', j_done: '已完成', j_failed: '失败',
    sum_install: '将把 <b>{route}</b> 安装到此文件夹', sum_re: '已安装：<b>{route}</b> —— 重新安装将替换它',
    sum_need_model: '请先选择模型文件', sum_need_plugin: '请至少启用 Mochizuki NR、OtterRR、OpenSR 或 CameraFilters', sum_busy: '处理中…',
    w_bits: '{exe} 是 {b} 位程序，而这是 {pb} 位包，其 DLL 无法加载 —— 请使用 RedOtter Linux {other} 包。',
    w_bits_t: '位数不匹配', w_foreign_t: '其他模组', w_foreign: '游戏文件夹中有 {file}，但并非 RedOtter 安装。安装会替换它。',
    w_ac_t: '检测到反作弊组件', w_ac: '检测到 {names}。向受反作弊保护的联机游戏注入代理 DLL / 插件可能导致无法启动或存在封号风险，请谨慎使用。',
    w_noexe_t: '未找到游戏 exe', w_noexe: '此处没有找到 Windows .exe。请用“更改…”选择游戏 exe 所在的文件夹（虚幻引擎游戏：<项目>/Binaries/Win64）。',
    w_missing: '此文件夹已不存在。', w_nopkg_t: '未找到安装包', w_nopkg: '启动器旁没有找到 install.sh。请从解压后的包中运行 OptiScalerNR-Launcher.sh。',
    ok_install: '已安装 {route}', ok_remove: '已卸载', ok_logs: '日志已打包', failed_t: '失败',
    ok_install_d: '将下方的 Steam 启动选项填入后即可启动游戏。', ok_remove_d: 'dlssnr-amd-install.txt 中记录的所有文件均已删除。',
    open_logs: '显示文件',
    cf_title: '从 {name} 卸载？', cf_text: '将删除 dlssnr-amd-install.txt 中列出的所有文件（包括配置文件和日志）；安装时自动备份的原版文件（如 remixbridge.dll）会自动无损还原。',
    cancel: '取消', close: '关闭',
    set_appearance: '外观', set_lang: '语言', set_theme: '主题', light: '浅色', dark: '深色', system: '跟随系统',
    set_author: '作者：TheAutomatic', set_prev: '原 OptiScalerNR', set_license: '免费开源 · 仅限非商业使用 (PolyForm 1.0.0)',
    set_pkg: '安装包', set_ver: '版本', set_arch: '架构', set_up: 'DLSSNR-AMD', set_openrr: 'OtterRR', set_cf: 'CameraFilters', set_rtx_mc: 'RTX Remix MC', set_path: '位置', set_model: '模型缓存',
    set_int: '系统集成', set_desktop: '应用菜单项', set_desktop_d: '将“RedOtter”添加到应用菜单（~/.local/share/applications）。',
    add: '添加', remove: '移除', set_quit: '退出启动器', set_quit_d: '停止本地服务。关闭此窗口片刻后也会自动退出。',
    quit: '退出', open: '打开',
    mc_ok: '已缓存', mc_missing: '缺失', mc_bad: '已损坏',
    fb_dir: '选择游戏文件夹', fb_model: '选择 nvngx_dlssnr.dll 或 zip', fb_dlssd: '选择 nvngx_dlssd.dll（310.9.1.0 / 310.9.16.0）或 zip', fb_selDir: '使用此文件夹', fb_select: '选择',
    fb_up: '上一级', fb_go: '前往', fb_hidden: '显示隐藏文件', fb_empty: '此文件夹为空。', fb_noitems: '这里没有 .dll 或 .zip 文件。',
    pl_home: '主目录', pl_downloads: '下载', pl_desktop: '桌面', pl_documents: '文档', pl_steam: 'Steam 库', pl_drive: '磁盘',
    lib_empty: '没有找到游戏', lib_empty_d: '会自动扫描 Steam、Heroic 和 Lutris 游戏库，也可以手动添加任意游戏文件夹。',
    no_match: '没有与“{q}”匹配的游戏。', select_game: '选择一个游戏', select_game_d: '在左侧选择游戏，即可为其安装 RedOtter。',
    ready: '就绪', games_n: '{n} 个游戏', inst_n: '{n} 个已安装', scanning: '正在扫描游戏库…',
    notice: '本工具完全免费，如果你是付费购买的，请立即退款并举报',
    stopped: '启动器已停止', stopped_d: '现在可以关闭此窗口。', lost: '与启动器的连接已断开，正在重试…',
    e_model_required: '请先选择 nvngx_dlssnr.dll（或其 zip）—— 安装包中还没有模型。',
    e_plugin_required: '请至少启用 Mochizuki NR、OtterRR、OpenSR 或 CameraFilters 其中一个插件。',
    e_opensr_unavailable: 'OpenSR 仅在 x86_64 安装包的 OptiScaler 路线（Proton 下的 D3D12 游戏）中提供。',
    e_openrr_unavailable: 'OtterRR 仅在 x86_64 包的 OptiScaler 路线中提供。',
    e_camerafilters_unavailable: 'CameraFilters 仅在 x86_64 包的 OptiScaler 路线中提供。',
    e_optipatcher_unavailable: 'OptiPatcher 仅在 x86_64 包的 OptiScaler 路线中提供。',
    e_rtx_mc_unavailable: 'RTX Remix Minecraft 补丁仅在 x86_64 包中提供。',
    e_dlssd_invalid: '这不是 nvngx_dlssd.dll 或 .zip 文件。',
    e_route_unavailable: '此路线仅在 x86_64 包中提供。', e_busy: '另一个操作仍在进行中。',
    e_dll_invalid: '这不是 nvngx_dlssnr.dll 或 .zip 文件。', e_folder_missing: '游戏文件夹不存在。',
    bits: '{b} 位', exe: 'exe', manualAdded: '已添加游戏', desktopAdded: '已添加菜单项', desktopRemoved: '已移除菜单项',
    override_on: '自定义文件夹',
    upd_pill_tip: '发现新版 v{ver} · 点击查看更新',
    upd_sec: '更新与在线资料',
    upd_ver_lbl: '启动器',
    upd_st_ok: '已是最新', upd_st_avail: 'v{ver}',
    upd_st_checking: '检查中…', upd_st_offline: '网络不可达', upd_st_err: '检查失败',
    upd_checked: '上次检查：{time}', upd_never: '尚未检查更新',
    upd_just_now: '刚刚', upd_mins_ago: '{n} 分钟前', upd_hours_ago: '{n} 小时前', upd_days_ago: '{n} 天前',
    upd_check: '检查更新', upd_recheck: '重新检查', upd_now: '立即更新', upd_download: '前往下载',
    upd_restarting: '已更新，正在重启启动器…',
    upd_auto: '启动时检查更新', upd_pre: '包含预览版',
    upd_hot_head: '组件与在线资料', upd_all: '全部更新',
    upd_dnr_title: 'mochizuki',
    upd_orr_title: 'OtterRR',
    upd_cf_title: 'CameraFilters',
    upd_opensr_title: 'OpenSR',
    upd_rtx_mc_title: 'RTX Remix Minecraft',
    upd_comp_bundled: '内置 {ver}', upd_comp_override: '已热更新 {ver}',
    upd_comp_avail: '{cur} → {remote}',
    upd_op_title: 'OptiPatcher',
    upd_op_only64: '仅 x86_64',
    upd_op_bundled: '内置 · {sha}', upd_op_override: '已热更新 ({date}) · {sha}',
    upd_op_avail: '可更新 · {ver}',
    upd_pr_title: '推荐预设 (Al菲比)',
    upd_pr_meta: '{n} 套预设 · rev {rev}', upd_pr_override: '已热更新 · {n} 套预设 · rev {rev}',
    upd_pr_avail: '新预设 · rev {rev}',
    upd_btn: '更新', upd_btn_idle: '检查', upd_updating: '更新中…', upd_reset: '还原', upd_cancelled: '已取消更新下载。',
    upd_inline_upd: '可更新', upd_inline_preset: '新预设', upd_inline_tip: '有可用更新 · 点击打开设置',
    upd_alerts_lbl: '更新提醒项目', upd_alerts_all: '全部开启', upd_alerts_part: '已选 {n}/{total}', upd_alerts_off: '已关闭',
    upd_al_launcher: '启动器本体', upd_al_data: '预设库与热更资料', upd_al_dlssnr: 'mochizuki', upd_al_openrr: 'OtterRR', upd_al_cf: 'CameraFilters',
    upd_alerts_hint: '启动器更新提示在顶部栏，组件与预设仅在主界面对应项旁轻提示。',
    upd_net_lbl: '网络代理与加速（可选）',
    upd_net_system: '跟随系统', upd_net_direct: '直连', upd_net_mirror: '镜像',
    upd_proxy_lbl: '代理协议', upd_proxy_system: '跟随系统', upd_proxy_direct: '直接连接',
    upd_proxy_save: '保存', upd_proxy_saved: '已保存代理设置',
    upd_mirror_lbl: 'GitHub 加速前缀（可选）',
    upd_mirror_ph: 'https://gh-proxy.com/（留空直连）',
    upd_mirror_save: '保存', upd_mirror_clear: '清空',
    upd_net_hint: '更新清单从源站获取；加速前缀仅用于清单中带 SHA-256 的文件。',
    upd_mirror_saved: '已保存加速前缀',
    upd_src_lbl: '更新源与自定义清单（高级）',
    upd_src_def: '默认源', upd_src_cust: '已自定义 ({n})',
    upd_src_manifest_lbl: '自定义 manifest.json URL（留空使用官方清单）',
    upd_src_manifest_ph: 'https://.../manifest.json',
    upd_src_dnr_lbl: 'mochizuki 更新源（优先精简包，兜底完整包）',
    upd_src_cf_lbl: 'CameraFilters 更新源',
    upd_src_opt_def: '默认（随清单 / RedOtter）',
    upd_src_opt_cf_def: '默认（D-PhoebeFOX）',
    upd_src_opt_gitlab: '上游 GitLab (mochizuki0323)',
    upd_src_opt_up: '上游 D-PhoebeFOX',
    upd_src_opt_cust: '自定义仓库 URL',
    upd_src_save: '保存并检查', upd_src_reset: '恢复默认',
    upd_src_hint: '可为 mochizuki / CameraFilters 指定 GitHub 或 GitLab 仓库（dlssnr 自动优先极速精简包并兜底完整包），或填写社区 manifest.json（将禁用启动器一键自更新）。',
    upd_src_manifest_invalid: '已保存的清单地址无效。修正或清除地址前将使用默认清单。',
    upd_src_saved: '已保存更新源配置',
    upd_src_reset_ok: '已恢复默认官方更新源',
    upd_src_err: '更新源错误',
    upd_src_empty_custom: '请输入有效的 GitHub 或 GitLab 仓库 https:// 地址。',
    upd_src_confirm: '请仅使用你信任的第三方仓库或清单。组件更新可安装可执行插件，并以你的用户身份运行脚本。自定义清单只禁用启动器本体的自更新，不限制组件更新。\n\n确定保存并立即检查更新吗？',
    upd_toast_n: '已更新 {n} 项组件/资料', upd_toast_none: '所有组件与资料均已是最新',
    upd_toast_reset: '已还原为内置版本',
    upd_toast_avail: '发现新版 v{ver}', upd_toast_ok: '启动器已是最新',
    e_bad_mirror: '加速前缀必须为有效的公网 https:// 地址。',
    e_bad_proxy: '请输入有效的代理主机和端口 (1–65535)。',
    e_readonly_dir: '安装包目录只读，请手动前往下载更新。',
  },
};
Object.assign(STR.en, {
  hk_btn: 'Hotkeys', preset_short: 'Curated', ws_btn: 'Workshop', cf_fb_btn: 'Report', cf_pr_btn: 'Presets',
  fg_summary: 'Frame Generation (FG / MFG): Not bundled; install a XeFG project separately if needed',
  fg_expand: 'Details ▾', fg_collapse: 'Hide ▴',
  fg_intro: 'Multiple FG/MFG projects exist with varied install methods, so none are bundled. Install separately if needed:',
  fg_xefg_lbl: 'XeFG (community picks):',
  fg_repo1_desc: '(General XeFG)',
  fg_repo2_desc: '(AMD ACO fork, RDNA 4 / experimental RDNA 3)',
  fg_fsr: 'FSR MFG: Please look up relevant projects separately.',
  fg_dlssg: "DLSSG: Not recommended due to native DLSSG's own frame-generation quality.",
  sec_proxy: 'Injection proxy', proxy_rec_lbl: 'Recommended', proxy_use_rec: 'Use recommended',
  proxy_refresh: 'Refresh Wiki', proxy_refreshed: 'Updated {n} compatibility entries',
  proxy_none: 'No specific override matched; dxgi.dll is the default.', proxy_op_hint: 'OptiPatcher supported',
  proxy_override_tag: 'Launcher override', proxy_wiki_tag: 'Wiki',
  sec_style_cfg: 'Look & config', sc_btn: 'Share code',
  prof_dlssnr: 'DLSSNR config', prof_cf: 'CameraFilters config', prof_opti: 'OptiScaler config',
  prof_apply: 'Apply', prof_save: 'Save', prof_import: 'Import', prof_export: 'Export',
  prof_rename: 'Rename', prof_delete: 'Delete', prof_none: 'No saved profiles',
  prof_saved: 'Profile saved', prof_applied: 'Profile applied (backup created)',
  prof_renamed: 'Profile renamed', prof_deleted: 'Profile deleted',
  prof_name_prompt: 'Enter profile name:', prof_rename_prompt: 'Enter new profile name:',
  prof_del_cf: 'Delete profile "{name}"?',
  diag_btn: 'Diagnostics', diag_title: 'Diagnostics & Log Triage',
  diag_pack: 'Pack Diagnostic ZIP', diag_packed: 'Diagnostic ZIP saved',
  diag_refresh: 'Re-run triage', diag_no_game: 'Select a game first.',
  sc_title: 'Visual Style Share Code', sc_tab_imp: 'Import / Preview', sc_tab_exp: 'Export',
  sc_ph: 'Paste MZ4 / MZ5 / MZ6 share code (or message containing it)…',
  sc_preview: 'Preview', sc_apply: 'Apply to game', sc_applied: 'Share code applied',
  sc_inc_nr: 'Include dlssnr-amd.ini', sc_inc_cf: 'Include CameraFilters.ini',
  sc_note_ph: 'Optional note (up to 60 chars)', sc_generate: 'Generate code',
  ws_title: 'Style Workshop (Community Presets)', ws_search_ph: 'Search game, #ID, tag, note…',
  ws_all_kinds: 'All types', ws_all_tags: 'All tags', ws_cur_game: 'Current game only',
  ws_refresh: 'Refresh', ws_apply: 'Apply', ws_copy_code: 'Copy code',
  ws_empty: 'No matching community presets.', ws_tab_browse: 'Browse', ws_tab_pub: 'Publish',
  ws_pub_btn: 'Submit to relay', ws_pub_ok: 'Submitted (relay ID: {id})',
  ws_pub_unavail: 'Community relay is currently unavailable.',
  ws_pub_dup: 'A preset with identical parameters already exists (#{id}). Submit anyway?',
  hk_title: 'Mochizuki Hotkeys', hk_opti_ro: 'OptiScaler Menu Key (read-only)',
  hk_hint: 'Click an input and press a key combo (e.g. Ctrl+F11), or type directly. Leave blank to unbind.',
  hk_reset: 'Reset defaults', hk_save: 'Save to game', hk_save_tpl: 'Save + defaults',
  hk_saved: 'Hotkeys saved',
  cf_fb_title: 'CameraFilters · Report analysis',
  cf_fb_hint: 'Select or paste the 60-second CameraFilters-Feedback-*.txt report. Local analysis only; CRC matches cannot verify HDR output.',
  cf_fb_pick: 'Load TXT…', cf_fb_hlsl: 'Compare HLSL…', cf_fb_analyze: 'Analyze', cf_fb_ph: 'Paste CameraFilters feedback-v1 text…',
  cf_pr_title: 'CameraFilters · Basic presets',
  cf_pr_hint: 'Manages the 14-slider basic color quick-switch presets in global presets.ini (does not alter HDR / Bloom).',
  cf_pr_import: 'Import preset…', cf_pr_export: 'Export selected', cf_pr_refresh: 'Refresh',
  cf_pr_empty: 'No custom presets yet. Save one in game or import a single [Preset] .ini.',
  cf_pr_imported: 'Preset added to presets.ini', cf_pr_confirm: 'Add "{name}" to CameraFilters presets.ini? Existing file is backed up.',
});
Object.assign(STR.zh, {
  hk_btn: '快捷键', preset_short: '推荐预设', ws_btn: '调色工坊', cf_fb_btn: '反馈分析', cf_pr_btn: '基础预设',
  fg_summary: '关于帧生成（FG / MFG）：多帧生成暂不内置，推荐按需自行安装 XeFG 方案',
  fg_expand: '展开说明 ▾', fg_collapse: '收起 ▴',
  fg_intro: '多帧生成项目较多且安装方式各异，暂不内置，建议按需自行安装：',
  fg_xefg_lbl: 'XeFG（近期社区推荐）：',
  fg_repo1_desc: '（通用 XeFG）',
  fg_repo2_desc: '（AMD ACO 优化分支，RDNA 4 / 实验性 RDNA 3）',
  fg_fsr: 'FSR MFG：相关项目请自行查找。',
  fg_dlssg: 'DLSSG：因原生 DLSSG 帧生成自身质量问题，相关项目不做推荐。',
  sec_proxy: '注入代理', proxy_rec_lbl: '推荐', proxy_use_rec: '应用推荐',
  proxy_refresh: '刷新 Wiki', proxy_refreshed: '已更新 {n} 条兼容记录',
  proxy_none: '未匹配到特定覆盖项，默认使用 dxgi.dll。', proxy_op_hint: '支持 OptiPatcher',
  proxy_override_tag: '启动器优先推荐', proxy_wiki_tag: 'Wiki',
  sec_style_cfg: '画面风格与配置', sc_btn: '分享码',
  prof_dlssnr: 'DLSSNR 配置', prof_cf: 'CameraFilters 配置', prof_opti: 'OptiScaler 配置',
  prof_apply: '应用', prof_save: '保存', prof_import: '导入', prof_export: '导出',
  prof_rename: '重命名', prof_delete: '删除', prof_none: '暂无保存的配置',
  prof_saved: '配置已保存', prof_applied: '配置已应用（原文件已自动备份）',
  prof_renamed: '配置已重命名', prof_deleted: '配置已删除',
  prof_name_prompt: '请输入配置名称：', prof_rename_prompt: '请输入新名称：',
  prof_del_cf: '确定删除配置「{name}」吗？',
  diag_btn: '诊断', diag_title: '诊断与日志排查',
  diag_pack: '打包诊断 ZIP', diag_packed: '已保存诊断 ZIP',
  diag_refresh: '重新检测', diag_no_game: '请先选择游戏。',
  sc_title: '画面风格分享码', sc_tab_imp: '导入 / 预览', sc_tab_exp: '导出',
  sc_ph: '粘贴 MZ4 / MZ5 / MZ6 分享码（或包含分享码的文本）…',
  sc_preview: '预览差异', sc_apply: '应用到当前游戏', sc_applied: '分享码已应用',
  sc_inc_nr: '包含 dlssnr-amd.ini', sc_inc_cf: '包含 CameraFilters.ini',
  sc_note_ph: '可选备注（最多 60 字）', sc_generate: '生成分享码',
  ws_title: '调色工坊（社区预设）', ws_search_ph: '搜索游戏、#编号、标签、备注…',
  ws_all_kinds: '全部类型', ws_all_tags: '全部标签', ws_cur_game: '仅看当前游戏',
  ws_refresh: '刷新', ws_apply: '应用', ws_copy_code: '复制分享码',
  ws_empty: '暂无匹配的社区预设。', ws_tab_browse: '浏览', ws_tab_pub: '投稿发布',
  ws_pub_btn: '提交投稿', ws_pub_ok: '投稿成功（编号：{id}）',
  ws_pub_unavail: '社区中转服务暂不可用。',
  ws_pub_dup: '已存在参数完全相同的预设（#{id}），仍要继续投稿吗？',
  hk_title: 'Mochizuki 快捷键', hk_opti_ro: 'OptiScaler 菜单键（只读）',
  hk_hint: '点击输入框后直接按下组合键（如 Ctrl+F11），也可手动输入；留空表示禁用。',
  hk_reset: '恢复默认', hk_save: '保存到当前游戏', hk_save_tpl: '保存并更新模板',
  hk_saved: '快捷键已保存',
  cf_fb_title: 'CameraFilters · 反馈分析',
  cf_fb_hint: '选择或粘贴 60 秒反馈 TXT。仅在本地分析，CRC 命中不能证明 HDR 生效。',
  cf_fb_pick: '加载 TXT…', cf_fb_hlsl: '对照 HLSL…', cf_fb_analyze: '分析', cf_fb_ph: '粘贴 CameraFilters feedback-v1 文本…',
  cf_pr_title: 'CameraFilters · 基础预设库',
  cf_pr_hint: '仅管理游戏内 Insert 菜单的 14 项基础调色快切预设（全局 presets.ini，不影响 HDR / Bloom 等设置）。',
  cf_pr_import: '导入预设…', cf_pr_export: '导出所选', cf_pr_refresh: '刷新',
  cf_pr_empty: '暂无自定义预设。请在游戏中保存或导入单个 [Preset] .ini。',
  cf_pr_imported: '已加入预设库 presets.ini', cf_pr_confirm: '确认将「{name}」加入 CameraFilters presets.ini？原文件会自动备份。',
});
const ROUTE_KEY = { 'optiscaler': 'optiscaler', 'rtx-remix-mc': 'rtxmc', 'reshade-feeder': 'reshade', 'reshade-feeder-vulkan': 'vulkan', 'reshade-feeder-dx9': 'dx9' };
const ROUTES = ['optiscaler', 'reshade-feeder', 'reshade-feeder-vulkan', 'reshade-feeder-dx9'];
const MODELS = ['CC_SMALL_FP8', 'CC_SMALL_FP8_OPTIMIZED', 'CC_SILVER_AARDWOLD', 'CC_SILVER_AARDWOLD_OPTIMIZED'];

/* ----------------------------------------------------------------------------------------- icons */
const P = {
  search: '<circle cx="10.5" cy="10.5" r="6.25"/><path d="m15.2 15.2 4.8 4.8"/>',
  refresh: '<path d="M19.25 12a7.25 7.25 0 1 1-2.12-5.13"/><path d="M19.25 4.75v4.5h-4.5"/>',
  globe: '<circle cx="12" cy="12" r="8.25"/><path d="M3.75 12h16.5"/><path d="M12 3.75c2.3 2.25 3.45 5 3.45 8.25S14.3 18 12 20.25C9.7 18 8.55 15.25 8.55 12S9.7 6 12 3.75z"/>',
  theme: '<circle cx="12" cy="12" r="8.25"/><path d="M12 3.75a8.25 8.25 0 0 1 0 16.5z" fill="currentColor" stroke="none"/>',
  gear: '<path d="M18.75 10.13 21.08 10.52 21.08 13.48 18.75 13.87 18.09 15.45 19.47 17.37 17.37 19.47 15.45 18.09 13.87 18.75 13.48 21.08 10.52 21.08 10.13 18.75 8.55 18.09 6.63 19.47 4.53 17.37 5.91 15.45 5.25 13.87 2.92 13.48 2.92 10.52 5.25 10.13 5.91 8.55 4.53 6.63 6.63 4.53 8.55 5.91 10.13 5.25 10.52 2.92 13.48 2.92 13.87 5.25 15.45 5.91 17.37 4.53 19.47 6.63 18.09 8.55Z"/><circle cx="12" cy="12" r="3"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  folder: '<path d="M3.75 7.25a2 2 0 0 1 2-2h3.6l2 2h6.9a2 2 0 0 1 2 2v7.5a2 2 0 0 1-2 2H5.75a2 2 0 0 1-2-2z"/>',
  file: '<path d="M6.75 3.75h6.5l4 4v12.5H6.75z"/><path d="M13.25 3.75v4h4"/>',
  copy: '<rect x="8.75" y="8.75" width="11.5" height="11.5" rx="2"/><path d="M15.25 8.75V5.75a2 2 0 0 0-2-2h-7.5a2 2 0 0 0-2 2v7.5a2 2 0 0 0 2 2h3"/>',
  check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
  checkCircle: '<circle cx="12" cy="12" r="8.25"/><path d="m8.25 12.25 2.5 2.5 5-5"/>',
  info: '<circle cx="12" cy="12" r="8.25"/><path d="M12 11v5.25"/><path d="M12 7.75v.01" stroke-width="2"/>',
  warn: '<path d="M10.3 4.6 3.4 17a2 2 0 0 0 1.7 3h13.8a2 2 0 0 0 1.7-3L13.7 4.6a2 2 0 0 0-3.4 0z"/><path d="M12 9.5v4"/><path d="M12 16.75v.01" stroke-width="2"/>',
  error: '<circle cx="12" cy="12" r="8.25"/><path d="m9.25 9.25 5.5 5.5M14.75 9.25l-5.5 5.5"/>',
  x: '<path d="m6.5 6.5 11 11M17.5 6.5l-11 11"/>',
  up: '<path d="M12 19V5"/><path d="m6.5 10.5 5.5-5.5 5.5 5.5"/>',
  layers: '<path d="m12 4 8.25 4.25L12 12.5 3.75 8.25z"/><path d="m3.75 12 8.25 4.25L20.25 12"/><path d="m3.75 15.75 8.25 4.25 8.25-4.25"/>',
  monitor: '<rect x="3.25" y="4.75" width="17.5" height="11.5" rx="2"/><path d="M8.5 19.75h7"/><path d="m12 8 .9 1.85 1.85.9-1.85.9L12 13.5l-.9-1.85-1.85-.9 1.85-.9z"/>',
  vulkan: '<path d="M4.25 5.5 12 19.25 19.75 5.5"/><path d="M8.6 5.5 12 11.6l3.4-6.1"/>',
  depth: '<rect x="3.75" y="8.75" width="11.5" height="11.5" rx="1.75"/><path d="M8 5.25h9.25a2 2 0 0 1 2 2v9.25"/><path d="M11 2.25h8.75a2 2 0 0 1 2 2v.01" opacity=".6"/>',
  chip: '<rect x="6.25" y="6.25" width="11.5" height="11.5" rx="2"/><rect x="9.5" y="9.5" width="5" height="5" rx="1"/><path d="M9.5 2.75v3.5M14.5 2.75v3.5M9.5 17.75v3.5M14.5 17.75v3.5M2.75 9.5h3.5M2.75 14.5h3.5M17.75 9.5h3.5M17.75 14.5h3.5"/>',
  wand: '<path d="m4.5 19.5 10-10"/><path d="m13 8 3 3"/><path d="M17.5 3.5v3M16 5h3M20 9.5v2M19 10.5h2M9.5 3.75v2M8.5 4.75h2"/>',
  motion: '<path d="M3.75 12h10.5"/><path d="M3.75 7.25h6.5"/><path d="M3.75 16.75h6.5"/><path d="m15.25 7.75 4.5 4.25-4.5 4.25"/>',
  terminal: '<rect x="3.25" y="4.75" width="17.5" height="14.5" rx="2"/><path d="m7.5 9.75 2.75 2.25-2.75 2.25"/><path d="M12.75 14.5h3.75"/>',
  box: '<path d="M3.75 7.5 12 3.75l8.25 3.75v9L12 20.25 3.75 16.5z"/><path d="M3.75 7.5 12 11.25l8.25-3.75M12 11.25v9"/>',
  trash: '<path d="M4.75 6.75h14.5"/><path d="M9.25 6.75V4.75h5.5v2"/><path d="M6.5 6.75l.85 12.1a1.5 1.5 0 0 0 1.5 1.4h6.3a1.5 1.5 0 0 0 1.5-1.4l.85-12.1"/>',
  download: '<path d="M12 4v11"/><path d="m7.25 10.5 4.75 4.75 4.75-4.75"/><path d="M4.75 19.25h14.5"/>',
  shield: '<path d="M12 3.5 5.25 6v5.5c0 4.2 2.9 7.6 6.75 9 3.85-1.4 6.75-4.8 6.75-9V6z"/><path d="m9.25 12 2 2 3.5-3.75"/>',
  gamepad: '<path d="M7.5 7.75h9a4.25 4.25 0 0 1 4.1 5.35l-.9 3.4a2.3 2.3 0 0 1-3.9 1.05l-1.85-2.05h-4.9l-1.85 2.05a2.3 2.3 0 0 1-3.9-1.05l-.9-3.4A4.25 4.25 0 0 1 7.5 7.75z"/><path d="M8.25 10.75v3M6.75 12.25h3"/><path d="M15.5 11.25v.01M17 13v.01" stroke-width="2"/>',
  drive: '<rect x="3.25" y="6.25" width="17.5" height="11.5" rx="2"/><path d="M7 14h.01M10 14h.01" stroke-width="2"/>',
  home: '<path d="m4 10.5 8-6.25 8 6.25"/><path d="M6.25 9v10.25h11.5V9"/>',
  power: '<path d="M12 3.75v7.5"/><path d="M7.4 6.6a7.25 7.25 0 1 0 9.2 0"/>',
  menu: '<rect x="3.75" y="3.75" width="7" height="7" rx="1.5"/><rect x="13.25" y="3.75" width="7" height="7" rx="1.5"/><rect x="3.75" y="13.25" width="7" height="7" rx="1.5"/><rect x="13.25" y="13.25" width="7" height="7" rx="1.5"/>',
  exe: '<rect x="4.75" y="4.75" width="14.5" height="14.5" rx="2.5"/><path d="M4.75 9.25h14.5"/>',
};
const icon = (n, cls = '') => `<svg class="i ${cls}" viewBox="0 0 24 24" aria-hidden="true">${P[n] || ''}</svg>`;
const ROUTE_ICON = { 'optiscaler': 'layers', 'reshade-feeder': 'monitor', 'reshade-feeder-vulkan': 'vulkan', 'reshade-feeder-dx9': 'depth' };
let logoSrc = '/icon.svg';
const logoHtml = (style = '') => `<img class="logo" src="${logoSrc}" alt="" aria-hidden="true"${style ? ` style="${style}"` : ''}>`;
fetch('/icon.svg').then((r) => (r.ok ? r.blob() : null)).then((b) => { if (b) logoSrc = URL.createObjectURL(b); }).catch(() => {});

/* ----------------------------------------------------------------------------------------- state */
const S = {
  info: null, games: [], loaded: false, scanning: false, selId: null, search: '',
  lang: 'en', themePref: 'system', forms: {}, job: null, jobLines: [], handled: new Set(), firstJobEvent: true,
  flash: {}, dialog: null, stopped: false, connected: true, status: null,
  updates: null, updChecking: false, updBusy: '', updTransfer: null, alertsOpen: false, netOpen: false, mirrorDraft: '',
  proxyModeDraft: 'system', proxyHostDraft: '', proxyPortDraft: '',
  sourcesOpen: false, manifestDraft: '', dnrSrcModeDraft: '', dnrSrcCustomDraft: '', cfSrcModeDraft: '', cfSrcCustomDraft: '',
  profiles: { dlssnr: [], camerafilters: [], optiscaler: [] }, profileSels: { dlssnr: '', camerafilters: '', optiscaler: '' },
  profilesForId: null, fgNoticeOpen: false,
};

const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
function t(key, vars) {
  let s = (STR[S.lang] && STR[S.lang][key]) || STR.en[key] || key;
  if (vars) s = s.replace(/\{(\w+)\}/g, (_, k) => (vars[k] == null ? '' : vars[k]));
  return s;
}
const tv = (key, vars) => { // like t(), with variables HTML-escaped but the template's own markup kept
  const safe = {};
  for (const k in vars || {}) safe[k] = esc(vars[k]);
  return t(key, safe);
};
const $ = (sel, root = document) => root.querySelector(sel);
const routeName = (r, short) => t((short ? 'rs_' : 'r_') + ROUTE_KEY[r]);

/* ------------------------------------------------------------------------------------------- api */
class ApiError extends Error { constructor(code, message, status, data) { super(message); this.code = code; this.status = status; this.data = data || null; } }
async function api(path, body) {
  const opts = { method: body === undefined ? 'GET' : 'POST', headers: { 'X-NR-Token': TOKEN }, cache: 'no-store' };
  if (body !== undefined) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
  let res;
  try { res = await fetch(path, opts); } catch (e) { throw new ApiError('network', String(e), 0); }
  let data = null;
  try { data = await res.json(); } catch (e) { /* empty */ }
  if (!res.ok) throw new ApiError((data && data.error) || 'http', (data && data.message) || res.statusText, res.status, data);
  return data;
}
const artUrl = (id, kind) => `/api/art?id=${encodeURIComponent(id)}&kind=${kind}&t=${encodeURIComponent(TOKEN)}`;
function errText(e) { const k = 'e_' + (e && e.code); return STR.en[k] ? t(k) : (e && e.message) || String(e); }

/* ----------------------------------------------------------------------------------------- theme */
const mql = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
function applyTheme() {
  const pref = S.themePref;
  const dark = pref === 'dark' || (pref === 'system' && mql && mql.matches);
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
}
if (mql) (mql.addEventListener ? mql.addEventListener('change', applyTheme) : mql.addListener(applyTheme));

/* ------------------------------------------------------------------------------------- helpers */
function hashHue(s) { let h = 0; for (const c of String(s)) h = (h * 31 + c.codePointAt(0)) >>> 0; return h % 360; }
function initial(name) { const m = String(name || '?').match(/[\p{L}\p{N}]/u); return (m ? m[0] : '?').toUpperCase(); }
function tileStyle(name, ink = true) {
  const h = hashHue(name);
  return `background:linear-gradient(135deg,hsl(${h} var(--tile-sat) var(--tile-l1)),hsl(${(h + 36) % 360} var(--tile-sat) var(--tile-l2)));` +
    (ink ? `color:hsl(${h} 28% var(--tile-ink));` : '');
}
function fmtSize(n) { if (n == null) return ''; const u = ['B', 'KB', 'MB', 'GB']; let i = 0; while (n >= 1024 && i < 3) { n /= 1024; i++; } return (i ? n.toFixed(1) : n) + ' ' + u[i]; }
const selected = () => S.games.find((g) => g.id === S.selId) || null;
const pkg = () => (S.info && S.info.package) || { ok: false, routes: {}, bits: 64, arch: 'x86_64', version: '' };
const busy = () => S.job && S.job.state === 'running';

function gameState(g) {
  if (g.missing) return { cls: 'bad', key: 'st_missing' };
  if (g.status.installed) return { cls: 'ok', key: 'st_installed', route: g.status.route };
  if (!g.exe && !g.isRtxRemixMc) return { cls: 'warn', key: 'st_noexe' };
  if (g.status.foreign) return { cls: 'warn', key: 'st_foreign' };
  return { cls: '', key: 'st_not' };
}
function shortStatus(g) {
  const st = gameState(g);
  return st.route ? `${t(st.key)} · ${routeName(st.route, true)}` : t(st.key);
}

const presetsList = () => (S.info && Array.isArray(S.info.presets) ? S.info.presets : []);
const presetCategories = () => (S.info && Array.isArray(S.info.presetCategories) ? S.info.presetCategories : []);

function formFor(g) {
  if (!S.forms[g.id]) {
    const p = pkg();
    const routes = p.routes || {};
    const c = g.choices || {};
    const st = g.status || {};
    const hasOpenRr = !!(p.openrr && p.openrr.available);
    const hasCameraFilters = !!(p.cameraFilters && p.cameraFilters.available);
    const isRtxMc = !!g.isRtxRemixMc;
    let route = isRtxMc
      ? 'rtx-remix-mc'
      : (c.route || st.route || (routes.optiscaler && routes.optiscaler.available ? 'optiscaler' : 'reshade-feeder'));
    if (!isRtxMc && routes[route] && !routes[route].available) route = 'reshade-feeder';
    const defOpenRr = hasOpenRr && (
      c.openrr !== undefined ? !!c.openrr :
      st.installed ? !!st.openrr : (isRtxMc || !!g.hasNativeDlssd)
    );
    const defCameraFilters = hasCameraFilters && (
      c.cameraFilters !== undefined ? !!c.cameraFilters :
      st.installed ? !!st.cameraFilters : false
    );
    const defOpenSr = !!(p.opensr && p.opensr.available) && !isRtxMc && (
      c.opensr !== undefined ? !!c.opensr : !!(st.installed && st.opensr)
    );
    const defNr = c.nr !== undefined
      ? !!c.nr
      : (st.installed && (st.route === 'optiscaler' || st.route === 'rtx-remix-mc') ? !!st.nr : !isRtxMc);
    const presets = presetsList();
    const recProxy = (g.proxyRec && g.proxyRec.matched && g.proxyRec.preferred) ? g.proxyRec.preferred : 'dxgi.dll';
    S.forms[g.id] = {
      route,
      proxy: c.proxy || st.proxy || recProxy,
      model: c.model || st.model || 'CC_SMALL_FP8_OPTIMIZED',
      style: c.style || st.style || 'renodx',
      lumenite: !!c.lumenite,
      nr: defNr,
      openrr: defOpenRr,
      opensr: defOpenSr,
      cameraFilters: defCameraFilters,
      openrrSpoof: (c.openrr && c.openrrSpoof) || (st.installed && st.openrr && st.openrrSpoof) || g.defaultOpenrrSpoof || 'auto',
      optipatcher: !!(p.optipatcher && (c.optipatcher !== undefined ? c.optipatcher : st.optipatcher)),
      presetId: (presets[0] && presets[0].id) || 'al-feibi-wuwa-hyperreal',
      dll: '', showDll: false,
      dlssd: '', showDlssd: false,
    };
    if (!MODELS.includes(S.forms[g.id].model)) S.forms[g.id].model = 'CC_SMALL_FP8_OPTIMIZED';
  }
  return S.forms[g.id];
}

function inferredLaunch(route, proxy) {
  if (!route || route === 'rtx-remix-mc') return null;
  if (route === 'reshade-feeder-vulkan' || route === 'reshade-feeder-dx9') {
    return 'WINEDLLOVERRIDES="winevulkan=n,b;vulkan-1=n,b" %command%';
  }
  const stem = (route === 'optiscaler' && proxy && proxy.endsWith('.dll')) ? proxy.slice(0, -4) : 'dxgi';
  return `WINEDLLOVERRIDES="${stem}=n,b" %command%`;
}

function fmtRelativeTime(ts) {
  if (!ts) return '';
  const diff = Math.max(0, Math.floor(Date.now() / 1000) - Number(ts));
  if (diff < 60) return t('upd_just_now');
  if (diff < 3600) return t('upd_mins_ago', { n: Math.floor(diff / 60) });
  if (diff < 86400) return t('upd_hours_ago', { n: Math.floor(diff / 3600) });
  return t('upd_days_ago', { n: Math.floor(diff / 86400) });
}
function notifyPrefs() {
  const n = (S.info && S.info.settings && S.info.settings.notifyUpdates) || {};
  return {
    launcher: n.launcher !== false,
    data: n.data !== false,
    dlssnr: n.dlssnr !== false,
    openrr: n.openrr !== false,
    opensr: n.opensr !== false,
    cameraFilters: n.cameraFilters !== false,
  };
}
function updInlineBtn(itemKey, label) {
  const items = (S.updates && S.updates.items) || {};
  const it = items[itemKey];
  if (!it || !it.updateAvailable) return '';
  const n = notifyPrefs();
  const prefKey = ['dlssnr', 'openrr', 'opensr', 'cameraFilters'].includes(itemKey) ? itemKey : 'data';
  if (!n[prefKey]) return '';
  return `<button class="upd-inline" data-act="open-updates" title="${esc(t('upd_inline_tip'))}"><span class="upd-dot" aria-hidden="true"></span><span>${esc(label)}</span></button>`;
}
function updatePillHtml() {
  const lu = S.updates && S.updates.launcher;
  if (!lu || !lu.available || !lu.latest || !notifyPrefs().launcher) return '';
  return `<button class="upd-pill" id="btn-upd-pill" data-act="open-updates" title="${esc(t('upd_pill_tip', { ver: lu.latest }))}"><span class="upd-dot lg" aria-hidden="true"></span><span>v${esc(lu.latest)}</span></button>`;
}
function renderUpdatePill() {
  const actions = $('.topbar .actions');
  if (!actions) return;
  const old = $('#btn-upd-pill', actions);
  const html = updatePillHtml();
  if (!html) { if (old) old.remove(); return; }
  if (old) old.outerHTML = html;
  else actions.insertAdjacentHTML('afterbegin', html);
}

/* ------------------------------------------------------------------------------------- rendering */
function renderShell() {
  const p = pkg();
  $('#app').innerHTML = `
    <header class="topbar">
      <div class="brand">${logoHtml()}<span class="name">RedOtter</span>
        <span class="ver" id="ver">${esc(p.version ? 'v' + p.version : '')}</span>
        <span class="arch" id="arch" title="Linux ${esc(p.arch)}">Linux ${esc(p.arch)}</span></div>
      <label class="search">${icon('search')}<input id="search" type="search" autocomplete="off" spellcheck="false" placeholder="${esc(t('search'))}" value="${esc(S.search)}"><span class="kbd">Ctrl F</span></label>
      <div class="actions">
        ${updatePillHtml()}
        <button class="icon-btn ${S.scanning ? 'spin' : ''}" id="btn-rescan" data-act="rescan" title="${esc(t('rescan'))}" aria-label="${esc(t('rescan'))}">${icon('refresh')}</button>
        <button class="icon-btn" data-act="lang" title="${esc(t('language'))}" aria-label="${esc(t('language'))}"><span class="lang-badge">${S.lang === 'zh' ? '中' : 'EN'}</span></button>
        <button class="icon-btn" data-act="theme" title="${esc(t('theme'))} · ${esc(t(S.themePref))}" aria-label="${esc(t('theme'))}">${icon('theme')}</button>
        <button class="icon-btn" data-act="settings" title="${esc(t('settings'))}" aria-label="${esc(t('settings'))}">${icon('gear')}</button>
      </div>
    </header>
    <div class="main">
      <aside class="library" aria-label="${esc(t('library'))}">
        <div class="lib-head"><h2>${esc(t('library'))}</h2><span class="count" id="lib-count"></span><span class="grow"></span>
          <button class="icon-btn sm" data-act="add-game" title="${esc(t('addGame'))}" aria-label="${esc(t('addGame'))}">${icon('plus')}</button></div>
        <div class="lib-list" id="lib-list" role="listbox"></div>
      </aside>
      <main class="detail" id="detail"></main>
    </div>
    <footer class="statusbar"><div class="left" id="status-left"></div>
      <div class="notice" title="${esc(t('notice'))}">${icon('shield')}<span>${esc(t('notice'))}</span></div></footer>`;
  document.documentElement.lang = S.lang === 'zh' ? 'zh-CN' : 'en';
  renderLibrary(); renderDetail(); renderStatus();
}

function filteredGames() {
  const q = S.search.trim().toLowerCase();
  if (!q) return S.games;
  return S.games.filter((g) => g.name.toLowerCase().includes(q) || (g.folder || '').toLowerCase().includes(q) || t('src_' + g.source).toLowerCase().includes(q));
}

function renderLibrary() {
  const list = $('#lib-list');
  if (!list) return;
  $('#lib-count').textContent = S.loaded ? String(S.games.length) : '';
  if (!S.loaded) {
    list.innerHTML = `<div class="skeleton">${'<div class="row"><div class="b" style="height:40px"></div><div><div class="b" style="height:12px;width:80%;margin:6px 0 8px"></div><div class="b" style="height:10px;width:50%"></div></div></div>'.repeat(6)}</div>`;
    return;
  }
  const games = filteredGames();
  if (!S.games.length) {
    list.innerHTML = `<div class="lib-empty">${esc(t('lib_empty'))}<br><br><button class="btn sm" data-act="add-game">${icon('plus', 'sm')}${esc(t('addGame'))}</button></div>`;
    return;
  }
  if (!games.length) { list.innerHTML = `<div class="lib-empty">${esc(t('no_match', { q: S.search }))}</div>`; return; }
  list.innerHTML = games.map((g) => {
    const st = gameState(g);
    const thumb = g.art.thumb || g.art.hero
      ? `<img loading="lazy" alt="" src="${artUrl(g.id, 'thumb')}" data-fallback="${esc(initial(g.name))}">`
      : `<div class="tile" style="${tileStyle(g.name)}">${esc(initial(g.name))}</div>`;
    return `<button class="item ${g.id === S.selId ? 'sel' : ''}" role="option" aria-selected="${g.id === S.selId}" data-act="select" data-id="${esc(g.id)}" title="${esc(g.name)}">
      <div class="thumb">${thumb}</div>
      <div style="min-width:0"><div class="l1">${esc(g.name)}</div>
        <div class="l2"><span class="tag">${esc(t('src_' + g.source))}</span><span class="dot ${st.cls}"></span><span class="txt">${esc(shortStatus(g))}</span></div></div>
    </button>`;
  }).join('');
}

function infobar(kind, title, text, extra = '') {
  const ic = { ok: 'checkCircle', warn: 'warn', bad: 'error', info: 'info' }[kind];
  return `<div class="infobar ${kind}">${icon(ic)}<div><span class="ib-t">${esc(title)}</span><span class="ib-d">${text}</span></div>${extra || '<span></span>'}</div>`;
}

function renderDetail() {
  const host = $('#detail');
  if (!host) return;
  const scrollTop = host.scrollTop;
  const g = selected();
  const p = pkg();
  if (!g) {
    host.innerHTML = S.loaded && !S.games.length
      ? `<div class="placeholder"><div><div class="big">${icon('gamepad')}</div><h2>${esc(t('lib_empty'))}</h2><p>${esc(t('lib_empty_d'))}</p><button class="btn" data-act="add-game">${icon('plus', 'sm')}${esc(t('addGame'))}</button></div></div>`
      : `<div class="placeholder"><div><div class="big">${icon('gamepad')}</div><h2>${esc(t(S.loaded ? 'select_game' : 'scanning'))}</h2><p>${esc(S.loaded ? t('select_game_d') : '')}</p></div></div>`;
    return;
  }
  const f = formFor(g);
  const st = gameState(g);
  const routes = p.routes || {};
  const model = (S.info && S.info.model) || { ready: false };
  const dlssdInfo = (S.info && S.info.dlssd) || { cached: false };
  const hasOpenRr = !!(p.openrr && p.openrr.available);
  const hasCameraFilters = !!(p.cameraFilters && p.cameraFilters.available);
  const hasOptiPatcher = !!p.optipatcher;
  const installed = g.status.installed;
  const jobHere = S.job && S.job.meta && S.job.meta.gameId === g.id;
  const running = busy();

  // hero
  const hasArt = g.art.hero || g.art.thumb;
  const heroBg = hasArt
    ? `<div class="bg" style="background-image:url('${artUrl(g.id, 'hero')}')"></div>`
    : `<div class="bg" style="${tileStyle(g.name, false)}"></div><div class="wm" style="color:hsl(${hashHue(g.name)} 30% var(--tile-ink));opacity:.16">${esc(initial(g.name))}</div>`;
  const bitsTag = g.exeBits ? `<span class="tag" title="${esc(g.exe || '')}">${esc(t('bits', { b: g.exeBits }))} ${esc(t('exe'))}</span>` : '';
  const installedPlugins = [];
  if (installed && (g.status.route === 'optiscaler' || g.status.route === 'rtx-remix-mc')) {
    if (g.status.nr) installedPlugins.push('NR');
    if (g.status.openrr) installedPlugins.push('OtterRR');
    if (g.status.cameraFilters) installedPlugins.push('CameraFilters');
    if (g.status.opensr) installedPlugins.push('OpenSR');
    if (g.status.optipatcher) installedPlugins.push('OptiPatcher');
  }
  const stateLine = st.route
    ? `<span class="dot ok"></span><b>${esc(t('st_installed'))}</b><span>·</span><span>${esc(routeName(st.route))}</span>${installedPlugins.length ? `<span>·</span><span>${esc(installedPlugins.join(' + '))}</span>` : ''}${g.status.model && g.status.nr ? `<span>·</span><span>${esc(g.status.model)}</span>` : ''}`
    : `<span class="dot ${st.cls}"></span><span>${esc(t(st.key))}</span>`;

  // alerts
  const alerts = [];
  if (!p.ok) alerts.push(infobar('bad', t('w_nopkg_t'), esc(t('w_nopkg'))));
  const flash = S.flash[g.id];
  if (flash) {
    const close = `<button class="icon-btn sm ib-x" data-act="dismiss" title="${esc(t('close'))}">${icon('x', 'sm')}</button>`;
    if (flash.ok) {
      const extra = flash.logs ? `<div style="display:flex;gap:4px"><button class="btn sm" data-act="open-logs" data-path="${esc(flash.logs)}">${esc(t('open_logs'))}</button>${close}</div>` : close;
      alerts.push(infobar('ok', flash.title, esc(flash.text), extra));
    } else alerts.push(infobar('bad', flash.title, esc(flash.text), close));
  }
  if (g.missing) alerts.push(infobar('bad', t('st_missing'), esc(t('w_missing'))));
  else if (!g.exe && !g.isRtxRemixMc) alerts.push(infobar('warn', t('w_noexe_t'), esc(t('w_noexe'))));
  if (g.bitsMismatch) alerts.push(infobar('warn', t('w_bits_t'), esc(t('w_bits', { exe: g.exe, b: g.exeBits, pb: p.bits, other: p.bits === 64 ? 'i686' : 'x86_64' }))));
  if (g.antiCheat && g.antiCheat.length) alerts.push(infobar('warn', t('w_ac_t'), esc(t('w_ac', { names: g.antiCheat.join(', ') }))));
  if (g.status.foreign && !installed) alerts.push(infobar('warn', t('w_foreign_t'), esc(t('w_foreign', { file: g.status.foreign }))));

  // route cards (RTX Remix MC gets a single dedicated card; regular games see the 4 normal routes)
  const updItems = (S.updates && S.updates.items) || {};
  const isRtxMc = !!g.isRtxRemixMc || f.route === 'rtx-remix-mc';
  let routeSectionHtml = '';
  if (isRtxMc) {
    const rtxAv = routes['rtx-remix-mc'] ? routes['rtx-remix-mc'].available : false;
    const rtxPill = updInlineBtn('rtxRemixMc', (updItems.rtxRemixMc && updItems.rtxRemixMc.remoteVersion) || '');
    const isCur = installed && g.status.route === 'rtx-remix-mc';
    routeSectionHtml = `<section class="section"><div class="section-head"><h3>${esc(t('sec_route'))}</h3></div>
      <div class="modes" style="grid-template-columns:1fr"><div class="mode sel" style="cursor:default">
        <div class="ic">${icon('layers', 'lg')}</div>
        <div style="min-width:0"><div class="t t-flex"><span>${esc(t('r_rtxmc'))}</span>${rtxPill}<span class="badge">${esc(t('rtxmc_tag'))}</span>${isCur ? `<span class="badge">${esc(t('current'))}</span>` : ''}</div>
          <div class="d">${esc(rtxAv ? t('rd_rtxmc') : t('only64'))}</div></div></div></div></section>`;
  } else {
    const modes = ROUTES.map((r) => {
      const av = routes[r] ? routes[r].available : false;
      const reason = routes[r] && routes[r].reason === 'only64';
      const isCur = installed && g.status.route === r;
      return `<button class="mode ${f.route === r ? 'sel' : ''}" data-act="route" data-route="${r}" ${av ? '' : 'disabled'} aria-pressed="${f.route === r}">
        <div class="ic">${icon(ROUTE_ICON[r], 'lg')}</div>
        <div style="min-width:0"><div class="t"><span>${esc(routeName(r))}</span>${isCur ? `<span class="badge">${esc(t('current'))}</span>` : ''}</div>
          <div class="d">${esc(reason ? t('only64') : t('rd_' + ROUTE_KEY[r]))}</div></div></button>`;
    }).join('');
    routeSectionHtml = `<section class="section"><div class="section-head"><h3>${esc(t('sec_route'))}</h3></div><div class="modes">${modes}</div></section>`;
  }

  const opti = f.route === 'optiscaler' || f.route === 'rtx-remix-mc';
  const hasOpenSr = f.route === 'optiscaler' && !!(p.opensr && p.opensr.available);
  const hasAnyOptiAddon = hasOpenRr || hasOpenSr || (opti && hasCameraFilters);
  const wantNr = f.route === 'rtx-remix-mc' ? !!f.nr : (!opti || !hasAnyOptiAddon || f.nr);
  const wantOpenRr = opti && hasOpenRr && f.openrr;
  const wantCameraFilters = opti && hasCameraFilters && f.cameraFilters;
  const wantOpenSr = hasOpenSr && f.opensr;
  const wantOptiPatcher = opti && hasOptiPatcher && f.optipatcher;

  // ASI plugins section (OptiScaler / RTX Remix MC route on x86_64 when OpenRR or CameraFilters is bundled)
  let pluginsSec = '';
  if (opti && hasAnyOptiAddon) {
    const dlssdBadge = g.hasNativeDlssd
      ? `<span class="mstat ok">${icon('checkCircle')}${esc(t('p_dlssd_yes'))}</span>`
      : `<span class="mstat missing">${icon('info')}${esc(t('p_dlssd_no'))}</span>`;
    let dlssdRow = '';
    if (wantOpenRr) {
      const hasCached = !!dlssdInfo.cached;
      const dTitle = hasCached ? t('dlssd_ok') : g.hasNativeDlssd ? t('dlssd_game') : t('dlssd_need');
      const dDesc = hasCached ? t('dlssd_ok_d') : g.hasNativeDlssd ? t('dlssd_game_d') : t('dlssd_need_d');
      const dIcon = hasCached ? 'checkCircle' : g.hasNativeDlssd ? 'info' : 'warn';
      const dColor = hasCached ? 'var(--success)' : g.hasNativeDlssd ? 'var(--muted)' : 'var(--warning)';
      const showDInput = !hasCached || f.showDlssd;
      dlssdRow = `
        <div class="row">${icon('shield')}<div><div class="t">${esc(t('p_spoof'))}</div><div class="d">${esc(t('p_spoof_d'))}</div></div>
          <div class="ctl"><button class="switch" role="switch" aria-checked="${f.openrrSpoof === 'full'}" data-act="openrr-spoof"><span class="lbl">${esc(f.openrrSpoof === 'full' ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>
        <div class="row ${showDInput ? 'stack' : ''}"><span style="color:${dColor}">${icon(dIcon, 'lg')}</span>
          <div><div class="t">${esc(dTitle)}</div><div class="d">${esc(dDesc)}</div></div>
          ${showDInput ? `<div class="full"><input class="input mono" id="dlssd" spellcheck="false" placeholder="${esc(t('dlssd_ph'))}" value="${esc(f.dlssd)}">
            <button class="btn" data-act="browse-dlssd">${icon('folder', 'sm')}${esc(t('browse'))}</button>
            ${hasCached ? `<button class="btn subtle" data-act="toggle-dlssd">${esc(t('hide'))}</button>` : ''}</div>`
          : `<div class="ctl"><button class="btn subtle sm" data-act="toggle-dlssd">${esc(t('other_dlssd'))}</button></div>`}
        </div>`;
    }
    const dnrPill = updInlineBtn('dlssnr', (updItems.dlssnr && updItems.dlssnr.remoteVersion) || '');
    const orrPill = updInlineBtn('openrr', (updItems.openrr && updItems.openrr.remoteVersion) || '');
    const cfPill = updInlineBtn('cameraFilters', (updItems.cameraFilters && updItems.cameraFilters.remoteVersion) || '');
    const opPill = updInlineBtn('optipatcher', t('upd_inline_upd'));
    const dnrVer = (updItems.dlssnr && updItems.dlssnr.activeVersion) || p.upstreamVersion || '0.1.0m9';
    const orrVer = (updItems.openrr && updItems.openrr.activeVersion) || (p.openrr && p.openrr.version) || '0.1.7.1plus6';
    const cfVer = (updItems.cameraFilters && updItems.cameraFilters.activeVersion) || (p.cameraFilters && p.cameraFilters.version) || '2.0.0';
    const openRrRows = hasOpenRr ? `
        <div class="row">${icon('layers')}<div><div class="t t-flex"><span>${esc(t('p_openrr', { ver: orrVer }))}</span>${orrPill}${dlssdBadge}</div><div class="d">${esc(t('p_openrr_d'))}</div></div>
          <div class="ctl"><button class="switch" role="switch" aria-checked="${f.openrr}" data-act="toggle-openrr"><span class="lbl">${esc(f.openrr ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>
        ${dlssdRow}` : '';
    const osr = updItems.opensr || {};
    const opensrRow = hasOpenSr ? `
        <div class="row">${icon('layers')}<div><div class="t t-flex"><span>${esc(t('p_opensr', { ver: osr.activeVersion || p.opensr.version }))}</span>${updInlineBtn('opensr', osr.remoteVersion || '')}</div><div class="d">${esc(t('p_opensr_d'))}</div></div>
          <div class="ctl"><button class="switch" role="switch" aria-checked="${f.opensr}" data-act="toggle-opensr"><span class="lbl">${esc(f.opensr ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button><span class="experimental-badge">${esc(t('opensr_tag'))}</span></div></div>` : '';
    const cameraFiltersRow = (opti && hasCameraFilters) ? `
        <div class="row">${icon('wand')}<div><div class="t t-flex"><span>${esc(t('p_cf', { ver: cfVer }))}</span>${cfPill}</div><div class="d">${esc(t('p_cf_d'))}</div></div>
          <div class="ctl plugin-ctl-group">
            <button class="plugin-chip-btn" data-act="open-cf-feedback" title="${esc(t('cf_fb_btn'))}">${esc(t('cf_fb_btn'))}</button>
            <button class="plugin-chip-btn" data-act="open-cf-presets" title="${esc(t('cf_pr_btn'))}">${esc(t('cf_pr_btn'))}</button>
            <button class="switch" role="switch" aria-checked="${f.cameraFilters}" data-act="toggle-cf"><span class="lbl">${esc(f.cameraFilters ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button>
          </div></div>` : '';
    const patcherRow = hasOptiPatcher ? `
      <div class="row">${icon('wand')}<div><div class="t t-flex"><span>${esc(t('p_optipatcher'))}</span>${opPill}</div><div class="d">${esc(t('p_optipatcher_d'))}</div></div>
        <div class="ctl"><button class="switch" role="switch" aria-checked="${wantOptiPatcher}" data-act="optipatcher"><span class="lbl">${esc(wantOptiPatcher ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>` : '';
    const fgNoticeHtml = (f.route === 'optiscaler') ? `
      <div class="fg-notice" id="fg-notice-bar">
        <div class="fg-notice-head">
          <span class="fg-notice-summary">${icon('info', 'sm')}<span>${esc(t('fg_summary'))}</span></span>
          <button class="fg-notice-toggle" data-act="toggle-fg-notice" aria-expanded="${S.fgNoticeOpen ? 'true' : 'false'}">${esc(S.fgNoticeOpen ? t('fg_collapse') : t('fg_expand'))}</button>
        </div>
        ${S.fgNoticeOpen ? `
          <div class="fg-notice-detail">
            <div>${esc(t('fg_intro'))}</div>
            <div class="fg-lbl">${esc(t('fg_xefg_lbl'))}</div>
            <div class="fg-repo-row">
              <a class="fg-link-chip" href="https://github.com/FakeMichau/dlssg-to-xefg" target="_blank" rel="noopener noreferrer">FakeMichau/dlssg-to-xefg ↗</a>
              <span>${esc(t('fg_repo1_desc'))}</span>
            </div>
            <div class="fg-repo-row">
              <a class="fg-link-chip" href="https://github.com/Overclockers/XeFG-Native-ACO" target="_blank" rel="noopener noreferrer">Overclockers/XeFG-Native-ACO ↗</a>
              <span>${esc(t('fg_repo2_desc'))}</span>
            </div>
            <div class="fg-notice-sep"></div>
            <div>${esc(t('fg_fsr'))}</div>
            <div>${esc(t('fg_dlssg'))}</div>
          </div>` : ''}
      </div>` : '';
    pluginsSec = `<section class="section"><div class="section-head"><h3>${esc(t('sec_plugins'))}</h3></div>
      <div class="card">
        <div class="row">${icon('chip')}<div><div class="t t-flex"><span>${esc(t('p_nr', { ver: dnrVer }))}</span>${dnrPill}</div><div class="d">${esc(t('p_nr_d'))}</div></div>
          <div class="ctl plugin-ctl-group">
            <button class="plugin-chip-btn" data-act="open-hotkeys" title="${esc(t('hk_btn'))}">${esc(t('hk_btn'))}</button>
            ${presetsList().length ? `<button class="plugin-chip-btn" data-act="open-preset-lib" ${running ? 'disabled' : ''}>${esc(t('preset_short'))}</button>` : ''}
            <button class="plugin-chip-btn" data-act="open-workshop">${esc(t('ws_btn'))}</button>
            <button class="switch" role="switch" aria-checked="${f.nr}" data-act="toggle-nr"><span class="lbl">${esc(f.nr ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button>
          </div></div>
        ${openRrRows}
        ${opensrRow}
        ${cameraFiltersRow}
        ${patcherRow}
      </div>${fgNoticeHtml}</section>`;
  }

  // injection proxy card (OptiScaler route only)
  let proxySec = '';
  if (f.route === 'optiscaler') {
    const proxyNames = (S.info && Array.isArray(S.info.proxyNames) && S.info.proxyNames.length)
      ? S.info.proxyNames
      : ['dxgi.dll', 'd3d12.dll', 'winmm.dll', 'winhttp.dll', 'wininet.dll', 'dbghelp.dll', 'version.dll'];
    const rec = g.proxyRec || { matched: false, preferred: 'dxgi.dll', notesZh: '', notesEn: '' };
    const curProxy = proxyNames.includes(f.proxy) ? f.proxy : (rec.preferred || 'dxgi.dll');
    f.proxy = curProxy;
    const pillsHtml = proxyNames.map((pn) => {
      const isRec = rec.matched && rec.preferred === pn;
      return `<button class="proxy-pill${curProxy === pn ? ' sel' : ''}" data-act="proxy-pick" data-proxy="${esc(pn)}" title="${esc(isRec ? t('proxy_rec_lbl') : pn)}">${isRec ? '<span class="rec-dot" aria-hidden="true"></span>' : ''}${esc(pn)}</button>`;
    }).join('');
    const noteText = rec.matched ? (S.lang === 'zh' ? (rec.notesZh || rec.notesEn) : (rec.notesEn || rec.notesZh)) : t('proxy_none');
    const srcTag = rec.matched ? `<span class="tag">${esc(rec.isOverride ? t('proxy_override_tag') : t('proxy_wiki_tag'))}</span>` : '';
    const opTag = rec.optiPatcher ? `<span class="tag">${esc(t('proxy_op_hint'))}</span>` : '';
    proxySec = `<section class="section"><div class="section-head"><h3>${esc(t('sec_proxy'))}</h3><span class="aside">${rec.reviewed ? esc(rec.reviewed + (rec.profileCount ? ' · ' + rec.profileCount : '')) : ''}</span></div>
      <div class="card proxy-card">
        <div class="proxy-pills">${pillsHtml}</div>
        <div class="proxy-rec-box">
          <div class="notes">${rec.matched ? `<strong>${esc(t('proxy_rec_lbl'))}: ${esc(rec.preferred)}</strong> ` : ''}${srcTag} ${opTag}<div style="margin-top:3px">${esc(noteText)}</div></div>
          <div class="proxy-rec-actions">
            ${rec.matched && curProxy !== rec.preferred ? `<button class="btn sm primary" data-act="proxy-use-rec">${esc(t('proxy_use_rec'))}</button>` : ''}
            <button class="btn sm" data-act="proxy-refresh">${esc(t('proxy_refresh'))}</button>
          </div>
        </div>
      </div></section>`;
  }

  // options (NR options; dimmed when NR is disabled on OptiScaler route)
  const options = `
    <div class="card">
      <div class="row ${wantNr ? '' : 'dis'}">${icon('chip')}<div><div class="t">${esc(t('o_model'))}</div><div class="d">${esc(t('o_model_d'))}</div></div>
        <div class="ctl"><select class="select" id="sel-model" aria-label="${esc(t('o_model'))}" ${wantNr ? '' : 'disabled'}>${MODELS.map((m) => `<option value="${m}" ${f.model === m ? 'selected' : ''}>${esc(t('m_' + m))}</option>`).join('')}</select></div></div>
      <div class="row ${wantNr ? '' : 'dis'}">${icon('wand')}<div><div class="t">${esc(t('o_style'))}</div><div class="d">${esc(t('o_style_d'))}</div></div>
        <div class="ctl"><div class="seg" role="radiogroup">${['renodx', 'wilsjo2'].map((s) => `<button role="radio" aria-checked="${f.style === s}" class="${f.style === s ? 'on' : ''}" data-act="style" data-style="${s}" ${wantNr ? '' : 'disabled'}>${s === 'renodx' ? 'RenoDX' : 'wilsjo2'}</button>`).join('')}</div></div></div>
      <div class="row ${opti ? 'dis' : ''}">${icon('motion')}<div><div class="t">${esc(t('o_lum'))}</div><div class="d">${esc(opti ? t('o_lum_opti') : t('o_lum_d'))}</div></div>
        <div class="ctl"><button class="switch" role="switch" aria-checked="${!opti && f.lumenite}" data-act="lumenite" ${opti ? 'disabled' : ''}><span class="lbl">${esc(!opti && f.lumenite ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>
    </div>`;

  // look & config: Curated presets + Style Workshop + Share Code + 3-kind INI profiles
  const presets = presetCards();
  let presetsSec = '';
  {
    const isZh = S.lang === 'zh';
    const cats = presetCategories();
    const matchedCat = g.presetCategory ? cats.find((c) => c.id === g.presetCategory && c.id !== 'all' && c.id !== 'universal') : null;
    const matchedCatText = matchedCat
      ? (isZh ? (matchedCat.labelZh + (/[A-Za-z0-9]$/.test(matchedCat.labelZh) ? ' ' : '')) : matchedCat.labelEn)
      : '';
    const libBtnLabel = matchedCat
      ? t('preset_lib_btn_m', { n: presets.length, cat: matchedCatText })
      : t('preset_lib_btn', { n: presets.length });
    const presetDesc = g.hasDlssnrIni ? t('preset_row_d', { n: presets.length }) : t('preset_need_ini');
    const prPill = updInlineBtn('presetsOverlay', t('upd_inline_preset'));
    const profDefs = [
      { kind: 'dlssnr', label: t('prof_dlssnr'), file: 'dlssnr-amd.ini', canSave: !!g.hasDlssnrIni },
      ...(opti ? [
        { kind: 'camerafilters', label: t('prof_cf'), file: 'CameraFilters.ini', canSave: !!g.hasCameraFiltersIni },
        { kind: 'optiscaler', label: t('prof_opti'), file: 'OptiScaler.ini', canSave: !!g.hasOptiScalerIni },
      ] : []),
    ];
    const profRowsHtml = profDefs.map((pd) => {
      const list = (S.profiles && Array.isArray(S.profiles[pd.kind])) ? S.profiles[pd.kind] : [];
      const curSel = (S.profileSels && S.profileSels[pd.kind]) || (list[0] || '');
      const opts = list.length
        ? list.map((nm) => `<option value="${esc(nm)}" ${nm === curSel ? 'selected' : ''}>${esc(nm)}</option>`).join('')
        : `<option value="">${esc(t('prof_none'))}</option>`;
      return `<div class="prof-row">
        <div><div class="pname">${esc(pd.label)}</div><div class="pfile">${esc(pd.file)}</div></div>
        <select class="select" data-prof-sel="${esc(pd.kind)}" ${list.length ? '' : 'disabled'}>${opts}</select>
        <div class="prof-btns">
          <button class="btn sm" data-act="prof-apply" data-kind="${esc(pd.kind)}" ${list.length && !running ? '' : 'disabled'}>${esc(t('prof_apply'))}</button>
          <button class="btn sm" data-act="prof-save" data-kind="${esc(pd.kind)}" ${pd.canSave ? '' : 'disabled'}>${esc(t('prof_save'))}</button>
          <button class="btn sm" data-act="prof-import" data-kind="${esc(pd.kind)}">${esc(t('prof_import'))}</button>
          <button class="btn sm" data-act="prof-export" data-kind="${esc(pd.kind)}" ${list.length ? '' : 'disabled'}>${esc(t('prof_export'))}</button>
          <button class="btn sm subtle" data-act="prof-rename" data-kind="${esc(pd.kind)}" ${list.length ? '' : 'disabled'}>${esc(t('prof_rename'))}</button>
          <button class="btn sm subtle danger-text" data-act="prof-delete" data-kind="${esc(pd.kind)}" ${list.length ? '' : 'disabled'}>${esc(t('prof_delete'))}</button>
        </div>
      </div>`;
    }).join('');
    presetsSec = `<section class="section"><div class="section-head"><h3>${esc(t('sec_style_cfg'))}</h3></div>
      <div class="card">
        <div class="row">${icon('wand')}<div><div class="t t-flex"><span>${esc(t('preset_row_t'))}</span>${prPill}</div><div class="d">${esc(presetDesc)}</div></div>
          <div class="ctl style-actions-row">
            ${presets.length ? `<button class="btn primary" data-act="open-preset-lib" ${running ? 'disabled' : ''}>${esc(libBtnLabel)}</button>` : ''}
            <button class="btn" data-act="open-workshop">${esc(t('ws_btn'))}</button>
            <button class="btn" data-act="open-sharecode">${esc(t('sc_btn'))}</button>
          </div>
        </div>
        <div class="prof-rows">${profRowsHtml}</div>
      </div></section>`;
  }

  // model (Mochizuki NR model; only required when NR is enabled)
  let mTitle, mDesc, mIcon, needDll;
  if (model.complete) { mTitle = t('mdl_ok'); mDesc = t('mdl_ok_d'); mIcon = 'checkCircle'; needDll = false; }
  else if (model.ready) { mTitle = t('mdl_part'); mDesc = t('mdl_part_d'); mIcon = 'info'; needDll = false; }
  else if (model.aardwold === 'bad' || model.small === 'bad') { mTitle = t('mdl_bad'); mDesc = t('mdl_bad_d'); mIcon = 'error'; needDll = true; }
  else { mTitle = t('mdl_need'); mDesc = t('mdl_need_d'); mIcon = 'warn'; needDll = true; }
  const showInput = needDll || f.showDll;
  const mColor = model.complete ? 'var(--success)' : needDll ? (mIcon === 'error' ? 'var(--danger)' : 'var(--warning)') : 'var(--muted)';
  const modelSec = wantNr ? `<section class="section"><div class="section-head"><h3>${esc(t('sec_model'))}</h3></div>
    <div class="card"><div class="row ${showInput ? 'stack' : ''}"><span style="color:${mColor}">${icon(mIcon, 'lg')}</span>
      <div><div class="t">${esc(mTitle)}</div><div class="d">${esc(mDesc)}</div></div>
      ${showInput ? `<div class="full"><input class="input mono" id="dll" spellcheck="false" placeholder="${esc(t('dll_ph'))}" value="${esc(f.dll)}">
        <button class="btn" data-act="browse-dll">${icon('folder', 'sm')}${esc(t('browse'))}</button>
        ${needDll ? '' : `<button class="btn subtle" data-act="toggle-dll">${esc(t('hide'))}</button>`}</div>`
      : `<div class="ctl"><button class="btn subtle sm" data-act="toggle-dll">${esc(t('other_dll'))}</button></div>`}
    </div></div></section>` : '';

  // launch options
  let launchSec = '';
  if (installed) {
    const rec = g.record || {};
    const main = rec.launch || inferredLaunch(g.status.route, g.status.proxy || rec.proxy);
    if (main) {
      const block = (label, val, guess) => `<div class="launch-block"><div class="lbl">${esc(label)}${guess ? ` <span class="tag">${esc(t('launch_guess'))}</span>` : ''}</div>
        <div class="code"><code>${esc(val)}</code><button class="btn sm" data-act="copy" data-text="${esc(val)}">${icon('copy', 'sm')}${esc(t('copy'))}</button></div></div>`;
      launchSec = `<section class="section"><div class="section-head"><h3>${esc(t('sec_launch'))}</h3><span class="aside">${esc(t('launch_hint'))}</span></div>
        <div class="card">${block(t('launch_main'), main, !rec.launch)}${rec.launchAlt ? block(t('launch_alt'), rec.launchAlt, false) : ''}</div></section>`;
    }
  }

  // console
  const lines = jobHere ? S.jobLines : [];
  const jstate = jobHere ? S.job.state : null;
  const jlabel = jobHere ? (jstate === 'running' ? t('j_' + S.job.kind) : t(jstate === 'done' ? 'j_done' : 'j_failed')) : '';
  const consoleSec = `<section class="section"><div class="card">
      <div class="console-head"><span class="t">${esc(t('sec_output'))}</span>
        <span class="s">${jstate === 'running' ? '<span class="spinner"></span>' : jstate === 'done' ? `<span style="color:var(--success)">${icon('check', 'sm')}</span>` : jstate === 'failed' ? `<span style="color:var(--danger)">${icon('error', 'sm')}</span>` : ''}${esc(jlabel)}</span>
        <span class="grow"></span>${lines.length && jstate !== 'running' ? `<button class="btn subtle sm" data-act="clear-log">${esc(t('clear'))}</button>` : ''}</div>
      <pre class="console" id="console">${lines.length ? lines.map(lineHtml).join('') : `<span class="empty">${esc(t('out_idle'))}</span>`}</pre></div></section>`;

  // action bar
  const noPlugin = f.route === 'optiscaler' && !wantNr && !wantOpenRr && !wantOpenSr && !wantCameraFilters;
  const missingNrDll = wantNr && needDll && !f.dll.trim();
  const canInstall = p.ok && !g.missing && !running && (routes[f.route] && routes[f.route].available) && !noPlugin && !missingNrDll;
  let summary;
  if (running) summary = esc(t('sum_busy'));
  else if (noPlugin) summary = esc(t('sum_need_plugin'));
  else if (missingNrDll) summary = esc(t('sum_need_model'));
  else if (installed) summary = tv('sum_re', { route: routeName(g.status.route || f.route) });
  else summary = tv('sum_install', { route: routeName(f.route) });
  const primaryBusy = running && jobHere && S.job.kind === 'install';

  host.innerHTML = `
    <div class="detail-inner">
      <div class="hero">
        <div class="hero-art">${heroBg}<div class="fade"></div>
          <div class="hero-body"><div class="hero-meta"><span class="tag">${esc(t('src_' + g.source))}</span>${bitsTag}${g.override ? `<span class="tag">${esc(t('override_on'))}</span>` : ''}</div>
            <h1 title="${esc(g.name)}">${esc(g.name)}</h1><div class="state">${stateLine}</div></div></div>
        <div class="pathbar">${icon('folder')}<span class="path" title="${esc(g.folder)}">${esc(g.folder)}</span>
          ${g.override ? `<button class="btn subtle sm" data-act="reset-folder">${esc(t('reset'))}</button>` : ''}
          ${g.source === 'manual' ? `<button class="btn subtle sm" data-act="remove-manual">${esc(t('remove_entry'))}</button>` : ''}
          <button class="btn subtle sm" data-act="change-folder">${esc(t('change'))}</button>
          <button class="btn sm" data-act="open-folder" ${g.missing ? 'disabled' : ''}>${icon('folder', 'sm')}${esc(t('openFolder'))}</button></div>
      </div>
      ${alerts.join('')}
      ${launchSec}
      ${routeSectionHtml}
      ${pluginsSec}
      ${proxySec}
      <section class="section"><div class="section-head"><h3>${esc(t('sec_options'))}</h3></div>${options}</section>
      ${presetsSec}
      ${modelSec}
      ${consoleSec}
    </div>
    <div class="actionbar"><div class="actionbar-inner">
      <div class="summary">${summary}</div>
      ${installed ? `<button class="btn danger-text" data-act="uninstall" ${running ? 'disabled' : ''}>${icon('trash', 'sm')}${esc(t('uninstall'))}</button><span class="sep"></span>` : ''}
      <button class="btn" data-act="open-diagnostics" ${g.missing ? 'disabled' : ''}>${icon('shield', 'sm')}${esc(t('diag_btn'))}</button>
      <button class="btn" data-act="logs" ${running || g.missing || !p.ok ? 'disabled' : ''}>${icon('box', 'sm')}${esc(t('packLogs'))}</button>
      <button class="btn primary" data-act="install" ${canInstall ? '' : 'disabled'}>${primaryBusy ? '<span class="spinner"></span>' : icon('download', 'sm')}${esc(installed ? t('reinstall') : t('install'))}</button>
    </div></div>`;
  host.scrollTop = scrollTop;
  scrollConsole();
}

function lineHtml(l) {
  const cls = l.s === 'err' ? 'err' : l.s === 'sys' ? 'sys' : /^(Installed the|Steam launch options|Uninstalled from|Logs packed|OtterRR |OpenRR |OpenSR |CameraFilters |OptiPatcher|Relocated OptiScaler proxy)/.test(l.t) ? 'hl' : '';
  return `<span class="${cls}">${esc(l.t)}</span>\n`;
}
function scrollConsole() { const c = $('#console'); if (c) c.scrollTop = c.scrollHeight; }

function renderStatus() {
  const el = $('#status-left');
  if (!el) return;
  const p = pkg();
  const hw = (S.info && S.info.hardware) || null;
  let hwChip = '';
  if (hw && (hw.primaryGpu || hw.mesaVersion)) {
    const parts = [];
    if (hw.primaryGpu) parts.push(hw.primaryGpu);
    if (hw.mesaVersion) parts.push('Mesa ' + hw.mesaVersion);
    const cls = (hw.arch === 'rdna2' || hw.mesaMeetsOpenRr === false) ? 'warn' : (hw.mesaMeetsOpenRr === true ? 'ok' : '');
    hwChip = ` <span class="hw-chip ${cls}" title="${esc(parts.join(' · '))}">${esc(parts.join(' · '))}</span>`;
  }
  if (busy()) {
    el.innerHTML = `<span class="spinner"></span><span>${esc(t('j_' + S.job.kind))} · ${esc(S.job.meta.name || '')}</span>${hwChip}`;
  } else if (!S.connected) {
    el.innerHTML = `<span style="color:var(--warning)">${icon('warn', 'sm')}</span><span>${esc(t('lost'))}</span>${hwChip}`;
  } else if (!S.loaded) {
    el.innerHTML = `<span class="spinner"></span><span>${esc(t('scanning'))}</span>${hwChip}`;
  } else {
    const inst = S.games.filter((g) => g.status.installed).length;
    const orr = p.openrr && p.openrr.available ? ` · OtterRR ${p.openrr.version || '1.0.0-beta1'}` : '';
    const cf = p.cameraFilters && p.cameraFilters.available ? ` · CameraFilters ${p.cameraFilters.version || '2.0.0'}` : '';
    el.innerHTML = `<span class="dot ok" style="opacity:${p.ok ? 1 : 0}"></span><span>${esc(t('ready'))} · ${esc(t('games_n', { n: S.games.length }))}${inst ? ` · ${esc(t('inst_n', { n: inst }))}` : ''}${p.upstreamVersion ? ` · DLSSNR-AMD ${esc(p.upstreamVersion)}` : ''}${esc(orr)}${esc(cf)}</span>${hwChip}`;
  }
}

/* --------------------------------------------------------------------------------------- dialogs */
function openDialog(d) { S.dialog = d; renderDialog(); }
function closeDialog() { S.dialog = null; renderDialog(); }
function renderDialog() {
  const root = $('#overlay-root');
  const d = S.dialog;
  if (!d) { root.innerHTML = ''; root._dlg = null; return; }
  let box = root.querySelector('.dialog');
  const fresh = !box || root._dlg !== d;
  if (fresh) {
    const widerTypes = ['sharecode', 'workshop', 'hotkeys', 'cf-feedback', 'cf-presets', 'diagnostics'];
    const extraCls = d.type === 'browse' ? ' wide' : (d.type === 'preset' ? ' plib' : (widerTypes.includes(d.type) ? ' wider' : ''));
    root.innerHTML = `<div class="overlay" data-act="backdrop"><div class="dialog${extraCls}" role="dialog" aria-modal="true" tabindex="-1"></div></div>`;
    box = root.querySelector('.dialog');
    root._dlg = d;
  }
  const scrollers = fresh ? [] : [...box.querySelectorAll('.dialog-body, .fb-list, .plib-list, .plib-detail, .ws-list')].map((el) => el.scrollTop);
  if (d.type === 'confirm') {
    const linkHtml = (d.linkUrl && /^https:\/\//i.test(d.linkUrl)) ? `<p style="margin-top:10px"><a href="${esc(d.linkUrl)}" target="_blank" rel="noopener noreferrer" style="color:var(--accent-text)">${esc(d.linkLabel || d.linkUrl)}</a></p>` : '';
    const cancelBtn = `<button class="btn ${esc(d.cancelClass || '')}" data-act="dlg-cancel">${esc(d.cancel || t('cancel'))}</button>`;
    const okBtn = `<button class="btn ${esc(d.okClass || 'danger')}" data-act="dlg-ok">${esc(d.ok)}</button>`;
    box.innerHTML = `<div class="dialog-head"><h2>${esc(d.title)}</h2></div>
      <div class="dialog-body"><p style="white-space:pre-line">${esc(d.text)}</p>${linkHtml}</div>
      <div class="dialog-foot">${d.reverseButtons ? (okBtn + cancelBtn) : (cancelBtn + okBtn)}</div>`;
  } else if (d.type === 'preset') {
    box.innerHTML = presetLibraryHtml(d);
  } else if (d.type === 'settings') {
    box.innerHTML = settingsHtml();
  } else if (d.type === 'browse') {
    box.innerHTML = browseHtml(d);
  } else if (d.type === 'sharecode') {
    box.innerHTML = shareCodeHtml(d);
  } else if (d.type === 'workshop') {
    box.innerHTML = workshopHtml(d);
  } else if (d.type === 'hotkeys') {
    box.innerHTML = hotkeysHtml(d);
  } else if (d.type === 'cf-feedback') {
    box.innerHTML = cfFeedbackHtml(d);
  } else if (d.type === 'cf-presets') {
    box.innerHTML = cfPresetsHtml(d);
  } else if (d.type === 'diagnostics') {
    box.innerHTML = diagnosticsHtml(d);
  }
  if (scrollers.length) box.querySelectorAll('.dialog-body, .fb-list, .plib-list, .plib-detail, .ws-list').forEach((el, i) => { el.scrollTop = scrollers[i] || 0; });
  if (fresh) setTimeout(() => { if (root._dlg === d) box.focus({ preventScroll: true }); }, 0);
}

const UNIVERSAL_PRESET_CARD = 'universal-parameters';

function presetCards() {
  const list = presetsList();
  const firstTier = list.find((p) => p.tierZh);
  const rest = list.filter((p) => !p.tierZh);
  if (!firstTier) return rest;
  return [{ ...firstTier, id: UNIVERSAL_PRESET_CARD, titleZh: STR.zh.preset_universal, titleEn: STR.en.preset_universal }, ...rest];
}

function dialogPreset(d) {
  return presetsList().find((p) => d.presetId === UNIVERSAL_PRESET_CARD
    ? p.tierZh === d.tier && p.id === d.effectId
    : p.id === d.presetId);
}

function presetLibraryHtml(d) {
  const presets = presetCards();
  const cats = presetCategories();
  const g = d.game;
  const isZh = S.lang === 'zh';
  const matched = (g && g.presetCategory) || '';
  const activeCat = d.cat || 'all';
  const filtered = activeCat === 'all' ? presets : presets.filter((p) => p.category === activeCat);
  const card = filtered.find((p) => p.id === d.presetId) || filtered[0] || presets[0];
  if (card) d.presetId = card.id;
  const universal = d.presetId === UNIVERSAL_PRESET_CARD;
  const pr = dialogPreset(d);
  const title = universal ? t('preset_universal') : pr ? (isZh ? pr.titleZh : pr.titleEn) : '';
  const summary = pr ? (isZh ? pr.summaryZh : pr.summaryEn) : '';
  const noticeParts = [];
  if (universal) noticeParts.push(t('preset_universal_notice'));
  const prNotice = pr ? (isZh ? pr.gameNoticeZh : pr.gameNoticeEn) : '';
  if (prNotice && !noticeParts.includes(prNotice)) noticeParts.push(prNotice);
  const notice = noticeParts.join(' ');
  const tips = pr ? (isZh ? pr.tipsZh : pr.tipsEn) : '';
  const haveModels = new Set((g && g.dlssnrModels) || []);
  const missing = pr ? (pr.requiredModels || []).filter((m) => !haveModels.has(m)) : [];
  const canApply = !!(g && g.hasDlssnrIni && !g.missing && !busy() && pr);
  const sparkleSvg = '<svg class="plib-sparkle" viewBox="0 0 12 12" aria-hidden="true"><path class="sp-main" d="M 6 0.5 L 7.2 4.4 L 11.2 5.6 L 7.2 6.8 L 6 10.8 L 4.8 6.8 L 0.8 5.6 L 4.8 4.4 Z"/><path class="sp-mini" d="M 9.6 0.6 L 10.1 2.0 L 11.5 2.5 L 10.1 3.0 L 9.6 4.4 L 9.1 3.0 L 7.7 2.5 L 9.1 2.0 Z"/></svg>';
  const catPills = cats.map((c) => {
    const cnt = c.id === 'all' ? presets.length : presets.filter((p) => p.category === c.id).length;
    const star = matched && c.id === matched ? ' ★' : '';
    const iconHtml = c.id === 'universal' ? sparkleSvg : '';
    return `<button class="plib-cat${c.id === activeCat ? ' on' : ''}" data-act="plib-cat" data-cat="${esc(c.id)}">${iconHtml}${esc((isZh ? c.labelZh : c.labelEn) + ' (' + cnt + ')' + star)}</button>`;
  }).join('');
  const listHtml = filtered.map((item) => {
    const sel = card && item.id === card.id;
    const itTitle = isZh ? item.titleZh : item.titleEn;
    const itModel = isZh ? item.modelTagZh : item.modelTagEn;
    const itScene = isZh ? item.badgeZh : item.badgeEn;
    return `<button class="plib-item${sel ? ' sel' : ''}${item.id === UNIVERSAL_PRESET_CARD ? ' universal' : ''}" data-act="plib-pick" data-id="${esc(item.id)}">
      <div class="plib-item-t">${esc(itTitle)}</div>
      <div class="plib-tags">${itModel ? `<span class="plib-tag">${esc(itModel)}</span>` : ''}${itScene ? `<span class="plib-tag scene">${esc(itScene)}</span>` : ''}${item.hasCameraFilters ? `<span class="plib-tag cf">${esc(t('preset_cf_badge'))}</span>` : ''}</div>
    </button>`;
  }).join('');
  const variants = universal ? presetsList().filter((p) => p.tierZh) : [];
  const tierHintZh = {
    '原生': '原生（最高画质）',
    '质量': '质量（高画质）',
    '平衡': '平衡（画质与帧数均衡）',
    '性能': '性能（更高帧数）',
    '超级性能': '超级性能（最高帧数）',
  };
  const tierHintEn = {
    '原生': 'Native (Highest quality)',
    '质量': 'Quality (High quality)',
    '平衡': 'Balanced (Quality & FPS balanced)',
    '性能': 'Performance (Higher FPS)',
    '超级性能': 'Ultra Performance (Highest FPS)',
  };
  const tiers = new Map(variants.map((p) => [p.tierZh, isZh ? (tierHintZh[p.tierZh] || p.tierZh) : (tierHintEn[p.tierZh] || p.tierEn)]));
  const effects = variants.filter((p) => p.tierZh === d.tier);
  const options = (items, selected) => items.map(([value, label]) =>
    `<option value="${esc(value)}" ${value === selected ? 'selected' : ''}>${esc(label)}</option>`).join('');
  const chooser = universal ? `<div class="plib-chooser">
      <label for="plib-tier">${esc(t('preset_tier'))}</label>
      <select id="plib-tier" class="select"><option value="">${esc(t('preset_choose_tier'))}</option>${options([...tiers], d.tier)}</select>
      <label for="plib-effect">${esc(t('preset_effect'))}</label>
      <select id="plib-effect" class="select" ${effects.length ? '' : 'disabled'}>
        <option value="">${esc(t(d.tier ? 'preset_choose_effect' : 'preset_choose_tier_first'))}</option>
        ${options(effects.map((p) => [p.id, isZh ? p.titleZh : p.titleEn]), d.effectId)}
      </select>
    </div>` : '';
  return `<div class="dialog-head"><h2>${esc(t('preset_dlg_t'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <div class="plib-sub">${esc(t('preset_lib_sub', { n: presets.length }))}</div>
      <div class="plib-cats">${catPills}</div>
      <div class="plib-split">
        <div class="plib-list">${listHtml}</div>
        <div class="plib-detail">
          ${notice ? infobar('warn', '', esc(notice)) : ''}
          <div class="preset-title">${esc(title)}</div>
          ${chooser}
          ${pr ? `<div class="preset-meta">${esc(t('preset_author', { author: pr.author }))} · ${esc(summary)}${pr.hasCameraFilters ? ` <span class="plib-tag cf">${esc(t('preset_cf_badge'))}</span>` : ''}</div>` : ''}
          ${pr && pr.hasCameraFilters && !(g && g.status && g.status.cameraFilters) ? infobar('info', '', esc(t('preset_cf_missing'))) : ''}
          ${missing.length ? infobar('warn', t('preset_missing_t'), esc(t('preset_missing_d', { files: missing.join(', ') }))) : ''}
          ${tips ? `<div class="preset-tips">${esc(tips)}</div>` : ''}
          ${g && !g.hasDlssnrIni ? infobar('info', '', esc(t('preset_need_ini'))) : ''}
          <div class="preset-note">${esc(t('preset_keep_note'))}</div>
        </div>
      </div>
    </div>
    <div class="dialog-foot">
      <button class="btn" data-act="plib-export" ${pr ? '' : 'disabled'}>${esc(t(pr && pr.hasCameraFilters ? 'preset_export_zip' : 'preset_export'))}</button>
      <button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button>
      <button class="btn primary" data-act="dlg-ok" ${canApply ? '' : 'disabled'}>${esc(t('preset_ok_btn'))}</button>
    </div>`;
}

function updatesCardHtml() {
  const info = S.info || {};
  const set = info.settings || {};
  const p = pkg();
  const u = S.updates || info.updates || {};
  const lu = u.launcher || {};
  const items = u.items || {};
  const dnr = items.dlssnr || {};
  const orr = items.openrr || {};
  const osr = items.opensr || {};
  const cf = items.cameraFilters || {};
  const rtx = items.rtxRemixMc || {};
  const op = items.optipatcher || {};
  const pr = items.presetsOverlay || {};
  const curVer = u.currentVersion || p.version || '—';

  // Zone 1 status pill (Refined Option B: neutral capsule + 5px Cobalt dot)
  let stCls = 'ok', stHtml = esc(t('upd_st_ok')), stTip = '';
  if (S.updChecking) {
    stCls = 'checking';
    stHtml = `<span class="upd-spinner" aria-hidden="true"></span>${esc(t('upd_st_checking'))}`;
  } else if (lu.available && lu.latest) {
    stCls = 'avail';
    stHtml = `<span class="upd-dot" aria-hidden="true"></span><span>${esc(t('upd_st_avail', { ver: lu.latest }))}</span>`;
  } else if (u.state === 'offline') {
    stCls = 'warn'; stHtml = esc(t('upd_st_offline')); stTip = u.error || '';
  } else if (u.state === 'error') {
    stCls = 'warn'; stHtml = esc(t('upd_st_err')); stTip = u.error || '';
  } else if (!u.checkedAt) {
    stCls = 'checking'; stHtml = esc(t('upd_never'));
  }

  const rawSummary = S.lang === 'zh' ? (lu.summaryZh || lu.summaryEn || '') : (lu.summaryEn || lu.summaryZh || '');
  const strippedSummary = rawSummary.replace(/^(?:预览版[：:]\s*|Pre-release:\s*)/i, '');
  const summary = strippedSummary ? strippedSummary.replace(/^[a-z]/, (c) => c.toUpperCase()) : '';
  const metaText = (lu.available && summary)
    ? summary
    : (u.checkedAt ? t('upd_checked', { time: fmtRelativeTime(u.checkedAt) }) : t('upd_never'));
  const metaTip = (lu.available && rawSummary) ? `v${lu.latest}: ${rawSummary}` : metaText;

  const autoOn = set.autoCheckUpdates !== false;
  const preOn = typeof set.includePrerelease === 'boolean' ? set.includePrerelease : !!info.effectiveIncludePrerelease;
  const updDisabled = S.updChecking || !!S.updBusy || busy();
  const transferButton = (target, action) => S.updTransfer && S.updBusy === target
    ? `data-act="upd-cancel" ${S.updTransfer.cancellable && !S.updTransfer.cancelling ? '' : 'disabled'}`
    : `data-act="${action}" ${updDisabled ? 'disabled' : ''}`;
  const transferLabel = (target, label) => S.updTransfer && S.updBusy === target ? t('cancel') : label;

  const availCount = [dnr, orr, osr, cf, rtx, pr, op].filter((x) => x && x.updateAvailable).length;

  const srcTag = (s) => {
    if (!s) return '';
    const l = String(s).toLowerCase();
    if (l === 'gitlab') return 'GitLab';
    if (l === 'upstream') return 'D-PhoebeFOX';
    if (l === 'theautomatic') return 'TheAutomatic';
    try { return new URL(s).host; } catch { return s; }
  };

  // Zone 3 helper for versioned component rows (mochizuki / OpenRR / CameraFilters / RTX Remix Minecraft)
  const compRow = (key, titleKey, comp, only64) => {
    const srcVal = comp.configuredSource || comp.activeSource || '';
    const sTag = srcTag(srcVal);
    const sfx = sTag ? ` · ${sTag}` : '';
    let metaHtml = '', metaTipStr = '';
    if (!comp.supported) {
      metaTipStr = only64 ? t('upd_op_only64') : '—';
      metaHtml = esc(metaTipStr);
    } else if (comp.sourceError && comp.configuredSource) {
      metaTipStr = comp.sourceError;
      metaHtml = esc(t('upd_src_err') + sfx);
    } else if (comp.updateAvailable && comp.remoteVersion) {
      const curV = comp.activeVersion || comp.bundledVersion || '—';
      metaTipStr = t('upd_comp_avail', { cur: curV, remote: comp.remoteVersion }) + sfx;
      metaHtml = `<span>${esc(curV)} →</span><span class="upd-dot" aria-hidden="true"></span><span class="upd-target">${esc(comp.remoteVersion + sfx)}</span>`;
    } else if (comp.hasOverride) {
      metaTipStr = t('upd_comp_override', { ver: comp.activeVersion || '—' }) + sfx;
      metaHtml = esc(metaTipStr);
    } else {
      metaTipStr = t('upd_comp_bundled', { ver: comp.bundledVersion || '—' }) + sfx;
      metaHtml = esc(metaTipStr);
    }
    let ctl = '';
    if (!comp.supported && !(S.updTransfer && S.updBusy === key)) {
      ctl = `<span class="upd-quiet">${esc(only64 ? t('upd_op_only64') : '—')}</span>`;
    } else {
      const busyThis = S.updBusy === key || S.updBusy === 'all';
      const resetLink = comp.hasOverride ? `<button class="upd-link" data-act="upd-reset" data-target="${key}" ${updDisabled ? 'disabled' : ''}>${esc(t('upd_reset'))}</button>` : '';
      const btnCls = comp.updateAvailable ? 'btn sm' : 'btn sm upd-idle';
      const btnLbl = busyThis ? t('upd_updating') : (comp.updateAvailable ? t('upd_btn') : t('upd_btn_idle'));
      ctl = `${resetLink}<button class="${btnCls}" ${transferButton(key, 'upd-apply')} data-target="${key}">${esc(transferLabel(key, btnLbl))}</button>`;
    }
    return `<div class="upd-item"><div><div class="t">${esc(t(titleKey))}</div><div class="d" title="${esc(metaTipStr)}">${metaHtml}</div></div><div class="upd-item-ctl">${ctl}</div></div>`;
  };

  // Zone 3: Presets overlay row
  const prCount = pr.totalCount || presetsList().length;
  const prRev = pr.activeRevision || 0;
  let prMetaHtml = '', prMetaTip = '';
  if (pr.updateAvailable) {
    prMetaTip = t('upd_pr_avail', { rev: pr.remoteRevision });
    prMetaHtml = `<span>${esc(S.lang === 'zh' ? '新预设' : 'Update')}</span><span class="upd-dot" aria-hidden="true"></span><span class="upd-target">rev ${esc(String(pr.remoteRevision))}</span>`;
  } else if (pr.hasOverride) {
    prMetaTip = t('upd_pr_override', { n: prCount, rev: prRev });
    prMetaHtml = esc(prMetaTip);
  } else {
    prMetaTip = t('upd_pr_meta', { n: prCount, rev: prRev });
    prMetaHtml = esc(prMetaTip);
  }
  const busyPr = S.updBusy === 'presetsOverlay' || S.updBusy === 'all';
  const prReset = pr.hasOverride ? `<button class="upd-link" data-act="upd-reset" data-target="presetsOverlay" ${updDisabled ? 'disabled' : ''}>${esc(t('upd_reset'))}</button>` : '';
  const prBtnCls = pr.updateAvailable ? 'btn sm' : 'btn sm upd-idle';
  const prBtnLbl = busyPr ? t('upd_updating') : (pr.updateAvailable ? t('upd_btn') : t('upd_btn_idle'));

  // Zone 3: OptiPatcher row (placed last)
  let opMetaHtml = '', opMetaTip = '';
  if (!op.supported) {
    opMetaTip = t('upd_op_only64');
    opMetaHtml = esc(opMetaTip);
  } else if (op.updateAvailable) {
    const v = op.remoteVersion || op.remoteSha || '';
    opMetaTip = t('upd_op_avail', { ver: v });
    opMetaHtml = `<span>${esc(S.lang === 'zh' ? '可更新' : 'Update')}</span><span class="upd-dot" aria-hidden="true"></span><span class="upd-target">${esc(v)}</span>`;
  } else if (op.hasOverride) {
    opMetaTip = t('upd_op_override', { date: op.overrideUpdated || 'cached', sha: op.localSha || '' });
    opMetaHtml = esc(opMetaTip);
  } else {
    opMetaTip = t('upd_op_bundled', { sha: op.localSha || '—' });
    opMetaHtml = esc(opMetaTip);
  }

  let opCtl = '';
  if (!op.supported && !(S.updTransfer && S.updBusy === 'optipatcher')) {
    opCtl = `<span class="upd-quiet">${esc(t('upd_op_only64'))}</span>`;
  } else {
    const busyOp = S.updBusy === 'optipatcher' || S.updBusy === 'all';
    const resetLink = op.hasOverride ? `<button class="upd-link" data-act="upd-reset" data-target="optipatcher" ${updDisabled ? 'disabled' : ''}>${esc(t('upd_reset'))}</button>` : '';
    const btnCls = op.updateAvailable ? 'btn sm' : 'btn sm upd-idle';
    const btnLbl = busyOp ? t('upd_updating') : (op.updateAvailable ? t('upd_btn') : t('upd_btn_idle'));
    opCtl = `${resetLink}<button class="${btnCls}" ${transferButton('optipatcher', 'upd-apply')} data-target="optipatcher">${esc(transferLabel('optipatcher', btnLbl))}</button>`;
  }

  // Zone 1 solo primary CTA (Monochrome Ink; Check/Refresh lives cleanly in the section heading)
  const busySelf = S.updBusy === 'launcher';
  const launcherCtl = (busySelf || (lu.available && lu.latest))
    ? `<div class="upd-actions">
        ${busySelf || lu.canSelfUpdate
          ? `<button class="btn sm upd-cta" ${transferButton('launcher', 'upd-self-update')}>${esc(transferLabel('launcher', busySelf ? t('upd_updating') : t('upd_now')))}</button>`
          : `<button class="btn sm upd-cta" data-act="upd-download" data-tag="${esc(lu.tag || '')}">${esc(t('upd_download'))}</button>`}
      </div>`
    : '';

  const allLabel = S.updBusy === 'all'
    ? t('upd_updating')
    : (availCount > 0 ? `${t('upd_all')} (${availCount})` : t('upd_all'));
  const allBtnCls = (!lu.available && availCount > 0) ? 'btn sm upd-cta' : 'btn sm upd-all-pill';

  // Disclosure 1: Update alerts (neutral checkboxes)
  const np = notifyPrefs();
  const alerts = Object.values(np);
  const nOn = alerts.filter(Boolean).length;
  const alertsBadge = nOn === alerts.length ? t('upd_alerts_all') : nOn === 0 ? t('upd_alerts_off') : t('upd_alerts_part', { n: nOn, total: alerts.length });

  // Disclosure 2: Proxy & mirror (optional)
  const savedMode = (set.proxyMode || 'system').toLowerCase();
  const hasMirror = !!(set.githubMirror && set.githubMirror.trim());
  const isCustomProxy = ['http', 'https', 'socks4', 'socks5'].includes(savedMode);
  const proxyTag = isCustomProxy ? savedMode.toUpperCase() : (savedMode === 'direct' ? t('upd_net_direct') : t('upd_net_system'));
  const netCustom = isCustomProxy || hasMirror;
  const netBadge = isCustomProxy && hasMirror
    ? `${proxyTag} · ${t('upd_net_mirror')}`
    : hasMirror ? t('upd_net_mirror') : proxyTag;
  const netBadgeHtml = netCustom
    ? `<span class="upd-conn-dot" aria-hidden="true"></span><span>${esc(netBadge)}</span>`
    : esc(netBadge);

  const pMode = S.netOpen ? (S.proxyModeDraft || savedMode) : savedMode;
  const pHost = S.netOpen ? S.proxyHostDraft : (set.proxyHost || '');
  const pPort = S.netOpen ? S.proxyPortDraft : (set.proxyPort ? String(set.proxyPort) : '');
  const showHostPort = ['http', 'https', 'socks4', 'socks5'].includes(pMode);
  const mirrorVal = S.netOpen ? S.mirrorDraft : (set.githubMirror || '');

  // Disclosure 3: Update sources (advanced)
  const savedCompSrc = set.componentSources || {};
  const savedManifestUrl = set.updateManifestUrl || '';
  const savedDnrSrc = savedCompSrc.dlssnr || '';
  const rawSavedCfSrc = savedCompSrc.cameraFilters || '';
  const savedCfSrc = rawSavedCfSrc.toLowerCase() === 'theautomatic' ? 'https://github.com/TheAutomatic/CameraFilters' : (rawSavedCfSrc.toLowerCase() === 'upstream' ? '' : rawSavedCfSrc);
  const customSrcCount = (savedManifestUrl ? 1 : 0) + (savedDnrSrc ? 1 : 0) + (savedCfSrc ? 1 : 0);
  const srcBadge = customSrcCount > 0 ? t('upd_src_cust', { n: customSrcCount }) : t('upd_src_def');
  const dnrSavedMode = !savedDnrSrc ? '' : (savedDnrSrc.toLowerCase() === 'gitlab' ? 'gitlab' : 'custom');
  const cfSavedMode = !savedCfSrc ? '' : 'custom';
  const mfDraft = S.sourcesOpen ? S.manifestDraft : savedManifestUrl;
  const dnrModeDraft = S.sourcesOpen ? S.dnrSrcModeDraft : dnrSavedMode;
  const dnrCustDraft = S.sourcesOpen ? S.dnrSrcCustomDraft : (dnrSavedMode === 'custom' ? savedDnrSrc : '');
  const cfModeDraft = S.sourcesOpen ? S.cfSrcModeDraft : cfSavedMode;
  const cfCustDraft = S.sourcesOpen ? S.cfSrcCustomDraft : (cfSavedMode === 'custom' ? savedCfSrc : '');
  const dnrSrcOpts = [
    ['', t('upd_src_opt_def')],
    ['gitlab', t('upd_src_opt_gitlab')],
    ['custom', t('upd_src_opt_cust')],
  ];
  const cfSrcOpts = [
    ['', t('upd_src_opt_cf_def')],
    ['custom', t('upd_src_opt_cust')],
  ];

  const chevronSvg = '<svg class="upd-disc-chev" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M6 3.5 10.5 8 6 12.5"/></svg>';
  const proxyOpts = [
    ['system', t('upd_proxy_system')],
    ['direct', t('upd_proxy_direct')],
    ['http', 'HTTP'],
    ['https', 'HTTPS'],
    ['socks4', 'SOCKS4'],
    ['socks5', 'SOCKS5'],
  ];

  return `<div class="settings-group" id="settings-updates">
    <div class="upd-sec-head">
      <div class="lbl">${esc(t('upd_sec'))}</div>
      <button class="btn sm subtle" data-act="upd-check" title="${esc(t('upd_recheck'))}" ${updDisabled ? 'disabled' : ''}>${icon('refresh', 'sm')}${esc(S.updChecking ? t('upd_st_checking') : t('upd_check'))}</button>
    </div>
    <div class="card upd-card">
    <div class="row">${icon('download')}<div>
      <div class="upd-head"><span class="t">${esc(t('upd_ver_lbl'))}</span><span class="upd-cur-ver">v${esc(curVer)}</span><span class="upd-status ${stCls}" title="${esc(stTip)}">${stHtml}</span></div>
      <div class="upd-meta" title="${esc(metaTip)}">${esc(metaText)}</div>
    </div>${launcherCtl ? `<div class="ctl">${launcherCtl}</div>` : ''}</div>
    <div class="row compact">${icon('checkCircle')}<div class="t">${esc(t('upd_auto'))}</div>
      <div class="ctl"><button class="switch" role="switch" aria-checked="${autoOn}" data-act="upd-toggle-auto"><span class="lbl">${esc(autoOn ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>
    <div class="row compact">${icon('layers')}<div class="t">${esc(t('upd_pre'))}</div>
      <div class="ctl"><button class="switch" role="switch" aria-checked="${preOn}" data-act="upd-toggle-pre"><span class="lbl">${esc(preOn ? t('on') : t('off'))}</span><span class="track"><span class="knob"></span></span></button></div></div>
    <div class="upd-subhead"><span>${esc(t('upd_hot_head'))}</span>
      <button class="${allBtnCls}" ${transferButton('all', 'upd-apply-all')}>${icon('refresh', 'sm')}${esc(transferLabel('all', allLabel))}</button></div>
    ${S.updTransfer ? `<div class="upd-item"><label class="d" for="update-download-progress">${esc(t('upd_updating'))}</label>
      <progress id="update-download-progress" ${S.updTransfer.total > 0 ? `max="${S.updTransfer.total}" value="${S.updTransfer.received}"` : ''}></progress></div>` : ''}
    ${compRow('dlssnr', 'upd_dnr_title', dnr, false)}
    ${compRow('openrr', 'upd_orr_title', orr, true)}
    ${compRow('opensr', 'upd_opensr_title', osr, true)}
    ${compRow('cameraFilters', 'upd_cf_title', cf, true)}
    ${compRow('rtxRemixMc', 'upd_rtx_mc_title', rtx, true)}
    <div class="upd-item"><div><div class="t">${esc(t('upd_pr_title'))}</div><div class="d" title="${esc(prMetaTip)}">${prMetaHtml}</div></div><div class="upd-item-ctl">${prReset}<button class="${prBtnCls}" ${transferButton('presetsOverlay', 'upd-apply')} data-target="presetsOverlay">${esc(transferLabel('presetsOverlay', prBtnLbl))}</button></div></div>
    <div class="upd-item"><div><div class="t">${esc(t('upd_op_title'))}</div><div class="d" title="${esc(opMetaTip)}">${opMetaHtml}</div></div><div class="upd-item-ctl">${opCtl}</div></div>
    <button class="upd-disc-toggle" id="btn-upd-alerts" data-act="upd-alerts-toggle" aria-expanded="${S.alertsOpen}">
      <span class="upd-disc-lbl">${chevronSvg}<span>${esc(t('upd_alerts_lbl'))}</span></span>
      <span class="upd-disc-badge">${esc(alertsBadge)}</span>
    </button>
    ${S.alertsOpen ? `<div class="upd-disc-body" id="upd-alerts-body">
      <div class="upd-alert-grid">
        <label class="upd-alert-chk"><input type="checkbox" data-notify="launcher" ${np.launcher ? 'checked' : ''}><span>${esc(t('upd_al_launcher'))}</span></label>
        <label class="upd-alert-chk"><input type="checkbox" data-notify="data" ${np.data ? 'checked' : ''}><span>${esc(t('upd_al_data'))}</span></label>
        <label class="upd-alert-chk"><input type="checkbox" data-notify="dlssnr" ${np.dlssnr ? 'checked' : ''}><span>${esc(t('upd_al_dlssnr'))}</span></label>
        <label class="upd-alert-chk"><input type="checkbox" data-notify="openrr" ${np.openrr ? 'checked' : ''}><span>${esc(t('upd_al_openrr'))}</span></label>
        <label class="upd-alert-chk"><input type="checkbox" data-notify="opensr" ${np.opensr ? 'checked' : ''}><span>${esc(t('upd_opensr_title'))}</span></label>
        <label class="upd-alert-chk"><input type="checkbox" data-notify="cameraFilters" ${np.cameraFilters ? 'checked' : ''}><span>${esc(t('upd_al_cf'))}</span></label>
      </div>
      <div class="upd-disc-hint">${esc(t('upd_alerts_hint'))}</div>
    </div>` : ''}
    <button class="upd-disc-toggle" id="btn-upd-net" data-act="upd-net-toggle" aria-expanded="${S.netOpen}">
      <span class="upd-disc-lbl">${chevronSvg}<span>${esc(t('upd_net_lbl'))}</span></span>
      <span class="upd-disc-badge ${netCustom ? 'on' : ''}">${netBadgeHtml}</span>
    </button>
    ${S.netOpen ? `<div class="upd-disc-body" id="upd-net-body">
      <div class="upd-sub-lbl">${esc(t('upd_proxy_lbl'))}</div>
      <div class="upd-proxy-row">
        <select class="select sm" id="upd-proxy-mode" aria-label="${esc(t('upd_proxy_lbl'))}">
          ${proxyOpts.map(([v, l]) => `<option value="${v}" ${pMode === v ? 'selected' : ''}>${esc(l)}</option>`).join('')}
        </select>
        ${showHostPort ? `
          <input class="input mono host" id="upd-proxy-host" spellcheck="false" placeholder="127.0.0.1" value="${esc(pHost)}">
          <span class="upd-proxy-sep">:</span>
          <input class="input mono port" id="upd-proxy-port" spellcheck="false" maxlength="5" inputmode="numeric" placeholder="7890" value="${esc(pPort)}">
        ` : ''}
        <button class="btn sm" data-act="upd-proxy-save">${esc(t('upd_proxy_save'))}</button>
      </div>
      <div class="upd-net-div"></div>
      <div class="upd-sub-lbl">${esc(t('upd_mirror_lbl'))}</div>
      <div class="upd-mirror-row">
        <input class="input mono" id="upd-mirror" spellcheck="false" placeholder="${esc(t('upd_mirror_ph'))}" value="${esc(mirrorVal)}">
        <button class="btn sm" data-act="upd-mirror-save">${esc(t('upd_mirror_save'))}</button>
        ${(hasMirror || mirrorVal) ? `<button class="btn sm subtle" data-act="upd-mirror-clear">${esc(t('upd_mirror_clear'))}</button>` : ''}
      </div>
      <div class="upd-disc-hint">${esc(t('upd_net_hint'))}</div>
    </div>` : ''}
    <button class="upd-disc-toggle" id="btn-upd-src" data-act="upd-src-toggle" aria-expanded="${S.sourcesOpen}">
      <span class="upd-disc-lbl">${chevronSvg}<span>${esc(t('upd_src_lbl'))}</span></span>
      <span class="upd-disc-badge ${customSrcCount ? 'on' : ''}">${esc(srcBadge)}</span>
    </button>
    ${S.sourcesOpen ? `<div class="upd-disc-body" id="upd-src-body">
      <div class="upd-sub-lbl">${esc(t('upd_src_manifest_lbl'))}</div>
      <div class="upd-mirror-row">
        <input class="input mono" id="upd-src-manifest" spellcheck="false" placeholder="${esc(t('upd_src_manifest_ph'))}" value="${esc(mfDraft)}">
      </div>
      <div class="upd-net-div"></div>
      <div class="upd-sub-lbl">${esc(t('upd_src_dnr_lbl'))}</div>
      <div class="upd-mirror-row">
        <select class="select sm" id="upd-src-dnr-mode" aria-label="${esc(t('upd_src_dnr_lbl'))}">
          ${dnrSrcOpts.map(([v, l]) => `<option value="${v}" ${dnrModeDraft === v ? 'selected' : ''}>${esc(l)}</option>`).join('')}
        </select>
      </div>
      ${dnrModeDraft === 'custom' ? `<div class="upd-mirror-row" style="margin-top:6px"><input class="input mono" id="upd-src-dnr-custom" spellcheck="false" placeholder="https://github.com/owner/DLSSNR-AMD" value="${esc(dnrCustDraft)}"></div>` : ''}
      <div class="upd-net-div"></div>
      <div class="upd-sub-lbl">${esc(t('upd_src_cf_lbl'))}</div>
      <div class="upd-mirror-row">
        <select class="select sm" id="upd-src-cf-mode" aria-label="${esc(t('upd_src_cf_lbl'))}">
          ${cfSrcOpts.map(([v, l]) => `<option value="${v}" ${cfModeDraft === v ? 'selected' : ''}>${esc(l)}</option>`).join('')}
        </select>
      </div>
      ${cfModeDraft === 'custom' ? `<div class="upd-mirror-row" style="margin-top:6px"><input class="input mono" id="upd-src-cf-custom" spellcheck="false" placeholder="https://github.com/owner/CameraFilters" value="${esc(cfCustDraft)}"></div>` : ''}
      <div class="upd-mirror-row" style="margin-top:10px">
        <button class="btn sm" data-act="upd-src-save" ${updDisabled ? 'disabled' : ''}>${esc(t('upd_src_save'))}</button>
        ${customSrcCount > 0 ? `<button class="btn sm subtle" data-act="upd-src-reset" ${updDisabled ? 'disabled' : ''}>${esc(t('upd_src_reset'))}</button>` : ''}
      </div>
      <div class="upd-disc-hint">${esc(t(savedManifestUrl && !u.configuredManifestUrl ? 'upd_src_manifest_invalid' : 'upd_src_hint'))}</div>
    </div>` : ''}
  </div></div>`;
}

function settingsHtml() {
  const info = S.info || {};
  const p = pkg();
  const m = info.model || {};
  const dl = info.dlssd || {};
  const hasOpenRr = !!(p.openrr && p.openrr.available);
  const hasOpenSr = !!(p.opensr && p.opensr.available);
  const hasCameraFilters = !!(p.cameraFilters && p.cameraFilters.available);
  const hasRtxMc = !!(p.rtxRemixMc && p.rtxRemixMc.available);
  const mc = (k) => `<span class="mstat ${m[k] || 'missing'}">${icon(m[k] === 'ok' ? 'checkCircle' : m[k] === 'bad' ? 'error' : 'info')}${k === 'aardwold' ? 'CC_SILVER_AARDWOLD' : 'CC_SMALL_FP8'} · ${esc(t('mc_' + (m[k] || 'missing')))}</span>`;
  const dc = hasOpenRr ? `<span class="mstat ${dl.cached ? 'ok' : 'missing'}">${icon(dl.cached ? 'checkCircle' : 'info')}nvngx_dlssd.dll · ${esc(t(dl.cached ? 'mc_ok' : 'mc_missing'))}</span>` : '';
  const seg = (act, cur, items) => `<div class="seg">${items.map(([v, l]) => `<button class="${cur === v ? 'on' : ''}" data-act="${act}" data-v="${v}">${esc(l)}</button>`).join('')}</div>`;
  return `<div class="dialog-head"><h2>${esc(t('settings'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <div class="card settings-brand">
        <img class="settings-logo" src="${esc(logoSrc)}" alt="RedOtter"/>
        <div class="settings-brand-meta">
          <div class="settings-brand-title">RedOtter${p.version ? ` <span class="settings-brand-ver">v${esc(p.version)}</span>` : ''}</div>
          <div class="settings-brand-sub">${esc(t('set_prev'))} · ${esc(t('set_author'))} · Linux ${esc(p.arch || 'x86_64')}</div>
          <div class="settings-brand-lic">${esc(t('set_license'))}</div>
        </div>
      </div>
      <div class="settings-group"><div class="lbl">${esc(t('set_appearance'))}</div><div class="card">
        <div class="row">${icon('globe')}<div class="t">${esc(t('set_lang'))}</div><div class="ctl">${seg('set-lang', S.lang, [['zh', '中文'], ['en', 'English']])}</div></div>
        <div class="row">${icon('theme')}<div class="t">${esc(t('set_theme'))}</div><div class="ctl">${seg('set-theme', S.themePref, [['light', t('light')], ['dark', t('dark')], ['system', t('system')]])}</div></div>
      </div></div>
      ${updatesCardHtml()}
      <div class="settings-group"><div class="lbl">${esc(t('set_pkg'))}</div><div class="card"><dl class="kv">
        <dt>${esc(t('set_ver'))}</dt><dd>${esc(p.version || '—')}</dd>
        <dt>${esc(t('set_arch'))}</dt><dd>Linux ${esc(p.arch)} · ${esc(t('bits', { b: p.bits }))}</dd>
        <dt>${esc(t('set_up'))}</dt><dd>${esc(p.upstreamVersion || '—')}</dd>
        ${hasOpenRr ? `<dt>${esc(t('set_openrr'))}</dt><dd>${esc(p.openrr.version || '0.1.7.1plus6')}${p.optipatcher ? ' · OptiPatcher' : ''}</dd>` : ''}
        ${hasOpenSr ? `<dt>${esc(t('upd_opensr_title'))}</dt><dd>${esc(p.opensr.version || '—')}</dd>` : ''}
        ${hasCameraFilters ? `<dt>${esc(t('set_cf'))}</dt><dd>${esc(p.cameraFilters.version || '2.0.0')}</dd>` : ''}
        ${hasRtxMc ? `<dt>${esc(t('set_rtx_mc'))}</dt><dd>${esc(p.rtxRemixMc.version || '0.2.0-amd.1')}</dd>` : ''}
        <dt>${esc(t('set_path'))}</dt><dd title="${esc(p.root || '')}">${esc(p.root || '—')}</dd>
        <dt>${esc(t('set_model'))}</dt><dd class="wrap">${mc('small')}${mc('aardwold')}${dc}</dd>
      </dl></div></div>
      <div class="settings-group"><div class="lbl">${esc(t('set_int'))}</div><div class="card">
        <div class="row">${icon('menu')}<div><div class="t">${esc(t('set_desktop'))}</div><div class="d">${esc(t('set_desktop_d'))}</div></div>
          <div class="ctl">${info.desktopInstalled ? `<button class="btn sm" data-act="desktop-remove">${esc(t('remove'))}</button>` : `<button class="btn sm" data-act="desktop-add" ${p.ok ? '' : 'disabled'}>${esc(t('add'))}</button>`}</div></div>
        <div class="row">${icon('folder')}<div><div class="t">${esc(t('set_pkg'))}</div><div class="d">${esc(p.root || '')}</div></div>
          <div class="ctl"><button class="btn sm" data-act="open-package" ${p.ok ? '' : 'disabled'}>${esc(t('open'))}</button></div></div>
        <div class="row">${icon('power')}<div><div class="t">${esc(t('set_quit'))}</div><div class="d">${esc(t('set_quit_d'))}</div></div>
          <div class="ctl"><button class="btn sm" data-act="quit" ${busy() ? 'disabled' : ''}>${esc(t('quit'))}</button></div></div>
      </div></div>
    </div>
    <div class="dialog-foot"><span class="grow fb-foot-path">${esc(t('notice'))}</span><button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button></div>`;
}

async function loadProfiles(gid) {
  try {
    const r = await api('/api/profiles' + (gid ? '?id=' + encodeURIComponent(gid) : ''));
    if (r && r.profiles) {
      S.profiles = r.profiles;
      S.profileSels = r.selections || { dlssnr: '', camerafilters: '', optiscaler: '' };
      S.profilesForId = gid || null;
      renderDetail();
    }
  } catch (e) { /* keep old */ }
}

async function fetchDownload(url, fallbackName) {
  const res = await fetch(url, { headers: { 'X-NR-Token': TOKEN }, cache: 'no-store' });
  if (!res.ok) {
    let data = null;
    try { data = await res.json(); } catch (e) { /* empty */ }
    throw new ApiError((data && data.error) || 'http', (data && data.message) || res.statusText, res.status, data);
  }
  const blob = await res.blob();
  const a = document.createElement('a');
  const objUrl = URL.createObjectURL(blob);
  a.href = objUrl;
  a.download = fallbackName;
  document.body.appendChild(a);
  try { a.click(); } finally { a.remove(); setTimeout(() => URL.revokeObjectURL(objUrl), 2000); }
}

function shareCodeHtml(d) {
  const tab = d.tab || 'import';
  const g = d.game;
  const pv = d.preview;
  let body = '';
  if (tab === 'import') {
    const changesHtml = (pv && Array.isArray(pv.changes) && pv.changes.length)
      ? `<pre class="sc-pre">${esc(pv.changes.slice(0, 60).map((c) => `${c.scope} · ${c.section}.${c.key}: ${c.old || '(unset)'} → ${c.new}`).join('\n'))}</pre>`
      : '';
    body = `
      <textarea class="sc-textarea" id="sc-input" placeholder="${esc(t('sc_ph'))}">${esc(d.input || '')}</textarea>
      <div style="display:flex;gap:8px;margin-top:8px">
        <button class="btn" data-act="sc-preview">${esc(t('sc_preview'))}</button>
        <button class="btn primary" data-act="sc-apply" ${pv && g ? '' : 'disabled'}>${esc(t('sc_apply'))}</button>
      </div>
      ${pv ? `<div class="sc-preview-card">
        <div><b>${esc(pv.kind || '')}</b>${pv.gameTag ? ' · ' + esc(pv.gameTag) : ''}${pv.note ? ' · ' + esc(pv.note) : ''}</div>
        <div style="color:var(--muted);margin-top:4px">${esc(S.lang === 'zh' ? pv.summaryZh : pv.summaryEn)}</div>
        ${changesHtml}
      </div>` : ''}`;
  } else {
    body = `
      <div style="display:flex;flex-direction:column;gap:8px">
        <label class="check"><input type="checkbox" id="sc-inc-nr" ${d.incNr ? 'checked' : ''} ${g && g.hasDlssnrIni ? '' : 'disabled'}>${esc(t('sc_inc_nr'))}</label>
        <label class="check"><input type="checkbox" id="sc-inc-cf" ${d.incCf ? 'checked' : ''} ${g && g.hasCameraFiltersIni ? '' : 'disabled'}>${esc(t('sc_inc_cf'))}</label>
        <input class="input" id="sc-note" maxlength="60" placeholder="${esc(t('sc_note_ph'))}" value="${esc(d.note || '')}">
        <div style="display:flex;gap:8px">
          <button class="btn primary" data-act="sc-generate" ${g ? '' : 'disabled'}>${esc(t('sc_generate'))}</button>
          ${d.exported ? `<button class="btn" data-act="copy" data-text="${esc(d.exported)}">${esc(t('copy'))}</button>` : ''}
        </div>
        ${d.exported ? `<textarea class="sc-textarea" readonly>${esc(d.exported)}</textarea>` : ''}
      </div>`;
  }
  return `<div class="dialog-head"><h2>${esc(t('sc_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <div class="modal-tabs">
        <button class="modal-tab ${tab === 'import' ? 'on' : ''}" data-act="sc-tab" data-tab="import">${esc(t('sc_tab_imp'))}</button>
        <button class="modal-tab ${tab === 'export' ? 'on' : ''}" data-act="sc-tab" data-tab="export">${esc(t('sc_tab_exp'))}</button>
      </div>
      ${body}
    </div>
    <div class="dialog-foot"><button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button></div>`;
}

function workshopHtml(d) {
  const tab = d.tab || 'browse';
  const g = d.game;
  const zh = S.lang === 'zh';
  const items = Array.isArray(d.presets) ? d.presets : [];
  const tagGroups = (d.tagsDoc && Array.isArray(d.tagsDoc.groups)) ? d.tagsDoc.groups : [];
  const tagOpts = tagGroups.flatMap((grp) => grp.tags || []).map((tg) =>
    `<option value="${esc(tg.id)}" ${d.tag === tg.id ? 'selected' : ''}>${esc(zh ? tg.labelZh : tg.labelEn)}</option>`
  ).join('');
  let body = '';
  if (tab === 'browse') {
    const listHtml = d.loading
      ? '<div class="fb-empty"><span class="spinner" style="display:inline-block"></span></div>'
      : (!items.length ? `<div class="fb-empty">${esc(t('ws_empty'))}</div>` : items.map((p) => {
          const disp = zh ? (p.gameNameZh || p.gameName || p.exe) : (p.gameNameEn || p.gameName || p.exe);
          const badge = zh ? p.scopeBadgeZh : p.scopeBadgeEn;
          const sum = zh ? p.summaryZh : p.summaryEn;
          const tagsHtml = (p.tags || []).map((tg) => `<span class="ws-tag">${esc(tg)}</span>`).join('');
          return `<div class="ws-item">
            <div class="ws-meta">
              <div class="ws-title"><span>#${esc(p.id)} · ${esc(disp)}</span>${badge ? `<span class="ws-badge">${esc(badge)}</span>` : ''}${p.note ? `<span class="tag">${esc(p.note)}</span>` : ''}</div>
              <div class="ws-sub">${esc(sum)}</div>
              <div class="ws-tags">${tagsHtml}${p.hardware && p.hardware.gpu ? `<span class="ws-tag">${esc(p.hardware.gpu)}</span>` : ''}</div>
            </div>
            <div class="ws-actions">
              <button class="btn sm primary" data-act="ws-apply" data-code="${esc(p.code)}" ${g && !busy() ? '' : 'disabled'}>${esc(t('ws_apply'))}</button>
              <button class="btn sm" data-act="copy" data-text="${esc(p.code)}">${esc(t('ws_copy_code'))}</button>
            </div>
          </div>`;
        }).join(''));
    body = `<div class="ws-toolbar">
        <input class="input" id="ws-q" placeholder="${esc(t('ws_search_ph'))}" value="${esc(d.q || '')}">
        <select class="select" id="ws-kind">
          <option value="">${esc(t('ws_all_kinds'))}</option>
          <option value="dlssnr-mz5" ${d.kind === 'dlssnr-mz5' ? 'selected' : ''}>MZ5 (NR)</option>
          <option value="dlssnr-mz6" ${d.kind === 'dlssnr-mz6' ? 'selected' : ''}>MZ6 (NR)</option>
          <option value="dlssnr-cf-mz6" ${d.kind === 'dlssnr-cf-mz6' ? 'selected' : ''}>MZ6 (NR+CF)</option>
          <option value="camerafilters-mz6" ${d.kind === 'camerafilters-mz6' ? 'selected' : ''}>MZ6 (CF)</option>
        </select>
        <select class="select" id="ws-tag"><option value="">${esc(t('ws_all_tags'))}</option>${tagOpts}</select>
        <label class="check"><input type="checkbox" id="ws-cur-game" ${d.curOnly ? 'checked' : ''} ${g ? '' : 'disabled'}>${esc(t('ws_cur_game'))}</label>
        <button class="btn sm" data-act="ws-refresh">${esc(t('ws_refresh'))}</button>
      </div>
      <div class="ws-list">${listHtml}</div>`;
  } else {
    body = d.relayAvailable
      ? `<div style="display:flex;flex-direction:column;gap:8px">
          <textarea class="sc-textarea" id="ws-pub-code" placeholder="${esc(t('sc_ph'))}">${esc(d.pubCode || '')}</textarea>
          <input class="input" id="ws-pub-name" placeholder="${esc(g ? g.name : '')}" value="${esc(d.pubName || (g ? g.name : ''))}">
          <select class="select" id="ws-pub-tag"><option value="">${esc(t('ws_all_tags'))}</option>${tagOpts}</select>
          <div style="display:flex;gap:8px">
            <button class="btn primary" data-act="ws-publish" ${g ? '' : 'disabled'}>${esc(t('ws_pub_btn'))}</button>
          </div>
        </div>`
      : `<div class="fb-empty">${esc(t('ws_pub_unavail'))}</div>`;
  }
  return `<div class="dialog-head"><h2>${esc(t('ws_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <div class="modal-tabs">
        <button class="modal-tab ${tab === 'browse' ? 'on' : ''}" data-act="ws-tab" data-tab="browse">${esc(t('ws_tab_browse'))}</button>
        <button class="modal-tab ${tab === 'publish' ? 'on' : ''}" data-act="ws-tab" data-tab="publish">${esc(t('ws_tab_pub'))}</button>
      </div>
      ${body}
    </div>
    <div class="dialog-foot"><span class="grow fb-foot-path">${esc(items.length + (d.total ? ' / ' + d.total : ''))}</span><button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button></div>`;
}

function hotkeysHtml(d) {
  const zh = S.lang === 'zh';
  const specs = Array.isArray(d.specs) ? d.specs : [];
  const vals = d.values || {};
  const rows = specs.map((sp) => {
    const mk = sp.section + '|' + sp.key;
    return `<div class="hk-row">
      <div><div class="ht">${esc(zh ? sp.titleZh : sp.titleEn)}</div><div class="hd">${esc(zh ? sp.descZh : sp.descEn)}</div></div>
      <input class="input hk-input" data-hk-key="${esc(mk)}" value="${esc(vals[mk] != null ? vals[mk] : sp.default)}" autocomplete="off" spellcheck="false">
    </div>`;
  }).join('');
  return `<div class="dialog-head"><h2>${esc(t('hk_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <p style="font-size:12px;color:var(--muted);margin:0 0 10px">${esc(t('hk_hint'))}</p>
      <div class="hk-list">
        <div class="hk-row"><div><div class="ht">${esc(t('hk_opti_ro'))}</div><div class="hd">[Menu] ShortcutKey · OptiScaler.ini</div></div>
          <input class="input hk-input" readonly value="${esc(d.optiMenuKey || 'Insert')}"></div>
        ${rows}
      </div>
    </div>
    <div class="dialog-foot">
      <button class="btn" data-act="hk-reset">${esc(t('hk_reset'))}</button>
      <span class="grow"></span>
      <button class="btn" data-act="dlg-cancel">${esc(t('cancel'))}</button>
      <button class="btn" data-act="hk-save" data-tpl="1">${esc(t('hk_save_tpl'))}</button>
      <button class="btn primary" data-act="hk-save" data-tpl="0" ${d.hasGameIni ? '' : 'disabled'}>${esc(t('hk_save'))}</button>
    </div>`;
}

function cfFeedbackHtml(d) {
  return `<div class="dialog-head"><h2>${esc(t('cf_fb_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <p style="font-size:12px;color:var(--muted);margin:0 0 10px">${esc(t('cf_fb_hint'))}</p>
      <div style="display:flex;gap:8px;flex-wrap:wrap;margin-bottom:8px">
        <label class="btn sm">${esc(t('cf_fb_pick'))}<input type="file" id="cf-fb-file" accept=".txt" hidden></label>
        <label class="btn sm">${esc(t('cf_fb_hlsl'))}<input type="file" id="cf-hlsl-files" accept=".hlsl" multiple hidden></label>
        <button class="btn sm primary" data-act="cf-fb-run">${esc(t('cf_fb_analyze'))}</button>
        ${d.summary ? `<button class="btn sm" data-act="copy" data-text="${esc(d.summary)}">${esc(t('copy'))}</button>` : ''}
      </div>
      ${d.hlslNames && d.hlslNames.length ? `<div style="font-size:11.5px;color:var(--muted);margin-bottom:6px">HLSL: ${esc(d.hlslNames.length)} file(s)</div>` : ''}
      <textarea class="sc-textarea" id="cf-fb-text" placeholder="${esc(t('cf_fb_ph'))}">${esc(d.text || '')}</textarea>
      ${d.summary ? `<pre class="sc-pre">${esc(d.summary)}</pre>` : ''}
    </div>
    <div class="dialog-foot"><button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button></div>`;
}

function cfPresetsHtml(d) {
  const cands = Array.isArray(d.candidates) ? d.candidates : [];
  const rows = Array.isArray(d.presets) ? d.presets : [];
  const selRow = rows[d.selIdx || 0] || null;
  const preview = selRow
    ? '[Preset]\nName=' + selRow.Name + '\n' + Object.keys(selRow).filter((k) => k !== 'Name').map((k) => k + '=' + selRow[k]).join('\n')
    : t('cf_pr_empty');
  return `<div class="dialog-head"><h2>${esc(t('cf_pr_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <p style="font-size:12px;color:var(--muted);margin:0 0 8px">${esc(t('cf_pr_hint'))}</p>
      <div class="cf-preset-row">
        <input class="input mono" id="cf-pr-path" value="${esc(d.path || '')}" placeholder="/path/to/CameraFilters/presets.ini" style="flex:1">
        <button class="btn sm" data-act="cf-pr-refresh">${esc(t('cf_pr_refresh'))}</button>
      </div>
      ${cands.length > 1 ? `<div style="font-size:11px;color:var(--muted);margin-bottom:6px">${cands.map((c) => `<button class="upd-link" data-act="cf-pr-pick-path" data-path="${esc(c)}">${esc(c)}</button>`).join(' ')}</div>` : ''}
      <div class="cf-preset-row">
        <select class="select" id="cf-pr-sel" ${rows.length ? '' : 'disabled'}>
          ${rows.length ? rows.map((r, i) => `<option value="${i}" ${i === (d.selIdx || 0) ? 'selected' : ''}>${esc(r.Name)}</option>`).join('') : `<option value="">${esc(t('cf_pr_empty'))}</option>`}
        </select>
        <label class="btn sm primary">${esc(t('cf_pr_import'))}<input type="file" id="cf-pr-file" accept=".ini" hidden></label>
        <button class="btn sm" data-act="cf-pr-export" ${selRow ? '' : 'disabled'}>${esc(t('cf_pr_export'))}</button>
      </div>
      <pre class="sc-pre">${esc(preview)}</pre>
    </div>
    <div class="dialog-foot"><button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button></div>`;
}

function diagnosticsHtml(d) {
  const zh = S.lang === 'zh';
  const hw = d.hardware || (S.info && S.info.hardware) || {};
  const findings = Array.isArray(d.findings) ? d.findings : [];
  const itemsHtml = d.loading
    ? '<div class="fb-empty"><span class="spinner" style="display:inline-block"></span></div>'
    : findings.map((f) => `<div class="diag-item ${esc(f.severity || 'info')}">
        <div class="dt">${esc(zh ? f.titleZh : f.titleEn)}</div>
        <div class="dd">${esc(zh ? f.detailZh : f.detailEn)}</div>
        ${f.evidence ? `<pre class="diag-ev">${esc(f.evidence)}</pre>` : ''}
      </div>`).join('');
  return `<div class="dialog-head"><h2>${esc(t('diag_title'))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="dialog-body">
      <div class="diag-hw">
        <span><b>GPU:</b> ${esc(hw.primaryGpu || 'unknown')} (${esc(hw.arch || 'unknown')})</span>
        <span><b>Mesa:</b> ${esc(hw.mesaVersion || 'unknown')}</span>
        <span><b>CPU:</b> ${esc(hw.cpu || 'unknown')}</span>
        <span><b>RAM:</b> ${esc((hw.memoryGb || 0) + ' GB')}</span>
      </div>
      <div class="diag-list">${itemsHtml}</div>
      ${d.packedPath ? `<div class="sc-preview-card"><b>${esc(t('diag_packed'))}:</b> ${esc(d.packedPath)} <button class="btn sm" style="margin-left:8px" data-act="open-logs" data-path="${esc(d.packedPath)}">${esc(t('open_logs'))}</button></div>` : ''}
    </div>
    <div class="dialog-foot">
      <button class="btn" data-act="diag-refresh">${esc(t('diag_refresh'))}</button>
      <span class="grow"></span>
      <button class="btn primary" data-act="diag-pack" ${d.game ? '' : 'disabled'}>${esc(t('diag_pack'))}</button>
      <button class="btn" data-act="dlg-cancel">${esc(t('close'))}</button>
    </div>`;
}

function browseHtml(d) {
  const r = d.res;
  const isFile = d.mode === 'model' || d.mode === 'dlssd';
  const titleKey = d.mode === 'dlssd' ? 'fb_dlssd' : d.mode === 'model' ? 'fb_model' : 'fb_dir';
  const placeIcon = { home: 'home', downloads: 'download', desktop: 'monitor', documents: 'file', steam: 'gamepad', drive: 'drive' };
  const places = (r ? r.places : []).map((pl) => `<button class="fb-place" data-act="fb-go" data-path="${esc(pl.path)}" title="${esc(pl.path)}">${icon(placeIcon[pl.key] || 'folder')}<span>${esc(pl.key === 'steam' || pl.key === 'drive' ? (pl.path.split('/').filter(Boolean).slice(-3).join('/')) : t('pl_' + pl.key))}</span></button>`).join('');
  let rows = '';
  if (!r) rows = '<div class="fb-empty"><span class="spinner" style="display:inline-block"></span></div>';
  else if (r.error) rows = `<div class="fb-empty">${esc(r.error)}</div>`;
  else if (!r.entries.length) rows = `<div class="fb-empty">${esc(t(isFile ? 'fb_noitems' : 'fb_empty'))}</div>`;
  else rows = r.entries.map((e) => `<button class="fb-row ${e.dir ? 'dir' : ''} ${d.sel === e.name ? 'sel' : ''} ${!e.dir && d.mode === 'dir' ? 'muted' : ''}" data-act="fb-item" data-name="${esc(e.name)}" data-dir="${e.dir ? 1 : 0}">${icon(e.dir ? 'folder' : e.exe ? 'exe' : 'file')}<span class="nm">${esc(e.name)}</span><span class="sz">${e.dir ? '' : esc(fmtSize(e.size))}</span></button>`).join('');
  const canPick = d.mode === 'dir' ? !!r : !!d.sel;
  return `<div class="dialog-head"><h2>${esc(t(titleKey))}</h2><button class="icon-btn sm" data-act="dlg-cancel" aria-label="${esc(t('close'))}">${icon('x')}</button></div>
    <div class="fb"><div class="fb-places">${places}</div>
      <div class="fb-main"><div class="fb-bar"><button class="btn sm" data-act="fb-up" ${r && r.parent ? '' : 'disabled'} title="${esc(t('fb_up'))}">${icon('up', 'sm')}</button>
        <input class="input mono" id="fb-path" spellcheck="false" value="${esc(r ? r.path : d.path || '')}">
        <button class="btn sm" data-act="fb-path-go">${esc(t('fb_go'))}</button></div>
        <div class="fb-list" id="fb-list">${rows}</div></div></div>
    <div class="dialog-foot"><label class="check"><input type="checkbox" id="fb-hidden" ${d.hidden ? 'checked' : ''}>${esc(t('fb_hidden'))}</label><span class="grow"></span>
      <button class="btn" data-act="dlg-cancel">${esc(t('cancel'))}</button>
      <button class="btn primary" data-act="fb-pick" ${canPick ? '' : 'disabled'}>${esc(t(d.mode === 'dir' ? 'fb_selDir' : 'fb_select'))}</button></div>`;
}

async function browse(d, path) {
  d.res = null; d.sel = null; renderDialog();
  try {
    d.res = await api(`/api/browse?mode=${d.mode}&hidden=${d.hidden ? 1 : 0}&path=${encodeURIComponent(path || '')}`);
  } catch (e) { d.res = { path: path || '', entries: [], places: [], error: errText(e) }; }
  if (S.dialog === d) renderDialog();
}
function openBrowser(mode, start, onPick) {
  const d = { type: 'browse', mode, hidden: false, res: null, sel: null, onPick };
  openDialog(d);
  browse(d, start);
}

/* ------------------------------------------------------------------------------------------ toast */
let toastTimer = null;
function toast(text, bad) {
  const root = $('#toast-root');
  root.innerHTML = `<div class="toast ${bad ? 'bad' : ''}">${icon(bad ? 'error' : 'checkCircle')}<span>${esc(text)}</span></div>`;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { root.innerHTML = ''; }, 2600);
}

/* ------------------------------------------------------------------------------------------- data */
async function loadInfo() {
  S.info = await api('/api/info');
  const s = S.info.settings || {};
  S.lang = OPT.lang || s.lang || S.info.defaultLang || 'en';
  S.themePref = OPT.theme || s.theme || 'system';
  S.updates = S.info.updates || null;
  S.mirrorDraft = s.githubMirror || '';
  S.proxyModeDraft = s.proxyMode || 'system';
  S.proxyHostDraft = s.proxyHost || '';
  S.proxyPortDraft = s.proxyPort ? String(s.proxyPort) : '';
  const cs = s.componentSources || {};
  S.manifestDraft = s.updateManifestUrl || '';
  S.dnrSrcModeDraft = !cs.dlssnr ? '' : (cs.dlssnr.toLowerCase() === 'gitlab' ? 'gitlab' : 'custom');
  S.dnrSrcCustomDraft = S.dnrSrcModeDraft === 'custom' ? cs.dlssnr : '';
  const normCf = (cs.cameraFilters || '').toLowerCase() === 'theautomatic' ? 'https://github.com/TheAutomatic/CameraFilters' : (cs.cameraFilters || '');
  S.cfSrcModeDraft = (!normCf || normCf.toLowerCase() === 'upstream') ? '' : 'custom';
  S.cfSrcCustomDraft = S.cfSrcModeDraft === 'custom' ? normCf : '';
  applyTheme();
}
async function checkUpdates(force, silent) {
  if (S.updChecking) return;
  S.updChecking = true;
  if (S.dialog && S.dialog.type === 'settings') renderDialog();
  try {
    const r = await api('/api/updates/check', { force: !!force });
    S.updates = r.updates || null;
    if (S.info) S.info.updates = S.updates;
    renderUpdatePill();
    renderDetail();
    if (!silent) {
      const lu = S.updates && S.updates.launcher;
      if (S.updates && (S.updates.state === 'offline' || S.updates.state === 'error')) {
        toast(S.updates.error || t('upd_st_offline'), true);
      } else if (lu && lu.available && lu.latest) {
        toast(t('upd_toast_avail', { ver: lu.latest }));
      } else {
        toast(t('upd_toast_ok'));
      }
    }
  } catch (e) {
    if (!silent) toast(errText(e), true);
  } finally {
    S.updChecking = false;
    if (S.dialog && S.dialog.type === 'settings') renderDialog();
  }
}
async function loadGames(refresh) {
  S.scanning = true; const b = $('#btn-rescan'); if (b) b.classList.add('spin');
  try {
    const r = await api('/api/games' + (refresh ? '?refresh=1' : ''));
    S.games = r.games; S.loaded = true;
    if (!S.selId || !S.games.some((g) => g.id === S.selId)) {
      const want = OPT.select && S.games.find((g) => g.id === OPT.select || g.name === OPT.select);
      S.selId = want ? want.id : (S.games[0] ? S.games[0].id : null);
      OPT.select = null;
    }
  } finally {
    S.scanning = false; const b2 = $('#btn-rescan'); if (b2) b2.classList.remove('spin');
  }
  renderLibrary(); renderDetail(); renderStatus();
  if (S.selId) loadProfiles(S.selId);
}
async function refreshGame(id) {
  try {
    const r = await api('/api/game?refresh=1&id=' + encodeURIComponent(id));
    const i = S.games.findIndex((g) => g.id === id);
    if (i >= 0) S.games[i] = r.game;
  } catch (e) { /* keep the old entry */ }
  if (id && id === S.selId) loadProfiles(id);
}
async function saveSettings(patch) { try { await api('/api/settings', patch); } catch (e) { /* not fatal */ } }

/* ------------------------------------------------------------------------------------------ jobs */
async function startJob(path, body) {
  try {
    const r = await api(path, body);
    onJob(r.job, true);
  } catch (e) {
    if (path === '/api/install' && e && e.code === 'rtx_mc_legacy_version' && e.data) {
      const zh = S.lang === 'zh';
      const det = e.data.detectedVersion || '0.1.x';
      const pv = e.data.patchVersion || '';
      const relUrl = e.data.releaseUrl || 'https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases';
      openDialog({
        type: 'confirm',
        title: zh ? 'RTX Remix for Minecraft 版本不兼容' : 'Incompatible RTX Remix for Minecraft Version',
        text: zh
          ? `检测到当前实例的 RTX Remix for Minecraft 版本为 ${det}。\n\n当前补丁版本（${pv}）最低适配 RTX Remix for Minecraft 0.2.0（Remix API 0.19.0），0.1.0 / 0.1.1 与新版不兼容，混用会被运行时拒绝启动。\n\n推荐尽快升级到官方 0.2.0（升级后先启动一次游戏并退出再安装），或前往 Releases 页面手动下载对应旧版补丁（如 v0.1.1-amd.4）。`
          : `Detected RTX Remix for Minecraft version ${det} in this instance.\n\nActive patch (${pv}) requires RTX Remix for Minecraft 0.2.0 or newer (Remix API 0.19.0). Mixing it with 0.1.0 / 0.1.1 causes an ABI mismatch and the runtime will refuse to launch.\n\nPlease upgrade to official v0.2.0 (launch once and exit before installing), or manually download a matching legacy patch (e.g. v0.1.1-amd.4).`,
        linkUrl: relUrl,
        linkLabel: zh ? '前往补丁 Releases 页面下载旧版 ↗' : 'Open patch Releases page ↗',
        ok: zh ? '强行安装' : 'Force install',
        okClass: 'danger-text',
        cancelClass: 'primary',
        reverseButtons: true,
        onOk: () => startJob(path, Object.assign({}, body, { forceRtxMcVersion: true })),
      });
      return;
    }
    if (path === '/api/install' && e && e.code === 'rtx_mc_unlaunched_upgrade' && e.data) {
      const zh = S.lang === 'zh';
      const mv = e.data.modVersion || '';
      const mk = e.data.markerVersion || '';
      openDialog({
        type: 'confirm',
        title: zh ? '请先启动一次新版 Minecraft' : 'Launch Updated Minecraft Once First',
        text: zh
          ? `检测到 mods/ 中的 RTX Remix for Minecraft 模组版本为 ${mv}，但上次启动解压的版本标记（.rtx-remix-version）仍为 ${mk}。\n\n首次启动新版模组会移走并重建 remix-sdk/，提前安装的补丁和插件会被清空。\n\n建议先启动一次新版 Minecraft 并完全退出，然后再回到 RedOtter 安装。`
          : `Detected RTX Remix for Minecraft mod version ${mv} in mods/, while .rtx-remix-version is still ${mk}.\n\nOn first launch after an upgrade, the mod replaces remix-sdk/ and wipes plugins installed beforehand.\n\nPlease launch updated Minecraft once and exit completely before installing.`,
        ok: zh ? '仍要安装' : 'Install anyway',
        okClass: 'danger-text',
        cancelClass: 'primary',
        reverseButtons: true,
        onOk: () => startJob(path, Object.assign({}, body, { forceRtxMcVersion: true })),
      });
      return;
    }
    toast(errText(e), true);
  }
}
function onJob(job, fresh) {
  if (!job) return;
  const isNew = !S.job || S.job.id !== job.id;
  if (isNew || job.since === 0) { S.jobLines = job.lines ? job.lines.slice() : []; }
  const prev = S.job;
  S.job = Object.assign({}, job, { lines: undefined });
  if (S.firstJobEvent && !fresh && job.state !== 'running') S.handled.add(job.id); // finished before this page loaded
  S.firstJobEvent = false;
  if (job.state !== 'running' && !S.handled.has(job.id)) { S.handled.add(job.id); finished(job); }
  if (isNew || !prev || prev.state !== job.state) { renderDetail(); renderStatus(); }
}
function appendLines(lines) {
  for (const l of lines) S.jobLines.push(l);
  const c = $('#console');
  const g = selected();
  if (c && g && S.job && S.job.meta && S.job.meta.gameId === g.id) {
    if (c.querySelector('.empty')) c.innerHTML = '';
    c.insertAdjacentHTML('beforeend', lines.map(lineHtml).join(''));
    scrollConsole();
  }
}
async function finished(job) {
  const id = job.meta && job.meta.gameId;
  const r = job.result || {};
  const ok = job.state === 'done';
  if (id) {
    let title, text;
    if (!ok) { title = t('failed_t'); text = r.error || ''; }
    else if (job.kind === 'install') { title = t('ok_install', { route: routeName(job.meta.route) }); text = t('ok_install_d'); }
    else if (job.kind === 'remove') { title = t('ok_remove'); text = t('ok_remove_d'); }
    else { title = t('ok_logs'); text = r.logs || ''; }
    S.flash[id] = { ok, title, text, logs: job.kind === 'logs' ? r.logs : null };
    if (job.kind === 'install' && ok && S.forms[id]) { S.forms[id].dll = ''; S.forms[id].dlssd = ''; }
    toast(ok ? title : `${t('failed_t')}: ${(r.error || '').split('\n').pop()}`, !ok);
  }
  try { S.info = await api('/api/info'); } catch (e) { /* ignore */ }
  if (id) await refreshGame(id);
  renderLibrary(); renderDetail(); renderStatus();
}

let es = null, esFails = 0;
function connectEvents() {
  if (OPT.noevents || !window.EventSource) return;
  es = new EventSource('/api/events?t=' + encodeURIComponent(TOKEN));
  es.onmessage = (ev) => {
    esFails = 0;
    if (!S.connected) { S.connected = true; renderStatus(); }
    let m; try { m = JSON.parse(ev.data); } catch (e) { return; }
    if (m.type === 'job') onJob(m.job, false);
    else if (m.type === 'lines' && S.job && m.id === S.job.id) appendLines(m.lines);
  };
  es.onerror = () => {
    esFails++;
    if (esFails >= 2 && S.connected) { S.connected = false; renderStatus(); }
    if (esFails >= 8) { es.close(); stopped(); }
  };
}
function stopped() {
  if (S.stopped) return;
  S.stopped = true;
  document.body.insertAdjacentHTML('beforeend', `<div class="stopped"><div>${logoHtml('width:48px;height:48px;margin:0 auto')}<h2>${esc(t('stopped'))}</h2><div>${esc(t('stopped_d'))}</div></div></div>`);
  try { window.close(); } catch (e) { /* browsers may refuse */ }
}

/* ---------------------------------------------------------------------------------------- actions */
async function copyText(text) {
  try { await navigator.clipboard.writeText(text); }
  catch (e) {
    const ta = document.createElement('textarea'); ta.value = text; document.body.appendChild(ta); ta.select();
    try { document.execCommand('copy'); } finally { ta.remove(); }
  }
  toast(t('copied'));
}

function beginUpdateTransfer(target) {
  const transfer = { id: crypto.randomUUID(), active: false, cancelling: false, received: 0, total: 0 };
  S.updBusy = target;
  S.updTransfer = transfer;
  renderDialog();
  const poll = async () => {
    try {
      const r = await api('/api/updates/progress?id=' + encodeURIComponent(transfer.id));
      if (S.updTransfer !== transfer || !r.active) return;
      Object.assign(transfer, r);
      const cancel = $('[data-act="upd-cancel"]');
      if (cancel) cancel.disabled = !transfer.cancellable || transfer.cancelling;
      const progress = $('#update-download-progress');
      if (progress) {
        if (r.total > 0) {
          progress.max = r.total;
          progress.value = r.received;
        } else {
          progress.removeAttribute('value');
        }
      }
    } catch (e) { /* A failed poll does not interrupt the update. */ }
    finally {
      if (S.updTransfer === transfer) transfer.timer = setTimeout(poll, 350);
    }
  };
  transfer.timer = setTimeout(poll, 350);
  return transfer.id;
}

function endUpdateTransfer(restarting = false) {
  if (S.updTransfer) clearTimeout(S.updTransfer.timer);
  S.updTransfer = null;
  if (!restarting) S.updBusy = '';
  renderDialog();
}

const ACT = {
  async select(el) { S.selId = el.dataset.id; renderLibrary(); renderDetail(); $('#detail').scrollTop = 0; loadProfiles(S.selId); },
  async rescan() { await loadGames(true); },
  async lang() { S.lang = S.lang === 'zh' ? 'en' : 'zh'; saveSettings({ lang: S.lang }); renderShell(); renderDialog(); },
  async theme() { const order = ['light', 'dark', 'system']; S.themePref = order[(order.indexOf(S.themePref) + 1) % 3]; applyTheme(); saveSettings({ theme: S.themePref }); renderShell(); toast(`${t('theme')}: ${t(S.themePref)}`); },
  async settings() { try { S.info = await api('/api/info'); S.updates = S.info.updates || S.updates; } catch (e) { /* stale ok */ } openDialog({ type: 'settings' }); },
  async 'open-updates'() {
    await ACT.settings();
    requestAnimationFrame(() => { const el = $('#settings-updates'); if (el) el.scrollIntoView({ behavior: 'smooth', block: 'nearest' }); });
  },
  async 'upd-check'() { await checkUpdates(true, false); },
  async 'upd-download'(el) {
    try { await api('/api/open', { target: 'release', tag: el.dataset.tag || '' }); }
    catch (e) { toast(errText(e), true); }
  },
  async 'upd-self-update'() {
    if (S.updBusy) return;
    const transferId = beginUpdateTransfer('launcher');
    try {
      const r = await api('/api/updates/self-update', { transferId });
      if (r.cancelled) { endUpdateTransfer(); toast(t('upd_cancelled')); return; }
      endUpdateTransfer(true);
      toast(t('upd_restarting'));
      if (r && r.restarting) {
        // Poll until the restarted launcher is back on the same port + token, then reload cleanly
        setTimeout(() => {
          let tries = 0;
          const timer = setInterval(async () => {
            tries++;
            try {
              await api('/api/heartbeat', {});
              clearInterval(timer);
              window.location.reload();
            } catch (e) {
              if (tries >= 30) clearInterval(timer);
            }
          }, 500);
        }, 700);
      }
    } catch (e) {
      toast(errText(e), true);
      endUpdateTransfer();
    }
  },
  async 'upd-cancel'() {
    const transfer = S.updTransfer;
    if (!transfer || !transfer.cancellable || transfer.cancelling) return;
    transfer.cancelling = true;
    renderDialog();
    try {
      const r = await api('/api/updates/cancel', { transferId: transfer.id });
      if (!r.ok && S.updTransfer === transfer) {
        transfer.cancellable = false;
        transfer.cancelling = false;
        renderDialog();
      }
    } catch (e) {
      transfer.cancelling = false;
      renderDialog();
      toast(errText(e), true);
    }
  },
  async 'upd-toggle-auto'() {
    const cur = S.info && S.info.settings ? S.info.settings.autoCheckUpdates !== false : true;
    try {
      const r = await api('/api/settings', { autoCheckUpdates: !cur });
      if (S.info) { S.info.settings = r.settings; S.info.updates = r.updates; }
      S.updates = r.updates || S.updates;
      renderDialog();
    } catch (e) { toast(errText(e), true); }
  },
  async 'upd-toggle-pre'() {
    const cur = S.info && S.info.settings && typeof S.info.settings.includePrerelease === 'boolean'
      ? S.info.settings.includePrerelease : !!(S.info && S.info.effectiveIncludePrerelease);
    try {
      const r = await api('/api/settings', { includePrerelease: !cur });
      if (S.info) {
        S.info.settings = r.settings;
        S.info.effectiveIncludePrerelease = r.effectiveIncludePrerelease;
        S.info.updates = r.updates;
      }
      S.updates = r.updates || S.updates;
      renderUpdatePill(); renderDialog();
    } catch (e) { toast(errText(e), true); }
  },
  async 'upd-apply'(el) {
    const target = el.dataset.target || '';
    if (!target || S.updBusy || S.updChecking) return;
    const item = ((S.updates && S.updates.items) || {})[target] || {};
    const forceCheck = !item.updateAvailable || target === 'optipatcher';
    const transferId = beginUpdateTransfer(target);
    try {
      const r = await api('/api/updates/apply', { target, forceCheck, transferId });
      S.updates = r.updates || S.updates;
      if (S.info) {
        S.info.updates = S.updates;
        if (Array.isArray(r.presets)) S.info.presets = r.presets;
        if (Array.isArray(r.presetCategories)) S.info.presetCategories = r.presetCategories;
      }
      renderUpdatePill(); renderDetail();
      toast(r.cancelled ? t('upd_cancelled') : r.updated && r.updated.length ? t('upd_toast_n', { n: r.updated.length }) : t('upd_toast_none'));
    } catch (e) { toast(errText(e), true); }
    finally { endUpdateTransfer(); }
  },
  async 'upd-apply-all'() {
    if (S.updBusy || S.updChecking) return;
    const transferId = beginUpdateTransfer('all');
    try {
      const r = await api('/api/updates/apply', { target: 'all', forceCheck: true, transferId });
      S.updates = r.updates || S.updates;
      if (S.info) {
        S.info.updates = S.updates;
        if (Array.isArray(r.presets)) S.info.presets = r.presets;
        if (Array.isArray(r.presetCategories)) S.info.presetCategories = r.presetCategories;
      }
      renderUpdatePill(); renderDetail();
      const n = (r.updated || []).length;
      const errKeys = Object.keys(r.errors || {});
      if (r.cancelled) toast(t('upd_cancelled'));
      else if (n > 0) toast(t('upd_toast_n', { n }));
      else if (errKeys.length) toast(r.errors[errKeys[0]], true);
      else toast(t('upd_toast_none'));
    } catch (e) { toast(errText(e), true); }
    finally { endUpdateTransfer(); }
  },
  async 'upd-reset'(el) {
    const target = el.dataset.target || '';
    if (!target || S.updBusy || S.updChecking) return;
    S.updBusy = target; renderDialog();
    try {
      const r = await api('/api/updates/reset', { target });
      S.updates = r.updates || S.updates;
      if (S.info) {
        S.info.updates = S.updates;
        if (Array.isArray(r.presets)) S.info.presets = r.presets;
        if (Array.isArray(r.presetCategories)) S.info.presetCategories = r.presetCategories;
      }
      renderUpdatePill(); renderDetail(); toast(t('upd_toast_reset'));
    } catch (e) { toast(errText(e), true); }
    finally { S.updBusy = ''; renderDialog(); }
  },
  'upd-alerts-toggle'() {
    S.alertsOpen = !S.alertsOpen;
    renderDialog();
  },
  'upd-net-toggle'() {
    S.netOpen = !S.netOpen;
    if (S.netOpen) {
      const set = (S.info && S.info.settings) || {};
      S.mirrorDraft = set.githubMirror || '';
      S.proxyModeDraft = set.proxyMode || 'system';
      S.proxyHostDraft = set.proxyHost || '';
      S.proxyPortDraft = set.proxyPort ? String(set.proxyPort) : '';
    }
    renderDialog();
  },
  async 'upd-proxy-save'() {
    const sel = $('#upd-proxy-mode');
    const mode = sel ? sel.value : S.proxyModeDraft;
    const hostEl = $('#upd-proxy-host');
    const portEl = $('#upd-proxy-port');
    const host = hostEl ? hostEl.value.trim() : S.proxyHostDraft.trim();
    const port = portEl ? portEl.value.trim() : S.proxyPortDraft.trim();
    try {
      const r = await api('/api/settings', { proxyMode: mode, proxyHost: host, proxyPort: port || 0 });
      if (S.info) S.info.settings = r.settings;
      S.proxyModeDraft = r.settings.proxyMode || 'system';
      S.proxyHostDraft = r.settings.proxyHost || '';
      S.proxyPortDraft = r.settings.proxyPort ? String(r.settings.proxyPort) : '';
      renderDialog(); toast(t('upd_proxy_saved'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'upd-mirror-save'() {
    const inp = $('#upd-mirror');
    const val = inp ? inp.value.trim() : S.mirrorDraft.trim();
    try {
      const r = await api('/api/settings', { githubMirror: val });
      if (S.info) S.info.settings = r.settings;
      S.mirrorDraft = r.settings.githubMirror || '';
      renderDialog(); toast(t('upd_mirror_saved'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'upd-mirror-clear'() {
    try {
      const r = await api('/api/settings', { githubMirror: '' });
      if (S.info) S.info.settings = r.settings;
      S.mirrorDraft = '';
      renderDialog(); toast(t('upd_mirror_saved'));
    } catch (e) { toast(errText(e), true); }
  },
  'upd-src-toggle'() {
    S.sourcesOpen = !S.sourcesOpen;
    if (S.sourcesOpen) {
      const set = (S.info && S.info.settings) || {};
      const cs = set.componentSources || {};
      S.manifestDraft = set.updateManifestUrl || '';
      S.dnrSrcModeDraft = !cs.dlssnr ? '' : (cs.dlssnr.toLowerCase() === 'gitlab' ? 'gitlab' : 'custom');
      S.dnrSrcCustomDraft = S.dnrSrcModeDraft === 'custom' ? cs.dlssnr : '';
      const normCf = (cs.cameraFilters || '').toLowerCase() === 'theautomatic' ? 'https://github.com/TheAutomatic/CameraFilters' : (cs.cameraFilters || '');
      S.cfSrcModeDraft = (!normCf || normCf.toLowerCase() === 'upstream') ? '' : 'custom';
      S.cfSrcCustomDraft = S.cfSrcModeDraft === 'custom' ? normCf : '';
    }
    renderDialog();
  },
  async 'upd-src-save'() {
    const mf = ($('#upd-src-manifest')?.value ?? S.manifestDraft).trim();
    const dMode = $('#upd-src-dnr-mode')?.value ?? S.dnrSrcModeDraft;
    const dVal = dMode === 'custom' ? ($('#upd-src-dnr-custom')?.value ?? S.dnrSrcCustomDraft).trim() : dMode;
    const cMode = $('#upd-src-cf-mode')?.value ?? S.cfSrcModeDraft;
    const rawCVal = cMode === 'custom' ? ($('#upd-src-cf-custom')?.value ?? S.cfSrcCustomDraft).trim() : cMode;
    const cVal = /^https:\/\/github\.com\/d-phoebefox\/camerafilters(?:\.git)?\/?$/i.test(rawCVal) ? '' : rawCVal;
    if ((dMode === 'custom' && !dVal) || (cMode === 'custom' && !rawCVal)) { toast(t('upd_src_empty_custom'), true); return; }
    const curS = (S.info && S.info.settings) || {};
    const curCs = curS.componentSources || {};
    const needConfirm = (
      (mf && mf.toLowerCase() !== (curS.updateManifestUrl || '').toLowerCase()) ||
      (/^https:\/\//i.test(dVal) && dVal.toLowerCase() !== (curCs.dlssnr || '').toLowerCase()) ||
      (/^https:\/\//i.test(cVal) && cVal.toLowerCase() !== (curCs.cameraFilters || '').toLowerCase())
    );
    if (needConfirm && !window.confirm(t('upd_src_confirm'))) return;
    try {
      const r = await api('/api/settings', {
        updateManifestUrl: mf,
        componentSources: { dlssnr: dVal, cameraFilters: cVal },
      });
      if (S.info) S.info.settings = r.settings;
      if (r.updates) { S.updates = r.updates; if (S.info) S.info.updates = r.updates; }
      const csNow = r.settings.componentSources || {};
      S.manifestDraft = r.settings.updateManifestUrl || '';
      S.dnrSrcModeDraft = !csNow.dlssnr ? '' : (csNow.dlssnr.toLowerCase() === 'gitlab' ? 'gitlab' : 'custom');
      S.dnrSrcCustomDraft = S.dnrSrcModeDraft === 'custom' ? csNow.dlssnr : '';
      const normCfNow = (csNow.cameraFilters || '').toLowerCase() === 'theautomatic' ? 'https://github.com/TheAutomatic/CameraFilters' : (csNow.cameraFilters || '');
      S.cfSrcModeDraft = (!normCfNow || normCfNow.toLowerCase() === 'upstream') ? '' : 'custom';
      S.cfSrcCustomDraft = S.cfSrcModeDraft === 'custom' ? normCfNow : '';
      renderDialog(); toast(t('upd_src_saved'));
      await checkUpdates(true, false);
    } catch (e) { toast(errText(e), true); }
  },
  async 'upd-src-reset'() {
    try {
      const r = await api('/api/settings', {
        updateManifestUrl: '',
        componentSources: { dlssnr: '', cameraFilters: '' },
      });
      if (S.info) S.info.settings = r.settings;
      if (r.updates) { S.updates = r.updates; if (S.info) S.info.updates = r.updates; }
      S.manifestDraft = '';
      S.dnrSrcModeDraft = ''; S.dnrSrcCustomDraft = '';
      S.cfSrcModeDraft = ''; S.cfSrcCustomDraft = '';
      renderDialog(); toast(t('upd_src_reset_ok'));
      await checkUpdates(true, false);
    } catch (e) { toast(errText(e), true); }
  },
  async 'set-lang'(el) { S.lang = el.dataset.v; saveSettings({ lang: S.lang }); renderShell(); renderDialog(); },
  async 'set-theme'(el) { S.themePref = el.dataset.v; applyTheme(); saveSettings({ theme: S.themePref }); renderShell(); renderDialog(); },
  async route(el) { const g = selected(); formFor(g).route = el.dataset.route; renderDetail(); },
  async style(el) { const g = selected(); formFor(g).style = el.dataset.style; renderDetail(); },
  async lumenite() { const g = selected(); const f = formFor(g); f.lumenite = !f.lumenite; renderDetail(); },
  async 'toggle-nr'() { const g = selected(); const f = formFor(g); f.nr = !f.nr; renderDetail(); },
  async 'toggle-openrr'() { const g = selected(); const f = formFor(g); f.openrr = !f.openrr; renderDetail(); },
  async 'toggle-opensr'() { const g = selected(); const f = formFor(g); f.opensr = !f.opensr; renderDetail(); },
  async 'toggle-cf'() { const g = selected(); const f = formFor(g); f.cameraFilters = !f.cameraFilters; renderDetail(); },
  async 'openrr-spoof'() { const g = selected(); const f = formFor(g); f.openrrSpoof = f.openrrSpoof === 'full' ? 'auto' : 'full'; renderDetail(); },
  async optipatcher() { const g = selected(); const f = formFor(g); f.optipatcher = !f.optipatcher; renderDetail(); },
  async 'toggle-dll'() { const g = selected(); const f = formFor(g); f.showDll = !f.showDll; renderDetail(); if (f.showDll) { const i = $('#dll'); if (i) i.focus(); } },
  async 'toggle-dlssd'() { const g = selected(); const f = formFor(g); f.showDlssd = !f.showDlssd; renderDetail(); if (f.showDlssd) { const i = $('#dlssd'); if (i) i.focus(); } },
  async 'browse-dll'() {
    const g = selected(); const f = formFor(g);
    openBrowser('model', f.dll || (S.info && S.info.home + '/Downloads'), (path) => { f.dll = path; renderDetail(); });
  },
  async 'browse-dlssd'() {
    const g = selected(); const f = formFor(g);
    openBrowser('dlssd', f.dlssd || (S.info && S.info.home + '/Downloads'), (path) => { f.dlssd = path; renderDetail(); });
  },
  async install() {
    const g = selected(); const f = formFor(g);
    const p = pkg();
    const opti = f.route === 'optiscaler' || f.route === 'rtx-remix-mc';
    const hasOpenRr = !!(p.openrr && p.openrr.available);
    const hasCameraFilters = !!(p.cameraFilters && p.cameraFilters.available);
    const hasOpenSr = f.route === 'optiscaler' && !!(p.opensr && p.opensr.available);
    const hasAnyOptiAddon = hasOpenRr || hasOpenSr || (opti && hasCameraFilters);
    const wantNr = f.route === 'rtx-remix-mc' ? !!f.nr : (!opti || !hasAnyOptiAddon || f.nr);
    const wantOpenRr = opti && hasOpenRr && f.openrr;
    const wantCameraFilters = opti && hasCameraFilters && f.cameraFilters;
    const wantOptiPatcher = opti && !!p.optipatcher && f.optipatcher;
    const wantOpenSr = hasOpenSr && f.opensr;
    const install = () => startJob('/api/install', {
      id: g.id, route: f.route, proxy: f.route === 'optiscaler' ? (f.proxy || 'dxgi.dll') : 'dxgi.dll',
      model: f.model, style: f.style,
      lumenite: !opti && f.lumenite,
      nr: wantNr, openrr: wantOpenRr, opensr: wantOpenSr, cameraFilters: wantCameraFilters, openrrSpoof: f.openrrSpoof, optipatcher: wantOptiPatcher,
      dll: wantNr ? (f.dll.trim() || null) : null,
      dlssd: wantOpenRr ? (f.dlssd.trim() || null) : null,
    });
    delete S.flash[g.id];
    if (wantOpenSr) {
      openDialog({ type: 'confirm', title: t('opensr_cf_title'), text: t('opensr_cf_text'),
        ok: t(g.status.installed ? 'reinstall' : 'install'), okClass: 'primary', onOk: install });
    } else {
      install();
    }
  },
  'toggle-fg-notice'() { S.fgNoticeOpen = !S.fgNoticeOpen; renderDetail(); },
  'proxy-pick'(el) { const g = selected(); if (!g) return; formFor(g).proxy = el.dataset.proxy || 'dxgi.dll'; renderDetail(); },
  'proxy-use-rec'() {
    const g = selected(); if (!g || !g.proxyRec || !g.proxyRec.preferred) return;
    formFor(g).proxy = g.proxyRec.preferred; renderDetail();
  },
  async 'proxy-refresh'() {
    try {
      const r = await api('/api/proxy/refresh', {});
      toast(t('proxy_refreshed', { n: r.profileCount || 0 }));
      await loadGames(true);
    } catch (e) { toast(errText(e), true); }
  },
  async 'prof-apply'(el) {
    const g = selected(); if (!g) return;
    const kind = el.dataset.kind;
    const sel = document.querySelector(`[data-prof-sel="${kind}"]`);
    const name = sel ? sel.value : '';
    if (!name) return;
    try {
      const r = await api('/api/profiles/apply', { kind, id: g.id, name });
      if (r.game) { const i = S.games.findIndex((x) => x.id === g.id); if (i >= 0) S.games[i] = r.game; }
      S.profileSels[kind] = name;
      renderDetail(); toast(t('prof_applied'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'prof-save'(el) {
    const g = selected(); if (!g) return;
    const kind = el.dataset.kind;
    const name = window.prompt(t('prof_name_prompt'), g.name || 'profile');
    if (!name || !name.trim()) return;
    try {
      const r = await api('/api/profiles/save', { kind, id: g.id, name: name.trim() });
      S.profiles[kind] = r.profiles || [];
      S.profileSels[kind] = r.name || name.trim();
      renderDetail(); toast(t('prof_saved'));
    } catch (e) { toast(errText(e), true); }
  },
  'prof-import'(el) {
    const kind = el.dataset.kind;
    const inp = document.createElement('input');
    inp.type = 'file'; inp.accept = '.ini';
    inp.onchange = async () => {
      const file = inp.files && inp.files[0]; if (!file) return;
      if (file.size > 1024 * 1024) { toast(t('e_too_large') || 'File exceeds 1 MB limit.', true); return; }
      const base = file.name.replace(/\.ini$/i, '').trim() || 'imported';
      const name = window.prompt(t('prof_name_prompt'), base);
      if (!name || !name.trim()) return;
      try {
        const bytes = new Uint8Array(await file.arrayBuffer());
        let bin = '';
        for (let i = 0; i < bytes.length; i += 0x8000) {
          bin += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
        }
        const r = await api('/api/profiles/import', { kind, name: name.trim(), content: btoa(bin), encoding: 'base64' });
        S.profiles[kind] = r.profiles || [];
        S.profileSels[kind] = r.name || name.trim();
        renderDetail(); toast(t('prof_saved'));
      } catch (e) { toast(errText(e), true); }
    };
    inp.click();
  },
  async 'prof-export'(el) {
    const kind = el.dataset.kind;
    const sel = document.querySelector(`[data-prof-sel="${kind}"]`);
    const name = sel ? sel.value : '';
    if (!name) return;
    try {
      await fetchDownload(`/api/profiles/export?kind=${encodeURIComponent(kind)}&name=${encodeURIComponent(name)}`, name + '.ini');
    } catch (e) { toast(errText(e), true); }
  },
  async 'prof-rename'(el) {
    const kind = el.dataset.kind;
    const sel = document.querySelector(`[data-prof-sel="${kind}"]`);
    const name = sel ? sel.value : '';
    if (!name) return;
    const newName = window.prompt(t('prof_rename_prompt'), name);
    if (!newName || !newName.trim() || newName.trim() === name) return;
    try {
      const r = await api('/api/profiles/rename', { kind, name, newName: newName.trim() });
      S.profiles[kind] = r.profiles || [];
      S.profileSels[kind] = r.name || newName.trim();
      renderDetail(); toast(t('prof_renamed'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'prof-delete'(el) {
    const kind = el.dataset.kind;
    const sel = document.querySelector(`[data-prof-sel="${kind}"]`);
    const name = sel ? sel.value : '';
    if (!name) return;
    if (!window.confirm(t('prof_del_cf', { name }))) return;
    try {
      const r = await api('/api/profiles/delete', { kind, name });
      S.profiles[kind] = r.profiles || [];
      if (S.profileSels[kind] === name) S.profileSels[kind] = '';
      renderDetail(); toast(t('prof_deleted'));
    } catch (e) { toast(errText(e), true); }
  },
  'open-sharecode'() {
    const g = selected();
    openDialog({ type: 'sharecode', game: g, tab: 'import', input: '', preview: null, incNr: !!(g && g.hasDlssnrIni), incCf: !!(g && g.hasCameraFiltersIni), note: '', exported: '' });
  },
  'sc-tab'(el) { if (S.dialog && S.dialog.type === 'sharecode') { S.dialog.tab = el.dataset.tab; renderDialog(); } },
  async 'sc-preview'() {
    const d = S.dialog; if (!d || d.type !== 'sharecode') return;
    d.input = ($('#sc-input') && $('#sc-input').value) || d.input || '';
    try {
      d.preview = await api('/api/sharecode/preview', { code: d.input, id: d.game ? d.game.id : '' });
      renderDialog();
    } catch (e) { d.preview = null; renderDialog(); toast(errText(e), true); }
  },
  async 'sc-apply'() {
    const d = S.dialog; if (!d || d.type !== 'sharecode' || !d.game) return;
    const code = (d.preview && d.preview.code) || ($('#sc-input') && $('#sc-input').value) || d.input;
    try {
      const r = await api('/api/sharecode/apply', { id: d.game.id, code });
      if (r.game) { const i = S.games.findIndex((x) => x.id === d.game.id); if (i >= 0) S.games[i] = r.game; }
      renderLibrary(); renderDetail(); closeDialog(); toast(t('sc_applied'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'sc-generate'() {
    const d = S.dialog; if (!d || d.type !== 'sharecode' || !d.game) return;
    d.incNr = !!($('#sc-inc-nr') && $('#sc-inc-nr').checked);
    d.incCf = !!($('#sc-inc-cf') && $('#sc-inc-cf').checked);
    d.note = ($('#sc-note') && $('#sc-note').value) || '';
    try {
      const r = await api('/api/sharecode/export', { id: d.game.id, includeNr: d.incNr, includeCf: d.incCf, note: d.note });
      d.exported = r.code || '';
      renderDialog();
    } catch (e) { toast(errText(e), true); }
  },
  async 'open-workshop'() {
    const g = selected();
    const d = { type: 'workshop', game: g, tab: 'browse', q: '', kind: '', tag: '', curOnly: false, loading: true, presets: [], tagsDoc: null, total: 0, relayAvailable: false, pubCode: '', pubName: g ? g.name : '', pubTag: '' };
    openDialog(d);
    await loadWorkshop(d, false);
  },
  'ws-tab'(el) { if (S.dialog && S.dialog.type === 'workshop') { S.dialog.tab = el.dataset.tab; renderDialog(); } },
  async 'ws-refresh'() { if (S.dialog && S.dialog.type === 'workshop') await loadWorkshop(S.dialog, true); },
  async 'ws-apply'(el) {
    const d = S.dialog; if (!d || !d.game) return;
    try {
      const r = await api('/api/community/apply', { id: d.game.id, code: el.dataset.code || '' });
      if (r.game) { const i = S.games.findIndex((x) => x.id === d.game.id); if (i >= 0) S.games[i] = r.game; }
      renderLibrary(); renderDetail(); closeDialog(); toast(t('sc_applied'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'ws-publish'() {
    const d = S.dialog; if (!d || d.type !== 'workshop' || !d.game) return;
    const code = ($('#ws-pub-code') && $('#ws-pub-code').value.trim()) || d.pubCode || '';
    const gameName = ($('#ws-pub-name') && $('#ws-pub-name').value.trim()) || d.game.name;
    const tag = ($('#ws-pub-tag') && $('#ws-pub-tag').value) || '';
    const submit = async (forceDuplicate) => {
      const r = await api('/api/community/publish', { id: d.game.id, code, gameName, tags: tag ? [tag] : [], forceDuplicate: !!forceDuplicate });
      toast(t('ws_pub_ok', { id: r.relayId || '' }));
      d.pubCode = ''; d.pubTag = '';
      d.tab = 'browse'; renderDialog();
      loadWorkshop(d, true);
    };
    try { await submit(false); }
    catch (e) {
      if (e && e.code === 'duplicate' && e.data && e.data.duplicate && e.data.duplicate.preset) {
        if (window.confirm(t('ws_pub_dup', { id: e.data.duplicate.preset.id || '' }))) {
          try { await submit(true); } catch (e2) { toast(errText(e2), true); }
        }
        return;
      }
      toast(errText(e), true);
    }
  },
  async 'open-hotkeys'() {
    const g = selected();
    try {
      const r = await api('/api/hotkeys' + (g ? '?id=' + encodeURIComponent(g.id) : ''));
      openDialog({ type: 'hotkeys', game: g, specs: r.specs || [], values: Object.assign({}, r.values || {}), optiMenuKey: r.optiMenuKey || 'Insert', hasGameIni: !!r.hasGameIni });
    } catch (e) { toast(errText(e), true); }
  },
  'hk-reset'() {
    const d = S.dialog; if (!d || d.type !== 'hotkeys') return;
    const next = {};
    for (const sp of d.specs || []) next[sp.section + '|' + sp.key] = sp.default;
    d.values = next; renderDialog();
  },
  async 'hk-save'(el) {
    const d = S.dialog; if (!d || d.type !== 'hotkeys') return;
    const updates = {};
    document.querySelectorAll('[data-hk-key]').forEach((inp) => { updates[inp.dataset.hkKey] = inp.value.trim(); });
    const applyToTemplates = el.dataset.tpl === '1';
    try {
      await api('/api/hotkeys', { id: d.game ? d.game.id : '', updates, applyToTemplates });
      closeDialog(); toast(t('hk_saved'));
    } catch (e) { toast(errText(e), true); }
  },
  'open-cf-feedback'() { openDialog({ type: 'cf-feedback', text: '', hlslNames: [], summary: '' }); },
  async 'cf-fb-run'() {
    const d = S.dialog; if (!d || d.type !== 'cf-feedback') return;
    d.text = ($('#cf-fb-text') && $('#cf-fb-text').value) || d.text || '';
    try {
      const r = await api('/api/cf/feedback', { text: d.text, hlslNames: d.hlslNames || [], lang: S.lang });
      d.summary = r.summary || '';
      renderDialog();
    } catch (e) { toast(errText(e), true); }
  },
  async 'open-cf-presets'() {
    const g = selected();
    const d = { type: 'cf-presets', game: g, path: '', candidates: [], presets: [], snapshot: '', selIdx: 0 };
    openDialog(d);
    await loadCfPresets(d, '');
  },
  async 'cf-pr-refresh'() {
    const d = S.dialog; if (!d || d.type !== 'cf-presets') return;
    const p = ($('#cf-pr-path') && $('#cf-pr-path').value.trim()) || '';
    await loadCfPresets(d, p);
  },
  async 'cf-pr-pick-path'(el) {
    const d = S.dialog; if (!d || d.type !== 'cf-presets') return;
    await loadCfPresets(d, el.dataset.path || '');
  },
  async 'cf-pr-export'() {
    const d = S.dialog; if (!d || d.type !== 'cf-presets') return;
    const row = (d.presets || [])[d.selIdx || 0]; if (!row || !d.path) return;
    try {
      await fetchDownload(`/api/cf/presets/export?path=${encodeURIComponent(d.path)}&name=${encodeURIComponent(row.Name)}`, 'CameraFilters-Preset.ini');
    } catch (e) { toast(errText(e), true); }
  },
  async 'open-diagnostics'() {
    const g = selected(); if (!g) { toast(t('diag_no_game'), true); return; }
    const d = { type: 'diagnostics', game: g, loading: true, findings: [], hardware: null, packedPath: '' };
    openDialog(d);
    try {
      const r = await api('/api/diagnostics/triage?id=' + encodeURIComponent(g.id));
      d.findings = r.findings || []; d.hardware = r.hardware || null;
    } catch (e) { toast(errText(e), true); }
    finally { d.loading = false; if (S.dialog === d) renderDialog(); }
  },
  async 'diag-refresh'() {
    const d = S.dialog; if (!d || d.type !== 'diagnostics' || !d.game) return;
    d.loading = true; renderDialog();
    try {
      const r = await api('/api/diagnostics/triage?id=' + encodeURIComponent(d.game.id));
      d.findings = r.findings || []; d.hardware = r.hardware || null;
    } catch (e) { toast(errText(e), true); }
    finally { d.loading = false; if (S.dialog === d) renderDialog(); }
  },
  async 'diag-pack'() {
    const d = S.dialog; if (!d || d.type !== 'diagnostics' || !d.game) return;
    try {
      const r = await api('/api/diagnostics/pack', { id: d.game.id });
      d.packedPath = r.path || '';
      renderDialog(); toast(t('diag_packed'));
    } catch (e) { toast(errText(e), true); }
  },
  async uninstall() {
    const g = selected();
    openDialog({ type: 'confirm', title: t('cf_title', { name: g.name }), text: t('cf_text'), ok: t('uninstall'),
      onOk: () => { delete S.flash[g.id]; startJob('/api/uninstall', { id: g.id }); } });
  },
  async logs() { const g = selected(); delete S.flash[g.id]; startJob('/api/logs', { id: g.id }); },
  async 'open-preset-lib'() {
    const g = selected();
    if (!g) return;
    const presets = presetCards();
    if (!presets.length) return;
    const initCat = g.presetCategory || 'all';
    const firstMatch = (initCat === 'all' ? presets : presets.filter((p) => p.category === initCat))[0] || presets[0];
    const dlg = {
      type: 'preset',
      game: g,
      cat: initCat,
      presetId: firstMatch.id,
    };
    dlg.onOk = async () => {
      const pr = dialogPreset(dlg);
      if (!pr) return;
      try {
        const r = await api('/api/preset/apply', { id: g.id, presetId: pr.id });
        if (r.game) {
          const idx = S.games.findIndex((x) => x.id === g.id);
          if (idx >= 0) S.games[idx] = r.game;
        }
        const title = S.lang === 'zh' ? pr.titleZh : pr.titleEn;
        const msgKey = r.cameraFiltersApplied ? 'preset_applied_cf' : 'preset_applied_d';
        const extra = r.cameraFiltersMissingPlugin ? ' ' + t('preset_cf_missing') : '';
        S.flash[g.id] = { ok: true, title: t('preset_applied'), text: t(msgKey, { title, backup: r.backup || '' }) + extra };
        renderLibrary(); renderDetail();
        toast(t('preset_applied'));
      } catch (e) { toast(errText(e), true); }
    };
    openDialog(dlg);
  },
  'plib-cat'(el) {
    if (!S.dialog || S.dialog.type !== 'preset') return;
    S.dialog.cat = el.dataset.cat || 'all';
    S.dialog.tier = S.dialog.effectId = '';
    renderDialog();
  },
  'plib-pick'(el) {
    if (!S.dialog || S.dialog.type !== 'preset') return;
    S.dialog.presetId = el.dataset.id || '';
    S.dialog.tier = S.dialog.effectId = '';
    renderDialog();
  },
  async 'plib-export'() {
    if (!S.dialog || S.dialog.type !== 'preset') return;
    const g = S.dialog.game || selected();
    const pr = dialogPreset(S.dialog);
    if (!g || !pr) return;
    try {
      const url = `/api/preset/export?id=${encodeURIComponent(g.id)}&preset=${encodeURIComponent(pr.id)}`;
      const res = await fetch(url, { headers: { 'X-NR-Token': TOKEN }, cache: 'no-store' });
      if (!res.ok) {
        let data = null;
        try { data = await res.json(); } catch (e) { /* empty */ }
        throw new ApiError((data && data.error) || 'http', (data && data.message) || res.statusText, res.status);
      }
      const blob = await res.blob();
      const a = document.createElement('a');
      const objUrl = URL.createObjectURL(blob);
      a.href = objUrl;
      a.download = pr.hasCameraFilters ? (pr.id + '.zip') : 'dlssnr-amd.ini';
      document.body.appendChild(a);
      try { a.click(); } finally { a.remove(); setTimeout(() => URL.revokeObjectURL(objUrl), 2000); }
      toast(t(pr.hasCameraFilters ? 'preset_exported_zip' : 'preset_exported'));
    } catch (e) { toast(errText(e), true); }
  },
  async 'open-folder'() { const g = selected(); try { await api('/api/open', { id: g.id }); } catch (e) { toast(errText(e), true); } },
  async 'open-logs'(el) { try { await api('/api/open', { target: 'logs', path: el.dataset.path }); } catch (e) { toast(errText(e), true); } },
  async 'open-package'() { try { await api('/api/open', { target: 'package' }); } catch (e) { toast(errText(e), true); } },
  async copy(el) { copyText(el.dataset.text); },
  async dismiss() { const g = selected(); delete S.flash[g.id]; renderDetail(); },
  async 'clear-log'() { S.jobLines = []; S.job = null; renderDetail(); },
  async 'add-game'() {
    openBrowser('dir', '', async (path) => {
      try {
        const r = await api('/api/library/add', { path });
        await loadGames(false);
        if (r.id) { S.selId = r.id; renderLibrary(); renderDetail(); }
        toast(t('manualAdded'));
      } catch (e) { toast(errText(e), true); }
    });
  },
  async 'change-folder'() {
    const g = selected();
    openBrowser('dir', g.folder, async (path) => {
      try { await api('/api/library/override', { id: g.id, folder: path }); delete S.forms[g.id]; await loadGames(false); }
      catch (e) { toast(errText(e), true); }
    });
  },
  async 'reset-folder'() { const g = selected(); try { await api('/api/library/override', { id: g.id, folder: null }); await loadGames(false); } catch (e) { toast(errText(e), true); } },
  async 'remove-manual'() { const g = selected(); try { await api('/api/library/remove', { id: g.id }); S.selId = null; await loadGames(false); } catch (e) { toast(errText(e), true); } },
  async 'desktop-add'() { try { await api('/api/desktop', { action: 'install' }); S.info = await api('/api/info'); renderDialog(); toast(t('desktopAdded')); } catch (e) { toast(errText(e), true); } },
  async 'desktop-remove'() { try { await api('/api/desktop', { action: 'remove' }); S.info = await api('/api/info'); renderDialog(); toast(t('desktopRemoved')); } catch (e) { toast(errText(e), true); } },
  async quit() { try { await api('/api/quit', {}); } catch (e) { if (e.code === 'busy') { toast(errText(e), true); return; } } closeDialog(); if (es) es.close(); stopped(); },
  async backdrop(el, ev) { if (ev.target === el) closeDialog(); },
  async 'dlg-cancel'() { closeDialog(); },
  async 'dlg-ok'() { const d = S.dialog; closeDialog(); if (d && d.onOk) d.onOk(); },
  async 'fb-go'(el) { browse(S.dialog, el.dataset.path); },
  async 'fb-up'() { const d = S.dialog; if (d.res && d.res.parent) browse(d, d.res.parent); },
  async 'fb-path-go'() { browse(S.dialog, $('#fb-path').value.trim()); },
  async 'fb-item'(el, ev) {
    const d = S.dialog; const name = el.dataset.name; const isDir = el.dataset.dir === '1';
    const full = d.res.path.replace(/\/$/, '') + '/' + name;
    if (isDir) { browse(d, full); return; }
    if (d.mode === 'model' || d.mode === 'dlssd') {
      if (ev.detail >= 2) { closeDialog(); d.onPick(full); return; }
      d.sel = name; renderDialog();
    }
  },
  async 'fb-pick'() {
    const d = S.dialog; if (!d || !d.res) return;
    const path = d.mode === 'dir' ? d.res.path : d.res.path.replace(/\/$/, '') + '/' + d.sel;
    closeDialog(); d.onPick(path);
  },
};

async function loadWorkshop(d, force) {
  d.loading = true; if (S.dialog === d) renderDialog();
  try {
    const params = new URLSearchParams();
    if (d.q) params.set('q', d.q);
    if (d.kind) params.set('kind', d.kind);
    if (d.tag) params.set('tag', d.tag);
    if (d.curOnly && d.game && d.game.exe) params.set('exe', d.game.exe);
    if (force) params.set('force', '1');
    const r = await api('/api/community/presets' + (params.toString() ? '?' + params.toString() : ''));
    d.presets = r.presets || [];
    d.tagsDoc = r.tags || null;
    d.total = r.total || d.presets.length;
    d.relayAvailable = !!r.relayAvailable;
  } catch (e) { toast(errText(e), true); }
  finally { d.loading = false; if (S.dialog === d) renderDialog(); }
}

async function loadCfPresets(d, rawPath) {
  try {
    const params = new URLSearchParams();
    if (d.game) params.set('id', d.game.id);
    if (rawPath) params.set('path', rawPath);
    const r = await api('/api/cf/presets' + (params.toString() ? '?' + params.toString() : ''));
    d.path = r.path || rawPath || '';
    d.candidates = r.candidates || [];
    d.presets = r.presets || [];
    d.snapshot = r.snapshot || '';
    d.selIdx = d.presets.length ? Math.min(d.selIdx || 0, d.presets.length - 1) : 0;
  } catch (e) { toast(errText(e), true); }
  if (S.dialog === d) renderDialog();
}

let _wsSearchTimer = null;

document.addEventListener('click', (ev) => {
  const el = ev.target.closest('[data-act]');
  if (!el || el.disabled) return;
  const fn = ACT[el.dataset.act];
  if (fn) { if (el.dataset.act !== 'backdrop') ev.stopPropagation(); fn(el, ev); }
});
document.addEventListener('input', (ev) => {
  const id = ev.target.id;
  if (id === 'search') { S.search = ev.target.value; renderLibrary(); }
  else if (id === 'sc-input' && S.dialog && S.dialog.type === 'sharecode') { S.dialog.input = ev.target.value; }
  else if (id === 'sc-note' && S.dialog && S.dialog.type === 'sharecode') { S.dialog.note = ev.target.value; }
  else if (id === 'cf-fb-text' && S.dialog && S.dialog.type === 'cf-feedback') { S.dialog.text = ev.target.value; }
  else if (id === 'ws-pub-code' && S.dialog && S.dialog.type === 'workshop') { S.dialog.pubCode = ev.target.value; }
  else if (id === 'ws-pub-name' && S.dialog && S.dialog.type === 'workshop') { S.dialog.pubName = ev.target.value; }
  else if (id === 'ws-q' && S.dialog && S.dialog.type === 'workshop') {
    const d = S.dialog; d.q = ev.target.value;
    clearTimeout(_wsSearchTimer);
    _wsSearchTimer = setTimeout(() => { if (S.dialog === d) loadWorkshop(d, false); }, 250);
  }
  else if (ev.target.dataset && ev.target.dataset.hkKey && S.dialog && S.dialog.type === 'hotkeys') {
    S.dialog.values[ev.target.dataset.hkKey] = ev.target.value;
  }
  else if (id === 'upd-mirror') { S.mirrorDraft = ev.target.value; }
  else if (id === 'upd-proxy-host') { S.proxyHostDraft = ev.target.value; }
  else if (id === 'upd-proxy-port') { S.proxyPortDraft = ev.target.value; }
  else if (id === 'upd-src-manifest') { S.manifestDraft = ev.target.value; }
  else if (id === 'upd-src-dnr-custom') { S.dnrSrcCustomDraft = ev.target.value; }
  else if (id === 'upd-src-cf-custom') { S.cfSrcCustomDraft = ev.target.value; }
  else if (id === 'dlssd') {
    const g = selected(); if (g) formFor(g).dlssd = ev.target.value;
  }
  else if (id === 'dll') {
    const g = selected(); formFor(g).dll = ev.target.value;
    // update only the action bar's enabled state, keep focus in the input
    const btn = $('[data-act="install"]'); const f = formFor(g);
    const model = (S.info && S.info.model) || {};
    const needDll = !model.ready;
    if (btn && needDll) btn.disabled = !f.dll.trim() || busy();
    const sum = $('.actionbar .summary');
    if (sum && needDll) sum.innerHTML = f.dll.trim() ? tv(g.status.installed ? 'sum_re' : 'sum_install', { route: routeName(g.status.installed ? g.status.route : f.route) }) : esc(t('sum_need_model'));
  }
});
document.addEventListener('change', async (ev) => {
  if (ev.target.dataset && ev.target.dataset.profSel) {
    S.profileSels[ev.target.dataset.profSel] = ev.target.value;
  }
  else if ((ev.target.id === 'ws-kind' || ev.target.id === 'ws-tag' || ev.target.id === 'ws-cur-game') && S.dialog && S.dialog.type === 'workshop') {
    const d = S.dialog;
    if (ev.target.id === 'ws-kind') d.kind = ev.target.value;
    else if (ev.target.id === 'ws-tag') d.tag = ev.target.value;
    else d.curOnly = !!ev.target.checked;
    await loadWorkshop(d, false);
  }
  else if (ev.target.id === 'cf-fb-file' && S.dialog && S.dialog.type === 'cf-feedback') {
    const f = ev.target.files && ev.target.files[0]; if (!f) return;
    if (f.size > 4 * 1024 * 1024) { ev.target.value = ''; toast('Feedback file exceeds 4 MB limit.', true); return; }
    const d = S.dialog; d.text = await f.text();
    try {
      const r = await api('/api/cf/feedback', { text: d.text, hlslNames: d.hlslNames || [], lang: S.lang });
      d.summary = r.summary || '';
    } catch (e) { toast(errText(e), true); }
    ev.target.value = '';
    renderDialog();
  }
  else if (ev.target.id === 'cf-hlsl-files' && S.dialog && S.dialog.type === 'cf-feedback') {
    const d = S.dialog; d.hlslNames = Array.from(ev.target.files || []).map((f) => f.name);
    if (d.text) {
      try {
        const r = await api('/api/cf/feedback', { text: d.text, hlslNames: d.hlslNames, lang: S.lang });
        d.summary = r.summary || '';
      } catch (e) { toast(errText(e), true); }
    }
    renderDialog();
  }
  else if (ev.target.id === 'cf-pr-sel' && S.dialog && S.dialog.type === 'cf-presets') {
    S.dialog.selIdx = Number(ev.target.value) || 0; renderDialog();
  }
  else if (ev.target.id === 'cf-pr-file' && S.dialog && S.dialog.type === 'cf-presets') {
    const f = ev.target.files && ev.target.files[0]; if (!f) return;
    const d = S.dialog;
    if (!d.path) { ev.target.value = ''; toast(t('cf_pr_hint'), true); return; }
    const text = await f.text();
    const nm = (text.match(/^\s*Name\s*=\s*(.+)$/m) || [])[1] || f.name;
    if (!window.confirm(t('cf_pr_confirm', { name: nm.trim() }))) { ev.target.value = ''; return; }
    try {
      const r = await api('/api/cf/presets/import', { path: d.path, snapshot: d.snapshot || '', text });
      d.presets = r.presets || []; d.snapshot = r.snapshot || '';
      d.selIdx = Math.max(0, d.presets.length - 1);
      renderDialog(); toast(t('cf_pr_imported'));
    } catch (e) { toast(errText(e), true); }
    ev.target.value = '';
  }
  else if (ev.target.id === 'plib-tier' || ev.target.id === 'plib-effect') {
    const d = S.dialog;
    if (!d || d.type !== 'preset') return;
    if (ev.target.id === 'plib-tier') { d.tier = ev.target.value; d.effectId = ''; }
    else d.effectId = ev.target.value;
    renderDialog();
    document.getElementById(ev.target.id)?.focus();
  }
  else if (ev.target.id === 'sel-model') { formFor(selected()).model = ev.target.value; }
  else if (ev.target.id === 'sel-preset') { const g = selected(); if (g) { formFor(g).presetId = ev.target.value; renderDetail(); } }
  else if (ev.target.id === 'fb-hidden') { const d = S.dialog; d.hidden = ev.target.checked; browse(d, d.res ? d.res.path : ''); }
  else if (ev.target.id === 'upd-proxy-mode') {
    S.proxyModeDraft = ev.target.value;
    if (['http', 'https', 'socks4', 'socks5'].includes(S.proxyModeDraft)) {
      if (!S.proxyHostDraft) S.proxyHostDraft = '127.0.0.1';
      if (!S.proxyPortDraft) S.proxyPortDraft = '7890';
    }
    renderDialog();
  }
  else if (ev.target.id === 'upd-src-dnr-mode') { S.dnrSrcModeDraft = ev.target.value; renderDialog(); }
  else if (ev.target.id === 'upd-src-cf-mode') { S.cfSrcModeDraft = ev.target.value; renderDialog(); }
  else if (ev.target.dataset && ev.target.dataset.notify) {
    const key = ev.target.dataset.notify;
    const cur = notifyPrefs();
    cur[key] = !!ev.target.checked;
    try {
      const r = await api('/api/settings', { notifyUpdates: cur });
      if (S.info) S.info.settings = r.settings;
      renderUpdatePill(); renderDetail(); renderDialog();
    } catch (e) { toast(errText(e), true); }
  }
});
document.addEventListener('keydown', (ev) => {
  if (ev.target && ev.target.dataset && ev.target.dataset.hkKey && S.dialog && S.dialog.type === 'hotkeys') {
    if (ev.key === 'Tab') return;
    if (ev.key === 'Escape') { closeDialog(); return; }
    if (ev.key === 'Backspace' || ev.key === 'Delete') {
      ev.preventDefault();
      ev.target.value = ev.key === 'Delete' ? 'Delete' : '';
      S.dialog.values[ev.target.dataset.hkKey] = ev.target.value;
      return;
    }
    if (['Control', 'Shift', 'Alt', 'Meta'].includes(ev.key)) return;
    const mods = [];
    if (ev.ctrlKey) mods.push('Ctrl');
    if (ev.shiftKey) mods.push('Shift');
    if (ev.altKey) mods.push('Alt');
    const keyMap = { ArrowUp: '', ArrowDown: '', ArrowLeft: '', ArrowRight: '', ' ': '' };
    const k = ev.key.length === 1 ? ev.key.toUpperCase() : (keyMap[ev.key] !== undefined ? keyMap[ev.key] : ev.key);
    if (/^(?:[A-Z0-9]|F(?:[1-9]|1[0-9]|2[0-4])|Insert|Delete|Home|End|PageUp|PageDown|Pause|ScrollLock)$/.test(k)) {
      ev.preventDefault();
      const val = mods.concat([k]).join('+');
      ev.target.value = val;
      S.dialog.values[ev.target.dataset.hkKey] = val;
    }
    return;
  }
  if (ev.key === 'Escape' && S.dialog) { closeDialog(); return; }
  if (ev.key === 'Enter' && ev.target.id === 'upd-mirror') { ACT['upd-mirror-save'](); return; }
  if (ev.key === 'Enter' && (ev.target.id === 'upd-proxy-host' || ev.target.id === 'upd-proxy-port')) { ACT['upd-proxy-save'](); return; }
  if (ev.key === 'Enter' && ev.target.id === 'fb-path') { browse(S.dialog, ev.target.value.trim()); return; }
  if ((ev.ctrlKey && ev.key.toLowerCase() === 'f') || (ev.key === '/' && !/INPUT|SELECT|TEXTAREA/.test(ev.target.tagName))) {
    ev.preventDefault(); const s = $('#search'); if (s) { s.focus(); s.select(); } return;
  }
  if ((ev.key === 'ArrowDown' || ev.key === 'ArrowUp') && !S.dialog && !/INPUT|SELECT|TEXTAREA/.test(ev.target.tagName)) {
    const list = filteredGames(); if (!list.length) return;
    let i = list.findIndex((g) => g.id === S.selId);
    i = Math.max(0, Math.min(list.length - 1, i + (ev.key === 'ArrowDown' ? 1 : -1)));
    S.selId = list[i].id; ev.preventDefault(); renderLibrary(); renderDetail(); loadProfiles(S.selId);
    const item = document.querySelector('.item.sel'); if (item) item.scrollIntoView({ block: 'nearest' });
  }
});
// replace broken cover images with the generated tile
document.addEventListener('error', (ev) => {
  const img = ev.target;
  if (img && img.tagName === 'IMG' && img.dataset.fallback !== undefined) {
    const name = img.closest('.item') ? img.closest('.item').title : img.dataset.fallback;
    img.outerHTML = `<div class="tile" style="${tileStyle(name)}">${esc(img.dataset.fallback)}</div>`;
  }
}, true);

/* ------------------------------------------------------------------------------------------- boot */
async function boot() {
  S.themePref = OPT.theme || 'system'; applyTheme();
  try { await loadInfo(); } catch (e) {
    $('#app').innerHTML = `<div class="placeholder"><div><div class="big">${icon('error')}</div><h2>RedOtter</h2><p>${esc(e.message)}</p></div></div>`;
    return;
  }
  renderShell();
  $('#app').removeAttribute('aria-busy');
  connectEvents();
  if (!OPT.noevents) setInterval(() => { api('/api/heartbeat', {}).then(() => { if (!S.connected) { S.connected = true; renderStatus(); } }).catch(() => {}); }, 15000);
  await loadGames(false);
  // last job (if any) - the event stream also sends it, this covers noevents / a slow stream
  try { const r = await api('/api/job'); if (r.job && (!S.job || S.job.id !== r.job.id)) onJob(r.job, false); } catch (e) { /* none */ }
  if (OPT.dialog === 'settings') ACT.settings();
  else if (OPT.dialog === 'confirm' && selected()) ACT.uninstall();
  else if (OPT.dialog === 'browse') openBrowser('model', S.info.home, () => {});
  if (S.info && S.info.settings && S.info.settings.autoCheckUpdates !== false) {
    setTimeout(() => { checkUpdates(false, true); }, 800);
  }
}
boot();
