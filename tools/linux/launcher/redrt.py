"""User-level RedRT Vulkan implicit layer management for the Linux launcher.

RedRT (VK_LAYER_REDRT_unlock) accelerates RTX Remix titles by unlocking Wave32 sparse
rendering on AMD Radeon GPUs. This fork adds Mesa RADV / RDNA 3 support, and the x86_64
package bundles the Linux layer under ``redrt/``. Installing is purely user-level:
payload files go to ``${XDG_DATA_HOME:-~/.local/share}/redrt`` and an absolute-path
implicit-layer manifest goes to ``.../vulkan/implicit_layer.d/``. No game folder or
system file is touched; ``REDRT_DISABLE=1`` still bypasses the layer.
"""
from __future__ import annotations

import json
import os
import tempfile
from pathlib import Path

MANIFEST_NAME = "VK_LAYER_REDRT_unlock.json"
PAYLOAD_FILES = (
    ("redrt_layer.so", 0o755),
    ("VERSION", 0o644),
    ("LICENSE", 0o644),
    ("NOTICE", 0o644),
    ("compat.json", 0o644),
    ("redrt_triage.py", 0o644),
    ("VK_LAYER_REDRT_unlock.json", 0o644),
    ("VK_LAYER_REDRT_unlock_autostart.json", 0o644),
)


def _data_home(home: Path | None = None, data_home: Path | None = None) -> Path:
    if data_home is not None:
        return Path(data_home)
    env = (os.environ.get("XDG_DATA_HOME") or "").strip()
    if env:
        return Path(env)
    return (Path(home) if home is not None else Path.home()) / ".local" / "share"


def _payload_root(pkg_root: Path | None) -> Path | None:
    if not pkg_root:
        return None
    root = Path(pkg_root) / "redrt"
    if (root / "redrt_layer.so").is_file() and (root / "profiles" / "rtx-remix-universal-radv.toml").is_file():
        return root
    return None


def bundled_version(pkg_root: Path | None) -> str:
    root = _payload_root(pkg_root)
    if not root:
        return ""
    try:
        return (root / "VERSION").read_text(encoding="utf-8").strip() or "0.2.1-rdna3-local"
    except OSError:
        return "0.2.1-rdna3-local"


def is_bundled(pkg_root: Path | None) -> bool:
    return _payload_root(pkg_root) is not None


def _atomic_write_bytes(dest: Path, data: bytes, mode: int) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp_name = tempfile.mkstemp(prefix=".redrt-", dir=str(dest.parent))
    tmp = Path(tmp_name)
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data)
        os.chmod(tmp, mode)
        os.replace(tmp, dest)
    finally:
        try:
            if tmp.exists():
                tmp.unlink()
        except OSError:
            pass


def _atomic_copy(src: Path, dest: Path, mode: int) -> None:
    _atomic_write_bytes(dest, src.read_bytes(), mode)


def status(pkg_root: Path | None, home: Path | None = None, data_home: Path | None = None) -> dict:
    data = _data_home(home, data_home)
    install_dir = data / "redrt"
    installed_so = install_dir / "redrt_layer.so"
    implicit_manifest = data / "vulkan" / "implicit_layer.d" / MANIFEST_NAME
    explicit_manifest = data / "vulkan" / "explicit_layer.d" / MANIFEST_NAME

    installed_version = ""
    if installed_so.is_file():
        try:
            installed_version = (install_dir / "VERSION").read_text(encoding="utf-8").strip()
        except OSError:
            installed_version = ""
        if not installed_version:
            installed_version = "0.2.1"

    manifest_path = None
    mode = ""
    manifest_valid = False
    for cand, cand_mode in ((implicit_manifest, "implicit"), (explicit_manifest, "explicit")):
        if cand.is_file():
            manifest_path = cand
            mode = cand_mode
            break
    if manifest_path is not None and installed_so.is_file():
        try:
            doc = json.loads(manifest_path.read_text(encoding="utf-8"))
            lib = (doc.get("layer") or {}).get("library_path") or ""
            if isinstance(lib, str) and lib:
                manifest_valid = os.path.realpath(lib) == os.path.realpath(installed_so)
        except (OSError, ValueError, TypeError):
            manifest_valid = False

    profiles_dir = install_dir / "profiles"
    return {
        "available": is_bundled(pkg_root),
        "bundledVersion": bundled_version(pkg_root),
        "installed": bool(installed_so.is_file() and manifest_valid),
        "installedVersion": installed_version if installed_so.is_file() else "",
        "mode": mode if manifest_valid else "",
        "layerPath": str(installed_so) if installed_so.is_file() else "",
        "manifestPath": str(manifest_path) if manifest_path is not None else "",
        "profiles": sorted(p.name for p in profiles_dir.glob("*.toml")) if profiles_dir.is_dir() else [],
        "home": str(install_dir),
    }


