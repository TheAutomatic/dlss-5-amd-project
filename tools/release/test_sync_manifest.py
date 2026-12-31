#!/usr/bin/env python3
"""Offline unit tests for tools/release/sync-manifest.py."""
from __future__ import annotations

import copy
import hashlib
import importlib.util
import io
import json
import struct
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

MOD_PATH = Path(__file__).resolve().parent / "sync-manifest.py"
spec = importlib.util.spec_from_file_location("sync_manifest", MOD_PATH)
assert spec and spec.loader
sm = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sm)


def make_pe64(tag: bytes = b"TEST") -> bytes:
    buf = bytearray(4096)
    buf[0:2] = b"MZ"
    struct.pack_into("<I", buf, 0x3C, 0x80)
    buf[0x80:0x84] = b"PE\x00\x00"
    struct.pack_into("<H", buf, 0x84, 0x8664)
    buf[-len(tag):] = tag
    return bytes(buf)


def make_pe32(tag: bytes = b"TE32") -> bytes:
    buf = bytearray(4096)
    buf[0:2] = b"MZ"
    struct.pack_into("<I", buf, 0x3C, 0x80)
    buf[0x80:0x84] = b"PE\x00\x00"
    struct.pack_into("<H", buf, 0x84, 0x014C)
    struct.pack_into("<H", buf, 0x98, 0x010B)
    buf[-len(tag):] = tag
    return bytes(buf)


def make_zip(entries: dict[str, bytes]) -> bytes:
    bio = io.BytesIO()
    with zipfile.ZipFile(bio, "w") as zf:
        for name, data in entries.items():
            zf.writestr(name, data)
    return bio.getvalue()


def make_targz(entries: dict[str, bytes]) -> bytes:
    bio = io.BytesIO()
    with tarfile.open(fileobj=bio, mode="w:gz") as tf:
        for name, data in entries.items():
            ti = tarfile.TarInfo(name)
            ti.size = len(data)
            tf.addfile(ti, io.BytesIO(data))
    return bio.getvalue()


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest().lower()


class FakeGitHubClient:
    def __init__(self, json_map: dict[str, object], bin_map: dict[str, bytes]):
        self.json_map = json_map
        self.bin_map = bin_map
        self.downloads: list[str] = []

    def get_json(self, url: str):
        if url not in self.json_map:
            raise RuntimeError(f"Unexpected API URL: {url}")
        return copy.deepcopy(self.json_map[url])

    def download_to_file(self, url: str, dest: Path) -> str:
        self.downloads.append(url)
        if url not in self.bin_map:
            raise RuntimeError(f"Unexpected download URL: {url}")
        data = self.bin_map[url]
        dest.write_bytes(data)
        return sha256_bytes(data)

    def get_text(self, url: str, max_bytes: int = 65536) -> str:
        return self.bin_map[url][:max_bytes].decode("utf-8")


LAUNCHER_API = "https://api.github.com/repos/TheAutomatic/dlss-5-amd-project/releases?per_page=10"
LAUNCHER_DL = "https://github.com/TheAutomatic/dlss-5-amd-project/releases/download"


def launcher_entry(tag: str) -> dict:
    win = f"{LAUNCHER_DL}/{tag}/OptiScalerNR-Launcher-Update-Windows.zip"
    linux = f"{LAUNCHER_DL}/{tag}/OptiScalerNR-Launcher-Update-Linux.tar.gz"
    return {
        "version": tag[1:],
        "tag": tag,
        "url": f"https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/{tag}",
        "winUpdateUrl": win,
        "winUpdateSha256": sha256_bytes(f"{tag}/OptiScalerNR-Launcher-Update-Windows.zip".encode()),
        "linuxUpdateUrl": linux,
        "linuxUpdateSha256": sha256_bytes(f"{tag}/OptiScalerNR-Launcher-Update-Linux.tar.gz".encode()),
    }


