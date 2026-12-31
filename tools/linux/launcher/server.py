"""Local HTTP server: the single-page UI plus a small JSON API.

Security model (the server can modify game folders, so it must only obey our own UI):
- binds to 127.0.0.1 only, on a random port by default;
- a random per-session token is required on every /api/ call (header ``X-NR-Token`` or ``t``
  query parameter for <img>/EventSource URLs) and compared in constant time;
- the Host header must be 127.0.0.1:<port> or localhost:<port> (DNS-rebinding protection) and a
  present Origin header must match it; POST bodies must be JSON (no simple cross-site form posts);
- strict Content-Security-Policy, no third-party content at all.
The server exits by itself when the UI is gone (no event stream and no heartbeat for ~45 s).
"""
from __future__ import annotations

import hmac
import json
import mimetypes
import os
import secrets
import sys
import threading
import time
import traceback
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

from . import (
    addons,
    cf_tools,
    community,
    desktop,
    diagnostics,
    hotkeys,
    library,
    presets,
    profiles,
    proxy_wiki,
    sharecode,
    state as state_mod,
    updates,
)
from .jobs import JobRunner, build_command, path_ok_for_dll
from .package import MODELS, Package
from .state import State

WEB_DIR = Path(__file__).resolve().parent / "web"
STATIC = {"/app.js": "app.js", "/app.css": "app.css", "/icon.svg": "icon.svg", "/favicon.svg": "icon.svg"}
IDLE_TIMEOUT = 45.0       # seconds without event stream / heartbeat before exiting
STARTUP_GRACE = 120.0     # seconds to wait for the window to connect the first time
MAX_BODY = 1 << 20
MAX_FEEDBACK_BODY = 6 << 20

CSP = ("default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; "
       "connect-src 'self'; font-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")


class ApiError(Exception):
    def __init__(self, status: int, code: str, message: str, extra: dict | None = None):
        super().__init__(message)
        self.status, self.code, self.message, self.extra = status, code, message, (extra or {})


def default_lang() -> str:
    for var in ("LC_ALL", "LC_MESSAGES", "LANGUAGE", "LANG"):
        raw = os.environ.get(var, "").strip()
        if not raw:
            continue
        if var == "LANGUAGE":
            tokens = [tok.strip().lower() for tok in raw.split(":") if tok.strip()]
            if not tokens:
                continue
            first = tokens[0]
            if first in ("c", "posix", "c.utf-8", "c.utf8"):
                continue
            return "zh" if (first == "zh" or first.startswith(("zh_", "zh-"))) else "en"
        low = raw.lower()
        if low in ("c", "posix", "c.utf-8", "c.utf8") and var != "LANG":
            continue
        return "zh" if (low == "zh" or low.startswith(("zh_", "zh-"))) else "en"
    return "en"