def install(pkg_root: Path | None, home: Path | None = None, data_home: Path | None = None) -> dict:
    src = _payload_root(pkg_root)
    if src is None:
        raise ValueError("RedRT payload is not bundled in this package (x86_64 only).")
    data = _data_home(home, data_home)
    install_dir = data / "redrt"
    profiles_dir = install_dir / "profiles"
    implicit_dir = data / "vulkan" / "implicit_layer.d"
    explicit_dir = data / "vulkan" / "explicit_layer.d"

    install_dir.mkdir(parents=True, exist_ok=True)
    profiles_dir.mkdir(parents=True, exist_ok=True)
    for name, mode in PAYLOAD_FILES:
        source = src / name
        if not source.is_file():
            raise ValueError("RedRT payload is incomplete (missing %s)." % name)
        _atomic_copy(source, install_dir / name, mode)
    for toml in sorted((src / "profiles").glob("*.toml")):
        if toml.is_file():
            _atomic_copy(toml, profiles_dir / toml.name, 0o644)

    manifest = json.loads((src / "VK_LAYER_REDRT_unlock_autostart.json").read_text(encoding="utf-8"))
    layer = manifest.setdefault("layer", {})
    layer["library_path"] = str(install_dir / "redrt_layer.so")
    manifest_bytes = (json.dumps(manifest, indent=4) + "\n").encode("utf-8")
    _atomic_write_bytes(implicit_dir / MANIFEST_NAME, manifest_bytes, 0o644)
    try:
        (explicit_dir / MANIFEST_NAME).unlink()
    except FileNotFoundError:
        pass
    except OSError:
        pass
    return status(pkg_root, home=home, data_home=data)


def uninstall(pkg_root: Path | None = None, home: Path | None = None, data_home: Path | None = None) -> dict:
    data = _data_home(home, data_home)
    install_dir = data / "redrt"
    for manifest in (
        data / "vulkan" / "implicit_layer.d" / MANIFEST_NAME,
        data / "vulkan" / "explicit_layer.d" / MANIFEST_NAME,
    ):
        try:
            manifest.unlink()
        except FileNotFoundError:
            pass
        except OSError:
            pass
    for name in (
        "redrt_layer.so", "VERSION", "LICENSE", "NOTICE", "compat.json", "redrt_triage.py",
        "VK_LAYER_REDRT_unlock.json", "VK_LAYER_REDRT_unlock_autostart.json",
        "install_user_layer.sh", "uninstall_user_layer.sh",
    ):
        try:
            (install_dir / name).unlink()
        except FileNotFoundError:
            pass
        except OSError:
            pass
    profiles_dir = install_dir / "profiles"
    for toml in list(profiles_dir.glob("*.toml")) if profiles_dir.is_dir() else []:
        try:
            toml.unlink()
        except OSError:
            pass
    try:
        profiles_dir.rmdir()
    except OSError:
        pass
    try:
        install_dir.rmdir()
    except OSError:
        pass
    return status(pkg_root, home=home, data_home=data)