def base_manifest() -> dict:
    return {
        "schema": 1,
        "generated": "2026-12-01",
        "launcher": {
            "stable": {"version": "2.1.0", "tag": "v2.1.0", "url": "https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/v2.1.0"},
            "prerelease": {"version": "2.3.0-alpha1", "tag": "v2.3.0-alpha1"},
        },
        "optipatcher": {
            "version": "v0.42-rolling",
            "updated": "2026-12-01",
            "url": "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi",
            "sha256": "0" * 64,
            "minLauncherVersion": "2.1.1-alpha4",
        },
        "launcherOverrides": {
            "revision": 2026120101,
            "updated": "2026-12-01",
            "count": 1,
            "url": "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/compatibility/launcher-overrides.json",
            "sha256": "0" * 64,
            "minLauncherVersion": "2.1.1-alpha4",
        },
        "presetsOverlay": {
            "revision": 2026120101,
            "updated": "2026-12-01",
            "extraCount": 0,
            "url": "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/updates/presets-overlay.json",
            "sha256": "0" * 64,
            "minLauncherVersion": "2.1.1-alpha4",
        },
        "dlssnr": {
            "version": "0.1.0m10",
            "layoutSchema": 3,
            "updated": "2026-12-01",
            "win64Url": "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.0m10/old.zip",
            "win64Sha256": "1" * 64,
            "linux64Url": "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.0m10/old.tar.gz",
            "linux64Sha256": "2" * 64,
            "releaseUrl": "https://github.com/TheAutomatic/DLSSNR-AMD/releases/tag/v0.1.0m10",
            "minLauncherVersion": "2.3.8-alpha1",
        },
        "openrr": {
            "version": "1.0.0-beta1",
            "layoutSchema": 2,
            "updated": "2026-12-01",
            "url": "https://github.com/TheAutomatic/OpenRR-ASI/releases/download/v1.0.0-beta1/OtterRR-v1.0.0-beta1-OptiScaler.zip",
            "sha256": "3" * 64,
            "releaseUrl": "https://github.com/TheAutomatic/OpenRR-ASI/releases/tag/v1.0.0-beta1",
            "minLauncherVersion": "2.3.1-alpha1",
        },
        "opensr": {
            "version": "0.1.0plus1",
            "layoutSchema": 1,
            "updated": "2026-12-01",
            "url": "https://github.com/TheAutomatic/OpenSR-ACO/releases/download/v0.1.0plus1/OpenSR-v0.1.0plus1-OptiScaler.zip",
            "sha256": "4" * 64,
            "releaseUrl": "https://github.com/TheAutomatic/OpenSR-ACO/releases/tag/v0.1.0plus1",
            "minLauncherVersion": "2.1.1-alpha6",
        },
        "cameraFilters": {
            "version": "3.0.2",
            "layoutSchema": 1,
            "updated": "2026-12-01",
            "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v3.0.2/CameraFilters-v3.0.2-win64.zip",
            "sha256": "5" * 64,
            "releaseUrl": "https://github.com/D-PhoebeFOX/CameraFilters/releases/tag/v3.0.2",
            "minLauncherVersion": "2.2.0-alpha",
        },
        "rtxRemixMc": {
            "version": "0.1.1-amd.4",
            "layoutSchema": 1,
            "updated": "2026-12-01",
            "url": "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases/download/v0.1.1-amd.4/rtx-remix-minecraft-0.1.1-amd-patch.zip",
            "sha256": "6" * 64,
            "releaseUrl": "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases/tag/v0.1.1-amd.4",
            "minLauncherVersion": "2.1.1-alpha5",
        },
        "redrt": {
            "version": "0.2.0",
            "layoutSchema": 1,
            "updated": "2026-12-01",
            "url": "https://github.com/TheAutomatic/RedRT/releases/download/v0.2.0/RedRT-v0.2.0-win64.zip",
            "sha256": "7" * 64,
            "releaseUrl": "https://github.com/TheAutomatic/RedRT/releases/tag/v0.2.0",
            "minLauncherVersion": "2.2.0-alpha5",
        },
        "components": {
            "dlssnr": "0.1.0m10",
            "openrr": "1.0.0-beta1",
            "opensr": "0.1.0plus1",
            "cameraFilters": "3.0.2",
            "optiscaler": "v10.0.0-pre1_20261207_7feee0fe",
            "rtxRemixMc": "0.1.1-amd.4",
            "redrt": "0.2.0",
        },
    }