class App:
    """Everything the request handlers share."""

    def __init__(self, pkg: Package, state: State, home: Path | None = None, wait_for_first_contact: bool = False,
                 entry_script: Path | None = None):
        self.pkg = pkg
        self.state = state
        self.home = Path(home) if home else Path.home()
        inherited_token = os.environ.pop("OPTISCALER_NR_SESSION_TOKEN", None)
        self.token = inherited_token if (inherited_token and len(inherited_token) >= 16) else secrets.token_urlsafe(24)
        self.jobs = JobRunner()
        self.port = 0
        self.entry_script = entry_script
        self.restart_requested = False
        self.launcher_backup = ""
        self._games = None
        self._games_lock = threading.Lock()
        self._updates_lock = threading.Lock()
        self._update_transfer_lock = threading.Lock()
        self.update_transfer = None
        self.cache_dir = state_mod.cache_dir() if state.path == state_mod.state_file() else (state.path.parent / "cache")
        self.updates = updates.UpdateManager(self.cache_dir, pkg)
        self.profiles = profiles.ProfileStore(self.state.path.parent)
        self.proxy_advisor = proxy_wiki.ProxyAdvisor(self.cache_dir, self.pkg.root if self.pkg.ok else None)
        self._hardware = None
        self._hardware_lock = threading.Lock()
        init_s = state.snapshot().get("settings") or {}
        try:
            self.configure_update_sources(init_s)
        except ValueError as e:
            print("Ignoring invalid component update sources: %s" % e, file=sys.stderr)
        self.last_seen = time.monotonic()
        self.ever_connected = False
        self.wait_for_first_contact = wait_for_first_contact
        self.streams = 0
        self._streams_lock = threading.Lock()
        self.quit = threading.Event()
        self.httpd = None

    def hardware(self) -> dict:
        with self._hardware_lock:
            if self._hardware is None:
                self._hardware = diagnostics.detect_linux_hardware()
            return self._hardware

    def configure_update_sources(self, settings: dict) -> None:
        try:
            manifest_url = updates.sanitize_manifest_url(settings.get("updateManifestUrl") or "")
        except ValueError as e:
            print("Ignoring invalid update manifest URL: %s" % e, file=sys.stderr)
            manifest_url = ""
        self.updates.set_sources(manifest_url, settings.get("componentSources"))

    def include_prerelease(self, settings: dict | None = None) -> bool:
        s = settings if settings is not None else self.state.snapshot().get("settings", {})
        val = s.get("includePrerelease")
        if isinstance(val, bool):
            return val
        return updates.is_prerelease(self.pkg.version if self.pkg else "")

    def proxy_config(self, settings: dict | None = None) -> dict:
        s = settings if settings is not None else self.state.snapshot().get("settings", {})
        try:
            return updates.sanitize_proxy(s.get("proxyMode"), s.get("proxyHost"), s.get("proxyPort"))
        except ValueError:
            return {"mode": "system", "host": "", "port": 0}

    # -- library ----------------------------------------------------------------------------
    def games(self, refresh: bool = False) -> list:
        with self._games_lock:
            if self._games is None or refresh:
                snap = self.state.snapshot()
                self._games = library.scan_all(self.home, snap["manual"], snap["overrides"])
            return self._games

    def game(self, gid: str) -> dict:
        for g in self.games():
            if g["id"] == gid:
                return g
        raise ApiError(404, "unknown_game", "unknown game: %s" % gid)

    def refresh_game(self, gid: str) -> None:
        with self._games_lock:
            for g in self._games or []:
                if g["id"] == gid:
                    library.enrich(g, self.state.snapshot()["overrides"].get(gid))

    def public_game(self, g: dict) -> dict:
        snap = self.state.snapshot()
        keys = ("id", "source", "store", "appid", "name", "folder", "installDir", "exe", "exeBits", "folderBits",
                "isRtxRemixMc", "status", "hasNativeDlssd", "antiCheat", "missing", "manual", "override")
        out = {k: g.get(k) for k in keys}
        out["antiCheat"] = list(out.get("antiCheat") or ())
        out["art"] = {k: True for k in (g.get("art") or {})}
        out["record"] = snap["installs"].get(g["folder"]) if g["status"]["installed"] else None
        out["choices"] = snap["choices"].get(g["id"])
        out["bitsMismatch"] = bool(g.get("exeBits") and g["exeBits"] != self.pkg.bits)
        folder = Path(g["folder"]) if g.get("folder") else None
        pkg_root = self.pkg.root if self.pkg.ok else None
        exe_name = g.get("exe")
        out["defaultOpenrrSpoof"] = "full" if (
            (folder or exe_name) and addons.find_openrr_full_spoof_exe(folder, pkg_root, exe_name=exe_name)
        ) else "auto"
        out["hasDlssnrIni"] = bool(folder and (folder / "dlssnr-amd.ini").is_file())
        out["hasCameraFiltersIni"] = bool(folder and (folder / "CameraFilters.ini").is_file())
        out["hasOptiScalerIni"] = bool(folder and (folder / "OptiScaler.ini").is_file())
        out["proxyRec"] = self.proxy_advisor.recommend(g)
        out["presetCategory"] = presets.detect_category(g, overlay_path=self.updates.active_presets_overlay_path())
        out["dlssnrModels"] = [
            name for name in ("CC_SMALL_FP8.bin", "CC_SMALL_FP8_OPTIMIZED.bin",
                              "CC_SILVER_AARDWOLD.bin", "CC_SILVER_AARDWOLD_OPTIMIZED.bin")
            if folder and (folder / "dlssnr-amd" / name).is_file()
        ]
        return out

    # -- liveness -----------------------------------------------------------------------------
    def touch(self) -> None:
        self.last_seen = time.monotonic()
        self.ever_connected = True

    def stream_opened(self) -> None:
        with self._streams_lock:
            self.streams += 1
        self.touch()

    def stream_closed(self) -> None:
        with self._streams_lock:
            self.streams -= 1
        self.last_seen = time.monotonic()

    def watchdog(self) -> None:
        while not self.quit.wait(2.0):
            if self.jobs.busy() or self._updates_lock.locked() or self.streams > 0:
                self.last_seen = time.monotonic()
                continue
            idle = time.monotonic() - self.last_seen
            if self.ever_connected:
                limit = IDLE_TIMEOUT
            elif self.wait_for_first_contact:
                continue
            else:
                limit = STARTUP_GRACE
            if idle > limit:
                print("The launcher window is gone; exiting.", flush=True)
                self.shutdown()

    def shutdown(self) -> None:
        with self._update_transfer_lock:
            if self.quit.is_set():
                return
            self.quit.set()
            active = self.update_transfer
        if active is not None:
            active[1].cancel(shutting_down=True)
        with self._updates_lock:
            if self.httpd:
                threading.Thread(target=self.httpd.shutdown, daemon=True).start()

    # -- jobs -----------------------------------------------------------------------------------
    @contextmanager
    def operation(self):
        if not self._updates_lock.acquire(blocking=False):
            raise ApiError(409, "busy", "Another operation is still running.")
        try:
            if self.jobs.busy() or self.restart_requested or self.quit.is_set():
                raise ApiError(409, "busy", "Another operation is still running.")
            yield
        finally:
            self._updates_lock.release()

    def start_install(self, body: dict):
        with self.operation():
            return self._start_install(body)

    @contextmanager
    def update_operation(self, transfer_id):
        with self.operation():
            transfer = updates.UpdateTransfer()
            with self._update_transfer_lock:
                if self.quit.is_set():
                    raise ApiError(409, "busy", "The launcher is shutting down.")
                self.update_transfer = (transfer_id, transfer)
            try:
                yield transfer
            finally:
                with self._update_transfer_lock:
                    self.update_transfer = None

    def _start_install(self, body: dict):
        g = self.game(str(body.get("id") or ""))
        folder = g["folder"]
        if not self.pkg.ok:
            raise ApiError(400, "no_package", "The package payload (install.sh) was not found.")
        if not Path(folder).is_dir():
            raise ApiError(400, "folder_missing", "The game folder does not exist: %s" % folder)
        route = body.get("route")
        routes = self.pkg.routes()
        if route not in routes:
            raise ApiError(400, "bad_route", "unknown route: %s" % route)
        if not routes[route]["available"]:
            raise ApiError(400, "route_unavailable",
                           "This route is only available in the 64-bit (x86_64) package." if route in ("optiscaler", "rtx-remix-mc")
                           else "This route is not available.")
        is_opti_like = route in ("optiscaler", "rtx-remix-mc")
        want_nr = True if not is_opti_like else bool(body.get("nr", route == "optiscaler"))
        want_openrr = bool(body.get("openrr"))
        want_opensr = bool(body.get("opensr"))
        want_camera_filters = bool(body.get("cameraFilters"))
        want_optipatcher = bool(body.get("optipatcher"))
        openrr_spoof = "full" if body.get("openrrSpoof") == "full" else "auto"
        raw_proxy = str(body.get("proxy") or "dxgi.dll").strip().lower()
        try:
            proxy = addons.normalize_proxy_name(raw_proxy)
        except ValueError as exc:
            raise ApiError(400, "bad_proxy_dll", str(exc))
        if route != "optiscaler":
            proxy = "dxgi.dll"
        if want_openrr:
            if not is_opti_like or not self.pkg.has_openrr:
                raise ApiError(400, "openrr_unavailable",
                               "OtterRR is only available on the 64-bit (x86_64) OptiScaler route.")
        if want_opensr and (route != "optiscaler" or not self.pkg.has_opensr):
            raise ApiError(400, "opensr_unavailable",
                           "OpenSR is only available on the 64-bit (x86_64) OptiScaler route (D3D12 under Proton).")
        if want_camera_filters:
            if not is_opti_like or not self.pkg.has_camera_filters:
                raise ApiError(400, "camerafilters_unavailable",
                               "CameraFilters is only available on the 64-bit (x86_64) OptiScaler route.")
        if want_optipatcher:
            if not is_opti_like or not self.pkg.has_optipatcher:
                raise ApiError(400, "optipatcher_unavailable",
                               "OptiPatcher is only available on the 64-bit (x86_64) OptiScaler route.")
        if route == "optiscaler" and not any((want_nr, want_openrr, want_opensr, want_camera_filters)):
            raise ApiError(400, "plugin_required", "Select at least one plugin (Mochizuki NR, OtterRR, OpenSR, or CameraFilters).")

        model = body.get("model") or None
        if model is not None and model not in MODELS:
            raise ApiError(400, "bad_model", "unknown model: %s" % model)
        style = "wilsjo2" if body.get("style") == "wilsjo2" else "renodx"
        lumenite = bool(body.get("lumenite")) and not is_opti_like
        dll = (body.get("dll") or "").strip() or None
        dlssd = (body.get("dlssd") or "").strip() or None
        if want_nr:
            if dll:
                dll = os.path.expanduser(dll)
                if not path_ok_for_dll(dll):
                    raise ApiError(400, "dll_invalid", "Not an nvngx_dlssnr.dll or .zip file: %s" % dll)
            elif not self.pkg.model_status()["ready"] and not body.get("skipModelCheck"):
                raise ApiError(400, "model_required",
                               "The package has no model yet: choose NVIDIA's nvngx_dlssnr.dll (310.9.16 or 310.8.0) "
                               "or a zip containing it. It is needed only the first time.")
        if want_openrr and dlssd:
            dlssd = os.path.expanduser(dlssd)
            if not path_ok_for_dll(dlssd):
                raise ApiError(400, "dlssd_invalid", "Not an nvngx_dlssd.dll or .zip file: %s" % dlssd)

        active_lang = (self.state.snapshot().get("settings", {}).get("lang") or default_lang())
        post_step = None
        install_sh_ov = None
        openrr_snap = None
        opensr_dll = None
        if route == "rtx-remix-mc":
            cmd = None
            op_override = self.updates.active_optipatcher_path() if want_optipatcher else None
            orr_override = self.updates.active_openrr_override() if want_openrr else None
            rtx_override = self.updates.active_rtx_mc_override()
            dnr_override = self.updates.active_dlssnr_override() if want_nr else None
            cf_override = self.updates.active_camera_filters_override() if want_camera_filters else None
            active_rtx_ver = (rtx_override or {}).get("version") or self.pkg.rtx_remix_mc_version
            if not body.get("forceRtxMcVersion"):
                mc_ver = library.inspect_rtx_remix_mc_version(Path(folder), active_rtx_ver)
                wk = mc_ver.get("warningKind")
                if wk == "legacy_01x":
                    raise ApiError(
                        409,
                        "rtx_mc_legacy_version",
                        "Incompatible RTX Remix for Minecraft version detected: %s (patch %s requires >= 0.2.0)."
                        % (mc_ver.get("detectedVersion") or "0.1.x", active_rtx_ver),
                        extra={
                            "detectedVersion": mc_ver.get("detectedVersion") or "0.1.x",
                            "patchVersion": active_rtx_ver,
                            "releaseUrl": "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases",
                        },
                    )
                if wk == "unlaunched_upgrade":
                    raise ApiError(
                        409,
                        "rtx_mc_unlaunched_upgrade",
                        "RTX Remix for Minecraft mod version %s differs from extracted marker %s."
                        % (mc_ver.get("modVersion") or "", mc_ver.get("markerVersion") or ""),
                        extra={
                            "modVersion": mc_ver.get("modVersion") or "",
                            "markerVersion": mc_ver.get("markerVersion") or "",
                            "patchVersion": active_rtx_ver,
                        },
                    )
            runner = lambda log: addons.install_rtx_remix_mc(  # noqa: E731
                self.pkg, Path(folder), want_nr, want_openrr, openrr_spoof, want_optipatcher, dlssd, log,
                lang=active_lang, optipatcher_override=op_override, openrr_override=orr_override,
                rtx_mc_override=rtx_override, dlssnr_override=dnr_override,
                want_camera_filters=want_camera_filters, camera_filters_override=cf_override,
            )
        else:
            if route == "optiscaler" and want_openrr:
                openrr_snap = addons.snapshot_openrr_user_state(Path(folder))
            if want_opensr:
                opensr_dll = addons.read_opensr_user_dll(Path(folder))
            install_sh_ov = self.updates.prepare_dlssnr_install_sh() if want_nr else None
            cmd = build_command(
                self.pkg, folder, "install", route, model, style, lumenite, dll,
                install_sh_override=install_sh_ov,
            ) if want_nr else None
            runner = None if want_nr else (lambda log: addons.install_optiscaler_only(self.pkg, Path(folder), log, proxy=proxy))
            if route == "optiscaler":
                op_override = self.updates.active_optipatcher_path() if want_optipatcher else None
                orr_override = self.updates.active_openrr_override() if want_openrr else None
                osr_override = self.updates.active_opensr_override() if want_opensr else None
                cf_override = self.updates.active_camera_filters_override() if want_camera_filters else None
                post_step = lambda log: addons.apply_optiscaler_addons(  # noqa: E731
                    self.pkg, Path(folder), want_nr, want_openrr, openrr_spoof, want_optipatcher, dlssd, log,
                    lang=active_lang, optipatcher_override=op_override, openrr_override=orr_override,
                    want_camera_filters=want_camera_filters, camera_filters_override=cf_override,
                    want_opensr=want_opensr, opensr_override=osr_override, preserved_opensr_dll=opensr_dll,
                    preserved_openrr=openrr_snap, proxy=proxy,
                )
            elif active_lang == "zh" and want_nr:
                def _apply_zh(log):
                    addons.apply_plugin_language(Path(folder), lang=active_lang, want_nr=True, want_openrr=False)
                    return 0
                post_step = _apply_zh

        meta = {
            "gameId": g["id"], "name": g["name"], "folder": folder, "route": route,
            "model": (model or "CC_SMALL_FP8") if want_nr else None,
            "style": style, "lumenite": lumenite, "withDll": bool(dll),
            "nr": want_nr, "openrr": want_openrr, "opensr": want_opensr, "cameraFilters": want_camera_filters,
            "openrrSpoof": openrr_spoof, "optipatcher": want_optipatcher, "proxy": proxy,
        }
        choices = {
            "route": route, "model": model or "CC_SMALL_FP8", "style": style, "lumenite": lumenite,
            "nr": want_nr, "openrr": want_openrr, "opensr": want_opensr, "cameraFilters": want_camera_filters,
            "openrrSpoof": openrr_spoof, "optipatcher": want_optipatcher, "proxy": proxy,
        }
        self.state.update(lambda d: d["choices"].__setitem__(g["id"], choices))

        def done(job):
            try:
                if job.exit_code == 0:
                    if want_nr and dll:
                        self.updates.sync_extracted_models_back()
                    rec = {
                        "route": route, "model": meta["model"], "style": style, "lumenite": lumenite,
                        "nr": want_nr, "openrr": want_openrr, "opensr": want_opensr, "cameraFilters": want_camera_filters,
                        "openrrSpoof": openrr_spoof, "optipatcher": want_optipatcher, "proxy": proxy,
                        "launch": job.result.get("launch"), "launchAlt": job.result.get("launchAlt"),
                        "gameId": g["id"], "name": g["name"], "time": int(time.time()),
                        "package": str(self.pkg.root), "arch": self.pkg.arch,
                        "hotInstaller": bool(install_sh_ov and install_sh_ov != self.pkg.install_sh),
                    }
                    self.state.update(lambda d: d["installs"].__setitem__(folder, rec))
                self.refresh_game(g["id"])
            finally:
                addons.cleanup_openrr_snapshot(openrr_snap)
        try:
            return self._start("install", cmd, meta, done, post_step=post_step, runner=runner)
        except Exception:
            addons.cleanup_openrr_snapshot(openrr_snap)
            raise

    def start_simple(self, kind: str, body: dict):
        with self.operation():
            return self._start_simple(kind, body)

    def _start_simple(self, kind: str, body: dict):
        g = self.game(str(body.get("id") or ""))
        folder = g["folder"]
        if not self.pkg.ok:
            raise ApiError(400, "no_package", "The package payload (install.sh) was not found.")
        if not Path(folder).is_dir():
            raise ApiError(400, "folder_missing", "The game folder does not exist: %s" % folder)
        record = self.state.snapshot()["installs"].get(folder, {})
        override = self.updates.active_dlssnr_override() if record.get("hotInstaller") else None
        cmd = build_command(self.pkg, folder, kind,
                            install_sh_override=override["path"] / "install.sh" if override else None)
        meta = {"gameId": g["id"], "name": g["name"], "folder": folder}

        def done(job):
            if kind == "remove" and job.exit_code == 0:
                self.state.update(lambda d: d["installs"].pop(folder, None))
            self.refresh_game(g["id"])
        return self._start(kind, cmd, meta, done)

    def _start(self, kind, cmd, meta, done, post_step=None, runner=None):
        try:
            job = self.jobs.start(kind, cmd, meta, cwd=str(self.pkg.root), on_done=done,
                                  post_step=post_step, runner=runner)
        except RuntimeError:
            raise ApiError(409, "busy", "Another operation is still running.")
        return {"job": job.to_dict()}

    # -- file browser ---------------------------------------------------------------------------
    def places(self) -> list:
        out = [{"key": "home", "path": str(self.home)}]
        for name in ("Downloads", "Desktop", "Documents"):
            p = self.home / name
            if p.is_dir():
                out.append({"key": name.lower(), "path": str(p)})
        seen = set()
        for root in library.steam_roots(self.home):
            for lib in library.steam_libraries(root):
                common = lib / "steamapps" / "common"
                if common.is_dir() and str(common) not in seen:
                    seen.add(str(common))
                    out.append({"key": "steam", "path": str(common)})
        user = os.environ.get("USER") or self.home.name
        for base in (Path("/run/media") / user, Path("/media") / user, Path("/mnt")):
            try:
                for e in sorted(os.scandir(base), key=lambda e: e.name):
                    if e.is_dir():
                        out.append({"key": "drive", "path": e.path})
            except OSError:
                pass
        return out

    def browse(self, path: str | None, mode: str, hidden: bool) -> dict:
        p = Path(os.path.expanduser(path)) if path else self.home
        if p.is_file():
            p = p.parent
        while not p.is_dir() and p != p.parent:
            p = p.parent
        entries = []
        error = None
        try:
            items = list(os.scandir(p))
        except OSError as e:
            items, error = [], str(e.strerror or e)
        for e in items:
            if not hidden and e.name.startswith("."):
                continue
            try:
                is_dir = e.is_dir()
            except OSError:
                continue
            if is_dir:
                entries.append({"name": e.name, "dir": True})
            elif mode in ("model", "dlssd") and e.name.lower().endswith((".dll", ".zip")):
                try:
                    size = e.stat().st_size
                except OSError:
                    size = None
                entries.append({"name": e.name, "dir": False, "size": size})
            elif mode == "dir" and e.name.lower().endswith(".exe"):
                entries.append({"name": e.name, "dir": False, "exe": True})
        entries.sort(key=lambda x: (not x["dir"], x["name"].casefold()))
        return {"path": str(p), "parent": str(p.parent) if p != p.parent else None,
                "entries": entries[:3000], "truncated": len(entries) > 3000, "error": error}

    # -- info -------------------------------------------------------------------------------------
    def info(self) -> dict:
        snap = self.state.snapshot()
        d_path, _ = desktop.desktop_paths()
        ov_path = self.updates.active_presets_overlay_path()
        inc_pre = self.include_prerelease(snap["settings"])
        return {
            "package": self.pkg.info(),
            "model": self.pkg.model_status() if self.pkg.ok else {"aardwold": "missing", "small": "missing",
                                                                    "ready": False, "complete": False},
            "dlssd": self.pkg.dlssd_status() if self.pkg.ok else {"cached": False, "path": None},
            "presets": presets.public_list(ov_path),
            "presetCategories": presets.public_categories(ov_path),
            "updates": self.updates.status(include_prerelease=inc_pre),
            "settings": snap["settings"],
            "effectiveIncludePrerelease": inc_pre,
            "defaultLang": default_lang(),
            "desktopInstalled": d_path.exists(),
            "busy": self.jobs.busy(),
            "hardware": self.hardware(),
            "proxyNames": list(proxy_wiki.PROXY_NAMES),
            "home": str(self.home),
            "stateFile": str(self.state.path),
        }


class Handler(BaseHTTPRequestHandler):
    server_version = "OptiScalerNR"
    sys_version = ""
    protocol_version = "HTTP/1.1"
    app: App = None  # set on the subclass created by make_server

    def log_message(self, fmt, *args):  # quiet unless debugging
        if os.environ.get("OPTISCALER_NR_DEBUG"):
            super().log_message(fmt, *args)

    # -- plumbing ---------------------------------------------------------------------------------
    def _host_ok(self) -> bool:
        host = (self.headers.get("Host") or "").strip().lower()
        allowed = {"127.0.0.1:%d" % self.app.port, "localhost:%d" % self.app.port}
        if host not in allowed:
            return False
        origin = self.headers.get("Origin")
        if origin and origin.lower() not in {"http://" + a for a in allowed}:
            return False
        return True

    def _token_ok(self, query: dict) -> bool:
        tok = self.headers.get("X-NR-Token") or (query.get("t") or [""])[0]
        return bool(tok) and hmac.compare_digest(tok.encode(), self.app.token.encode())

    def _headers(self, status: int, ctype: str, length: int | None, extra: dict | None = None):
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        if length is not None:
            self.send_header("Content-Length", str(length))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("X-Frame-Options", "DENY")
        self.send_header("Content-Security-Policy", CSP)
        for k, v in (extra or {}).items():
            self.send_header(k, v)
        self.end_headers()

    def _send(self, status: int, body: bytes, ctype: str, extra: dict | None = None):
        self._headers(status, ctype, len(body), extra)
        if self.command != "HEAD":
            self.wfile.write(body)

    def _json(self, obj, status: int = 200):
        self._send(status, json.dumps(obj, ensure_ascii=False).encode("utf-8"), "application/json; charset=utf-8")

    def _error(self, status: int, code: str, message: str, extra: dict | None = None):
        payload = {"ok": False, "error": code, "message": message}
        if extra:
            payload.update(extra)
        self._json(payload, status)

    def _body(self, max_body: int = MAX_BODY) -> dict:
        ctype = (self.headers.get("Content-Type") or "").split(";")[0].strip().lower()
        if ctype != "application/json":
            raise ApiError(415, "bad_content_type", "JSON body required")
        length = int(self.headers.get("Content-Length") or 0)
        if length < 0 or length > max_body:
            raise ApiError(413, "too_large", "body too large")
        raw = self.rfile.read(length) if length else b"{}"
        try:
            data = json.loads(raw.decode("utf-8") or "{}")
        except ValueError:
            raise ApiError(400, "bad_json", "invalid JSON")
        if not isinstance(data, dict):
            raise ApiError(400, "bad_json", "JSON object expected")
        return data

    # -- dispatch ----------------------------------------------------------------------------------
    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        self._dispatch("GET")

    def do_POST(self):
        self._dispatch("POST")

    def _dispatch(self, method: str):
        url = urlparse(self.path)
        query = parse_qs(url.query)
        if not self._host_ok():
            return self._error(403, "bad_host", "forbidden")
        try:
            if not url.path.startswith("/api/"):
                if method != "GET":
                    return self._error(405, "method", "method not allowed")
                return self._static(url.path, query)
            if not self._token_ok(query):
                return self._error(403, "bad_token", "missing or invalid session token")
            if url.path in ("/api/heartbeat", "/api/info"):
                self.app.touch()
            fn = ROUTES.get((method, url.path))
            if fn is None:
                return self._error(404, "not_found", "no such endpoint")
            body_limit = MAX_FEEDBACK_BODY if url.path == "/api/cf/feedback" else MAX_BODY
            body = self._body(max_body=body_limit) if method == "POST" else {}
            result = fn(self, query, body)
            if result is not None:
                self._json(result)
        except ApiError as e:
            self._error(e.status, e.code, e.message, e.extra)
        except (BrokenPipeError, ConnectionResetError):
            pass
        except Exception as e:  # report, never crash the server thread silently
            traceback.print_exc()
            try:
                self._error(500, "internal", "%s: %s" % (type(e).__name__, e))
            except OSError:
                pass

    def _static(self, path: str, query: dict):
        if path in ("/", "/index.html"):
            if not self._token_ok(query):
                body = ("<!doctype html><meta charset=utf-8><title>RedOtter</title>"
                        "<p style='font-family:sans-serif'>Session token missing. Start the launcher with "
                        "OptiScalerNR-Launcher.sh.</p>").encode()
                return self._send(403, body, "text/html; charset=utf-8")
            name = "index.html"
        elif path in STATIC:
            name = STATIC[path]
        else:
            return self._error(404, "not_found", "not found")
        f = WEB_DIR / name
        try:
            data = f.read_bytes()
        except OSError:
            return self._error(404, "not_found", "not found")
        ctype = mimetypes.guess_type(name)[0] or "application/octet-stream"
        if ctype.startswith("text/") or ctype in ("application/javascript", "image/svg+xml"):
            ctype += "; charset=utf-8"
        self._send(200, data, ctype)

    # -- endpoints -----------------------------------------------------------------------------------
    def api_info(self, q, b):
        return self.app.info()

    def api_games(self, q, b):
        refresh = (q.get("refresh") or ["0"])[0] == "1"
        return {"games": [self.app.public_game(g) for g in self.app.games(refresh)]}

    def api_game(self, q, b):
        gid = (q.get("id") or [""])[0]
        if (q.get("refresh") or ["0"])[0] == "1":
            self.app.refresh_game(gid)
        return {"game": self.app.public_game(self.app.game(gid))}

    def api_art(self, q, b):
        g = self.app.game((q.get("id") or [""])[0])
        kind = (q.get("kind") or ["thumb"])[0]
        art = g.get("art") or {}
        path = art.get(kind) or art.get("hero") or art.get("thumb")
        if not path:
            raise ApiError(404, "no_art", "no art")
        try:
            data = Path(path).read_bytes()
        except OSError:
            raise ApiError(404, "no_art", "no art")
        ctype = mimetypes.guess_type(path)[0] or "image/jpeg"
        self._send(200, data, ctype)
        return None

    def api_settings(self, q, b):
        if "githubMirror" in b:
            try:
                clean_mirror = updates.sanitize_mirror(b.get("githubMirror"))
            except ValueError as e:
                raise ApiError(400, "bad_mirror", str(e))
        else:
            clean_mirror = None

        cur_settings = self.app.state.snapshot().get("settings", {})
        clean_proxy = None
        if any(k in b for k in ("proxyMode", "proxyHost", "proxyPort")):
            p_mode = b.get("proxyMode", cur_settings.get("proxyMode", "system"))
            p_host = b.get("proxyHost", cur_settings.get("proxyHost", ""))
            p_port = b.get("proxyPort", cur_settings.get("proxyPort", 0))
            try:
                clean_proxy = updates.sanitize_proxy(p_mode, p_host, p_port)
            except ValueError as e:
                raise ApiError(400, "bad_proxy", str(e))

        clean_notify = None
        if "notifyUpdates" in b:
            if not isinstance(b.get("notifyUpdates"), dict):
                raise ApiError(400, "bad_notify", "notifyUpdates must be an object.")
            clean_notify = updates.sanitize_notify_updates(b.get("notifyUpdates"), cur_settings.get("notifyUpdates"))

        clean_manifest_url = None
        if "updateManifestUrl" in b:
            try:
                clean_manifest_url = updates.sanitize_manifest_url(b.get("updateManifestUrl"))
            except ValueError as e:
                raise ApiError(400, "bad_manifest_url", str(e))

        clean_sources = None
        if "componentSources" in b:
            raw_cs = b.get("componentSources")
            if not isinstance(raw_cs, dict):
                raise ApiError(400, "bad_component_sources", "componentSources must be an object.")
            cur_cs = cur_settings.get("componentSources") or {}
            clean_sources = {
                "dlssnr": cur_cs.get("dlssnr") or "",
                "cameraFilters": cur_cs.get("cameraFilters") or "",
            }
            for key in ("dlssnr", "cameraFilters"):
                if key in raw_cs:
                    try:
                        clean_sources[key] = updates.sanitize_component_source(key, raw_cs.get(key))
                    except ValueError as e:
                        raise ApiError(400, "bad_component_sources", str(e))

        def apply(d):
            s = d["settings"]
            if "lang" in b and b["lang"] in ("zh", "en", None):
                s["lang"] = b["lang"]
            if b.get("theme") in ("light", "dark", "system"):
                s["theme"] = b["theme"]
            if "autoCheckUpdates" in b and isinstance(b["autoCheckUpdates"], bool):
                s["autoCheckUpdates"] = b["autoCheckUpdates"]
            if "includePrerelease" in b and (isinstance(b["includePrerelease"], bool) or b["includePrerelease"] is None):
                s["includePrerelease"] = b["includePrerelease"]
            if clean_mirror is not None:
                s["githubMirror"] = clean_mirror
            if clean_manifest_url is not None:
                s["updateManifestUrl"] = clean_manifest_url
            if clean_sources is not None:
                s["componentSources"] = clean_sources
            if clean_proxy is not None:
                s["proxyMode"] = clean_proxy["mode"]
                s["proxyHost"] = clean_proxy["host"]
                s["proxyPort"] = clean_proxy["port"]
            if clean_notify is not None:
                s["notifyUpdates"] = clean_notify
        self.app.state.update(apply)
        snap = self.app.state.snapshot()
        if clean_manifest_url is not None or clean_sources is not None:
            s_now = snap.get("settings") or {}
            with self.app._updates_lock:
                self.app.configure_update_sources(s_now)
        inc_pre = self.app.include_prerelease(snap["settings"])
        return {
            "ok": True,
            "settings": snap["settings"],
            "effectiveIncludePrerelease": inc_pre,
            "updates": self.app.updates.status(include_prerelease=inc_pre),
        }

    def api_updates(self, q, b):
        return {"ok": True, "updates": self.app.updates.status(include_prerelease=self.app.include_prerelease())}

    def api_updates_progress(self, q, b):
        active = self.app.update_transfer
        if not active or active[0] != (q.get("id") or [""])[0]:
            return {"active": False}
        received, total = active[1].progress
        return {"active": True, "received": received, "total": total, "cancellable": active[1].cancellable}

    def api_updates_cancel(self, q, b):
        active = self.app.update_transfer
        if not active or not active[0] or active[0] != b.get("transferId"):
            return {"ok": False}
        return {"ok": active[1].cancel()}

    def api_updates_check(self, q, b):
        snap = self.app.state.snapshot()
        s = snap.get("settings") or {}
        force = bool(b.get("force", True))
        inc_pre = self.app.include_prerelease(s)
        mirror = s.get("githubMirror") or ""
        proxy = self.app.proxy_config(s)
        with self.app._updates_lock:
            st = self.app.updates.check(force=force, include_prerelease=inc_pre, mirror=mirror, proxy=proxy)
        return {"ok": True, "updates": st}

    def api_updates_apply(self, q, b):
        target = str(b.get("target") or "").strip()
        if target not in ("dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "optipatcher", "presetsOverlay", "all"):
            raise ApiError(400, "bad_target", "Unknown update target: %s" % target)
        if target == "optipatcher" and not (self.app.pkg.bits == 64 and self.app.pkg.has_optiscaler):
            raise ApiError(400, "optipatcher_unavailable", "OptiPatcher is only available on 64-bit (x86_64) packages.")
        if target == "openrr" and not (self.app.pkg.bits == 64 and self.app.pkg.has_openrr):
            raise ApiError(400, "openrr_unavailable", "OtterRR is only available on 64-bit (x86_64) packages.")
        if target == "opensr" and not self.app.pkg.has_opensr:
            raise ApiError(400, "opensr_unavailable", "OpenSR is only available on 64-bit (x86_64) packages.")
        if target == "cameraFilters" and not (self.app.pkg.bits == 64 and self.app.pkg.has_camera_filters):
            raise ApiError(400, "camerafilters_unavailable", "CameraFilters is only available on 64-bit (x86_64) packages.")
        if target == "rtxRemixMc" and not (self.app.pkg.bits == 64 and self.app.pkg.has_rtx_remix_mc):
            raise ApiError(400, "rtx_mc_unavailable", "RTX Remix Minecraft patch is only available on 64-bit (x86_64) packages.")
        snap = self.app.state.snapshot()
        s = snap.get("settings") or {}
        inc_pre = self.app.include_prerelease(s)
        mirror = s.get("githubMirror") or ""
        proxy = self.app.proxy_config(s)
        force_check = bool(b.get("forceCheck", False))
        try:
            with self.app.update_operation(b.get("transferId")) as transfer:
                res = self.app.updates.apply(
                    target=target, mirror=mirror, include_prerelease=inc_pre, proxy=proxy, force_check=force_check,
                    transfer=transfer,
                )
        except updates.DownloadCancelled:
            res = {"updated": [], "skipped": [], "errors": {}, "cancelled": True,
                   "status": self.app.updates.status(include_prerelease=inc_pre)}
        except ApiError:
            raise
        except ValueError as e:
            raise ApiError(400, "update_invalid", str(e))
        except Exception as e:
            raise ApiError(502, "update_failed", str(e))
        ov_path = self.app.updates.active_presets_overlay_path()
        if res.get("cancelled"):
            print("Update download cancelled.", file=sys.stderr)
        return {
            "ok": True,
            "updated": res["updated"],
            "skipped": res["skipped"],
            "errors": res["errors"],
            "cancelled": res.get("cancelled", False),
            "updates": res["status"],
            "presets": presets.public_list(ov_path),
            "presetCategories": presets.public_categories(ov_path),
        }

    def api_updates_reset(self, q, b):
        target = str(b.get("target") or "").strip()
        if target not in ("dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "optipatcher", "presetsOverlay"):
            raise ApiError(400, "bad_target", "Unknown reset target: %s" % target)
        inc_pre = self.app.include_prerelease()
        with self.app.operation():
            res = self.app.updates.reset(target=target, include_prerelease=inc_pre)
        ov_path = self.app.updates.active_presets_overlay_path()
        return {
            "ok": True,
            "reset": res["reset"],
            "updates": res["status"],
            "presets": presets.public_list(ov_path),
            "presetCategories": presets.public_categories(ov_path),
        }

    def api_updates_self_update(self, q, b):
        snap = self.app.state.snapshot()
        s = snap.get("settings") or {}
        inc_pre = self.app.include_prerelease(s)
        mirror = s.get("githubMirror") or ""
        proxy = self.app.proxy_config(s)
        try:
            with self.app.update_operation(b.get("transferId")) as transfer:
                res = self.app.updates.self_update_launcher(include_prerelease=inc_pre, mirror=mirror, proxy=proxy, transfer=transfer)
                self.app.launcher_backup = res["backup"]
                self.app.restart_requested = True
        except updates.DownloadCancelled:
            print("Update download cancelled.", file=sys.stderr)
            return {"ok": True, "cancelled": True}
        except ApiError:
            raise
        except PermissionError as e:
            raise ApiError(403, "readonly_dir", str(e))
        except ValueError as e:
            raise ApiError(400, "update_invalid", str(e))
        except Exception as e:
            raise ApiError(502, "update_failed", str(e))
        self._json({"ok": True, "restarting": True, "version": res.get("version") or ""})

        def _trigger_restart():
            time.sleep(0.35)
            self.app.shutdown()

        threading.Thread(target=_trigger_restart, name="self-update-restart", daemon=True).start()
        return None

    def api_library_add(self, q, b):
        raw = os.path.expanduser(str(b.get("path") or "").strip())
        if not raw or not Path(raw).is_dir():
            raise ApiError(400, "not_a_folder", "Not a folder: %s" % raw)
        path = str(Path(raw).resolve())
        self.app.state.update(lambda d: path in d["manual"] or d["manual"].append(path))
        games = self.app.games(refresh=True)
        gid = library.manual_game(path)["id"]
        match = next((g for g in games if g["id"] == gid), None)
        if match is None:  # the folder already belongs to a scanned game
            folder, _ = library.resolve_game_folder(path)
            match = next((g for g in games if g["folder"] == str(folder)), None)
        return {"ok": True, "id": match["id"] if match else None}

    def api_library_remove(self, q, b):
        g = self.app.game(str(b.get("id") or ""))
        if g.get("source") != "manual":
            raise ApiError(400, "not_manual", "Only manually added games can be removed from the list.")
        self.app.state.update(lambda d: d.__setitem__("manual", [m for m in d["manual"] if m != g["installDir"]]))
        self.app.games(refresh=True)
        return {"ok": True}

    def api_library_override(self, q, b):
        gid = str(b.get("id") or "")
        self.app.game(gid)
        folder = b.get("folder")
        if folder:
            folder = str(Path(os.path.expanduser(str(folder))).resolve())
            if not Path(folder).is_dir():
                raise ApiError(400, "not_a_folder", "Not a folder: %s" % folder)
            self.app.state.update(lambda d: d["overrides"].__setitem__(gid, folder))
        else:
            self.app.state.update(lambda d: d["overrides"].pop(gid, None))
        self.app.games(refresh=True)
        return {"ok": True, "game": self.app.public_game(self.app.game(gid))}

    def api_browse(self, q, b):
        mode = (q.get("mode") or ["dir"])[0]
        hidden = (q.get("hidden") or ["0"])[0] == "1"
        safe_mode = mode if mode in ("model", "dlssd") else "dir"
        res = self.app.browse((q.get("path") or [""])[0] or None, safe_mode, hidden)
        res["places"] = self.app.places()
        return res

    def api_install(self, q, b):
        return self.app.start_install(b)

    def api_uninstall(self, q, b):
        return self.app.start_simple("remove", b)

    def api_logs(self, q, b):
        return self.app.start_simple("logs", b)

    def api_preset_apply(self, q, b):
        g = self.app.game(str(b.get("id") or ""))
        preset_id = str(b.get("presetId") or "").strip()
        ov_path = self.app.updates.active_presets_overlay_path()
        if presets.get_preset(preset_id, overlay_path=ov_path) is None:
            raise ApiError(400, "bad_preset", "Unknown built-in preset: %s" % preset_id)
        folder = Path(g["folder"])
        if not folder.is_dir():
            raise ApiError(400, "folder_missing", "The game folder does not exist: %s" % folder)
        try:
            with self.app.operation():
                with self.app.jobs.exclusive():
                    if not (folder / "dlssnr-amd.ini").is_file() or (folder / "dlssnr-amd.ini").is_symlink():
                        raise ApiError(400, "no_dlssnr_ini", "dlssnr-amd.ini was not found in %s." % folder)
                    res = presets.apply_preset_to_game(folder, preset_id, overlay_path=ov_path)
        except RuntimeError as exc:
            if str(exc) == "busy":
                raise ApiError(409, "busy", "Another operation is still running.") from exc
            raise
        except ValueError as exc:
            raise ApiError(400, "invalid_ini", str(exc)) from exc
        self.app.refresh_game(g["id"])
        return {
            "ok": True,
            "backup": res["backup"],
            "cameraFiltersBackup": res.get("cameraFiltersBackup"),
            "preset": res["preset"],
            "missingModels": res["missingModels"],
            "cameraFiltersApplied": res.get("cameraFiltersApplied", False),
            "cameraFiltersMissingPlugin": res.get("cameraFiltersMissingPlugin", False),
            "game": self.app.public_game(self.app.game(g["id"])),
        }

    def api_preset_export(self, q, b):
        preset_id = (q.get("preset") or [""])[0].strip()
        ov_path = self.app.updates.active_presets_overlay_path()
        preset = presets.get_preset(preset_id, overlay_path=ov_path)
        if preset is None:
            raise ApiError(400, "bad_preset", "Unknown built-in preset: %s" % preset_id)
        gid = (q.get("id") or [""])[0].strip()
        base_bytes = None
        if gid:
            g = self.app.game(gid)
            game_ini = Path(g["folder"]) / "dlssnr-amd.ini"
            if game_ini.is_file() and not game_ini.is_symlink():
                base_bytes = game_ini.read_bytes()
        if base_bytes is None and self.app.pkg.ok and self.app.pkg.root:
            for rel in ("ini/dlssnr-amd-optiscaler-renodx.ini", "ini/dlssnr-amd-optiscaler.ini"):
                cand = self.app.pkg.root / rel
                if cand.is_file():
                    base_bytes = cand.read_bytes()
                    break
        data = presets.apply_preset_bytes(base_bytes, preset) if base_bytes is not None else preset["iniSource"].encode("utf-8")
        cf_ini = (preset.get("cameraFiltersIni") or "").strip()
        if cf_ini:
            import io, zipfile
            buf = io.BytesIO()
            cf_bytes = presets.apply_camera_filters_bytes(None, cf_ini)
            with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_DEFLATED) as zf:
                zf.writestr("dlssnr-amd.ini", data)
                zf.writestr("CameraFilters.ini", cf_bytes)
            safe_name = preset["id"] + ".zip"
            self._send(200, buf.getvalue(), "application/zip", {"Content-Disposition": 'attachment; filename="%s"' % safe_name})
            return
        self._send(200, data, "text/plain; charset=utf-8", {"Content-Disposition": 'attachment; filename="dlssnr-amd.ini"'})
        return None

    def api_job(self, q, b):
        job = self.app.jobs.get((q.get("id") or [""])[0]) if q.get("id") else self.app.jobs.latest()
        if job is None:
            return {"job": None}
        since = int((q.get("since") or ["0"])[0] or 0)
        return {"job": job.to_dict(max(0, since))}

    def api_open(self, q, b):
        target = b.get("target")
        if target == "release":
            st = self.app.updates.status(include_prerelease=self.app.include_prerelease())
            lu = st.get("launcher") or {}
            cand = str(lu.get("url") or "")
            mf_url = st.get("configuredManifestUrl") or ""
            url = cand if updates._is_allowed_manifest_target_url("launcher", cand, mf_url) else updates.canonical_release_url(b.get("tag"))
            return {"ok": desktop.open_path(url), "url": url}
        if target == "package":
            path = self.app.pkg.root
        elif target == "logs":
            p = Path(str(b.get("path") or ""))
            if not (p.is_file() and p.name.startswith(("dlssnr-amd-logs-", "redotter-diag-", "RedOtter-logs-", "红水獭日志包-"))):
                raise ApiError(400, "bad_path", "not a log archive")
            path = p.parent
        else:
            path = Path(self.app.game(str(b.get("id") or ""))["folder"])
        if not path or not Path(path).is_dir():
            raise ApiError(400, "bad_path", "folder not found")
        return {"ok": desktop.open_path(str(path))}

    # -- v2.5.0 parity endpoints --------------------------------------------------------------------
    def _active_manifest(self) -> dict:
        with self.app.updates._lock:
            mf = self.app.updates._state.get("manifest")
            return dict(mf) if isinstance(mf, dict) else {}

    def _net_opts(self) -> tuple[dict, str]:
        s = self.app.state.snapshot().get("settings") or {}
        return self.app.proxy_config(s), str(s.get("githubMirror") or "")

    def _validate_cf_presets_path(self, raw_path: str) -> Path:
        raw = os.path.expanduser(str(raw_path or "").strip())
        if not raw:
            raise ApiError(400, "bad_path", "presets.ini path is required.")
        p = Path(raw)
        if p.name.lower() != "presets.ini":
            raise ApiError(400, "bad_path", "Only CameraFilters presets.ini files are allowed.")
        if p.is_symlink():
            raise ApiError(400, "bad_path", "Refusing symlinked presets.ini.")
        return p

    def _apply_sharecode_body(self, b: dict) -> dict:
        g = self.app.game(str(b.get("id") or ""))
        folder = Path(g["folder"])
        if not folder.is_dir():
            raise ApiError(400, "folder_missing", "The game folder does not exist: %s" % folder)
        extracted = sharecode.extract_code(str(b.get("code") or ""))
        if not extracted:
            raise ApiError(400, "invalid_code", "No valid MZ share code found.")
        try:
            with self.app.operation():
                with self.app.jobs.exclusive():
                    res = sharecode.apply_share_code_to_game(folder, extracted)
        except RuntimeError as exc:
            if str(exc) == "busy":
                raise ApiError(409, "busy", "Another operation is still running.") from exc
            raise
        except sharecode.CodeError as exc:
            raise ApiError(400, exc.reason or "invalid_code", str(exc)) from exc
        except (FileNotFoundError, ValueError, OSError) as exc:
            raise ApiError(400, "apply_failed", str(exc)) from exc
        self.app.refresh_game(g["id"])
        return {
            "ok": True,
            "kind": res["kind"],
            "backups": res["backups"],
            "updated": res["updated"],
            "hasCameraFiltersPlugin": res["hasCameraFiltersPlugin"],
            "game": self.app.public_game(self.app.game(g["id"])),
        }

    def api_sharecode_export(self, q, b):
        g = self.app.game(str(b.get("id") or ""))
        folder = Path(g["folder"])
        inc_nr = bool(b.get("includeNr", True))
        inc_cf = bool(b.get("includeCf", False))
        note = str(b.get("note") or "")
        if not inc_nr and not inc_cf:
            raise ApiError(400, "empty", "Select at least DLSSNR or CameraFilters to export.")
        nr_bytes = None
        cf_bytes = None
        if inc_nr:
            p_nr = folder / "dlssnr-amd.ini"
            if p_nr.is_file() and not p_nr.is_symlink():
                nr_bytes = p_nr.read_bytes()
            elif not inc_cf:
                raise ApiError(400, "no_dlssnr_ini", "dlssnr-amd.ini was not found in %s." % folder)
        if inc_cf:
            p_cf = folder / "CameraFilters.ini"
            if p_cf.is_file() and not p_cf.is_symlink():
                cf_bytes = p_cf.read_bytes()
            elif not inc_nr:
                raise ApiError(400, "no_cf_ini", "CameraFilters.ini was not found in %s." % folder)
        game_tag = Path(g.get("exe") or folder.name).stem
        try:
            code = sharecode.encode(nr_bytes, cf_bytes, game=game_tag, note=note)
            dec = sharecode.decode(code)
        except sharecode.CodeError as exc:
            raise ApiError(400, exc.reason or "encode_failed", str(exc)) from exc
        return {
            "ok": True,
            "code": code,
            "kind": dec.community_kind,
            "summaryZh": sharecode.summary(dec, zh=True),
            "summaryEn": sharecode.summary(dec, zh=False),
            "nrCount": len(dec.entries),
            "cfCount": len(dec.cf_entries),
            "fingerprint": sharecode.content_fingerprint(dec),
        }

    def api_sharecode_preview(self, q, b):
        extracted = sharecode.extract_code(str(b.get("code") or ""))
        if not extracted:
            raise ApiError(400, "invalid_code", "No valid MZ share code found.")
        try:
            dec = sharecode.decode(extracted)
        except sharecode.CodeError as exc:
            raise ApiError(400, exc.reason or "invalid_code", str(exc)) from exc
        changes: list[dict] = []
        gid = str(b.get("id") or "").strip()
        if gid:
            g = self.app.game(gid)
            folder = Path(g["folder"])
            if dec.has_dlssnr and (folder / "dlssnr-amd.ini").is_file() and not (folder / "dlssnr-amd.ini").is_symlink():
                try:
                    changes.extend(sharecode.changed_entries((folder / "dlssnr-amd.ini").read_bytes(), dec))
                except sharecode.CodeError:
                    pass
            if dec.has_camera_filters:
                p_cf = folder / "CameraFilters.ini"
                cf_raw = p_cf.read_bytes() if (p_cf.is_file() and not p_cf.is_symlink()) else None
                changes.extend(sharecode.changed_cf_entries(cf_raw, dec))
        return {
            "ok": True,
            "code": extracted,
            "version": dec.version,
            "kind": dec.community_kind,
            "gameTag": dec.game_tag,
            "note": dec.note,
            "hasDlssnr": dec.has_dlssnr,
            "hasCameraFilters": dec.has_camera_filters,
            "nrCount": len(dec.entries),
            "cfCount": len(dec.cf_entries),
            "summaryZh": sharecode.summary(dec, zh=True),
            "summaryEn": sharecode.summary(dec, zh=False),
            "fingerprint": sharecode.content_fingerprint(dec),
            "changes": changes[:200],
        }

    def api_sharecode_apply(self, q, b):
        return self._apply_sharecode_body(b)

    def api_community_presets(self, q, b):
        proxy, mirror = self._net_opts()
        force = (q.get("force") or ["0"])[0] == "1"
        cat = community.load_catalog(
            self.app.cache_dir, manifest=self._active_manifest(), proxy=proxy, mirror=mirror, force=force,
            pkg_root=self.app.pkg.root,
        )
        active_lang = (self.app.state.snapshot().get("settings", {}).get("lang") or default_lang())
        filtered = community.filter_presets(
            cat["presets"],
            query=(q.get("q") or [""])[0],
            kind=(q.get("kind") or [""])[0],
            tag=(q.get("tag") or [""])[0],
            game_exe=(q.get("exe") or [""])[0],
            zh=(active_lang == "zh"),
        )
        return {
            "ok": True,
            "enabled": cat["enabled"],
            "relayAvailable": cat["relayAvailable"],
            "tags": cat["tags"],
            "presets": filtered,
            "total": len(cat["presets"]),
        }

    def api_community_apply(self, q, b):
        return self._apply_sharecode_body(b)

    def api_community_publish(self, q, b):
        g = self.app.game(str(b.get("id") or ""))
        extracted = sharecode.extract_code(str(b.get("code") or ""))
        if not extracted:
            raise ApiError(400, "invalid_code", "No valid MZ share code found.")
        try:
            dec = sharecode.decode(extracted)
        except sharecode.CodeError as exc:
            raise ApiError(400, exc.reason or "invalid_code", str(exc)) from exc
        kind = str(b.get("kind") or dec.community_kind).strip()
        proxy, mirror = self._net_opts()
        cat = community.load_catalog(
            self.app.cache_dir, manifest=self._active_manifest(), proxy=proxy, mirror=mirror, force=False,
            pkg_root=self.app.pkg.root,
        )
        if not cat["relayAvailable"]:
            raise ApiError(400, "relay_unavailable", "Community preset relay is unavailable.")
        game_tag = Path(g.get("exe") or g["folder"]).stem or g["name"]
        if not b.get("forceDuplicate"):
            dup = community.find_duplicate(cat["presets"], sharecode.content_fingerprint(dec), game_tag)
            if dup is not None:
                raise ApiError(409, "duplicate", "A preset with identical parameters already exists.", extra={"duplicate": dup})
        hw = self.app.hardware()
        st = self.app.updates.status(include_prerelease=self.app.include_prerelease())
        items = st.get("items") or {}
        versions = {
            "launcher": self.app.pkg.version,
            "dlssnr": (items.get("dlssnr") or {}).get("activeVersion") or self.app.pkg.upstream_version,
            "cameraFilters": (items.get("cameraFilters") or {}).get("activeVersion") or self.app.pkg.camera_filters_version,
        }
        tags = [str(t) for t in (b.get("tags") or ()) if isinstance(t, str)]
        try:
            relay_id = community.publish_preset(
                cat["relayEndpoint"],
                kind=kind,
                game=game_tag,
                game_name=str(b.get("gameName") or g["name"]),
                code=extracted,
                hardware=hw,
                tags=tags,
                versions=versions,
                proxy=proxy,
            )
        except ValueError as exc:
            raise ApiError(400, "publish_invalid", str(exc)) from exc
        except Exception as exc:
            raise ApiError(502, "publish_failed", str(exc)) from exc
        return {"ok": True, "relayId": relay_id}

    def api_profiles_list(self, q, b):
        gid = (q.get("id") or [""])[0].strip()
        game_key = ""
        if gid:
            g = self.app.game(gid)
            game_key = g["folder"]
        res = {k: self.app.profiles.list_profiles(k) for k in profiles.KIND_FILES}
        sels = {k: (self.app.profiles.get_selection(k, game_key) if game_key else "") for k in profiles.KIND_FILES}
        return {"ok": True, "profiles": res, "selections": sels}

    def api_profiles_save(self, q, b):
        kind = str(b.get("kind") or "").strip().lower()
        g = self.app.game(str(b.get("id") or ""))
        name = str(b.get("name") or "").strip()
        try:
            saved = self.app.profiles.save_from_game(kind, Path(g["folder"]), name)
            self.app.profiles.set_selection(kind, g["folder"], saved)
        except profiles.ProfileError as exc:
            raise ApiError(400, exc.code, str(exc)) from exc
        return {"ok": True, "name": saved, "profiles": self.app.profiles.list_profiles(kind)}

    def api_profiles_import(self, q, b):
        import base64
        kind = str(b.get("kind") or "").strip().lower()
        name = str(b.get("name") or "").strip()
        content = b.get("content")
        if not isinstance(content, str):
            raise ApiError(400, "bad_content", "Profile content string required.")
        try:
            if b.get("encoding") == "base64":
                raw = base64.b64decode(content, validate=True)
            else:
                raw = content.encode("utf-8")
            saved = self.app.profiles.import_bytes(kind, raw, name)
        except (ValueError, profiles.ProfileError) as exc:
            code = exc.code if isinstance(exc, profiles.ProfileError) else "bad_content"
            raise ApiError(400, code, str(exc)) from exc
        return {"ok": True, "name": saved, "profiles": self.app.profiles.list_profiles(kind)}

    def api_profiles_export(self, q, b):
        import re
        kind = (q.get("kind") or [""])[0].strip().lower()
        name = (q.get("name") or [""])[0].strip()
        try:
            data = self.app.profiles.read_profile(kind, name)
        except profiles.ProfileError as exc:
            raise ApiError(400, exc.code, str(exc)) from exc
        safe_fn = re.sub(r"[^a-zA-Z0-9._-]+", "_", name).strip("_") or "profile"
        self._send(200, data, "text/plain; charset=utf-8", {"Content-Disposition": 'attachment; filename="%s.ini"' % safe_fn})
        return None

    def api_profiles_apply(self, q, b):
        kind = str(b.get("kind") or "").strip().lower()
        name = str(b.get("name") or "").strip()
        g = self.app.game(str(b.get("id") or ""))
        try:
            with self.app.operation():
                with self.app.jobs.exclusive():
                    res = self.app.profiles.apply_profile(kind, Path(g["folder"]), name)
            self.app.profiles.set_selection(kind, g["folder"], name)
        except RuntimeError as exc:
            if str(exc) == "busy":
                raise ApiError(409, "busy", "Another operation is still running.") from exc
            raise
        except profiles.ProfileError as exc:
            raise ApiError(400, exc.code, str(exc)) from exc
        self.app.refresh_game(g["id"])
        return {"ok": True, "file": res["file"], "backup": res["backup"], "game": self.app.public_game(self.app.game(g["id"]))}

    def api_profiles_rename(self, q, b):
        kind = str(b.get("kind") or "").strip().lower()
        old = str(b.get("name") or "").strip()
        new = str(b.get("newName") or "").strip()
        try:
            renamed = self.app.profiles.rename_profile(kind, old, new)
        except profiles.ProfileError as exc:
            raise ApiError(400, exc.code, str(exc)) from exc
        return {"ok": True, "name": renamed, "profiles": self.app.profiles.list_profiles(kind)}

    def api_profiles_delete(self, q, b):
        kind = str(b.get("kind") or "").strip().lower()
        name = str(b.get("name") or "").strip()
        try:
            self.app.profiles.delete_profile(kind, name)
        except profiles.ProfileError as exc:
            raise ApiError(400, exc.code, str(exc)) from exc
        return {"ok": True, "profiles": self.app.profiles.list_profiles(kind)}

    def api_hotkeys_get(self, q, b):
        gid = (q.get("id") or [""])[0].strip()
        game_dir = Path(self.app.game(gid)["folder"]) if gid else None
        pkg_root = self.app.pkg.root if self.app.pkg.ok else None
        data = hotkeys.read_hotkeys(game_dir, pkg_root)
        return {"ok": True, **data}

    def api_hotkeys_save(self, q, b):
        gid = str(b.get("id") or "").strip()
        game_dir = Path(self.app.game(gid)["folder"]) if gid else None
        pkg_root = self.app.pkg.root if self.app.pkg.ok else None
        updates_map = b.get("updates")
        if not isinstance(updates_map, dict):
            raise ApiError(400, "bad_updates", "updates object required.")
        apply_tpl = bool(b.get("applyToTemplates", False))
        try:
            with self.app.operation():
                with self.app.jobs.exclusive():
                    res = hotkeys.save_hotkeys(game_dir, pkg_root, updates_map, apply_to_templates=apply_tpl)
        except RuntimeError as exc:
            if str(exc) == "busy":
                raise ApiError(409, "busy", "Another operation is still running.") from exc
            raise
        except (ValueError, FileNotFoundError, OSError) as exc:
            raise ApiError(400, "hotkeys_invalid", str(exc)) from exc
        return {"ok": True, **res}

    def api_cf_feedback(self, q, b):
        text = b.get("text")
        if not isinstance(text, str):
            raise ApiError(400, "bad_text", "Feedback report text required.")
        hlsl_names = b.get("hlslNames")
        known = cf_tools.extract_hlsl_crcs(hlsl_names) if isinstance(hlsl_names, list) and hlsl_names else None
        lang = str(b.get("lang") or (self.app.state.snapshot().get("settings", {}).get("lang") or default_lang()))
        try:
            res = cf_tools.analyze_feedback(text, zh=(lang == "zh"), known_crcs=known)
        except ValueError as exc:
            raise ApiError(400, "bad_feedback", str(exc)) from exc
        return {"ok": True, **res}

    def api_cf_presets_get(self, q, b):
        gid = (q.get("id") or [""])[0].strip()
        game_dir = Path(self.app.game(gid)["folder"]) if gid else None
        candidates = [str(p) for p in cf_tools.discover_cf_presets_ini(game_dir, self.app.home)]
        raw_path = (q.get("path") or [""])[0].strip()
        chosen = self._validate_cf_presets_path(raw_path) if raw_path else (Path(candidates[0]) if candidates else None)
        snapshot = ""
        rows: list[dict[str, str]] = []
        if chosen is not None and chosen.is_file():
            try:
                snapshot = cf_tools.read_utf8_limited(chosen, cf_tools.MAX_PRESETS_BYTES)
                rows = cf_tools.parse_presets_ini(snapshot)
            except (ValueError, UnicodeDecodeError, OSError) as exc:
                raise ApiError(400, "bad_presets", str(exc)) from exc
        return {
            "ok": True,
            "path": str(chosen) if chosen is not None else "",
            "candidates": candidates,
            "presets": rows,
            "snapshot": snapshot,
        }

    def api_cf_presets_import(self, q, b):
        target = self._validate_cf_presets_path(str(b.get("path") or ""))
        snapshot = b.get("snapshot")
        text = b.get("text")
        if not isinstance(snapshot, str) or not isinstance(text, str):
            raise ApiError(400, "bad_payload", "snapshot and text strings required.")
        try:
            imported = cf_tools.parse_presets_ini(text)
            if len(imported) != 1:
                raise ValueError("Import file must contain exactly one [Preset] entry.")
            rows = cf_tools.append_preset(target, snapshot, imported[0])
            new_snap = cf_tools.read_utf8_limited(target, cf_tools.MAX_PRESETS_BYTES)
        except (ValueError, UnicodeDecodeError, OSError) as exc:
            raise ApiError(400, "import_failed", str(exc)) from exc
        return {"ok": True, "path": str(target), "presets": rows, "snapshot": new_snap}

    def api_cf_presets_export(self, q, b):
        target = self._validate_cf_presets_path((q.get("path") or [""])[0])
        name = (q.get("name") or [""])[0].strip()
        if not target.is_file():
            raise ApiError(404, "missing", "presets.ini not found.")
        try:
            snap = cf_tools.read_utf8_limited(target, cf_tools.MAX_PRESETS_BYTES)
            rows = cf_tools.parse_presets_ini(snap)
        except (ValueError, UnicodeDecodeError, OSError) as exc:
            raise ApiError(400, "bad_presets", str(exc)) from exc
        row = next((r for r in rows if r["Name"].casefold() == name.casefold()), None)
        if row is None:
            raise ApiError(404, "missing", "Preset not found.")
        data = cf_tools.encode_preset(row).encode("utf-8")
        self._send(200, data, "text/plain; charset=utf-8", {"Content-Disposition": 'attachment; filename="CameraFilters-Preset.ini"'})
        return None

    def api_proxy_recommend(self, q, b):
        g = self.app.game((q.get("id") or [""])[0])
        return {
            "ok": True,
            "recommendation": self.app.proxy_advisor.recommend(g),
            "proxyNames": list(proxy_wiki.PROXY_NAMES),
        }

    def api_proxy_refresh(self, q, b):
        proxy, mirror = self._net_opts()
        try:
            res = self.app.proxy_advisor.refresh_from_wiki(proxy=proxy, mirror=mirror)
        except Exception as exc:
            raise ApiError(502, "wiki_refresh_failed", str(exc)) from exc
        return res

    def api_diagnostics_triage(self, q, b):
        g = self.app.game((q.get("id") or [""])[0])
        res = diagnostics.triage_game_logs(Path(g["folder"]), self.app.hardware())
        return {"ok": True, **res}

    def api_diagnostics_pack(self, q, b):
        g = self.app.game(str(b.get("id") or ""))
        out_dir = self.app.home / "Downloads"
        if not out_dir.is_dir():
            out_dir = self.app.home
        try:
            lang = str(b.get("lang") or (self.app.state.snapshot().get("settings", {}).get("lang") or default_lang()))
            zip_path = diagnostics.pack_diagnostic_zip(Path(g["folder"]), out_dir, self.app.hardware(), lang=lang)
        except OSError as exc:
            raise ApiError(500, "pack_failed", str(exc)) from exc
        return {"ok": True, "path": str(zip_path)}

    def api_desktop(self, q, b):
        if b.get("action") == "remove":
            return {"ok": True, "removed": desktop.remove_desktop()}
        entry = self.app.entry_script
        if not entry or not Path(entry).is_file():
            raise ApiError(400, "no_entry", "OptiScalerNR-Launcher.sh not found next to the launcher")
        path = desktop.install_desktop(Path(entry), WEB_DIR / "icon.svg", self.app.pkg.version, self.app.pkg.arch)
        return {"ok": True, "path": str(path)}

    def api_heartbeat(self, q, b):
        return {"ok": True, "busy": self.app.jobs.busy()}

    def api_quit(self, q, b):
        if self.app.jobs.busy():
            raise ApiError(409, "busy", "An operation is still running.")
        self._json({"ok": True})
        self.app.shutdown()
        return None

    def api_events(self, q, b):
        """Server-sent events: the current job's output, live. Also the window's liveness signal."""
        app = self.app
        self._headers(200, "text/event-stream; charset=utf-8", None, {"Connection": "keep-alive"})
        self.close_connection = True
        app.stream_opened()

        def send(obj):
            self.wfile.write(("data: %s\n\n" % json.dumps(obj, ensure_ascii=False)).encode("utf-8"))
            self.wfile.flush()

        try:
            send({"type": "hello", "busy": app.jobs.busy()})
            job, sent, sent_state = None, 0, None
            last_write = time.monotonic()
            while not app.quit.is_set():
                cur = app.jobs.latest()
                if cur is not None and cur is not job:
                    job = cur
                    d = job.to_dict(0)
                    sent, sent_state = d["count"], d["state"]
                    send({"type": "job", "job": d})
                    last_write = time.monotonic()
                    continue
                if job is not None:
                    with job.cond:
                        if len(job.lines) == sent and job.state == sent_state:
                            job.cond.wait(0.5)
                    d = job.to_dict(sent)
                    if d["lines"]:
                        send({"type": "lines", "id": job.id, "since": sent, "lines": d["lines"]})
                        sent = d["count"]
                        last_write = time.monotonic()
                    if d["state"] != sent_state:
                        sent_state = d["state"]
                        d["lines"] = []
                        send({"type": "job", "job": d})
                        last_write = time.monotonic()
                else:
                    time.sleep(0.4)
                if time.monotonic() - last_write > 10:
                    self.wfile.write(b": ping\n\n")
                    self.wfile.flush()
                    last_write = time.monotonic()
        except (BrokenPipeError, ConnectionResetError, OSError):
            pass
        finally:
            app.stream_closed()
        return None


ROUTES = {
    ("GET", "/api/info"): Handler.api_info,
    ("GET", "/api/updates"): Handler.api_updates,
    ("GET", "/api/updates/progress"): Handler.api_updates_progress,
    ("GET", "/api/games"): Handler.api_games,
    ("GET", "/api/game"): Handler.api_game,
    ("GET", "/api/art"): Handler.api_art,
    ("GET", "/api/browse"): Handler.api_browse,
    ("GET", "/api/preset/export"): Handler.api_preset_export,
    ("GET", "/api/community/presets"): Handler.api_community_presets,
    ("GET", "/api/profiles"): Handler.api_profiles_list,
    ("GET", "/api/profiles/export"): Handler.api_profiles_export,
    ("GET", "/api/hotkeys"): Handler.api_hotkeys_get,
    ("GET", "/api/cf/presets"): Handler.api_cf_presets_get,
    ("GET", "/api/cf/presets/export"): Handler.api_cf_presets_export,
    ("GET", "/api/proxy/recommend"): Handler.api_proxy_recommend,
    ("GET", "/api/diagnostics/triage"): Handler.api_diagnostics_triage,
    ("GET", "/api/job"): Handler.api_job,
    ("GET", "/api/events"): Handler.api_events,
    ("POST", "/api/settings"): Handler.api_settings,
    ("POST", "/api/updates/check"): Handler.api_updates_check,
    ("POST", "/api/updates/cancel"): Handler.api_updates_cancel,
    ("POST", "/api/updates/apply"): Handler.api_updates_apply,
    ("POST", "/api/updates/reset"): Handler.api_updates_reset,
    ("POST", "/api/updates/self-update"): Handler.api_updates_self_update,
    ("POST", "/api/library/add"): Handler.api_library_add,
    ("POST", "/api/library/remove"): Handler.api_library_remove,
    ("POST", "/api/library/override"): Handler.api_library_override,
    ("POST", "/api/install"): Handler.api_install,
    ("POST", "/api/uninstall"): Handler.api_uninstall,
    ("POST", "/api/logs"): Handler.api_logs,
    ("POST", "/api/preset/apply"): Handler.api_preset_apply,
    ("POST", "/api/sharecode/export"): Handler.api_sharecode_export,
    ("POST", "/api/sharecode/preview"): Handler.api_sharecode_preview,
    ("POST", "/api/sharecode/apply"): Handler.api_sharecode_apply,
    ("POST", "/api/community/apply"): Handler.api_community_apply,
    ("POST", "/api/community/publish"): Handler.api_community_publish,
    ("POST", "/api/profiles/save"): Handler.api_profiles_save,
    ("POST", "/api/profiles/import"): Handler.api_profiles_import,
    ("POST", "/api/profiles/apply"): Handler.api_profiles_apply,
    ("POST", "/api/profiles/rename"): Handler.api_profiles_rename,
    ("POST", "/api/profiles/delete"): Handler.api_profiles_delete,
    ("POST", "/api/hotkeys"): Handler.api_hotkeys_save,
    ("POST", "/api/cf/feedback"): Handler.api_cf_feedback,
    ("POST", "/api/cf/presets/import"): Handler.api_cf_presets_import,
    ("POST", "/api/proxy/refresh"): Handler.api_proxy_refresh,
    ("POST", "/api/diagnostics/pack"): Handler.api_diagnostics_pack,
    ("POST", "/api/open"): Handler.api_open,
    ("POST", "/api/desktop"): Handler.api_desktop,
    ("POST", "/api/heartbeat"): Handler.api_heartbeat,
    ("POST", "/api/quit"): Handler.api_quit,
}


class _Server(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def make_server(app: App, port: int = 0) -> _Server:
    handler = type("BoundHandler", (Handler,), {"app": app})
    httpd = _Server(("127.0.0.1", port), handler)
    app.port = httpd.server_address[1]
    app.httpd = httpd
    return httpd


def url_for(app: App, **extra) -> str:
    q = "&".join(["t=" + app.token] + ["%s=%s" % (k, v) for k, v in extra.items()])
    return "http://127.0.0.1:%d/?%s" % (app.port, q)