class TestSyncManifest(unittest.TestCase):
    def _build_fixture(self, repo_root: Path):
        (repo_root / "assets" / "compatibility").mkdir(parents=True)
        (repo_root / "assets" / "updates").mkdir(parents=True)
        (repo_root / "assets" / "compatibility" / "launcher-overrides.json").write_text(
            json.dumps({"revision": 2026120801, "openRrVulkanAutoExes": ["DOOMTheDarkAges.exe", "GameB.exe"]}),
            encoding="utf-8",
        )
        (repo_root / "assets" / "updates" / "presets-overlay.json").write_text(
            json.dumps({"revision": 2026120802, "presets": [{"id": "p1"}]}),
            encoding="utf-8",
        )

        pe = make_pe64(b"PE64")
        op_bytes = make_pe64(b"OP43")
        dnr_win64 = make_zip({
            "optiscaler/asi/dlssnr-amd.asi": pe,
            "dlssnr-amd/aco/rdna4/d3d12_outer.nra": b"R4",
            "dlssnr-amd/aco/rdna3/d3d12_outer.nra": b"R3",
            "dlssnr-amd/shaders/k.spv": b"SPV",
            "model-tools/gpu-ids.txt": b"7550 rdna4\n",
            "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta": b"D4S",
            "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta": b"D3S",
            "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D4A",
            "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D3A",
            "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
            "compat.json": json.dumps({"component": "dlssnr", "layoutSchema": 3, "minLauncherVersion": "2.3.8-alpha1"}).encode(),
        })
        dnr_win32 = make_zip({"reshade/dlssnr_amd.addon32": b"A32"})
        dnr_lin64 = make_targz({"DLSSNR/install.sh": b"#!/bin/sh\n", "DLSSNR/optiscaler/asi/dlssnr-amd.asi": pe})
        dnr_lin32 = make_targz({"DLSSNR/install.sh": b"#!/bin/sh\n"})
        otter_zip = make_zip({
            "OptiScaler/plugins/OtterRR.asi": pe,
            "OtterRR/shaders/ae.spv": b"SPV",
            "OtterRR.ini": b"[OtterRR]\n",
        })
        sr_zip = make_zip({"OptiScaler/plugins/opensr-amd.asi": pe, "opensr-amd/shaders/s.spv": b"SPV"})
        cf_zip = make_zip({"CameraFilters.asi": pe, "LICENSE": b"MIT"})
        rtx_zip = make_zip({"remixbridge.dll": pe, "LICENSE": b"PF"})
        redrt_zip = make_zip({"RedRT_layer.dll": pe, "RedRT_layer.json": b"{}"})

        bin_map = {
            "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi": op_bytes,
            "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-win64-0.1.1m1.zip": dnr_win64,
            "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/DLSSNR-AMD-Vulkan-Windows-0.1.1m1-preview-i686.zip": dnr_win32,
            "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-linux64-0.1.1m1.tar.gz": dnr_lin64,
            "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/DLSSNR-AMD-Vulkan-Linux-0.1.1m1-i686.tar.gz": dnr_lin32,
            "https://github.com/TheAutomatic/OtterRR/releases/download/v1.0.0-beta2/OtterRR-v1.0.0-beta2-OptiScaler.zip": otter_zip,
            "https://github.com/TheAutomatic/OpenSR-ACO/releases/download/v0.1.0plus2/OpenSR-v0.1.0plus2-OptiScaler.zip": sr_zip,
            "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v3.1.2/CameraFilters-v3.1.2-win64.zip": cf_zip,
            "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases/download/v0.1.1-amd.5/rtx-remix-minecraft-0.1.1-amd-patch.zip": rtx_zip,
            "https://github.com/TheAutomatic/RedRT/releases/download/v0.2.1/RedRT-v0.2.1-win64.zip": redrt_zip,
        }
        for tag in ("v2.3.0-linux1", "v2.3.0-alpha2", "v2.2.0"):
            for name in ("OptiScalerNR-Launcher-Update-Windows.zip", "OptiScalerNR-Launcher-Update-Linux.tar.gz"):
                bin_map[f"{LAUNCHER_DL}/{tag}/{name}"] = f"{tag}/{name}".encode()

        def mk_asset(url: str, extra: dict | None = None) -> dict:
            d = {
                "name": url.rsplit("/", 1)[-1],
                "browser_download_url": url,
                "digest": "sha256:" + sha256_bytes(bin_map[url]),
            }
            if extra:
                d.update(extra)
            return d

        def launcher_rel(tag: str, prerelease: bool, names: tuple[str, ...]) -> dict:
            return {
                "tag_name": tag,
                "draft": False,
                "prerelease": prerelease,
                "assets": [mk_asset(f"{LAUNCHER_DL}/{tag}/{n}") for n in names],
            }

        both = ("OptiScalerNR-Launcher-Update-Windows.zip", "OptiScalerNR-Launcher-Update-Linux.tar.gz")
        json_map = {
            LAUNCHER_API: [
                launcher_rel("v2.3.0-linux1", True, both[1:]),
                launcher_rel("v2.3.0-alpha2", True, both),
                launcher_rel("v2.2.0", False, both),
            ],
            "https://api.github.com/repos/optiscaler/OptiPatcher/releases/tags/rolling": {
                "tag_name": "rolling",
                "draft": False,
                "published_at": "2026-05-14T18:26:56Z",
                "assets": [mk_asset("https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi", {"updated_at": "2026-12-08T10:00:00Z"})],
            },
            "https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10": [{
                "tag_name": "v0.1.1m1",
                "draft": False,
                "published_at": "2026-12-07T12:00:00Z",
                "assets": [
                    mk_asset("https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-win64-0.1.1m1.zip"),
                    mk_asset("https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/DLSSNR-AMD-Vulkan-Windows-0.1.1m1-preview-i686.zip"),
                    mk_asset("https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-linux64-0.1.1m1.tar.gz"),
                    mk_asset("https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/DLSSNR-AMD-Vulkan-Linux-0.1.1m1-i686.tar.gz"),
                ],
            }],
            "https://api.github.com/repos/TheAutomatic/OtterRR/releases?per_page=10": [{
                "tag_name": "v1.0.0-beta2",
                "draft": False,
                "prerelease": True,
                "published_at": "2026-12-08T06:00:00Z",
                "assets": [mk_asset("https://github.com/TheAutomatic/OtterRR/releases/download/v1.0.0-beta2/OtterRR-v1.0.0-beta2-OptiScaler.zip")],
            }],
            "https://api.github.com/repos/TheAutomatic/OpenSR-ACO/releases?per_page=10": [{
                "tag_name": "v0.1.0plus2",
                "draft": False,
                "published_at": "2026-12-08T06:00:00Z",
                "assets": [mk_asset("https://github.com/TheAutomatic/OpenSR-ACO/releases/download/v0.1.0plus2/OpenSR-v0.1.0plus2-OptiScaler.zip")],
            }],
            "https://api.github.com/repos/D-PhoebeFOX/CameraFilters/releases?per_page=10": [{
                "tag_name": "v3.1.2",
                "draft": False,
                "published_at": "2026-12-06T09:59:10Z",
                "assets": [mk_asset("https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v3.1.2/CameraFilters-v3.1.2-win64.zip")],
            }],
            "https://api.github.com/repos/TheAutomatic/rtx-remix-minecraft-amd-patch/releases?per_page=10": [{
                "tag_name": "v0.1.1-amd.5",
                "draft": False,
                "published_at": "2026-12-08T06:00:00Z",
                "assets": [mk_asset("https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases/download/v0.1.1-amd.5/rtx-remix-minecraft-0.1.1-amd-patch.zip")],
            }],
            "https://api.github.com/repos/TheAutomatic/RedRT/releases?per_page=10": [{
                "tag_name": "v0.2.1",
                "draft": False,
                "published_at": "2026-12-08T06:00:00Z",
                "assets": [mk_asset("https://github.com/TheAutomatic/RedRT/releases/download/v0.2.1/RedRT-v0.2.1-win64.zip")],
            }],
        }
        return FakeGitHubClient(json_map, bin_map)

    def test_full_sync_and_idempotency(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()

            mf1, changed1, errs1 = sm.sync_manifest(mf0, client, root, component="all", today="2026-12-08")
            self.assertEqual(errs1, [])
            self.assertEqual(
                set(changed1),
                {"launcher", "optipatcher", "dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "redrt", "launcherOverrides", "presetsOverlay"},
            )
            # Preserved invariants
            self.assertEqual(
                mf1["launcher"],
                {"stable": launcher_entry("v2.2.0"), "prerelease": launcher_entry("v2.3.0-alpha2")},
            )
            self.assertEqual(mf1["components"]["optiscaler"], "v10.0.0-pre1_20261207_7feee0fe")
            self.assertEqual(mf1["openrr"]["layoutSchema"], 2)
            self.assertEqual(mf1["openrr"]["minLauncherVersion"], "2.3.1-alpha1")
            self.assertEqual(
                mf1["openrr"]["url"],
                "https://github.com/TheAutomatic/OtterRR/releases/download/v1.0.0-beta2/OtterRR-v1.0.0-beta2-OptiScaler.zip",
            )
            self.assertEqual(
                mf1["openrr"]["releaseUrl"],
                "https://github.com/TheAutomatic/OtterRR/releases/tag/v1.0.0-beta2",
            )
            self.assertEqual(mf1["dlssnr"]["layoutSchema"], 3)
            self.assertEqual(mf1["dlssnr"]["minLauncherVersion"], "2.3.8-alpha1")
            self.assertEqual(mf1["components"]["openrr"], "1.0.0-beta2")
            self.assertEqual(mf1["components"]["cameraFilters"], "3.1.2")
            self.assertEqual(mf1["generated"], "2026-12-08")

            # Second run with same releases MUST be 100% idempotent (0 downloads, 0 changes, generated unchanged!)
            client.downloads.clear()
            mf2, changed2, errs2 = sm.sync_manifest(mf1, client, root, component="all", today="2026-12-09")
            self.assertEqual(errs2, [])
            self.assertEqual(changed2, [])
            self.assertEqual(client.downloads, [])
            self.assertEqual(mf2["generated"], "2026-12-08")
            self.assertEqual(mf2, mf1)

    def test_openrr_opensr_select_first_zip_named_for_exact_tag(self):
        with tempfile.TemporaryDirectory() as td:
            for comp, repo, prefix, schema, extra in (
                ("openrr", "OtterRR", "OtterRR", 2, "-Linux.zip"),
                ("openrr", "OtterRR", "OpenRR", 1, "-debug.zip"),
                ("opensr", "OpenSR-ACO", "OpenSR", 1, "-source.zip"),
            ):
                with self.subTest(prefix=prefix):
                    root = Path(td) / prefix
                    client = self._build_fixture(root)
                    api = f"https://api.github.com/repos/TheAutomatic/{repo}/releases?per_page=10"
                    release = client.json_map[api][0]
                    original = release["assets"][0]
                    base_url = original["browser_download_url"].rsplit("/", 1)[0]
                    data = client.bin_map[original["browser_download_url"]]
                    if prefix == "OpenRR":
                        data = make_zip({"openrr-amd.asi": make_pe64(), "openrr-amd/shaders/ae.spv": b"SPV"})
                    stem = f"{prefix}-{release['tag_name']}"
                    assets = []
                    for name in (
                        stem + extra, stem.replace(".", "x", 1) + ".zip", stem + ".tar.gz",
                        stem + ".zip.sha256", stem + ".zip", stem + "-OptiScaler.zip",
                    ):
                        url = f"{base_url}/{name}"
                        payload = sha256_bytes(data).encode() if name.endswith(".sha256") else data
                        client.bin_map[url] = payload
                        assets.append({"name": name, "browser_download_url": url, "digest": "sha256:" + sha256_bytes(payload)})
                    release["assets"] = assets
                    before = base_manifest()
                    before[comp]["layoutSchema"] = schema
                    mf, changed, errs = sm.sync_manifest(before, client, root, component=comp, today="2026-12-08")
                    self.assertEqual(errs, [])
                    self.assertEqual(changed, [comp])
                    self.assertEqual(mf[comp]["url"], f"{base_url}/{stem}.zip")
                    self.assertEqual(client.downloads, [mf[comp]["url"]])

    def test_launcher_follows_own_releases(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()
            releases = client.json_map[LAUNCHER_API]

            # Prerelease published: only the prerelease slot moves to it; other components untouched.
            mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="launcher", today="2026-12-08")
            self.assertEqual((changed, errs), (["launcher"], []))
            self.assertEqual(mf1["launcher"]["prerelease"], launcher_entry("v2.3.0-alpha2"))
            self.assertEqual(mf1["launcher"]["stable"], launcher_entry("v2.2.0"))
            self.assertEqual(client.downloads, [])
            self.assertEqual({k: v for k, v in mf1.items() if k not in ("launcher", "generated")},
                             {k: v for k, v in mf0.items() if k not in ("launcher", "generated")})

            # Hand-written summaries survive a re-sync of the same version.
            mf1["launcher"]["prerelease"]["summaryZh"] = "摘要"
            mf1["launcher"]["stable"]["summaryEn"] = "old stable summary"
            mf2, changed2, _ = sm.sync_manifest(mf1, client, root, component="launcher", today="2026-12-09")
            self.assertEqual(changed2, [])
            self.assertEqual(mf2, mf1)

            # The prerelease is promoted to a full release: both slots point at it, archives included,
            # and the summary written for the previous stable version is dropped.
            releases[1]["prerelease"] = False
            mf3, changed3, errs3 = sm.sync_manifest(mf2, client, root, component="launcher", today="2026-12-10")
            self.assertEqual((changed3, errs3), (["launcher"], []))
            promoted = dict(launcher_entry("v2.3.0-alpha2"), summaryZh="摘要")
            self.assertEqual(mf3["launcher"]["prerelease"], promoted)
            self.assertEqual({k: v for k, v in mf3["launcher"]["stable"].items() if k != "summaryZh"},
                             launcher_entry("v2.3.0-alpha2"))
            self.assertNotIn("summaryEn", mf3["launcher"]["stable"])

            # No API digest: the archive is downloaded and hashed.
            for asset in releases[1]["assets"]:
                del asset["digest"]
            mf4, _, errs4 = sm.sync_manifest(mf0, client, root, component="launcher", today="2026-12-10")
            self.assertEqual(errs4, [])
            self.assertEqual(mf4["launcher"]["stable"], launcher_entry("v2.3.0-alpha2"))
            self.assertEqual(len(client.downloads), 4)

            # No release with both archives: fail closed, manifest untouched.
            client.json_map[LAUNCHER_API] = releases[:1]
            mf5, changed5, errs5 = sm.sync_manifest(mf0, client, root, component="launcher", today="2026-12-10")
            self.assertEqual(changed5, [])
            self.assertTrue(any("launcher:" in e for e in errs5))
            self.assertEqual(mf5, mf0)

    def test_fail_closed_layout_schema_and_digest_mismatch(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()

            # 1) openrr zip containing legacy openrr-amd.asi instead of OtterRR.asi MUST fail closed under layoutSchema 2
            bad_otter = make_zip({"OptiScaler/plugins/openrr-amd.asi": make_pe64(), "openrr-amd/shaders/ae.spv": b"S"})
            bad_url = "https://github.com/TheAutomatic/OtterRR/releases/download/v1.0.0-beta2/OtterRR-v1.0.0-beta2-OptiScaler.zip"
            client.bin_map[bad_url] = bad_otter
            client.json_map["https://api.github.com/repos/TheAutomatic/OtterRR/releases?per_page=10"][0]["assets"][0]["digest"] = (
                "sha256:" + sha256_bytes(bad_otter)
            )
            mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="openrr", today="2026-12-08")
            self.assertEqual(changed, [])
            self.assertTrue(any("openrr:" in e for e in errs))
            self.assertEqual(mf1["openrr"], mf0["openrr"])
            self.assertEqual(mf1["generated"], "2026-12-01")

            # 2) dlssnr zip missing aco/rdna4/d3d12_outer.nra MUST fail closed under layoutSchema 3
            bad_dnr = make_zip({"optiscaler/asi/dlssnr-amd.asi": make_pe64(), "dlssnr-amd/aco/d3d12_outer.nra": b"V1"})
            dnr_url = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-win64-0.1.1m1.zip"
            client.bin_map[dnr_url] = bad_dnr
            client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][0]["digest"] = (
                "sha256:" + sha256_bytes(bad_dnr)
            )
            mf2, changed2, errs2 = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-08")
            self.assertEqual(changed2, [])
            self.assertTrue(any("dlssnr:" in e for e in errs2))
            self.assertEqual(mf2["dlssnr"], mf0["dlssnr"])

            # 2b) schema 3 missing gpu-ids.txt, containing retired aco/rdna4/int4/, or forbidden *_RDNA4.bin MUST fail closed
            schema3_base = {
                "optiscaler/asi/dlssnr-amd.asi": make_pe64(),
                "dlssnr-amd/aco/rdna4/d3d12_outer.nra": b"R4",
                "dlssnr-amd/aco/rdna3/d3d12_outer.nra": b"R3",
                "dlssnr-amd/shaders/k.spv": b"SPV",
                "model-tools/gpu-ids.txt": b"7550 rdna4\n",
                "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta": b"D4S",
                "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
                "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta": b"D3S",
                "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
                "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D4A",
                "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
                "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D3A",
                "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
                "compat.json": json.dumps({"component": "dlssnr", "layoutSchema": 3}).encode(),
            }
            for label, bad_entries in (
                ("missing_gpu_ids", {k: v for k, v in schema3_base.items() if k != "model-tools/gpu-ids.txt"}),
                ("retired_rdna4_int4", {**schema3_base, "dlssnr-amd/aco/rdna4/int4/x.bin": b"X"}),
                ("forbidden_rdna4_bin", {**schema3_base, "dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_RDNA4.bin": b"BIN"}),
            ):
                with self.subTest(label=label):
                    bz = make_zip(bad_entries)
                    client.bin_map[dnr_url] = bz
                    client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][0]["digest"] = (
                        "sha256:" + sha256_bytes(bz)
                    )
                    mfb, chb, erb = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-08")
                    self.assertEqual(chb, [])
                    self.assertTrue(any("dlssnr:" in e for e in erb))
                    self.assertEqual(mfb["dlssnr"], mf0["dlssnr"])

            # 2c) Linux schema 2 tar.gz containing int4/ MUST fail closed
            lin_url = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-linux64-0.1.1m1.tar.gz"
            good_z = make_zip(schema3_base)
            client.bin_map[dnr_url] = good_z
            client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][0]["digest"] = (
                "sha256:" + sha256_bytes(good_z)
            )
            bad_lin = make_targz({
                "DLSSNR/install.sh": b"#!/bin/sh\n",
                "DLSSNR/optiscaler/asi/dlssnr-amd.asi": make_pe64(),
                "DLSSNR/int4/dlssnr-int4-weights": b"OLD",
                "DLSSNR/compat.json": json.dumps({"component": "dlssnr", "layoutSchema": 2}).encode(),
            })
            client.bin_map[lin_url] = bad_lin
            client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][2]["digest"] = (
                "sha256:" + sha256_bytes(bad_lin)
            )
            mfl, chl, erl = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-08")
            self.assertEqual(chl, [])
            self.assertTrue(any("int4" in e for e in erl))
            self.assertEqual(mfl["dlssnr"], mf0["dlssnr"])

            # 3) Digest mismatch between GitHub API digest and downloaded payload MUST fail closed
            client.json_map["https://api.github.com/repos/D-PhoebeFOX/CameraFilters/releases?per_page=10"][0]["assets"][0]["digest"] = (
                "sha256:" + ("f" * 64)
            )
            mf3, changed3, errs3 = sm.sync_manifest(mf0, client, root, component="cameraFilters", today="2026-12-08")
            self.assertEqual(changed3, [])
            self.assertTrue(any("SHA-256 mismatch" in e for e in errs3))
            self.assertEqual(mf3["cameraFilters"], mf0["cameraFilters"])

    def test_dlssnr_bundled_win32_compat(self):
        base_entries = {
            "optiscaler/asi/dlssnr-amd.asi": make_pe64(b"PE64"),
            "dlssnr-amd/aco/rdna4/d3d12_outer.nra": b"R4",
            "dlssnr-amd/aco/rdna3/d3d12_outer.nra": b"R3",
            "dlssnr-amd/shaders/k.spv": b"SPV",
            "model-tools/gpu-ids.txt": b"7550 rdna4\n",
            "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta": b"D4S",
            "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta": b"D3S",
            "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D4A",
            "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
            "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta": b"D3A",
            "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256": b"0" * 64,
            "compat.json": json.dumps({"component": "dlssnr", "layoutSchema": 3}).encode(),
        }
        win32_entries = {
            "reshade/ReShade32.dll": make_pe32(b"RS32"),
            "reshade/dlssnr_amd.addon32": make_pe32(b"AD32"),
            "reshade/vk-override/implicit_layer/ReShade32.json": b"{}",
            "dxvk/x86/d3d9.dll": make_pe32(b"D932"),
            "dxvk/x86/dxgi.dll": make_pe32(b"DG32"),
            "vulkan/x86/vulkan-1.dll": make_pe32(b"VK32"),
            "vulkan/x86/Vulkan-Loader-LICENSE.txt": b"LIC",
            "vulkan/x86/Vulkan-Loader-PATCHES.diff": b"DIFF",
        }
        win64_url = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-win64-0.1.1m1.zip"
        win32_url = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/DLSSNR-AMD-Vulkan-Windows-0.1.1m1-preview-i686.zip"

        # 1) Complete bundled 64+32 zip clears/omits win32Url & win32Sha256 and never downloads i686.zip
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()
            mf0["dlssnr"]["win32Url"] = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.0m10/old-i686.zip"
            mf0["dlssnr"]["win32Sha256"] = "3" * 64
            bundled = make_zip({**base_entries, **win32_entries})
            client.bin_map[win64_url] = bundled
            client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][0]["digest"] = (
                "sha256:" + sha256_bytes(bundled)
            )
            mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-22")
            self.assertEqual(errs, [])
            self.assertEqual(changed, ["dlssnr"])
            self.assertNotIn("win32Url", mf1["dlssnr"])
            self.assertNotIn("win32Sha256", mf1["dlssnr"])
            self.assertNotIn(win32_url, client.downloads)
            # Second sync is a no-op and keeps win32Url omitted
            client.downloads.clear()
            mf2, changed2, errs2 = sm.sync_manifest(mf1, client, root, component="dlssnr", today="2026-12-23")
            self.assertEqual(errs2, [])
            self.assertEqual(changed2, [])
            self.assertNotIn("win32Url", mf2["dlssnr"])
            self.assertEqual(client.downloads, [])

        # 2) Legacy 64-only zip still emits win32Url & win32Sha256
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()
            mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-22")
            self.assertEqual(errs, [])
            self.assertEqual(changed, ["dlssnr"])
            self.assertEqual(mf1["dlssnr"]["win32Url"], win32_url)
            self.assertIn(win32_url, client.downloads)

        # 3) Partial (missing dxvk/x86/d3d9.dll) and non-PE32 addon32 both fall back to win32Url
        for label, entries in [
            ("missing_d3d9", {**base_entries, **{k: v for k, v in win32_entries.items() if k != "dxvk/x86/d3d9.dll"}}),
            ("pe64_in_addon32", {**base_entries, **win32_entries, "reshade/dlssnr_amd.addon32": make_pe64(b"BAD")}),
        ]:
            with self.subTest(label=label), tempfile.TemporaryDirectory() as td:
                root = Path(td)
                client = self._build_fixture(root)
                mf0 = base_manifest()
                z = make_zip(entries)
                client.bin_map[win64_url] = z
                client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"][0]["digest"] = (
                    "sha256:" + sha256_bytes(z)
                )
                mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-22")
                self.assertEqual(errs, [])
                self.assertEqual(changed, ["dlssnr"])
                self.assertEqual(mf1["dlssnr"]["win32Url"], win32_url)
                self.assertIn(win32_url, client.downloads)

        # 4) Release drops i686.zip while win64 is 64-only: clear stale win32Url & win32Sha256
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            client = self._build_fixture(root)
            mf0 = base_manifest()
            mf0["dlssnr"]["win32Url"] = "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.0m10/old-i686.zip"
            mf0["dlssnr"]["win32Sha256"] = "3" * 64
            assets = client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"]
            client.json_map["https://api.github.com/repos/TheAutomatic/DLSSNR-AMD/releases?per_page=10"][0]["assets"] = [
                a for a in assets if a["browser_download_url"] != win32_url
            ]
            mf1, changed, errs = sm.sync_manifest(mf0, client, root, component="dlssnr", today="2026-12-22")
            self.assertEqual(errs, [])
            self.assertEqual(changed, ["dlssnr"])
            self.assertNotIn("win32Url", mf1["dlssnr"])
            self.assertNotIn("win32Sha256", mf1["dlssnr"])
            self.assertNotIn(win32_url, client.downloads)

    def test_validate_opensr_schema2_checks_compat_and_aco(self):
        pe = make_pe64(b"OSR2")
        with tempfile.TemporaryDirectory() as td:
            tdp = Path(td)
            good = tdp / "good.zip"
            good.write_bytes(make_zip({
                "OptiScaler/plugins/opensr-amd.asi": pe,
                "opensr-amd/shaders/s.spv": b"SPV",
                "opensr-amd/compat.json": json.dumps({"component": "opensr", "layoutSchema": 2}).encode(),
                "opensr-amd/aco/gfx1200/a.osra": b"A",
                "opensr-amd/aco/gfx1201/b.osra": b"B",
            }))
            sm.validate_opensr_zip(good, 2)

            missing_aco = tdp / "missing_aco.zip"
            missing_aco.write_bytes(make_zip({
                "OptiScaler/plugins/opensr-amd.asi": pe,
                "opensr-amd/shaders/s.spv": b"SPV",
                "opensr-amd/compat.json": json.dumps({"component": "opensr", "layoutSchema": 2}).encode(),
                "opensr-amd/aco/gfx1201/b.osra": b"B",
            }))
            with self.assertRaises(ValueError):
                sm.validate_opensr_zip(missing_aco, 2)

            wrong_schema = tdp / "wrong_schema.zip"
            wrong_schema.write_bytes(make_zip({
                "OptiScaler/plugins/opensr-amd.asi": pe,
                "opensr-amd/shaders/s.spv": b"SPV",
                "opensr-amd/compat.json": json.dumps({"component": "opensr", "layoutSchema": 1}).encode(),
            }))
            with self.assertRaises(ValueError):
                sm.validate_opensr_zip(wrong_schema, 2)

    def test_validate_camera_filters_schema2_checks_compat_and_data(self):
        pe = make_pe64(b"CF51")
        with tempfile.TemporaryDirectory() as td:
            tdp = Path(td)
            v1_zip = tdp / "v1.zip"
            v1_zip.write_bytes(make_zip({
                "CameraFilters.asi": pe,
                "LICENSE": b"MIT",
            }))
            sm.validate_camera_filters_zip(v1_zip, 1)
            with self.assertRaises(ValueError):
                sm.validate_camera_filters_zip(v1_zip, 2)

            v2_good = tdp / "v2_good.zip"
            v2_good.write_bytes(make_zip({
                "CameraFilters.asi": pe,
                "compat.json": json.dumps({"component": "cameraFilters", "layoutSchema": 2, "minLauncherVersion": "2.4.1"}).encode(),
                "CameraFilters/GameHDR.cfpak": b"CFPAK",
                "CameraFilters/Native82/catalog.ini": b"[Games]\n",
            }))
            sm.validate_camera_filters_zip(v2_good, 2)
            with self.assertRaises(ValueError):
                sm.validate_camera_filters_zip(v2_good, 1)

            v2_missing_data = tdp / "v2_missing_data.zip"
            v2_missing_data.write_bytes(make_zip({
                "CameraFilters.asi": pe,
                "compat.json": json.dumps({"component": "cameraFilters", "layoutSchema": 2}).encode(),
            }))
            with self.assertRaises(ValueError):
                sm.validate_camera_filters_zip(v2_missing_data, 2)

            v2_wrong_schema = tdp / "v2_wrong_schema.zip"
            v2_wrong_schema.write_bytes(make_zip({
                "CameraFilters.asi": pe,
                "compat.json": json.dumps({"component": "cameraFilters", "layoutSchema": 1}).encode(),
                "CameraFilters/GameHDR.cfpak": b"CFPAK",
            }))
            with self.assertRaises(ValueError):
                sm.validate_camera_filters_zip(v2_wrong_schema, 2)

            # Verify sync_component defaults minLauncherVersion to 2.4.1 for cameraFilters layoutSchema 2.
            client = self._build_fixture(tdp)
            v2_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.1.1/CameraFilters-v5.1.1-win64.zip"
            v2_bytes = v2_good.read_bytes()
            client.bin_map[v2_url] = v2_bytes
            client.json_map["https://api.github.com/repos/D-PhoebeFOX/CameraFilters/releases?per_page=10"] = [{
                "tag_name": "v5.1.1", "draft": False, "prerelease": False, "published_at": "2026-12-28T00:00:00Z",
                "assets": [{
                    "name": "CameraFilters-v5.1.1-win64.zip",
                    "browser_download_url": v2_url,
                    "digest": "sha256:" + hashlib.sha256(v2_bytes).hexdigest(),
                }],
            }]
            mf0 = base_manifest()
            mf0["cameraFilters"]["layoutSchema"] = 2
            mf0["cameraFilters"].pop("minLauncherVersion", None)
            mf1, changed, errs = sm.sync_manifest(mf0, client, tdp, component="cameraFilters", today="2026-12-28")
            self.assertEqual(errs, [])
            self.assertEqual(changed, ["cameraFilters"])
            self.assertEqual(mf1["cameraFilters"]["layoutSchema"], 2)
            self.assertEqual(mf1["cameraFilters"]["minLauncherVersion"], "2.4.1")
            self.assertEqual(mf1["components"]["cameraFilters"], "5.1.1")
            self.assertNotIn("url7z", mf1["cameraFilters"])
            self.assertNotIn("sha256_7z", mf1["cameraFilters"])

            # Verify optional CameraFilters .7z asset is recorded and cleared when absent.
            cf7z_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.7z"
            cf7z_sha = "fc674bb63ba8de9b29c387986c67d41b9c97ac9cf869abb367e173ad92e693a9"
            cf_zip_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.zip"
            client.bin_map[cf_zip_url] = v2_bytes
            client.json_map["https://api.github.com/repos/D-PhoebeFOX/CameraFilters/releases?per_page=10"] = [{
                "tag_name": "v5.2.0-rc.1", "draft": False, "prerelease": False, "published_at": "2026-12-28T00:00:00Z",
                "assets": [
                    {
                        "name": "CameraFilters-v5.2.0-rc.1-win64.zip",
                        "browser_download_url": cf_zip_url,
                        "digest": "sha256:" + hashlib.sha256(v2_bytes).hexdigest(),
                    },
                    {
                        "name": "CameraFilters-v5.2.0-rc.1-win64.7z",
                        "browser_download_url": cf7z_url,
                        "digest": "sha256:" + cf7z_sha,
                    },
                ],
            }]
            mf2, changed2, errs2 = sm.sync_manifest(mf1, client, tdp, component="cameraFilters", today="2026-12-29")
            self.assertEqual(errs2, [])
            self.assertEqual(changed2, ["cameraFilters"])
            self.assertEqual(mf2["cameraFilters"]["url7z"], cf7z_url)
            self.assertEqual(mf2["cameraFilters"]["sha256_7z"], cf7z_sha)

            # Removing .7z from a newer release drops stale url7z/sha256_7z fields.
            v53_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.3.0/CameraFilters-v5.3.0-win64.zip"
            client.bin_map[v53_url] = v2_bytes
            client.json_map["https://api.github.com/repos/D-PhoebeFOX/CameraFilters/releases?per_page=10"] = [{
                "tag_name": "v5.3.0", "draft": False, "prerelease": False, "published_at": "2026-12-29T00:00:00Z",
                "assets": [{
                    "name": "CameraFilters-v5.3.0-win64.zip",
                    "browser_download_url": v53_url,
                    "digest": "sha256:" + hashlib.sha256(v2_bytes).hexdigest(),
                }],
            }]
            mf3, changed3, errs3 = sm.sync_manifest(mf2, client, tdp, component="cameraFilters", today="2026-12-29")
            self.assertEqual(errs3, [])
            self.assertEqual(changed3, ["cameraFilters"])
            self.assertNotIn("url7z", mf3["cameraFilters"])
            self.assertNotIn("sha256_7z", mf3["cameraFilters"])

    def test_validate_rtx_mc_schema2_checks_compat(self):
        pe = make_pe64(b"MC02")
        with tempfile.TemporaryDirectory() as td:
            tdp = Path(td)
            v1_zip = tdp / "mc-v1.zip"
            v1_zip.write_bytes(make_zip({
                "remixbridge.dll": pe,
                "LICENSE": b"PF",
            }))
            sm.validate_rtx_mc_zip(v1_zip, 1)
            with self.assertRaises(ValueError):
                sm.validate_rtx_mc_zip(v1_zip, 2)

            v2_good = tdp / "mc-v2.zip"
            v2_good.write_bytes(make_zip({
                "remixbridge.dll": pe,
                "compat.json": json.dumps({"component": "rtxRemixMc", "layoutSchema": 2}).encode(),
                "LICENSE": b"PF",
            }))
            sm.validate_rtx_mc_zip(v2_good, 2)
            with self.assertRaises(ValueError):
                sm.validate_rtx_mc_zip(v2_good, 1)

            v2_wrong_schema = tdp / "mc-v2-wrong.zip"
            v2_wrong_schema.write_bytes(make_zip({
                "remixbridge.dll": pe,
                "compat.json": json.dumps({"component": "rtxRemixMc", "layoutSchema": 1}).encode(),
            }))
            with self.assertRaises(ValueError):
                sm.validate_rtx_mc_zip(v2_wrong_schema, 2)

            client = self._build_fixture(tdp)
            v2_url = "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch/releases/download/v0.2.0-amd.1/rtx-remix-minecraft-0.2.0-amd-patch.zip"
            v2_bytes = v2_good.read_bytes()
            client.bin_map[v2_url] = v2_bytes
            client.json_map["https://api.github.com/repos/TheAutomatic/rtx-remix-minecraft-amd-patch/releases?per_page=10"] = [{
                "tag_name": "v0.2.0-amd.1", "draft": False, "prerelease": False, "published_at": "2026-12-31T00:00:00Z",
                "assets": [{
                    "name": "rtx-remix-minecraft-0.2.0-amd-patch.zip",
                    "browser_download_url": v2_url,
                    "digest": "sha256:" + hashlib.sha256(v2_bytes).hexdigest(),
                }],
            }]
            mf0 = base_manifest()
            mf0["rtxRemixMc"]["layoutSchema"] = 2
            mf0["rtxRemixMc"].pop("minLauncherVersion", None)
            mf1, changed, errs = sm.sync_manifest(mf0, client, tdp, component="rtxRemixMc", today="2026-12-31")
            self.assertEqual(errs, [])
            self.assertEqual(changed, ["rtxRemixMc"])
            self.assertEqual(mf1["rtxRemixMc"]["layoutSchema"], 2)
            self.assertEqual(mf1["rtxRemixMc"]["minLauncherVersion"], "2.5.0")
            self.assertEqual(mf1["components"]["rtxRemixMc"], "0.2.0-amd.1")


if __name__ == "__main__":
    unittest.main()
