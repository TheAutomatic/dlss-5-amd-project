#!/usr/bin/env python3
"""Self-test for the OptiScaler NR Linux launcher (standard library only).

    python3 launcher/selftest.py                      unit tests; plus the end-to-end test when this
                                                      file sits inside an extracted package
    python3 launcher/selftest.py --package DIR [...]  end-to-end test against these package folders
    python3 launcher/selftest.py --unit-only          skip the end-to-end test

The end-to-end test never touches the given package: it hard-link-copies it into a temporary folder
and only there creates synthetic model packs, compatible deltas and SHA-256 fixtures (real NVIDIA
models cannot be shipped or downloaded). The upstream installer still validates and applies the
deltas normally. It then drives the launcher's HTTP API:
install -> status -> reinstall -> remove for every route of the package, on fake 64-bit and 32-bit
game folders, and checks that the game folders return exactly to their original file set.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import io
import json
import os
import re
import shutil
import socket
import sqlite3
import ssl
import struct
import subprocess
import sys
import tempfile
import threading
import time
import types
import unittest
import urllib.error
import urllib.request
import zipfile
from pathlib import Path
from unittest.mock import Mock, patch

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))

from launcher import (  # noqa: E402
    addons,
    app as launcher_app,
    cf_tools,
    community,
    desktop,
    diagnostics,
    hotkeys,
    jobs,
    library,
    presets,
    profiles,
    proxy_wiki,
    sharecode,
    updates,
)
from launcher.package import Package, find_package, is_package_root  # noqa: E402
from launcher.server import App, make_server  # noqa: E402
from launcher.state import State  # noqa: E402

PACKAGES: list = []
LAUNCH_DXGI = 'WINEDLLOVERRIDES="dxgi=n,b" %command%'
LAUNCH_VK = 'WINEDLLOVERRIDES="winevulkan=n,b;vulkan-1=n,b" %command%'


# ------------------------------------------------------------------------------------------------
# helpers
# ------------------------------------------------------------------------------------------------
def make_pe(path: Path, bits: int, size: int = 4096) -> Path:
    """A tiny file with just enough of a PE header for bitness detection."""
    path.parent.mkdir(parents=True, exist_ok=True)
    head = bytearray(0x80)
    head[0:2] = b"MZ"
    struct.pack_into("<I", head, 0x3C, 0x80)
    pe = b"PE\0\0" + struct.pack("<H", 0x8664 if bits == 64 else 0x14C) + b"\0" * 18
    path.write_bytes(bytes(head) + pe + b"\0" * max(0, size - len(head) - len(pe)))
    return path


def write(path: Path, text: str = "x") -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


def snapshot(folder: Path) -> list:
    out = []
    for root, dirs, files in os.walk(folder):
        for d in dirs:
            out.append((os.path.relpath(os.path.join(root, d), folder) + "/", None))
        for f in files:
            p = os.path.join(root, f)
            out.append((os.path.relpath(p, folder), hashlib.sha256(Path(p).read_bytes()).hexdigest()))
    return sorted(out)


class Client:
    """Minimal HTTP client for the launcher API."""

    def __init__(self, app: App):
        self.app = app
        self.base = "http://127.0.0.1:%d" % app.port

    def call(self, path, body=None, token=True, headers=None, raw=False):
        h = {"Host": "127.0.0.1:%d" % self.app.port}
        if token:
            h["X-NR-Token"] = self.app.token if token is True else token
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            h["Content-Type"] = "application/json"
        h.update(headers or {})
        req = urllib.request.Request(self.base + path, data=data, headers=h, method="POST" if body is not None else "GET")
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                payload = r.read()
                return r.status, (payload if raw else json.loads(payload or b"null"))
        except urllib.error.HTTPError as e:
            payload = e.read()
            try:
                return e.code, json.loads(payload)
            except ValueError:
                return e.code, payload

    def wait_job(self, job_id, timeout=600):
        deadline = time.time() + timeout
        while time.time() < deadline:
            status, r = self.call("/api/job?id=%d" % job_id)
            assert status == 200, r
            if r["job"]["state"] != "running":
                return r["job"]
            time.sleep(0.2)
        raise AssertionError("job %s timed out" % job_id)


class ServerFixture:
    def __init__(self, pkg_root, home: Path, state_path: Path):
        self.app = App(Package(pkg_root), State(state_path), home=home, wait_for_first_contact=True)
        self.httpd = make_server(self.app, 0)
        self.thread = threading.Thread(target=self.httpd.serve_forever, kwargs={"poll_interval": 0.1}, daemon=True)
        self.thread.start()
        self.client = Client(self.app)

    def close(self):
        self.app.quit.set()
        self.httpd.shutdown()
        self.httpd.server_close()


# ------------------------------------------------------------------------------------------------
# unit tests
# ------------------------------------------------------------------------------------------------
class TestVdf(unittest.TestCase):
    def test_libraryfolders_new_format(self):
        text = '''// comment
"libraryfolders"
{
\t"0"
\t{
\t\t"path"\t\t"/home/deck/.local/share/Steam"
\t\t"label"\t\t""
\t\t"apps" { "620" "123" "1091500" "456" }
\t}
\t"1" { "path" "/run/media/deck/SD card/SteamLibrary" }
}'''
        d = library.parse_vdf(text)
        self.assertEqual(d["libraryfolders"]["0"]["path"], "/home/deck/.local/share/Steam")
        self.assertEqual(d["libraryfolders"]["1"]["path"], "/run/media/deck/SD card/SteamLibrary")
        self.assertEqual(d["libraryfolders"]["0"]["apps"]["1091500"], "456")

    def test_old_format_escapes_and_case(self):
        d = library.parse_vdf('"LibraryFolders" { "TimeNextStatsReport" "1" "1" "D:\\\\Games\\\\Steam" "Name" "a \\"q\\" b" }')
        lf = d["libraryfolders"]
        self.assertEqual(lf["1"], "D:\\Games\\Steam")
        self.assertEqual(lf["name"], 'a "q" b')

    def test_appmanifest(self):
        d = library.parse_vdf('"AppState"\n{\n"appid" "1091500"\n"Name" "Cyberpunk 2077"\n"installdir" "Cyberpunk 2077"\n"StateFlags" "4"\n}')
        self.assertEqual(d["appstate"]["name"], "Cyberpunk 2077")
        self.assertEqual(d["appstate"]["installdir"], "Cyberpunk 2077")

    def test_garbage_does_not_raise(self):
        self.assertIsInstance(library.parse_vdf('"a" { "b" { "c" '), dict)
        self.assertEqual(library.parse_vdf(""), {})


class TestPe(unittest.TestCase):
    def test_bits(self):
        with tempfile.TemporaryDirectory() as td:
            t = Path(td)
            self.assertEqual(library.pe_bits(make_pe(t / "a64.exe", 64)), 64)
            self.assertEqual(library.pe_bits(make_pe(t / "a32.exe", 32)), 32)
            self.assertIsNone(library.pe_bits(write(t / "text.exe", "not a pe")))
            (t / "trunc.exe").write_bytes(b"MZ" + b"\0" * 10)
            self.assertIsNone(library.pe_bits(t / "trunc.exe"))
            far = bytearray(0x2000)  # PE header beyond the first 4 KiB
            far[0:2] = b"MZ"
            struct.pack_into("<I", far, 0x3C, 0x1800)
            far[0x1800:0x1806] = b"PE\0\0" + struct.pack("<H", 0x14C)
            (t / "far.exe").write_bytes(bytes(far))
            self.assertEqual(library.pe_bits(t / "far.exe"), 32)
            self.assertIsNone(library.pe_bits(t / "missing.exe"))
            self.assertEqual(library.folder_bits(t), [32, 64])


class TestExeDiscovery(unittest.TestCase):
    def test_unreal_and_largest(self):
        with tempfile.TemporaryDirectory() as td:
            t = Path(td)
            ue = t / "ue"
            make_pe(ue / "Launcher.exe", 64, 900000)
            make_pe(ue / "Proj" / "Binaries" / "Win64" / "Proj-Win64-Shipping.exe", 64, 5000)
            make_pe(ue / "Engine" / "Binaries" / "Win64" / "CrashReportClient.exe", 64, 9000000)
            self.assertEqual(library.find_game_exe(ue).name, "Proj-Win64-Shipping.exe")
            folder, exe = library.resolve_game_folder(ue)
            self.assertEqual(folder, ue / "Proj" / "Binaries" / "Win64")

            g = t / "plain"
            make_pe(g / "bin" / "x64" / "Game.exe", 64, 50000)
            make_pe(g / "_CommonRedist" / "vcredist" / "vc_redist.x64.exe", 64, 9000000)
            make_pe(g / "UnityCrashHandler64.exe", 64, 900000)
            make_pe(g / "unins000.exe", 32, 800000)
            self.assertEqual(library.find_game_exe(g), g / "bin" / "x64" / "Game.exe")
            folder, exe = library.resolve_game_folder(g)  # only helper exes directly in it -> the game below
            self.assertEqual(folder, g / "bin" / "x64")
            make_pe(g / "Direct.exe", 64, 10)
            self.assertEqual(library.resolve_game_folder(g)[0], g)  # a real exe in the picked folder wins

            only_helpers = t / "helpers"
            make_pe(only_helpers / "GameLauncher.exe", 64, 100)
            self.assertEqual(library.find_game_exe(only_helpers).name, "GameLauncher.exe")

            # Trainers / cheat tools in the game directory must not win over the real game exe.
            mhw = t / "MonsterHunterWilds"
            make_pe(mhw / "DaMueTrainer_Setup_1.1.7.exe", 64, 500000)
            make_pe(mhw / "FLiNGTrainer.exe", 64, 900000)
            make_pe(mhw / "CheatEngine-x86_64.exe", 64, 800000)
            make_pe(mhw / "MonsterHunterWilds.exe", 64, 100000)
            self.assertEqual(library.find_game_exe(mhw).name, "MonsterHunterWilds.exe")
            self.assertEqual(library.resolve_game_folder(mhw)[1].name, "MonsterHunterWilds.exe")

            # Negative guard: legitimate "Train..." game titles must not be filtered as trainers.
            tsw = t / "TrainSimWorld"
            make_pe(tsw / "TrainSimWorld.exe", 64, 50000)
            make_pe(tsw / "OtherHelper.exe", 64, 5000)
            self.assertFalse(library._SKIP_EXE.match("TrainSimWorld.exe"))
            self.assertEqual(library.find_game_exe(tsw).name, "TrainSimWorld.exe")

            # Bundled RedOtter/OtterRR/dlssnr-amd helper dirs and EXEs must be ignored;
            # cpLauncher.exe is still picked as the fallback when it is the only real game exe.
            cp = t / "Cyberpunk 2077" / "Content"
            make_pe(cp / "cpLauncher.exe", 64, 500000)
            make_pe(cp / "gamelaunchhelper.exe", 64, 50000)
            make_pe(cp / "OtterRR" / "tools" / "otterrr-cap-check.exe", 64, 900000)
            make_pe(cp / "dlssnr-amd" / "nr_present_probe.exe", 64, 800000)
            make_pe(cp / "backup-amd-presr-1" / "stale.exe", 64, 950000)
            self.assertEqual(library.find_game_exe(cp), cp / "cpLauncher.exe")
            self.assertEqual(library.resolve_game_folder(cp), (cp, cp / "cpLauncher.exe"))
            self.assertEqual(library.resolve_game_folder(cp.parent), (cp, cp / "cpLauncher.exe"))


class TestDetection(unittest.TestCase):
    def setUp(self):
        self.td = tempfile.TemporaryDirectory()
        self.t = Path(self.td.name)

    def tearDown(self):
        self.td.cleanup()

    def mk(self, name, manifest, files, preset=None, ini=None):
        d = self.t / name
        for f in files:
            if f.endswith("/"):
                (d / f).mkdir(parents=True, exist_ok=True)
            else:
                write(d / f)
        if manifest is not None:
            write(d / library.MANIFEST, "\n".join(manifest) + "\n")
        if preset:
            write(d / "ReShadePreset.ini", preset)
        if ini:
            write(d / "dlssnr-amd.ini", ini)
        return d

    def test_routes(self):
        ini = "[Network]\n; [RenoDX] in a comment\nModel = CC_SILVER_AARDWOLD\n[RenoDX]\n; see [Network]\nEnabled = 0\n"
        d = self.mk("opti", ["dlssnr-amd-install.txt", "dlssnr-amd/", "dxgi.dll", "OptiScaler.ini", "OptiScaler/"],
                    ["dlssnr-amd/", "dxgi.dll", "OptiScaler.ini", "OptiScaler/"], ini=ini)
        s = library.detect_install(d)
        self.assertEqual((s["installed"], s["route"], s["model"], s["style"]), (True, "optiscaler", "CC_SILVER_AARDWOLD", "wilsjo2"))
        d = self.mk("rs", ["dlssnr-amd-install.txt", "dxgi.dll", "ReShade.ini", "ReShadePreset.ini"],
                    ["dxgi.dll", "ReShade.ini"], ini="[RenoDX]\nEnabled = 1\n")
        s = library.detect_install(d)
        self.assertEqual((s["route"], s["style"]), ("reshade-feeder", "renodx"))
        d = self.mk("vk", ["dlssnr-amd-install.txt", "vulkan-1.dll", "winevulkan.dll", "ReShadePreset.ini"],
                    ["vulkan-1.dll", "winevulkan.dll"], preset="PreprocessorDefinitions=DLSS5_MV_PROVIDER=2\n")
        self.assertEqual(library.detect_install(d)["route"], "reshade-feeder-vulkan")
        d = self.mk("dx9", ["dlssnr-amd-install.txt", "vulkan-1.dll", "winevulkan.dll", "ReShadePreset.ini"],
                    ["vulkan-1.dll", "winevulkan.dll"], preset="PreprocessorDefinitions=X=1,RESHADE_DEPTH_INPUT_IS_REVERSED=0\n")
        self.assertEqual(library.detect_install(d)["route"], "reshade-feeder-dx9")
        d = self.mk("foreign", None, ["dxgi.dll", "Game.exe"])
        s = library.detect_install(d)
        self.assertEqual((s["installed"], s["foreign"]), (False, "dxgi.dll"))
        d = self.mk("clean", None, ["Game.exe"])
        self.assertEqual(library.detect_install(d), {
            "installed": False, "route": None, "proxy": None, "entries": 0, "foreign": None,
            "model": None, "style": None, "nr": False, "openrr": False, "cameraFilters": False,
            "opensr": False,
            "optipatcher": False, "openrrSpoof": "auto",
        })

    def test_typed_manifest_v2(self):
        d = self.mk(
            "typed",
            [
                "# format=v2-per-file",
                "F dlssnr-amd-install.txt",
                "B dxgi.dll",
                "F dxgi.dll",
                "F OptiScaler.ini",
                "M OptiScaler",
                "D dlssnr-amd",
            ],
            ["dxgi.dll", "OptiScaler.ini", "OptiScaler/", "dlssnr-amd/"],
            ini="[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n",
        )
        entries = library.read_manifest(d)
        self.assertEqual(entries, ["dlssnr-amd-install.txt", "dxgi.dll", "OptiScaler.ini", "OptiScaler/", "dlssnr-amd/"])
        s = library.detect_install(d)
        self.assertEqual((s["installed"], s["route"], s["model"]), (True, "optiscaler", "CC_SMALL_FP8_OPTIMIZED"))


class TestOutputParsing(unittest.TestCase):
    def test_install_output(self):
        lines = [("out", "Making CC_SILVER_AARDWOLD_OPTIMIZED's weights ..."),
                 ("err", "Note: this is the 64-bit package but the game exe is 32-bit; DLLs of the other bitness will not load."),
                 ("out", ""), ("out", "Installed the reshade-feeder route into: /g (RenoDX style)"),
                 ("out", 'Steam launch options:  WINEDLLOVERRIDES="dxgi=n,b" %command%'),
                 ("out", "For CC_SILVER_AARDWOLD_OPTIMIZED with its int4 layers in game, use this line instead (every network can be switched to):"),
                 ("out", '                 VK_ADD_LAYER_PATH="/g/dlssnr-amd/int4/layer" VK_INSTANCE_LAYERS=VK_LAYER_DLSSNR_int4 WINEDLLOVERRIDES="dxgi=n,b" %command%'),
                 ("out", "Uninstall:  bash install.sh \"/g\" remove")]
        r = jobs.parse_output(lines)
        self.assertEqual(r["launch"], LAUNCH_DXGI)
        self.assertTrue(r["launchAlt"].startswith('VK_ADD_LAYER_PATH="/g/dlssnr-amd/int4/layer"'))
        self.assertTrue(r["launchAlt"].endswith("%command%"))
        self.assertEqual(r["installed"], "reshade-feeder")
        self.assertIsNone(r["error"])
        self.assertEqual(len(r["notes"]), 1)

    def test_errors_logs_remove(self):
        r = jobs.parse_output([("err", "The package has no model file: point --dll at nvngx_dlssnr.dll (310.9.16 - both models - or 310.8.0) or its zip."),
                               ("err", "Only the first time: the extracted model is kept in this package's dlssnr-amd/ and used by later installs.")])
        self.assertIn("no model file", r["error"])
        self.assertEqual(jobs.parse_output([("out", "Logs packed: /home/u/dlssnr-amd-logs-1.tar.gz")])["logs"], "/home/u/dlssnr-amd-logs-1.tar.gz")
        self.assertTrue(jobs.parse_output([("out", "Uninstalled from /g.")])["removed"])

    def test_build_command(self):
        pkg = Package(None)
        pkg.root = Path("/p")
        c = jobs.build_command(pkg, "/g", "install", "reshade-feeder", "CC_SILVER_AARDWOLD", "wilsjo2", True, "/d.zip")
        self.assertEqual(c, ["bash", "/p/install.sh", "/g", "reshade-feeder", "--model", "CC_SILVER_AARDWOLD", "--wilsjo2",
                             "--lumenite", "--dll", "/d.zip"])
        c = jobs.build_command(pkg, "/g", "install", "optiscaler", None, "renodx", True, None)
        self.assertEqual(c, ["bash", "/p/install.sh", "/g", "optiscaler", "--renodx"])  # no lumenite flag on optiscaler
        self.assertEqual(jobs.build_command(pkg, "/g", "remove"), ["bash", "/p/install.sh", "/g", "remove"])
        with self.assertRaises(ValueError):
            jobs.build_command(pkg, "/g", "install", "bogus")


def build_fake_home(home: Path) -> dict:
    """Steam (native + ~/.steam symlink + flatpak + an extra library), Heroic and Lutris installs."""
    ids = {}
    steam = home / ".local" / "share" / "Steam"
    lib2 = home / "SDCard" / "SteamLibrary"
    write(steam / "steamapps" / "libraryfolders.vdf",
          '"libraryfolders"\n{\n "0" { "path" "%s" }\n "1" { "path" "%s" }\n}\n' % (steam, lib2))
    (home / ".steam").mkdir(parents=True)
    os.symlink(steam, home / ".steam" / "steam")

    def app(lib, appid, name, installdir):
        write(lib / "steamapps" / ("appmanifest_%s.acf" % appid),
              '"AppState"\n{\n "appid" "%s"\n "name" "%s"\n "installdir" "%s"\n}\n' % (appid, name, installdir))
        return lib / "steamapps" / "common" / installdir

    ue = app(steam, "1001", "Unreal Game", "UnrealGame")
    make_pe(ue / "UnrealGame.exe", 64, 300000)
    make_pe(ue / "UnrealGame" / "Binaries" / "Win64" / "UnrealGame-Win64-Shipping.exe", 64, 20000)
    old = app(lib2, "1002", "Old 32-bit Game", "OldGame")
    make_pe(old / "OldGame.exe", 32, 30000)
    make_pe(old / "Redist" / "dxsetup.exe", 32, 900000)
    app(steam, "1493710", "Proton Experimental", "Proton - Experimental").mkdir(parents=True)
    make_pe(steam / "steamapps" / "common" / "Proton - Experimental" / "proton.exe", 64)
    app(steam, "1003", "Not Installed", "Missing")  # manifest without folder: skipped
    write(steam / "appcache" / "librarycache" / "1001" / "header.jpg", "jpg")
    write(steam / "appcache" / "librarycache" / "1001" / "abc123" / "library_600x900.jpg", "jpg")
    write(steam / "appcache" / "librarycache" / "1002_header.jpg", "jpg")

    flat = home / ".var" / "app" / "com.valvesoftware.Steam" / ".local" / "share" / "Steam"
    fg = app(flat, "1004", "Flatpak Game", "FlatGame")
    make_pe(fg / "FlatGame.exe", 64)

    heroic = home / ".config" / "heroic"
    epic = home / "Games" / "Heroic" / "EpicGame"
    make_pe(epic / "EpicGame.exe", 64)
    write(heroic / "legendaryConfig" / "legendary" / "installed.json",
          json.dumps({"abc": {"title": "Epic Game", "install_path": str(epic), "platform": "Windows"}}))
    gog = home / "Games" / "Heroic" / "GogGame"
    make_pe(gog / "GogGame.exe", 32)
    write(heroic / "gog_store" / "installed.json",
          json.dumps({"installed": [{"appName": "777", "install_path": str(gog), "platform": "windows"}]}))
    write(heroic / "store_cache" / "gog_library.json", json.dumps({"games": [{"app_name": "777", "title": "GOG Game"}]}))

    lutris_dir = home / ".local" / "share" / "lutris"
    lg = home / "Games" / "lutris-game" / "drive_c" / "Game"
    make_pe(lg / "Bin" / "LutrisGame.exe", 64)
    lutris_dir.mkdir(parents=True)
    con = sqlite3.connect(str(lutris_dir / "pga.db"))
    con.execute("CREATE TABLE games (id INTEGER, slug TEXT, name TEXT, runner TEXT, directory TEXT, configpath TEXT, installed INTEGER)")
    con.execute("INSERT INTO games VALUES (1, 'lutris-game', 'Lutris Game', 'wine', ?, 'lutris-game-1', 1)", (str(home / "Games" / "lutris-game"),))
    con.execute("INSERT INTO games VALUES (2, 'native', 'Native Game', 'linux', '/nonexistent', 'native-1', 1)")
    con.commit()
    con.close()
    write(home / ".config" / "lutris" / "games" / "lutris-game-1.yml", "game:\n  exe: %s\n  prefix: x\n" % (lg / "Bin" / "LutrisGame.exe"))
    ids.update(ue=ue, old=old, epic=epic, gog=gog, lutris=lg / "Bin")
    return ids


class TestLibrary(unittest.TestCase):
    def test_scan(self):
        with tempfile.TemporaryDirectory() as td:
            home = Path(td) / "home"
            ids = build_fake_home(home)
            manual = home / "Manual Game"
            make_pe(manual / "Manual.exe", 64)
            games = library.scan_all(home, [str(manual)], {})
            by = {g["id"]: g for g in games}
            self.assertEqual(sorted(by), sorted(["steam:1001", "steam:1002", "steam:1004", "heroic:epic-abc", "heroic:gog-777",
                                                 "lutris:lutris-game", library.manual_game(str(manual))["id"]]))
            ue = by["steam:1001"]
            self.assertEqual(Path(ue["folder"]), (ids["ue"] / "UnrealGame" / "Binaries" / "Win64").resolve())
            self.assertEqual(ue["exeBits"], 64)
            self.assertTrue(ue["art"]["hero"].endswith("1001/header.jpg"))
            self.assertTrue(ue["art"]["thumb"].endswith("library_600x900.jpg"))
            old = by["steam:1002"]
            self.assertEqual((old["exe"], old["exeBits"]), ("OldGame.exe", 32))
            self.assertTrue(old["art"]["hero"].endswith("1002_header.jpg"))
            self.assertEqual(by["heroic:gog-777"]["name"], "GOG Game")
            self.assertEqual(Path(by["lutris:lutris-game"]["folder"]), ids["lutris"])
            self.assertEqual([g["name"] for g in games], sorted([g["name"] for g in games], key=str.casefold))
            # an override wins and is used as is
            ov = library.scan_all(home, [], {"steam:1002": str(ids["old"] / "Redist")})
            self.assertEqual(next(g for g in ov if g["id"] == "steam:1002")["folder"], str(ids["old"] / "Redist"))

    def test_manual_game_walks_up_generic_subdirs(self):
        self.assertEqual(
            library.manual_game("/games/Where Winds Meet/Engine/Binaries/Win64r")["name"],
            "Where Winds Meet",
        )
        self.assertEqual(
            library.manual_game("/games/Wuthering Waves Game/Client/Binaries/Win64")["name"],
            "Wuthering Waves Game",
        )
        # Do not collapse onto container folders
        self.assertEqual(library.manual_game("/games/Win64")["name"], "Win64")
        # Keep non-generic folders untouched
        self.assertEqual(library.manual_game("/games/Cyberpunk 2077")["name"], "Cyberpunk 2077")


class TestApiSecurity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.td = tempfile.TemporaryDirectory()
        t = Path(cls.td.name)
        pkg = t / "pkg"
        write(pkg / "install.sh", "#!/bin/bash\necho fake\n")
        (pkg / "dlssnr-amd").mkdir()
        (pkg / "reshade").mkdir()
        write(pkg / "reshade" / "dlssnr_amd.addon32")  # a 32-bit package: no OptiScaler
        cls.home = t / "home"
        build_fake_home(cls.home)
        cls.fx = ServerFixture(pkg, cls.home, t / "cfg" / "launcher.json")
        cls.c = cls.fx.client

    @classmethod
    def tearDownClass(cls):
        cls.fx.close()
        cls.td.cleanup()

    def test_token_required(self):
        self.assertEqual(self.c.call("/api/info", token=False)[0], 403)
        self.assertEqual(self.c.call("/api/info", token="wrong")[0], 403)
        self.assertEqual(self.c.call("/api/install", {"id": "x"}, token=False)[0], 403)
        status, info = self.c.call("/api/info")
        self.assertEqual(status, 200)
        self.assertEqual((info["package"]["arch"], info["package"]["bits"]), ("i686", 32))
        self.assertFalse(info["package"]["routes"]["optiscaler"]["available"])
        status, _ = self.c.call("/api/info?t=" + self.fx.app.token, token=False)
        self.assertEqual(status, 200)

    def test_host_and_origin(self):
        self.assertEqual(self.c.call("/api/info", headers={"Host": "evil.example:%d" % self.fx.app.port})[0], 403)
        self.assertEqual(self.c.call("/api/info", headers={"Origin": "http://evil.example"})[0], 403)
        self.assertEqual(self.c.call("/api/info", headers={"Origin": "http://127.0.0.1:%d" % self.fx.app.port})[0], 200)
        self.assertEqual(self.c.call("/api/info", headers={"Host": "localhost:%d" % self.fx.app.port})[0], 200)

    def test_json_only_posts(self):
        req = urllib.request.Request(self.c.base + "/api/settings", data=b"lang=zh", method="POST",
                                     headers={"X-NR-Token": self.fx.app.token, "Content-Type": "application/x-www-form-urlencoded"})
        with self.assertRaises(urllib.error.HTTPError) as cm:
            urllib.request.urlopen(req, timeout=10)
        self.assertEqual(cm.exception.code, 415)

    def test_static_and_index(self):
        status, body = self.c.call("/", token=False, raw=True)
        self.assertEqual(status, 403)
        status, body = self.c.call("/?t=" + self.fx.app.token, token=False, raw=True)
        self.assertEqual(status, 200)
        self.assertIn(b"/app.js", body)
        self.assertEqual(self.c.call("/app.js", token=False, raw=True)[0], 200)
        self.assertEqual(self.c.call("/../server.py", token=False, raw=True)[0], 404)

    def test_library_and_art(self):
        status, r = self.c.call("/api/games")
        self.assertEqual(status, 200)
        ids = {g["id"]: g for g in r["games"]}
        self.assertIn("steam:1001", ids)
        self.assertTrue(ids["steam:1001"]["bitsMismatch"])   # 64-bit game, 32-bit package
        self.assertFalse(ids["steam:1002"]["bitsMismatch"])
        self.assertEqual(ids["steam:1001"]["art"], {"hero": True, "thumb": True})  # flags only, no paths
        status, data = self.c.call("/api/art?id=steam:1001&kind=hero", raw=True)
        self.assertEqual((status, data), (200, b"jpg"))
        self.assertEqual(self.c.call("/api/art?id=heroic:epic-abc&kind=hero")[0], 404)

    def test_settings_and_browse(self):
        status, r = self.c.call("/api/settings", {"lang": "zh", "theme": "dark"})
        self.assertEqual((status, r["settings"]["lang"], r["settings"]["theme"]), (200, "zh", "dark"))
        self.assertEqual(self.c.call("/api/settings", {"theme": "neon"})[1]["settings"]["theme"], "dark")
        status, r = self.c.call("/api/browse?mode=dir&path=" + urllib.request.quote(str(self.home)))
        self.assertEqual(status, 200)
        self.assertIn("Games", [e["name"] for e in r["entries"]])
        self.assertTrue(any(p["key"] == "steam" for p in r["places"]))

    def test_route_refused_on_i686(self):
        status, r = self.c.call("/api/install", {"id": "steam:1002", "route": "optiscaler"})
        self.assertEqual((status, r["error"]), (400, "route_unavailable"))
        status, r = self.c.call("/api/install", {"id": "steam:1002", "route": "reshade-feeder"})
        self.assertEqual((status, r["error"]), (400, "model_required"))
        self.assertIn("nvngx_dlssnr.dll", r["message"])
        status, r = self.c.call("/api/install", {"id": "steam:1002", "route": "reshade-feeder", "dll": "/nonexistent.dll"})
        self.assertEqual((status, r["error"]), (400, "dll_invalid"))

    def test_presets_api(self):
        status, info = self.c.call("/api/info")
        self.assertEqual(status, 200)
        self.assertEqual(len(info["presets"]), 44)
        self.assertTrue(len(info["presetCategories"]) >= 10)
        self.assertTrue(all(p["author"] == "Al菲比" for p in info["presets"]))

        # Applying without dlssnr-amd.ini returns no_dlssnr_ini
        status, r = self.c.call("/api/preset/apply", {"id": "steam:1001", "presetId": "al-feibi-wuwa-hyperreal"})
        self.assertEqual((status, r["error"]), (400, "no_dlssnr_ini"))
        status, r = self.c.call("/api/preset/apply", {"id": "steam:1001", "presetId": "nonexistent"})
        self.assertEqual((status, r["error"]), (400, "bad_preset"))

        # Export works even before install (returns preset INI)
        status, raw = self.c.call("/api/preset/export?id=steam:1001&preset=al-feibi-wuwa-hyperreal", raw=True)
        self.assertEqual(status, 200)
        self.assertIn(b"CC_SMALL_FP8_OPTIMIZED", raw)

        # Create a dlssnr-amd.ini in steam:1001's folder, apply preset, verify preservation and backup
        status, gres = self.c.call("/api/game?id=steam:1001")
        self.assertEqual(status, 200)
        folder = Path(gres["game"]["folder"])
        ini = folder / "dlssnr-amd.ini"
        ini.write_text(
            "; keep comment\n"
            "[Network]\nModel = CC_SMALL_FP8\nHotkey = Ctrl+F11\n"
            "[RenoDX]\nEnabled = 0\nNRToggleKey = F8\n"
            "[NRControl]\nMenuKey = F9\nLanguage = zh-CN\nLayers = 0\n"
            "[Layer3]\nEnabled = 1\nProcessing = RenoDX\nPlacement = after\n",
            encoding="utf-8",
        )
        status, applied = self.c.call("/api/preset/apply", {"id": "steam:1001", "presetId": "al-feibi-wuwa-hyperreal"})
        self.assertEqual(status, 200, applied)
        self.assertTrue(applied["backup"].startswith("dlssnr-amd.ini.bak-"))
        self.assertTrue((folder / applied["backup"]).is_file())
        self.assertEqual(applied["game"]["status"]["model"], "CC_SMALL_FP8_OPTIMIZED")
        self.assertEqual(applied["missingModels"], ["CC_SMALL_FP8_OPTIMIZED.bin"])
        updated = ini.read_text(encoding="utf-8")
        self.assertIn("; keep comment", updated)
        self.assertIn("NRToggleKey = F8", updated)
        self.assertIn("MenuKey = F9", updated)
        self.assertIn("Language = zh-CN", updated)
        self.assertIn("Layers=1", updated)
        self.assertNotIn("[CC_SMALL_FP8_OPTIMIZED]", updated)
        self.assertNotIn("[CC_SILVER_AARDWOLD_OPTIMIZED]", updated)
        self.assertIn("[Layer1]", updated)
        self.assertIn("[Layer2]", updated)
        self.assertNotIn("[Layer3]", updated)

        # P1-02: /api/preset/export returns pure ZIP for CF presets without leaking local CameraFilters.ini
        import io, zipfile
        cf_file = folder / "CameraFilters.ini"
        cf_file.write_bytes("[CameraFilters]\r\nLanguage=2\r\n[Games]\r\nSecret=1\r\n".encode("utf-16"))
        status, zbytes = self.c.call("/api/preset/export?id=steam:1001&preset=al-feibi-stellar-blade-realistic", raw=True)
        self.assertEqual(status, 200)
        with zipfile.ZipFile(io.BytesIO(zbytes)) as zf:
            self.assertEqual(sorted(zf.namelist()), ["CameraFilters.ini", "dlssnr-amd.ini"])
            exported_cf = zf.read("CameraFilters.ini").decode("utf-16")
            self.assertNotIn("Language=2", exported_cf)
            self.assertNotIn("Secret=1", exported_cf)
            self.assertIn("Enable=1", exported_cf)
        cf_file.unlink()

        # Cleanup created files so later tests stay isolated
        ini.unlink()
        (folder / applied["backup"]).unlink()

    def test_filter_presets_variants_and_api(self):
        status, info = self.c.call("/api/info")
        self.assertEqual(status, 200)
        variants = [pr for pr in info["presets"] if pr["tierZh"]]
        tiers = {}
        for pr in variants:
            tiers.setdefault((pr["tierZh"], pr["tierEn"]), []).append(pr)
            self.assertEqual(pr["category"], "universal")
        self.assertEqual([(zh, en, len(items)) for (zh, en), items in tiers.items()], [
            ("原生", "Native", 4), ("质量", "Quality", 4), ("平衡", "Balanced", 6),
            ("性能", "Performance", 2), ("超级性能", "Ultra Performance", 2),
        ])
        cutscene = next(pr for pr in info["presets"] if pr["id"] == "al-feibi-wuwa-cutscene")
        self.assertEqual(cutscene["category"], "wuwa")
        self.assertIn("CameraFilters", cutscene["gameNoticeEn"])
        variant_id = "al-feibi-filter-performance-single-texture"
        for pr in variants + [cutscene]:
            status, raw = self.c.call("/api/preset/export?id=steam:1001&preset=" + pr["id"], raw=True)
            self.assertEqual(status, 200)
            self.assertEqual((pr["modelTagZh"], pr["modelTagEn"]), ("Small", "Small"))
            self.assertIn(b"Model = CC_SMALL_FP8_OPTIMIZED\n", raw)
            self.assertNotIn(b"[CC_SMALL_FP8_OPTIMIZED]\n", raw)
            self.assertNotIn(b"[CC_SILVER_AARDWOLD_OPTIMIZED]\n", raw)
            self.assertIn(b"[Layer1]\n", raw)
            self.assertEqual(b"[Layer2]\n" in raw, not "-single-" in pr["id"])
        status, game = self.c.call("/api/game?id=steam:1001")
        self.assertEqual(status, 200)
        folder = Path(game["game"]["folder"])
        ini = folder / "dlssnr-amd.ini"
        original = b"[GPU]\nArchitecture = custom\n[NRControl]\nMenuKey = F9\nLanguage = zh-CN\n[Layer2]\nEnabled = 1\n"
        ini.write_bytes(original)
        status, applied = self.c.call("/api/preset/apply", {"id": "steam:1001", "presetId": variant_id})
        self.assertEqual(status, 200, applied)
        self.assertEqual((folder / applied["backup"]).read_bytes(), original)
        updated = ini.read_bytes()
        self.assertIn(b"Model=CC_SMALL_FP8_OPTIMIZED", updated)
        self.assertNotIn(b"[CC_SMALL_FP8_OPTIMIZED]", updated)
        self.assertNotIn(b"[CC_SILVER_AARDWOLD_OPTIMIZED]", updated)
        self.assertIn(b"Placement=before", updated)
        self.assertIn(b"MenuKey = F9", updated)
        self.assertIn(b"Architecture = custom", updated)
        ini.unlink()
        (folder / applied["backup"]).unlink()

    def test_silver_palace_preset(self):
        status, info = self.c.call("/api/info")
        self.assertEqual(status, 200)
        category = next(c for c in info["presetCategories"] if c["id"] == "silver-palace")
        self.assertEqual((category["labelZh"], category["labelEn"]), ("白银之城", "Silver Palace"))
        preset_id = "al-feibi-silver-palace-hyperreal"
        pr = next(pr for pr in info["presets"] if pr["id"] == preset_id)
        self.assertEqual((pr["category"], pr["tierZh"]), ("silver-palace", None))
        self.assertEqual(pr["requiredModels"], ["CC_SMALL_FP8_OPTIMIZED.bin"])
        self.assertEqual((pr["modelTagZh"], pr["modelTagEn"]), ("Small", "Small"))

        status, raw = self.c.call("/api/preset/export?preset=" + preset_id, raw=True)
        self.assertEqual(status, 200)
        self.assertRegex(raw, rb"Model\s*=\s*CC_SMALL_FP8_OPTIMIZED\b")
        self.assertNotIn(b"[CC_SMALL_FP8_OPTIMIZED]", raw)
        self.assertNotIn(b"[CC_SILVER_AARDWOLD_OPTIMIZED]", raw)
        self.assertRegex(raw, rb"\[Layer1\]\s+Enabled\s*=\s*1\s+Processing\s*=\s*wilsjo2\s+Placement\s*=\s*before")
        self.assertRegex(raw, rb"\[Layer2\]\s+Enabled\s*=\s*1\s+Processing\s*=\s*RenoDX\s+Placement\s*=\s*before")
        self.assertRegex(raw, rb"WorkingScale\s*=\s*0\.75\b")
        base = b"[RenoDX]\nNRSpatialCompression=0\n[Layer2]\nNRSpatialCompression=0\n"
        merged = presets.apply_preset_bytes(base, presets.get_preset(preset_id))
        self.assertEqual(merged.count(b"NRSpatialCompression=0\n"), 1)
        self.assertRegex(merged, rb"\[Layer2\][^\[]*\nNRSpatialCompression=1\n")
        previous = presets.apply_preset_bytes(base, presets.get_preset("al-feibi-wuwa-cutscene"))
        self.assertEqual(previous.count(b"NRSpatialCompression=0\n"), 2)

    def test_silver_palace_preset_2(self):
        preset_id = "al-feibi-silver-palace-hyperreal-2"
        status, info = self.c.call("/api/info")
        self.assertEqual(status, 200)
        pr = next(pr for pr in info["presets"] if pr["id"] == preset_id)
        self.assertEqual((pr["category"], pr["author"], pr["tierZh"]), ("silver-palace", "Al菲比", None))
        self.assertEqual(pr["requiredModels"], ["CC_SMALL_FP8_OPTIMIZED.bin"])
        self.assertEqual((pr["modelTagZh"], pr["modelTagEn"]), ("Small", "Small"))

        status, raw = self.c.call("/api/preset/export?preset=" + preset_id, raw=True)
        self.assertEqual(status, 200)
        self.assertRegex(raw, rb"\[Layer1\][^\[]*\nLocalTone\s*=\s*0\.65\b")
        self.assertRegex(raw, rb"\[Layer2\][^\[]*\nNRLocalTone\s*=\s*0\.20\b")
        base = b"[RenoDX]\nNRSpatialCompression=1\n[Layer2]\nNRSpatialCompression=0\n"
        merged = presets.apply_preset_bytes(base, presets.get_preset(preset_id))
        self.assertRegex(merged, rb"\[RenoDX\][^\[]*\nNRSpatialCompression=1\n")
        self.assertRegex(merged, rb"\[Layer2\][^\[]*\nNRSpatialCompression=1\n")


class TestPresets(unittest.TestCase):
    def test_all_fifteen_presets_merge_and_metadata(self):
        original = [pr for pr in presets.PRESETS if not pr.get("tierZh") and pr["id"] not in {
            "al-feibi-wuwa-cutscene", "al-feibi-silver-palace-hyperreal",
            "al-feibi-silver-palace-hyperreal-2",
            "al-feibi-stellar-blade-realistic", "al-feibi-nte-realistic",
            "al-feibi-silver-palace-hyperreal-3", "al-feibi-silver-palace-natural",
            "al-feibi-silver-palace-realistic",
            "al-feibi-crimson-desert-natural", "al-feibi-wuwa-hyperreal-cg",
            "al-feibi-wuwa-hyperreal-texture",
        }]
        self.assertEqual(len(original), 15)
        valid_cats = {c["id"] for c in presets.CATEGORIES} - {"all"}
        base = (
            b"; header comment\r\n"
            b"[Network]\r\nModel = CC_SMALL_FP8\r\nHotkey = Ctrl+F11\r\n"
            b"[CC_SILVER_AARDWOLD_OPTIMIZED]\r\nLayers = 1\r\n"
            b"[CC_SMALL_FP8_OPTIMIZED]\r\nLayers = 0\r\n"
            b"[Preprocess]\r\nEnabled = 1\r\n"
            b"[RenoDX]\r\nEnabled = 0\r\nNRToggleKey = F7\r\n"
            b"[HudFix]\r\nMode = auto\r\n"
            b"[NRControl]\r\nMenuKey = F10\r\nLanguage = zh-CN\nLayers = 0\r\n"
            b"[Layer3]\r\nToggleKey = F12\r\nEnabled = 1\r\nProcessing = RenoDX\r\n"
        )
        for pr in original:
            self.assertEqual(pr["author"], "Al菲比")
            self.assertIn(pr["category"], valid_cats)
            if pr["category"] == "universal":
                self.assertEqual(pr["gameNoticeZh"], "")
                self.assertIn("人物阴影过黑", pr["tipsZh"])
            else:
                self.assertTrue(bool(pr["gameNoticeZh"]))
                self.assertTrue(bool(pr["gameNoticeEn"]))
            if pr["category"] == "wuwa":
                self.assertIn("-643K", pr["tipsZh"])
            elif pr["category"] == "wwm":
                self.assertIn("DLSS5专用风格", pr["tipsZh"])
            out = presets.apply_preset_bytes(base, pr).decode("utf-8")
            self.assertIn("\r\n", out)
            self.assertIn("; header comment", out)
            self.assertIn("NRToggleKey = F7", out)
            self.assertIn("MenuKey = F10", out)
            self.assertIn("Language = zh-CN", out)
            self.assertNotIn("NRToggleKey = Home", out)
            self.assertNotIn("NRToggleKey=Home", out)
            expected_net = pr["requiredModels"][0][:-4]
            self.assertIn("Model=" + expected_net, out)
            self.assertIn("Network=" + expected_net, out)
            self.assertIn("[CC_SMALL_FP8_OPTIMIZED]\r\n;Layers = 0", out)
            self.assertIn("[CC_SILVER_AARDWOLD_OPTIMIZED]\r\n;Layers = 1", out)
            self.assertIn("; [Layer3] retired; local settings kept (inactive)", out)
            self.assertIn("; ToggleKey = F12", out)

    def test_detect_category(self):
        self.assertEqual(presets.detect_category({"id": "steam:3513350"}), "wuwa")
        self.assertEqual(presets.detect_category({"appid": "4508340"}), "nte")
        self.assertEqual(presets.detect_category({"appid": "1091500"}), "cp2077")
        self.assertEqual(presets.detect_category({"appid": "2483190"}), "fh6")
        self.assertEqual(presets.detect_category({"appid": "3564740"}), "wwm")
        self.assertEqual(presets.detect_category({"exe": "/games/HT-Win64-Shipping.exe"}), "nte")
        self.assertEqual(presets.detect_category({"exe": "C:\\NetEase\\yysls.exe"}), "wwm")
        self.assertEqual(presets.detect_category({"exe": "/steam/Engine/Binaries/Win64r/wwm.exe"}), "wwm")
        self.assertEqual(presets.detect_category({"exe": "/games/ForzaHorizon6.exe"}), "fh6")
        self.assertEqual(presets.detect_category({"exe": "/games/Cyberpunk2077.exe"}), "cp2077")
        self.assertEqual(presets.detect_category({"id": "steam:1685960"}), "fallendoll")
        self.assertEqual(presets.detect_category({"appid": "292030"}), "witcher3")
        self.assertEqual(presets.detect_category({"appid": "4115450"}), "pbz")
        self.assertEqual(presets.detect_category({"name": "白银之城"}), "silver-palace")
        self.assertEqual(presets.detect_category({"exe": "/games/SilverPalace/Game.exe"}), "silver-palace")
        self.assertEqual(presets.detect_category({"exe": "/games/SilverPalaceClient-Win64-Shipping.exe"}), "silver-palace")
        self.assertEqual(presets.detect_category({"exe": "/games/FallenDoll/Binaries/Win64/FallenDoll-Win64-Shipping.exe"}), "fallendoll")
        self.assertEqual(presets.detect_category({"exe": "/games/The Witcher 3/bin/x64_dx12/witcher3.exe"}), "witcher3")
        self.assertEqual(presets.detect_category({"exe": "/games/PBZ/PBZ.exe"}), "pbz")
        self.assertEqual(presets.detect_category({"exe": "/games/影之刃零/Game.exe", "name": "影之刃零"}), "pbz")
        self.assertEqual(presets.detect_category({"exe": "/games/OtherUE/Client-Win64-Shipping.exe", "name": "Other UE"}), "")
        self.assertEqual(presets.detect_category({"exe": "/games/鸣潮/Client-Win64-Shipping.exe", "name": "鸣潮"}), "wuwa")


class TestUpdates(unittest.TestCase):
    def test_cancel_interrupts_http_proxy_connect(self):
        self._assert_cancel_interrupts_http_proxy_connect(system=False)

    def test_cancel_interrupts_authenticated_system_proxy_connect(self):
        self._assert_cancel_interrupts_http_proxy_connect(system=True)

    def test_cancel_interrupts_system_proxy_tls_handshake(self):
        self._assert_cancel_interrupts_http_proxy_connect(system=True, tls=True)

    def _assert_cancel_interrupts_http_proxy_connect(self, system, tls=False):
        transfer = updates.UpdateTransfer()
        with socket.socket() as proxy:
            proxy.bind(("127.0.0.1", 0))
            proxy.listen()
            proxy.settimeout(3)
            observed = []

            def wait_for_connect():
                with proxy.accept()[0] as conn:
                    conn.settimeout(3)
                    request = bytearray()
                    while b"\r\n\r\n" not in request:
                        chunk = conn.recv(4096)
                        if not chunk:
                            return
                        request.extend(chunk)
                    if tls:
                        conn.sendall(b"HTTP/1.1 200 Connection established\r\n\r\n")
                        if not conn.recv(4096).startswith(b"\x16"):
                            return
                    transfer.cancel()
                    try:
                        while conn.recv(4096):
                            pass
                    except TimeoutError:
                        return
                    observed.append(bytes(request))

            worker = threading.Thread(target=wait_for_connect)
            worker.start()
            try:
                port = proxy.getsockname()[1]
                config = {"mode": "system"} if system else {"mode": "http", "host": "127.0.0.1", "port": port}
                with patch.object(urllib.request, "getproxies", return_value={
                    "https": f"http://user:pass@127.0.0.1:{port}",
                }), patch.object(urllib.request, "proxy_bypass", return_value=False), self.assertRaises(updates.DownloadCancelled):
                    updates._http_get_bytes(
                        "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v1/test.zip",
                        updates.MAX_DLSSNR_ARCHIVE_BYTES, timeout=None, transfer=transfer,
                        proxy=config,
                    )
            finally:
                worker.join(3)
            self.assertEqual(len(observed), 1)
            if system:
                self.assertIn(b"proxy-authorization: basic dxnlcjpwyxnz\r\n", observed[0].lower())

    def test_apply_is_not_cancellable_while_building_the_final_status(self):
        for target in ("presetsOverlay", "all"):
            with self.subTest(target=target), tempfile.TemporaryDirectory() as td:
                transfer = updates.UpdateTransfer()
                mgr = updates.UpdateManager(Path(td), None)
                mgr._state.update(manifest={"presetsOverlay": {}}, checkedAt=1)
                observed = []

                def apply_one(key, *args, transfer, bulk):
                    observed.append((key, transfer.cancellable))
                    transfer.begin_commit()
                    return True

                def status(**kwargs):
                    if observed:
                        self.assertFalse(transfer.cancel())
                    return {"state": "ok", "items": {"presetsOverlay": {"updateAvailable": True}}}

                with patch.object(mgr, "status", side_effect=status), \
                     patch.object(mgr, "check", return_value={"state": "ok"}), \
                     patch.object(updates, "_network_disabled", return_value=False), \
                     patch.object(mgr, "_apply_one", side_effect=apply_one):
                    result = mgr.apply(target, transfer=transfer)
                self.assertFalse(result.get("cancelled"))
                self.assertEqual(result["updated"], [key for key, _ in observed])
                self.assertEqual(len(observed), 1 if target != "all" else 7)
                self.assertTrue(all(cancellable for _, cancellable in observed))

    def test_opensr_accepts_launcher_repository_release_asset(self):
        with tempfile.TemporaryDirectory() as td:
            mgr = updates.UpdateManager(Path(td), None)
            for asset in (
                f"https://github.com/{updates.REPO_OWNER}/{updates.REPO_NAME}/releases/download/v1/OpenSR.zip",
                f"https://github.com/{updates.REPO_OWNER}/OpenSR-ACO/releases/download/v0.1.6-preview/OpenSR-v0.1.6-preview-OptiScaler.zip",
                f"https://github.com/{updates.REPO_OWNER}/OpenSR/releases/download/v0.1.2plus2/OpenSR-v0.1.2plus2-OptiScaler.zip",
            ):
                doc = {"schema": 1, "opensr": {"url": asset, "version": "1.0.0", "sha256": "a" * 64}}
                self.assertEqual(mgr._validate_manifest(doc)["opensr"]["url"], asset)

    def test_bulk_apply_skips_plugins_omitted_by_community_manifest(self):
        with tempfile.TemporaryDirectory() as td:
            mgr = updates.UpdateManager(Path(td), None)
            url = "https://example.org/manifest.json"
            mgr.set_sources(url)
            with patch.object(updates, "_network_disabled", return_value=False), \
                 patch.object(updates, "_http_get_bytes", return_value=(200, b'{"schema":1}', {})) as fetch:
                result = mgr.apply("all")
                self.assertEqual(fetch.call_args.args[0], url)
                self.assertEqual(result["status"]["state"], "ok")
                for key in ("openrr", "opensr", "cameraFilters"):
                    self.assertIn(key, result["skipped"])
                    self.assertNotIn(key, result["errors"])
                with self.assertRaisesRegex(ValueError, "No manifest entry for opensr"):
                    mgr.apply("opensr")

    def test_bulk_apply_reports_invalid_plugin_from_community_manifest(self):
        with tempfile.TemporaryDirectory() as td:
            mgr = updates.UpdateManager(Path(td), None)
            mgr.set_sources("https://example.org/manifest.json")
            doc = {
                "schema": 1,
                "opensr": {"version": "0.1.2plus2", "url": "https://example.org/OpenSR.zip", "sha256": "malformed"},
            }
            with patch.object(updates, "_network_disabled", return_value=False), \
                 patch.object(updates, "_http_get_bytes", return_value=(200, json.dumps(doc).encode(), {})):
                result = mgr.apply("all")
                self.assertEqual(result["status"]["state"], "ok")
                self.assertNotIn("opensr", result["skipped"])
                self.assertEqual(result["errors"]["opensr"], "Invalid manifest entry for opensr.")

    def test_bulk_apply_skips_omitted_plugins_from_same_version_cached_manifest(self):
        with tempfile.TemporaryDirectory() as td:
            pkg = Package(None)
            mgr = updates.UpdateManager(Path(td), pkg)
            mgr.set_sources("https://example.org/manifest.json")
            mgr._state.update(
                manifest={"schema": 1, "launcher": {}},
                manifestEtag='"old"',
                manifestLauncherVersion=pkg.version,
            )
            with patch.object(updates, "_network_disabled", return_value=False), \
                 patch.object(updates, "_http_get_bytes", return_value=(304, None, {})) as fetch:
                result = mgr.apply("all")
                self.assertEqual(fetch.call_args.kwargs["etag"], '"old"')
                self.assertEqual(result["status"]["state"], "ok")
                for key in ("openrr", "opensr", "cameraFilters"):
                    self.assertIn(key, result["skipped"])
                    self.assertNotIn(key, result["errors"])

    def test_cancel_interrupts_blocked_download_without_mirror_fallback(self):
        transfer = updates.UpdateTransfer()
        reading = threading.Event()

        with tempfile.TemporaryDirectory() as td:
            reader, writer = socket.socketpair()
            with reader, writer:
                reader.settimeout(3)

                def open_response(*args, watchdog, **kwargs):
                    watchdog.transfer.bind(reader)
                    watchdog.set_length(1024)
                    watchdog.record(128)
                    reading.set()
                    return 200, {}, reader.recv(1024)

                def cancel():
                    if reading.wait(2):
                        transfer.cancel()

                worker = threading.Thread(target=cancel)
                worker.start()
                try:
                    mgr = updates.UpdateManager(Path(td), None)
                    with patch.object(updates, "_open_https_once", side_effect=open_response) as request:
                        with self.assertRaises(updates.DownloadCancelled):
                            mgr._download_with_fallback(
                                "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v1/test.zip",
                                updates.MAX_DLSSNR_ARCHIVE_BYTES, None, "https://mirror.example", {"mode": "direct"},
                                transfer=transfer,
                            )
                        request.assert_called_once()
                    self.assertEqual(transfer.progress, (128, 1024))
                finally:
                    worker.join()

    def test_semver_natural_prerelease_order(self):
        ordered = ["2.1.0", "2.1.1-dev", "2.1.1-alpha4", "2.1.1-alpha10", "2.1.1-beta1", "2.1.1-rc1", "2.1.1", "2.1.2-alpha1"]
        for i in range(len(ordered) - 1):
            self.assertEqual(updates.compare_versions(ordered[i], ordered[i + 1]), -1, (ordered[i], ordered[i + 1]))
            self.assertEqual(updates.compare_versions(ordered[i + 1], ordered[i]), 1, (ordered[i + 1], ordered[i]))
        self.assertEqual(updates.compare_versions("v2.1.1-alpha4+build9", "2.1.1-alpha4"), 0)
        self.assertIsNone(updates.compare_versions("dev", "2.1.1"))
        self.assertTrue(updates.is_prerelease("2.1.1-alpha4"))
        self.assertFalse(updates.is_prerelease("2.1.1"))

    def test_promoted_prerelease_stays_self_updatable(self):
        # A pre-release later marked as a full release: /releases/latest returns its tag,
        # while the manifest still lists it (with the update archive) under launcher.prerelease.
        entry = {
            "version": "2.3.1-alpha6",
            "tag": "v2.3.1-alpha6",
            "summaryZh": "",
            "summaryEn": "",
            "linuxUpdateUrl": "https://github.com/TheAutomatic/dlss-5-amd-project/releases/download/v2.3.1-alpha6/OptiScalerNR-Launcher-Update-Linux.tar.gz",
            "linuxUpdateSha256": "a" * 64,
        }
        manifest = {"launcher": {"stable": {"version": "2.1.0", "tag": "v2.1.0"}, "prerelease": entry}}
        with tempfile.TemporaryDirectory() as tmp:
            (Path(tmp) / "launcher").mkdir()
            pkg = types.SimpleNamespace(version="2.3.1-alpha4", ok=True, root=Path(tmp))
            mgr = updates.UpdateManager(Path(tmp), pkg)
            for include_prerelease in (True, False):
                got = mgr._resolve_launcher_candidate(manifest, "v2.3.1-alpha6", include_prerelease)
                self.assertEqual(got["latest"], "2.3.1-alpha6")
                self.assertTrue(got["available"])
                self.assertTrue(got["canSelfUpdate"], "includePrerelease=%s" % include_prerelease)
            # A full release the manifest does not list yet still falls back to the download page.
            got = mgr._resolve_launcher_candidate(manifest, "v2.4.0", True)
            self.assertEqual(got["latest"], "2.4.0")
            self.assertFalse(got["canSelfUpdate"])

    def test_metadata_never_falls_back_to_mirror(self):
        with tempfile.TemporaryDirectory() as tmp:
            state_path = Path(tmp) / "updates-state.json"
            state_path.write_text(json.dumps({"manifest": {"schema": 1}, "manifestEtag": "old"}))
            mgr = updates.UpdateManager(Path(tmp), None)
            self.assertEqual(mgr._state, {})
            with patch.object(updates, "_http_get_bytes", side_effect=OSError("offline")) as get, \
                 patch.object(updates, "_head_releases_latest_tag", return_value="v9.0.0") as head, \
                 patch.object(updates, "_network_disabled", return_value=False):
                mgr.check(force=True, mirror="https://mirror.example.org/")
                self.assertNotEqual(mgr._state["lastStatus"], "ok")
                self.assertEqual(mgr._state["fallbackStableTag"], "v9.0.0")
                self.assertFalse(mgr._state.get("checkedAt"))
            self.assertEqual(get.call_count, 1)
            self.assertFalse(get.call_args.kwargs.get("mirror"))
            self.assertTrue(get.call_args.kwargs["same_host_only"])
            self.assertFalse(head.call_args.kwargs.get("mirror"))

    def test_same_host_only_download_stops_before_cross_host_request(self):
        first = "https://github.com/repo/file.zip"
        for location, allowed in (("/repo/moved.zip", True), ("https://release-assets.githubusercontent.com/file.zip", False)):
            with self.subTest(location=location), patch.object(updates, "_open_https_once", side_effect=[
                (302, {"Location": location}, b""), (200, {}, b"verified separately"),
            ]) as request:
                if allowed:
                    self.assertEqual(updates._http_get_bytes(first, 1024, same_host_only=True)[1], b"verified separately")
                    self.assertEqual(request.call_count, 2)
                else:
                    with self.assertRaisesRegex(ValueError, "cross-host"):
                        updates._http_get_bytes(first, 1024, same_host_only=True)
                    self.assertEqual(request.call_count, 1)

    def test_system_proxy_respects_bypass_and_handles_invalid_urls(self):
        for raw, bypass, expected in (
            ("socks5h://proxy.example:1080", False, "socks5"),
            ("socks5h://proxy.example:1080", True, "direct"),
            ("socks5h://proxy.example:bad", False, "direct"),
        ):
            with self.subTest(raw=raw, bypass=bypass), \
                 patch.object(urllib.request, "getproxies", return_value={"https": raw}), \
                 patch.object(urllib.request, "proxy_bypass", return_value=bypass):
                self.assertEqual(updates._resolve_system_proxy("github.com")["mode"], expected)
        with patch.object(urllib.request, "getproxies", return_value={"https": "https://user@proxy.example"}), \
             patch.object(urllib.request, "proxy_bypass", return_value=False):
            with self.assertRaisesRegex(ValueError, "Authenticated"):
                updates._resolve_system_proxy("github.com")

    def test_chunked_tunnel_body_and_clean_tls_close(self):
        payload = b"x" * 200_000
        response = b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n"
        response += b"%x\r\n" % len(payload) + payload + b"\r\n1\r\ny\r\n0\r\n\r\n"
        stream = io.BytesIO(response)
        stream.recv = stream.read
        self.assertEqual(updates._read_http_response(stream, "GET", len(payload) + 1)[2], payload + b"y")
        stream.seek(0)
        with self.assertRaisesRegex(ValueError, "maximum"):
            updates._read_http_response(stream, "GET", len(payload))
        tls = object.__new__(updates._MemoryBioTlsStream)
        tls._ssl_obj = Mock()
        tls._ssl_obj.read.side_effect = ssl.SSLZeroReturnError
        self.assertEqual(tls.recv(10), b"")

    def test_chunked_proxy_json_checks_remaining_time_during_framing(self):
        stream = Mock()
        stream.recv.side_effect = [
            b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n1",
            b"\r",
        ]
        with patch.object(updates.time, "monotonic", side_effect=[0, 0, 1, 2, 3]):
            watchdog = updates._DownloadWatchdog(3)
            with self.assertRaisesRegex(TimeoutError, "timed out"):
                updates._read_http_response(stream, "GET", updates.MAX_JSON_BYTES, watchdog)
        self.assertEqual([c.args[0] for c in stream.settimeout.call_args_list], [3, 1])
        self.assertEqual(watchdog.transfer.progress, (0, 0))

    def test_invalid_manifest_url_keeps_valid_component_sources(self):
        with tempfile.TemporaryDirectory() as td:
            home = Path(td)
            state = State(home / "state.json")
            state.update(lambda d: d["settings"].update({
                "updateManifestUrl": "http://invalid.example/manifest.json",
                "componentSources": {"dlssnr": "gitlab"},
            }))
            with patch("sys.stderr", new_callable=io.StringIO) as stderr:
                app = App(Package(None), state, home=home)
            status = app.updates.status()
            self.assertEqual(status["configuredManifestUrl"], "")
            self.assertEqual(status["items"]["dlssnr"]["configuredSource"], "gitlab")
            self.assertIn("Ignoring invalid update manifest URL", stderr.getvalue())
            app.updates.pkg = None
            self.assertFalse(app.updates._min_version_ok("2.0.0"))

    def test_close_delimited_tunnel_body(self):
        payload = b"x" * 20_000
        for maximum in (len(payload), len(payload) - 1, 1):
            with self.subTest(maximum=maximum):
                stream = io.BytesIO(b"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + payload)
                stream.recv = stream.read
                if maximum == len(payload):
                    self.assertEqual(updates._read_http_response(stream, "GET", maximum)[2], payload)
                else:
                    with self.assertRaisesRegex(ValueError, "maximum"):
                        updates._read_http_response(stream, "GET", maximum)

    def test_mirror_sanitizer_blocks_ssrf_and_http(self):
        self.assertEqual(updates.sanitize_mirror(""), "")
        self.assertEqual(updates.sanitize_mirror("https://gh-proxy.com"), "https://gh-proxy.com/")
        self.assertEqual(updates.sanitize_mirror("https://mirror.example.org/gh/"), "https://mirror.example.org/gh/")
        for bad in (
            "http://gh-proxy.com/",
            "https://localhost/",
            "https://127.0.0.1/",
            "https://10.0.0.1/",
            "https://169.254.169.254/",
            "https://192.168.1.5/",
            "https://100.64.0.1/",
            "https://[::1]/",
            "https://[::ffff:127.0.0.1]/",
            "https://user:pass@gh-proxy.com/",
            "https://gh-proxy.com/?q=1",
            "https://gh-proxy.com/#frag",
            "https://gh-proxy.com/../evil/",
            "file:///etc/passwd",
        ):
            with self.assertRaises(ValueError, msg=f"should reject {bad}"):
                updates.sanitize_mirror(bad)

    def test_asi_pe64_dll_validation(self):
        buf = bytearray(8192)
        buf[0:2] = b"MZ"
        struct.pack_into("<I", buf, 0x3C, 0x80)
        buf[0x80:0x84] = b"PE\x00\x00"
        struct.pack_into("<HHIIIHH", buf, 0x84, 0x8664, 1, 0, 0, 0, 0xF0, 0x2002)  # AMD64 + IMAGE_FILE_DLL
        struct.pack_into("<H", buf, 0x98, 0x020B)  # PE32+
        self.assertTrue(updates.is_valid_asi_pe64(bytes(buf)))
        # Clear IMAGE_FILE_DLL -> must reject EXE
        struct.pack_into("<H", buf, 0x96, 0x0002)
        self.assertFalse(updates.is_valid_asi_pe64(bytes(buf)))
        # Too small
        self.assertFalse(updates.is_valid_asi_pe64(bytes(buf[:512])))

    def test_presets_overlay_validation_and_merge(self):
        good = {
            "schema": 1,
            "revision": presets.BASE_REVISION + 1,
            "categories": [{"id": "demo-game", "labelZh": "测试游戏", "labelEn": "Demo Game"}],
            "appIds": {"999999": "demo-game"},
            "exes": {"demogame.exe": "demo-game"},
            "tokens": [["demo game", "demo-game"]],
            "presets": [{
                "id": "al-feibi-demo-test",
                "category": "demo-game",
                "author": "Al菲比",
                "badgeZh": "日常", "badgeEn": "Daily",
                "modelTagZh": "新模型 SMALL", "modelTagEn": "New SMALL",
                "titleZh": "测试 · 双层", "titleEn": "Demo · Dual-Layer",
                "subtitleZh": "sub", "subtitleEn": "sub",
                "summaryZh": "sum", "summaryEn": "sum",
                "gameNoticeZh": "", "gameNoticeEn": "",
                "tipsZh": "tip", "tipsEn": "tip",
                "requiredModels": ["CC_SMALL_FP8_OPTIMIZED.bin"],
                "iniSource": "[Network]\nModel=CC_SMALL_FP8_OPTIMIZED\n[CC_SMALL_FP8_OPTIMIZED]\nLayers=3\n[NRControl]\nLayers=true\n[Layer1]\nEnabled=true\nProcessing=wilsjo2\nPlacement=present\nNetwork=CC_SMALL_FP8_OPTIMIZED\n",
            }],
        }
        self.assertIsNotNone(presets.validate_overlay(good))
        with tempfile.TemporaryDirectory() as td:
            ov_file = Path(td) / "presets-overlay.json"
            ov_file.write_text(json.dumps(good), encoding="utf-8")
            self.assertEqual(len(presets.public_list(ov_file)), len(presets.PRESETS) + 1)
            self.assertEqual(presets.detect_category({"appid": "999999"}, overlay_path=ov_file), "demo-game")
            self.assertIsNotNone(presets.get_preset("al-feibi-demo-test", overlay_path=ov_file))
        # Reject stale revision (including pre-cleanup 2026122301 caches carrying old Layers=3)
        stale = dict(good, revision=presets.BASE_REVISION - 1)
        self.assertIsNone(presets.validate_overlay(stale))
        stale_legacy = copy.deepcopy(good)
        stale_legacy["revision"] = 2026122301
        stale_legacy["presets"][0]["iniSource"] = "[Network]\nModel=CC_SMALL_FP8_OPTIMIZED\n[CC_SMALL_FP8_OPTIMIZED]\nLayers=3\n[NRControl]\nLayers=1\n[Layer1]\nEnabled=1\nProcessing=wilsjo2\nPlacement=present\nNetwork=CC_SMALL_FP8_OPTIMIZED\n"
        self.assertIsNone(presets.validate_overlay(stale_legacy))
        with tempfile.TemporaryDirectory() as td_stale:
            stale_file = Path(td_stale) / "presets-overlay.json"
            stale_file.write_text(json.dumps(stale_legacy), encoding="utf-8")
            self.assertIsNone(presets.get_preset("al-feibi-demo-test", overlay_path=stale_file))
        # Reject path traversal in requiredModels
        bad_model = copy.deepcopy(good)
        bad_model["presets"][0]["requiredModels"] = ["../evil.bin"]
        self.assertIsNone(presets.validate_overlay(bad_model))
        # Reject unknown INI section
        bad_ini = copy.deepcopy(good)
        bad_ini["presets"][0]["iniSource"] = "[EvilSection]\nFoo=Bar\n"
        self.assertIsNone(presets.validate_overlay(bad_ini))
        # Reject disallowed CameraFilters keys or sections
        bad_cf = copy.deepcopy(good)
        bad_cf["presets"][0]["cameraFiltersIni"] = "[CameraFilters]\nEnable=1\nCjkFontPath=C:\\evil.ttf\n"
        self.assertIsNone(presets.validate_overlay(bad_cf))
        bad_cf_sec = copy.deepcopy(good)
        bad_cf_sec["presets"][0]["cameraFiltersIni"] = "[Games]\nfoo=bar\n"
        self.assertIsNone(presets.validate_overlay(bad_cf_sec))

    def test_new_phoebe_presets_and_camera_filters_merge(self):
        here = Path(__file__).resolve()
        ov_candidate = here.parents[3] / "assets" / "updates" / "presets-overlay.json" if len(here.parents) > 3 else None
        ov_path = ov_candidate if (ov_candidate is not None and ov_candidate.is_file()) else None
        if ov_path is not None:
            ov_doc = json.loads(ov_path.read_text(encoding="utf-8"))
            self.assertEqual(ov_doc["revision"], 2026122901)
            self.assertEqual(len(ov_doc["presets"]), 29)
            self.assertIsNotNone(presets.validate_overlay(ov_doc))
            cf_presets = [p for p in ov_doc["presets"][-8:] if p.get("cameraFiltersIni")]
            self.assertEqual(len(cf_presets), 7)
        self.assertFalse(presets.get_preset("al-feibi-crimson-desert-natural", ov_path).get("cameraFiltersIni"))
        self.assertTrue(presets.get_preset("al-feibi-stellar-blade-realistic", ov_path).get("cameraFiltersIni"))
        self.assertEqual(presets.detect_category({"exe": r"D:\Games\SB\SB-Win64-Shipping.exe"}), "stellar-blade")
        self.assertEqual(presets.detect_category({"exe": r"D:\Games\CrimsonDesert\CrimsonDesert.exe"}), "crimson-desert")
        with tempfile.TemporaryDirectory() as td:
            game = Path(td)
            (game / "dlssnr-amd.ini").write_text("[Network]\r\nModel=CC_SMALL_FP8\r\nHotkey=Ctrl+F11\r\n", encoding="utf-8")
            existing_cf = (
                "[CameraFilters]\r\n"
                "Enable=0\r\n"
                "Language=1\r\n"
                "CjkFontPath=C:\\字体\\custom.ttf\r\n"
                "AutoApplyPreset=1\r\n"
                "SharpenAmount=1\r\n"
                "\r\n"
                "[Games]\r\n"
                "MyGame=KeepMe\r\n"
            ).encode("utf-16")
            (game / "CameraFilters.ini").write_bytes(existing_cf)
            res = presets.apply_preset_to_game(game, "al-feibi-stellar-blade-realistic", ov_path)
            self.assertTrue(res["cameraFiltersApplied"])
            self.assertTrue(res["cameraFiltersMissingPlugin"])
            self.assertEqual(len(list(game.glob("CameraFilters.ini.bak-*"))), 1)
            raw_cf = (game / "CameraFilters.ini").read_bytes()
            self.assertTrue(raw_cf.startswith(b"\xff\xfe"))
            text_cf = raw_cf.decode("utf-16")
            self.assertIn("Enable=1\r\n", text_cf)
            self.assertIn("SharpenAmount=5\r\n", text_cf)
            self.assertIn("Language=1\r\n", text_cf)
            self.assertIn("CjkFontPath=C:\\字体\\custom.ttf\r\n", text_cf)
            self.assertIn("AutoApplyPreset=1\r\n", text_cf)
            self.assertIn("[Games]\r\nMyGame=KeepMe", text_cf)
            nr_text = (game / "dlssnr-amd.ini").read_text(encoding="utf-8")
            self.assertIn("Style Grade Acceleration=1", nr_text)
            self.assertIn("NRSpatialCenterX=", nr_text)
            self.assertIn("Hotkey=Ctrl+F11", nr_text)
            # P2-06: repeated apply must be byte-for-byte idempotent (no growing blank CRLF)
            cf_after_1 = (game / "CameraFilters.ini").read_bytes()
            presets.apply_preset_to_game(game, "al-feibi-stellar-blade-realistic", ov_path)
            cf_after_2 = (game / "CameraFilters.ini").read_bytes()
            self.assertEqual(len(cf_after_1), len(cf_after_2))
            self.assertEqual(cf_after_1, cf_after_2)
            # P2-05: diagnostic keys stripped from shipped CF presets
            cf_lower = cf_after_1.decode("utf-16").lower()
            for diag_key in ("shaderdump=", "shaderhotreload=", "perflog=", "gputiming=", "hdrhistogram=", "debugview=", "huddebug="):
                self.assertNotIn(diag_key, cf_lower)
            # P2-10: accurate summary/requiredModels derived from iniSource (incl. active Layer1)
            nte = presets.get_preset("al-feibi-nte-realistic")
            self.assertEqual(nte["summaryZh"], "CC_SMALL_FP8")
            self.assertEqual(list(nte["requiredModels"]), ["CC_SMALL_FP8.bin"])
            cd = presets.get_preset("al-feibi-crimson-desert-natural")
            self.assertEqual(cd["summaryZh"], "CC_SMALL_FP8_OPTIMIZED")
            self.assertIn("CC_SMALL_FP8_OPTIMIZED.bin", cd["requiredModels"])
            # P2-11: legacy OptimizedLayers migrated cleanly in presets.py
            legacy_preset = dict(nte, iniSource="[Network]\nModel = CC_SMALL_FP8\nOptimizedLayers = 3\n[NRControl]\nLayers = 1\n[Layer1]\nEnabled = 1\nProcessing = RenoDX\n")
            nte_res = presets.apply_preset_bytes(b"[Network]\nModel=CC_SMALL_FP8\n[CC_SILVER_AARDWOLD_OPTIMIZED]\nLayers=1\n", legacy_preset)
            self.assertIn(b"[CC_SILVER_AARDWOLD_OPTIMIZED]\nLayers=3", nte_res)
            self.assertNotIn(b"OptimizedLayers=3", nte_res)
            # P2-06: strict decode rejects corrupt/GBK CameraFilters.ini without clobbering
            bad_gbk = "[CameraFilters]\r\nCjkFontPath=C:\\中文\\font.ttf\r\n".encode("gbk")
            (game / "CameraFilters.ini").write_bytes(bad_gbk)
            nr_before_fail = (game / "dlssnr-amd.ini").read_bytes()
            with self.assertRaises(ValueError):
                presets.apply_preset_to_game(game, "al-feibi-stellar-blade-realistic", ov_path)
            # P1-03: NR must stay untouched when CF preflight fails
            self.assertEqual((game / "dlssnr-amd.ini").read_bytes(), nr_before_fail)
            self.assertEqual((game / "CameraFilters.ini").read_bytes(), bad_gbk)
            # P1-03: symlink CameraFilters.ini fails preflight without modifying NR
            (game / "CameraFilters.ini").unlink()
            (game / "CameraFilters.ini").symlink_to(game / "missing-target.ini")
            with self.assertRaises(ValueError):
                presets.apply_preset_to_game(game, "al-feibi-stellar-blade-realistic", ov_path)
            self.assertEqual((game / "dlssnr-amd.ini").read_bytes(), nr_before_fail)

    def test_entry_script_recovers_interrupted_launcher_rename(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            entry = root / "OptiScalerNR-Launcher.sh"
            shutil.copyfile(HERE.parent / entry.name, entry)
            old = root / ".launcher-backup-deadbeef" / "launcher"
            old.mkdir(parents=True)
            (old / "__main__.py").write_text("print('restored launcher')\n")
            result = subprocess.run(["bash", str(entry), "--version"], check=True, capture_output=True, text=True)
            self.assertEqual(result.stdout.strip(), "restored launcher")
            self.assertTrue((root / "launcher" / "__main__.py").is_file())
            self.assertFalse(old.exists())

    def test_failed_launcher_restart_restores_package_before_relaunch(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            backup = root / ".launcher-backup-deadbeef"
            write(backup / "launcher" / "__main__.py", "print('previous launcher')\n")
            write(backup / "VERSION", "2.1.0\n")
            write(root / "launcher" / "__main__.py", "raise SystemExit(1)\n")
            write(root / "VERSION", "2.2.0\n")
            cmd = [sys.executable, "-m", "launcher"]
            self.assertIsNone(launcher_app._run_updated_launcher(cmd, root, backup.name, os.environ))
            self.assertFalse(backup.exists())
            self.assertEqual((root / "VERSION").read_text(), "2.1.0\n")
            self.assertEqual(subprocess.check_output(cmd, cwd=root, text=True).strip(), "previous launcher")

    def test_confirmed_launcher_restart_discards_backup_and_waits_for_child(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            backup = root / ".launcher-backup-deadbeef"
            write(backup / "launcher" / "__main__.py", "# previous launcher\n")
            write(root / "launcher" / "__main__.py",
                  "import os\nos.write(int(os.environ['OPTISCALER_NR_READY_FD']), b'1')\nraise SystemExit(7)\n")
            cmd = [sys.executable, "-m", "launcher"]
            self.assertEqual(launcher_app._run_updated_launcher(cmd, root, backup.name, os.environ), 7)
            self.assertFalse(backup.exists())
            self.assertTrue((root / "launcher" / "__main__.py").is_file())

    def test_confirmed_launcher_restart_forwards_sigterm_to_child(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            backup = root / ".launcher-backup-deadbeef"
            write(backup / "launcher" / "__main__.py", "# previous launcher\n")
            write(root / "launcher" / "__main__.py",
                  "import os, signal, sys, time\n"
                  "signal.signal(signal.SIGTERM, lambda *_: sys.exit(42))\n"
                  "os.write(int(os.environ['OPTISCALER_NR_READY_FD']), b'1')\n"
                  "print('READY', flush=True)\n"
                  "time.sleep(10)\n")
            parent_code = (
                "import os, signal, sys; from pathlib import Path; "
                f"sys.path.insert(0, {str(HERE.parent)!r}); "
                "from launcher import app; "
                "signal.signal(signal.SIGTERM, lambda *_: None); "
                f"root = Path({str(root)!r}); "
                "rc = app._run_updated_launcher([sys.executable, '-m', 'launcher'], root, "
                f"{backup.name!r}, os.environ); "
                "sys.exit(0 if rc is None else rc)"
            )
            parent = subprocess.Popen([sys.executable, "-c", parent_code], stdout=subprocess.PIPE, text=True)
            try:
                self.assertEqual(parent.stdout.readline().strip(), "READY")
                deadline = time.monotonic() + 5.0
                while backup.exists() and time.monotonic() < deadline:
                    time.sleep(0.01)
                self.assertFalse(backup.exists())
                parent.terminate()
                self.assertEqual(parent.wait(timeout=5), 42)
            finally:
                if parent.poll() is None:
                    parent.kill()
                    parent.wait()
                if parent.stdout:
                    parent.stdout.close()

    def test_jobs_and_updates_are_mutually_exclusive(self):
        with tempfile.TemporaryDirectory() as td:
            home = Path(td)
            fixture = ServerFixture(None, home, home / "state.json")
            release = threading.Event()
            try:
                with fixture.app.operation():
                    status, result = fixture.client.call("/api/install", {})
                    self.assertEqual((status, result["error"]), (409, "busy"))
                with fixture.app.update_operation("test-transfer") as transfer:
                    transfer.progress = (128, 1024)
                    _, progress = fixture.client.call("/api/updates/progress?id=test-transfer")
                    self.assertEqual(progress, {"active": True, "received": 128, "total": 1024, "cancellable": True})
                    _, result = fixture.client.call("/api/updates/cancel", {"transferId": "other-transfer"})
                    self.assertFalse(result["ok"])
                    transfer.begin_commit()
                    _, progress = fixture.client.call("/api/updates/progress?id=test-transfer")
                    self.assertFalse(progress["cancellable"])
                    _, result = fixture.client.call("/api/updates/cancel", {"transferId": "test-transfer"})
                    self.assertFalse(result["ok"])
                    transfer.check()
                    transfer.begin_next_target()
                    _, result = fixture.client.call("/api/updates/cancel", {"transferId": "test-transfer"})
                    self.assertTrue(result["ok"])
                    with self.assertRaises(updates.DownloadCancelled):
                        transfer.check()
                _, progress = fixture.client.call("/api/updates/progress?id=test-transfer")
                self.assertFalse(progress["active"])
                fixture.app.jobs.start("install", None, {}, runner=lambda _: (release.wait(5), 0)[1])
                status, result = fixture.client.call("/api/updates/reset", {"target": "dlssnr"})
                self.assertEqual((status, result["error"]), (409, "busy"))
            finally:
                release.set()
                fixture.close()

    def test_quit_interrupts_active_update_before_waiting_for_operation_lock(self):
        with tempfile.TemporaryDirectory() as td:
            home = Path(td)
            fixture = ServerFixture(None, home, home / "state.json")
            ready = threading.Event()
            interrupted = threading.Event()
            reader, writer = socket.socketpair()
            with reader, writer:
                reader.settimeout(3)

                def run_update():
                    with fixture.app.update_operation("test-transfer") as transfer:
                        transfer.bind(reader)
                        ready.set()
                        try:
                            reader.recv(1024)
                            transfer.check()
                        except updates.DownloadCancelled:
                            interrupted.set()
                        except TimeoutError:
                            pass

                worker = threading.Thread(target=run_update)
                worker.start()
                try:
                    self.assertTrue(ready.wait(1))
                    self.assertEqual(fixture.client.call("/api/quit", {}), (200, {"ok": True}))
                    self.assertTrue(interrupted.wait(1))
                    fixture.thread.join(1)
                    self.assertFalse(fixture.thread.is_alive())
                finally:
                    worker.join()
                    fixture.close()

    def test_updates_api_security_and_offline_isolation(self):
        old_env = os.environ.get("OPTISCALER_NO_NETWORK")
        os.environ["OPTISCALER_NO_NETWORK"] = "1"
        try:
            with tempfile.TemporaryDirectory(prefix="nr-upd-test-") as td:
                root = Path(td)
                pkg_dir = root / "pkg"
                (pkg_dir / "reshade").mkdir(parents=True)
                write(pkg_dir / "install.sh", "#!/bin/bash\n")
                (pkg_dir / "reshade" / "dlssnr_amd.addon32").write_bytes(b"\x00" * 16)
                write(pkg_dir / "OptiScaler-NR-package.json", json.dumps({"version": "2.1.1-alpha4", "arch": "i686", "bits": 32}))
                fx = ServerFixture(pkg_dir, root / "home", root / "state.json")
                c = fx.client
                try:
                    code, r = c.call("/api/updates")
                    self.assertEqual(code, 200)
                    self.assertFalse(r["updates"]["items"]["optipatcher"]["supported"])
                    self.assertFalse(r["updates"]["items"]["cameraFilters"]["supported"])
                    code, r = c.call("/api/updates/check", {"force": True})
                    self.assertEqual(code, 200)
                    self.assertEqual(r["updates"]["state"], "offline")
                    # i686 refuses optipatcher and cameraFilters updates
                    code, r = c.call("/api/updates/apply", {"target": "optipatcher"})
                    self.assertEqual(code, 400)
                    self.assertEqual(r["error"], "optipatcher_unavailable")
                    code, r = c.call("/api/updates/apply", {"target": "cameraFilters"})
                    self.assertEqual(code, 400)
                    self.assertEqual(r["error"], "camerafilters_unavailable")
                    # Invalid mirror rejected with 400 bad_mirror
                    code, r = c.call("/api/settings", {"githubMirror": "http://127.0.0.1/"})
                    self.assertEqual(code, 400)
                    self.assertEqual(r["error"], "bad_mirror")
                    # Valid mirror accepted and persisted
                    code, r = c.call("/api/settings", {"githubMirror": "https://gh-proxy.com", "includePrerelease": True})
                    self.assertEqual(code, 200)
                    self.assertEqual(r["settings"]["githubMirror"], "https://gh-proxy.com/")
                    self.assertTrue(r["settings"]["includePrerelease"])
                    # Proxy & notifyUpdates persisted and validated
                    code, r = c.call("/api/settings", {"proxyMode": "socks5", "proxyHost": "127.0.0.1", "proxyPort": 7890,
                                                       "notifyUpdates": {"launcher": True, "data": False, "dlssnr": True, "openrr": False, "cameraFilters": False}})
                    self.assertEqual(code, 200)
                    self.assertEqual(r["settings"]["proxyMode"], "socks5")
                    self.assertEqual(r["settings"]["proxyHost"], "127.0.0.1")
                    self.assertEqual(r["settings"]["proxyPort"], 7890)
                    self.assertFalse(r["settings"]["notifyUpdates"]["data"])
                    self.assertFalse(r["settings"]["notifyUpdates"]["openrr"])
                    self.assertFalse(r["settings"]["notifyUpdates"]["cameraFilters"])
                    code, r = c.call("/api/settings", {"proxyMode": "socks5", "proxyHost": "127.0.0.1", "proxyPort": 99999})
                    self.assertEqual(code, 400)
                    # Open release synthesizes canonical GitHub URL
                    code, r = c.call("/api/open", {"target": "release", "tag": "v2.1.2"})
                    self.assertEqual(code, 200)
                    self.assertEqual(r["url"], "https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/v2.1.2")
                finally:
                    fx.close()
        finally:
            if old_env is None:
                os.environ.pop("OPTISCALER_NO_NETWORK", None)
            else:
                os.environ["OPTISCALER_NO_NETWORK"] = old_env

    def test_stage2_component_versions_and_proxy_packets(self):
        self.assertEqual(updates.compare_component_versions("0.1.0m7", "0.1.0m8"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.0m8", "0.1.0m10"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.7.1plus5", "0.1.7.1plus6"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.7.1plus5", "0.1.7.1plus10"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.0plus1", "0.1.0plus2"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.0plus2", "0.1.0plus10"), -1)
        self.assertEqual(updates.compare_component_versions("0.1.0m7", "0.1.0m7"), 0)
        # Proxy sanitization allows localhost/LAN proxy endpoints while blocking credentials/injection
        self.assertEqual(updates.sanitize_proxy("system"), {"mode": "system", "host": "", "port": 0})
        self.assertEqual(updates.sanitize_proxy("direct"), {"mode": "direct", "host": "", "port": 0})
        self.assertEqual(updates.sanitize_proxy("socks5", "127.0.0.1", "7890"), {"mode": "socks5", "host": "127.0.0.1", "port": 7890})
        self.assertEqual(updates.sanitize_proxy("https", "[::1]", 8443), {"mode": "https", "host": "::1", "port": 8443})
        for bad in (("ftp", "127.0.0.1", 80), ("http", "", 8080), ("socks5", "user@host", 1080), ("socks4", "127.0.0.1", 0), ("http", "a\r\nb", 80)):
            with self.assertRaises(ValueError):
                updates.sanitize_proxy(*bad)
        # SOCKS4a and SOCKS5 hostname packet framing
        s4 = updates._build_socks4a_request("github.com", 443)
        self.assertTrue(s4.startswith(b"\x04\x01\x01\xbb\x00\x00\x00\x01\x00github.com\x00"))
        s5 = updates._build_socks5_connect_request("github.com", 443)
        self.assertEqual(s5, b"\x05\x01\x00\x03\x0agithub.com\x01\xbb")
        required = 420 * 16 * 1024
        wd_ok = updates._DownloadWatchdog(None)
        wd_ok.check_elapsed(1.0, required)
        wd_ok.check_elapsed(420.0, 0)
        wd_ok.check_elapsed(420.5, 0)
        with self.assertRaises(TimeoutError):
            wd_ok.check_elapsed(421.0, 0)
        wd_stall = updates._DownloadWatchdog(None)
        wd_stall.check_elapsed(419.9, required - 1)
        with self.assertRaises(TimeoutError):
            wd_stall.check_elapsed(420.0, 0)
        wd_total = updates._DownloadWatchdog(15.0)
        with self.assertRaises(TimeoutError):
            wd_total.check_elapsed(15.1, 10 * 1024 * 1024)

    def test_stage2_component_hot_updates_and_launcher_self_update(self):
        import io as _io
        import tarfile as _tf
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            pkg_root = d / "pkg"
            (pkg_root / "launcher" / "web").mkdir(parents=True)
            (pkg_root / "dlssnr-amd" / "lang" / "fonts").mkdir(parents=True)
            (pkg_root / "optiscaler" / "release").mkdir(parents=True)
            (pkg_root / "optiscaler" / "asi").mkdir(parents=True)
            (pkg_root / "openrr-amd" / "shaders").mkdir(parents=True)
            (pkg_root / "reshade").mkdir(parents=True)
            (pkg_root / "install.sh").write_text("#!/bin/sh\necho bundled\n", encoding="utf-8")
            (pkg_root / "OptiScalerNR-Launcher.sh").write_text("#!/bin/sh\n", encoding="utf-8")
            (pkg_root / "uninstall.sh").write_text("#!/bin/sh\n", encoding="utf-8")
            (pkg_root / "VERSION").write_text("2.1.1-alpha6\n", encoding="utf-8")
            (pkg_root / "OptiScaler-NR-package.json").write_text(json.dumps({
                "version": "2.1.1-alpha6", "arch": "x86_64", "bits": 64,
                "upstreamVersion": "0.1.0m8", "openrrVersion": "0.1.7.1plus6", "cameraFiltersVersion": "1.1.2m1",
                "opensrVersion": "0.1.2plus1",
            }), encoding="utf-8")
            (pkg_root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI")
            (pkg_root / "dlssnr-amd" / "lang" / "zh-CN.txt").write_text("zh", encoding="utf-8")
            (pkg_root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf").write_bytes(b"FONT")
            pe_buf = bytearray(4096)
            pe_buf[0:2] = b"MZ"
            struct.pack_into("<I", pe_buf, 0x3C, 0x80)
            pe_buf[0x80:0x84] = b"PE\x00\x00"
            struct.pack_into("<HHIIIHH", pe_buf, 0x84, 0x8664, 1, 0, 0, 0, 240, 0x2002)
            struct.pack_into("<H", pe_buf, 0x98, 0x020B)
            pe64 = bytes(pe_buf)
            (pkg_root / "optiscaler" / "asi" / "openrr-amd.asi").write_bytes(pe64)
            (pkg_root / "optiscaler" / "asi" / "opensr-amd.asi").write_bytes(pe64)
            (pkg_root / "opensr-amd" / "shaders").mkdir(parents=True)
            (pkg_root / "optiscaler" / "asi" / "CameraFilters.asi").write_bytes(pe64)
            (pkg_root / "optiscaler" / "asi" / "OptiPatcher.asi").write_bytes(pe64)
            (pkg_root / "optiscaler" / "asi" / "dlssnr-amd.asi").write_bytes(pe64)
            (pkg_root / "reshade" / "dlssnr_amd.addon64").write_bytes(pe64)
            (pkg_root / "launcher" / "__main__.py").write_text("# old\n", encoding="utf-8")
            (pkg_root / "launcher" / "updates.py").write_text("# old\n", encoding="utf-8")
            (pkg_root / "launcher" / "web" / "app.js").write_text("// old\n", encoding="utf-8")

            pkg = Package(pkg_root)
            self.assertTrue(pkg.has_camera_filters)
            mgr = updates.UpdateManager(d / "cache", pkg)

            # 1) OpenRR zip hot-update skips aco/, activates, and resets cleanly
            zbuf = _io.BytesIO()
            with zipfile.ZipFile(zbuf, "w") as zf:
                zf.writestr("OptiScaler/plugins/openrr-amd.asi", pe64)
                zf.writestr("openrr-amd/shaders/ae.spv", b"NEWSPV")
                zf.writestr("openrr-amd/aco/win-only.bin", b"SKIPME")
                zf.writestr("openrr-amd.ini", b"[OpenRR]\n")
            zbytes = zbuf.getvalue()
            zsha = hashlib.sha256(zbytes).hexdigest()
            self.assertTrue(mgr._stage_openrr_archive(zbytes, "0.1.7.1plus7", zsha, "2026-12-02"))
            ov = mgr.active_openrr_override()
            self.assertIsNotNone(ov)
            self.assertEqual(ov["version"], "0.1.7.1plus7")
            self.assertFalse((ov["assetsDir"] / "aco").exists())
            mgr.reset("openrr")
            self.assertIsNone(mgr.active_openrr_override())

            # 1a) OtterRR layoutSchema 2 zip hot-update skips OtterRR/aco/, activates, and resets cleanly
            otter_buf = _io.BytesIO()
            with zipfile.ZipFile(otter_buf, "w") as zf:
                zf.writestr("OptiScaler/plugins/OtterRR.asi", pe64 + b"OTTERV2")
                zf.writestr("OtterRR/shaders/ae.spv", b"NEWSPV2")
                zf.writestr("OtterRR/aco/gfx1201/win-only.nrp", b"SKIPME")
                zf.writestr("OtterRR.ini", b"[OtterRR]\nEnabled = true\n")
                zf.writestr("compat.json", json.dumps({"component": "openrr", "layoutSchema": 2}))
            otter_bytes = otter_buf.getvalue()
            otter_sha = hashlib.sha256(otter_bytes).hexdigest()
            self.assertTrue(mgr._stage_openrr_archive(otter_bytes, "1.0.0-beta1", otter_sha, "2026-12-08"))
            otter_ov = mgr.active_openrr_override()
            self.assertIsNotNone(otter_ov)
            self.assertEqual(otter_ov["version"], "1.0.0-beta1")
            self.assertEqual(otter_ov["layoutSchema"], 2)
            self.assertEqual(otter_ov["asiPath"].name, "OtterRR.asi")
            self.assertEqual(otter_ov["assetsDir"].name, "OtterRR")
            self.assertTrue(otter_ov["iniPath"].name == "OtterRR.ini")
            self.assertFalse((otter_ov["assetsDir"] / "aco").exists())
            mgr.reset("openrr")
            self.assertIsNone(mgr.active_openrr_override())

            # 1b) CameraFilters zip hot-update activates, verifies PE64, rejects bad compat.json, and resets
            cf_buf = _io.BytesIO()
            with zipfile.ZipFile(cf_buf, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64 + b"CF2")
                zf.writestr("README.md", b"CameraFilters")
            cf_bytes = cf_buf.getvalue()
            cf_sha = hashlib.sha256(cf_bytes).hexdigest()
            self.assertTrue(mgr._stage_camera_filters_archive(cf_bytes, "1.1.2m2", cf_sha, "2026-12-02"))
            cf_ov = mgr.active_camera_filters_override()
            self.assertIsNotNone(cf_ov)
            self.assertEqual(cf_ov["version"], "1.1.2m2")
            self.assertTrue(cf_ov["asiPath"].read_bytes().endswith(b"CF2"))
            mgr.reset("cameraFilters")
            self.assertIsNone(mgr.active_camera_filters_override())

            # Schema 2 CameraFilters without CameraFilters/ data dir must fail closed
            bad_cf_zip = _io.BytesIO()
            with zipfile.ZipFile(bad_cf_zip, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64)
                zf.writestr("compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 2}))
            with self.assertRaises(ValueError):
                mgr._stage_camera_filters_archive(bad_cf_zip.getvalue(), "5.1.0", hashlib.sha256(bad_cf_zip.getvalue()).hexdigest(), "2026-12-28")

            # Schema 2 CameraFilters with CameraFilters/ companion data stages and exposes dataDir
            cf_v2_zip = _io.BytesIO()
            with zipfile.ZipFile(cf_v2_zip, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64 + b"CF51")
                zf.writestr("compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 2}))
                zf.writestr("CameraFilters/GameHDR.cfpak", b"CFPAK")
                zf.writestr("CameraFilters/Native82/catalog.ini", b"[Games]\n")
            cf_v2_bytes = cf_v2_zip.getvalue()
            self.assertTrue(mgr._stage_camera_filters_archive(cf_v2_bytes, "5.1.0", hashlib.sha256(cf_v2_bytes).hexdigest(), "2026-12-28"))
            cf_v2_ov = mgr.active_camera_filters_override()
            self.assertIsNotNone(cf_v2_ov)
            self.assertEqual(cf_v2_ov["layoutSchema"], 2)
            self.assertIsNotNone(cf_v2_ov["dataDir"])
            self.assertEqual((cf_v2_ov["dataDir"] / "GameHDR.cfpak").read_bytes(), b"CFPAK")
            mgr.reset("cameraFilters")
            self.assertIsNone(mgr.active_camera_filters_override())

            # Timeout during 7z extraction must fall back cleanly to .zip
            cf7_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.7z"
            cfz_url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.zip"
            cf7_bytes = b"FAKE-7Z"
            cf7_sha = hashlib.sha256(cf7_bytes).hexdigest()
            cfz_sha = hashlib.sha256(cf_v2_bytes).hexdigest()
            requested = []
            def fake_dl(url, *args, **kwargs):
                requested.append(url)
                if url == cf7_url:
                    return cf7_bytes
                if url == cfz_url:
                    return cf_v2_bytes
                raise AssertionError(f"unexpected url: {url}")
            def fake_ext7z(*args, **kwargs):
                raise subprocess.TimeoutExpired(cmd="7z", timeout=120)
            mgr._state["manifest"] = {
                "schema": 1,
                "cameraFilters": {
                    "version": "5.2.0-rc.1",
                    "layoutSchema": 2,
                    "updated": "2026-12-28",
                    "url": cfz_url,
                    "sha256": cfz_sha,
                    "url7z": cf7_url,
                    "sha256_7z": cf7_sha,
                    "minLauncherVersion": "",
                },
            }
            orig_find7z, orig_ext7z, orig_dl = updates._find_7z_cli, updates.safe_extract_7z, mgr._download_with_fallback
            try:
                updates._find_7z_cli = lambda: "/usr/bin/7z"
                updates.safe_extract_7z = fake_ext7z
                mgr._download_with_fallback = fake_dl
                self.assertTrue(mgr._apply_one("cameraFilters", "", {"mode": "direct"}))
            finally:
                updates._find_7z_cli, updates.safe_extract_7z, mgr._download_with_fallback = orig_find7z, orig_ext7z, orig_dl
            self.assertEqual(requested, [cf7_url, cfz_url])
            fb_ov = mgr.active_camera_filters_override()
            self.assertIsNotNone(fb_ov)
            self.assertEqual(fb_ov["version"], "5.2.0-rc.1")
            self.assertEqual(fb_ov["sha256"], cfz_sha)
            mgr.reset("cameraFilters")
            self.assertIsNone(mgr.active_camera_filters_override())

            # Schema 3 CameraFilters must be rejected
            cf_v3_zip = _io.BytesIO()
            with zipfile.ZipFile(cf_v3_zip, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64)
                zf.writestr("CameraFilters/GameHDR.cfpak", b"CFPAK")
                zf.writestr("compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 3}))
            with self.assertRaises(ValueError):
                mgr._stage_camera_filters_archive(cf_v3_zip.getvalue(), "6.0.0", hashlib.sha256(cf_v3_zip.getvalue()).hexdigest(), "2026-12-28")

            # Nested OptiScaler/plugins/CameraFilters/compat.json (layoutSchema 2) without companion data must be rejected
            cf_nested_nodata = _io.BytesIO()
            with zipfile.ZipFile(cf_nested_nodata, "w") as zf:
                zf.writestr("OptiScaler/plugins/CameraFilters.asi", pe64)
                zf.writestr("OptiScaler/plugins/CameraFilters/compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 2}))
            with self.assertRaises(ValueError):
                mgr._stage_camera_filters_archive(
                    cf_nested_nodata.getvalue(), "5.1.1", hashlib.sha256(cf_nested_nodata.getvalue()).hexdigest(), "2026-12-28"
                )

            # Nested plugins/CameraFilters/compat.json (layoutSchema 2) WITH companion data succeeds
            cf_plugins_compat = _io.BytesIO()
            with zipfile.ZipFile(cf_plugins_compat, "w") as zf:
                zf.writestr("plugins/CameraFilters.asi", pe64 + b"CFPL")
                zf.writestr("plugins/CameraFilters/compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 2}))
                zf.writestr("plugins/CameraFilters/GameHDR.cfpak", b"CFPAK2")
            cf_pl_bytes = cf_plugins_compat.getvalue()
            self.assertTrue(
                mgr._stage_camera_filters_archive(cf_pl_bytes, "5.1.1", hashlib.sha256(cf_pl_bytes).hexdigest(), "2026-12-28", expected_layout_schema=2)
            )
            cf_pl_ov = mgr.active_camera_filters_override()
            self.assertIsNotNone(cf_pl_ov)
            self.assertEqual(cf_pl_ov["layoutSchema"], 2)
            self.assertEqual((cf_pl_ov["dataDir"] / "GameHDR.cfpak").read_bytes(), b"CFPAK2")
            mgr.reset("cameraFilters")

            # Manifest expected_layout_schema=2 rejects archive missing companion data and rejects explicit schema 1 mismatch
            cf_no_compat_nodata = _io.BytesIO()
            with zipfile.ZipFile(cf_no_compat_nodata, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64)
            with self.assertRaises(ValueError):
                mgr._stage_camera_filters_archive(
                    cf_no_compat_nodata.getvalue(), "5.1.2", hashlib.sha256(cf_no_compat_nodata.getvalue()).hexdigest(), "2026-12-28",
                    expected_layout_schema=2,
                )
            cf_schema1_mismatch = _io.BytesIO()
            with zipfile.ZipFile(cf_schema1_mismatch, "w") as zf:
                zf.writestr("CameraFilters.asi", pe64)
                zf.writestr("CameraFilters/GameHDR.cfpak", b"CFPAK")
                zf.writestr("compat.json", json.dumps({"component": "cameraFilters", "layoutSchema": 1}))
            with self.assertRaises(ValueError):
                mgr._stage_camera_filters_archive(
                    cf_schema1_mismatch.getvalue(), "5.1.2", hashlib.sha256(cf_schema1_mismatch.getvalue()).hexdigest(), "2026-12-28",
                    expected_layout_schema=2,
                )

            osr_buf = _io.BytesIO()
            with zipfile.ZipFile(osr_buf, "w") as zf:
                zf.writestr("OptiScaler/plugins/opensr-amd.asi", pe64)
                zf.writestr("opensr-amd/shaders/ae.spv", b"SPV")
            osr_bytes = osr_buf.getvalue()
            osr_sha = hashlib.sha256(osr_bytes).hexdigest()
            self.assertTrue(mgr._stage_opensr_archive(osr_bytes, "0.1.2plus2", osr_sha, "2026-12-17"))
            osr_override = mgr.active_opensr_override()
            self.assertEqual(osr_override["version"], "0.1.2plus2")
            self.assertEqual((osr_override["assetsDir"] / "shaders/ae.spv").read_bytes(), b"SPV")
            mgr.reset("opensr")
            self.assertIsNone(mgr.active_opensr_override())

            osr_flat_buf = _io.BytesIO()
            with zipfile.ZipFile(osr_flat_buf, "w") as zf:
                zf.writestr("opensr-amd.asi", pe64)
                zf.writestr("opensr-amd/shaders/ae.spv", b"SPV")
            osr_flat = osr_flat_buf.getvalue()
            with patch.dict(mgr.pkg.meta, {"opensrVersion": ""}):
                self.assertTrue(mgr._stage_opensr_archive(
                    osr_flat, "0.1.2plus2", hashlib.sha256(osr_flat).hexdigest(), "2026-12-17"
                ))
                osr_override = mgr.active_opensr_override()
                self.assertEqual(osr_override["asiPath"], osr_override["path"] / "opensr-amd.asi")

            # OpenSR-ACO layoutSchema 2 staging (opensr-amd/compat.json + aco/{gfx1200,gfx1201}/*.osra) and schema 3 rejection
            osr_v2_buf = _io.BytesIO()
            with zipfile.ZipFile(osr_v2_buf, "w") as zf:
                zf.writestr("OptiScaler/plugins/opensr-amd.asi", pe64)
                zf.writestr("opensr-amd/shaders/ae.spv", b"SPV")
                zf.writestr("opensr-amd/compat.json", json.dumps({"component": "opensr", "layoutSchema": 2, "acoTargets": ["gfx1201", "gfx1200"]}))
                zf.writestr("opensr-amd/aco/gfx1200/a.osra", b"OSRA0")
                zf.writestr("opensr-amd/aco/gfx1201/b.osra", b"OSRA1")
            osr_v2_bytes = osr_v2_buf.getvalue()
            self.assertTrue(mgr._stage_opensr_archive(osr_v2_bytes, "0.1.6-preview", hashlib.sha256(osr_v2_bytes).hexdigest(), "2026-12-27"))
            osr_v2_ov = mgr.active_opensr_override()
            self.assertEqual(osr_v2_ov["version"], "0.1.6-preview")
            # Verify Linux addons._copy_tree_filtered skips Windows-only aco/
            osr_copy_dst = Path(td) / "osr-game-copy"
            addons._copy_tree_filtered(osr_v2_ov["assetsDir"], osr_copy_dst, skip_top=("aco",))
            self.assertTrue((osr_copy_dst / "shaders/ae.spv").is_file())
            self.assertFalse((osr_copy_dst / "aco").exists())
            mgr.reset("opensr")

            osr_v2_bad = _io.BytesIO()
            with zipfile.ZipFile(osr_v2_bad, "w") as zf:
                zf.writestr("OptiScaler/plugins/opensr-amd.asi", pe64)
                zf.writestr("opensr-amd/shaders/ae.spv", b"SPV")
                zf.writestr("opensr-amd/compat.json", json.dumps({"component": "opensr", "layoutSchema": 2}))
                zf.writestr("opensr-amd/aco/gfx1201/b.osra", b"OSRA1")
            with self.assertRaises(ValueError):
                mgr._stage_opensr_archive(osr_v2_bad.getvalue(), "0.1.6-bad", hashlib.sha256(osr_v2_bad.getvalue()).hexdigest(), "2026-12-27")

            osr_v3_bad = _io.BytesIO()
            with zipfile.ZipFile(osr_v3_bad, "w") as zf:
                zf.writestr("OptiScaler/plugins/opensr-amd.asi", pe64)
                zf.writestr("opensr-amd/shaders/ae.spv", b"SPV")
                zf.writestr("opensr-amd/compat.json", json.dumps({"component": "opensr", "layoutSchema": 3}))
            with self.assertRaises(ValueError):
                mgr._stage_opensr_archive(osr_v3_bad.getvalue(), "0.1.7-bad", hashlib.sha256(osr_v3_bad.getvalue()).hexdigest(), "2026-12-27")

            # 2) DLSSNR tar.gz hot-update overlays bundled optiscaler/release & CJK lang, activates, checks layoutSchema & resets
            self.assertGreaterEqual(updates.MAX_DLSSNR_ARCHIVE_BYTES, 512 * 1024 * 1024)
            self.assertGreaterEqual(updates.MAX_DLSSNR_EXTRACTED_BYTES, 1024 * 1024 * 1024)
            tbuf = _io.BytesIO()
            with _tf.open(fileobj=tbuf, mode="w:gz") as tf:
                for rel, content in [
                    ("DLSSNR-AMD/install.sh", b"#!/bin/sh\necho m9\n"),
                    ("DLSSNR-AMD/dlssnr-amd/readme.txt", b"m9"),
                    ("DLSSNR-AMD/optiscaler/asi/dlssnr-amd.asi", pe64),
                    ("DLSSNR-AMD/reshade/dlssnr_amd.addon64", pe64),
                    *((f"DLSSNR-AMD/{rel}", b"payload") for rel in updates.DLSSNR_REQUIRED_FILES),
                    ("DLSSNR-AMD/compat.json", json.dumps({"component": "dlssnr", "layoutSchema": 1}).encode("utf-8")),
                ]:
                    ti = _tf.TarInfo(rel)
                    ti.size = len(content)
                    tf.addfile(ti, _io.BytesIO(content))
            tbytes = tbuf.getvalue()
            tsha = hashlib.sha256(tbytes).hexdigest()
            self.assertTrue(mgr._stage_dlssnr_archive(tbytes, "0.1.0m9", tsha, "2026-12-02"))
            dov = mgr.active_dlssnr_override()
            self.assertIsNotNone(dov)
            self.assertEqual(dov["version"], "0.1.0m9")
            self.assertTrue((dov["path"] / "optiscaler" / "release" / "OptiScaler.dll").is_file())
            self.assertTrue((dov["path"] / "dlssnr-amd" / "lang" / "zh-CN.txt").is_file())
            mgr.reset("dlssnr")
            self.assertIsNone(mgr.active_dlssnr_override())

            bad_dnr_tbuf = _io.BytesIO()
            with _tf.open(fileobj=bad_dnr_tbuf, mode="w:gz") as tf:
                for rel, content in [
                    ("DLSSNR-AMD/install.sh", b"#!/bin/sh\necho m99\n"),
                    ("DLSSNR-AMD/dlssnr-amd/readme.txt", b"m99"),
                    ("DLSSNR-AMD/optiscaler/asi/dlssnr-amd.asi", pe64),
                    ("DLSSNR-AMD/reshade/dlssnr_amd.addon64", pe64),
                    ("DLSSNR-AMD/compat.json", json.dumps({"component": "dlssnr", "layoutSchema": 3}).encode("utf-8")),
                ]:
                    ti = _tf.TarInfo(rel)
                    ti.size = len(content)
                    tf.addfile(ti, _io.BytesIO(content))
            with self.assertRaises(ValueError):
                mgr._stage_dlssnr_archive(bad_dnr_tbuf.getvalue(), "0.9.0", hashlib.sha256(bad_dnr_tbuf.getvalue()).hexdigest(), "2026-12-04")

            # 2a) RTX Remix Minecraft zip hot-update activates, verifies PE64, rejects bad compat.json, and resets
            (pkg_root / "rtx-remix-mc").mkdir(parents=True, exist_ok=True)
            (pkg_root / "rtx-remix-mc" / "remixbridge.dll").write_bytes(pe64)
            mc_buf = _io.BytesIO()
            with zipfile.ZipFile(mc_buf, "w") as zf:
                zf.writestr("remixbridge.dll", pe64 + b"MC_AMD_4")
                zf.writestr("compat.json", json.dumps({"component": "rtxRemixMc", "layoutSchema": 2}))
                zf.writestr("LICENSE", b"MIT")
            mc_bytes = mc_buf.getvalue()
            mc_sha = hashlib.sha256(mc_bytes).hexdigest()
            self.assertTrue(mgr._stage_rtx_mc_archive(mc_bytes, "0.2.0-amd.2", mc_sha, "2026-12-31"))
            mc_ov = mgr.active_rtx_mc_override()
            self.assertIsNotNone(mc_ov)
            self.assertEqual(mc_ov["version"], "0.2.0-amd.2")
            self.assertTrue(mc_ov["dllPath"].is_file())
            self.assertTrue(mc_ov["dllPath"].read_bytes().endswith(b"MC_AMD_4"))
            mgr.reset("rtxRemixMc")
            self.assertIsNone(mgr.active_rtx_mc_override())

            bad_mc_zip = _io.BytesIO()
            with zipfile.ZipFile(bad_mc_zip, "w") as zf:
                zf.writestr("remixbridge.dll", pe64)
                zf.writestr("compat.json", json.dumps({"component": "rtxRemixMc", "layoutSchema": 3}))
            with self.assertRaises(ValueError):
                mgr._stage_rtx_mc_archive(bad_mc_zip.getvalue(), "0.3.0", hashlib.sha256(bad_mc_zip.getvalue()).hexdigest(), "2026-12-31")

            # 2b) Bidirectional layoutSchema + archive compat.json protocol
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("dlssnr", 1))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("dlssnr", 2))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("dlssnr", 3))
            self.assertFalse(updates.UpdateManager.is_layout_schema_supported("dlssnr", 4))
            self.assertTrue(updates._FORBIDDEN_RE.match("CC_SMALL_FP8_OPTIMIZED_RDNA4.bin"))
            self.assertTrue(updates._FORBIDDEN_RE.match("CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin"))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("openrr", None))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("openrr", 1))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("openrr", 2))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("cameraFilters", 1))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("cameraFilters", 2))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("rtxRemixMc", 1))
            self.assertTrue(updates.UpdateManager.is_layout_schema_supported("rtxRemixMc", 2))
            self.assertFalse(updates.UpdateManager.is_layout_schema_supported("openrr", 3))
            self.assertFalse(updates.UpdateManager.is_layout_schema_supported("cameraFilters", 3))
            self.assertFalse(updates.UpdateManager.is_layout_schema_supported("rtxRemixMc", 3))

            # Linux schema 2 archive without int4/ succeeds, while schema 2 containing int4/ is rejected.
            pkg_v238 = Package(pkg_root)
            pkg_v238.meta["version"] = "2.3.8-alpha1"
            mgr_v238 = updates.UpdateManager(d / "cache-v238", pkg_v238)
            def _mk_linux_tgz(extra_entries):
                tbuf = _io.BytesIO()
                with _tf.open(fileobj=tbuf, mode="w:gz") as tf:
                    for rel, content in [
                        ("DLSSNR-AMD/install.sh", b"#!/bin/sh\necho 012\n"),
                        ("DLSSNR-AMD/dlssnr-amd/readme.txt", b"012"),
                        ("DLSSNR-AMD/optiscaler/asi/dlssnr-amd.asi", pe64),
                        ("DLSSNR-AMD/reshade/dlssnr_amd.addon64", pe64),
                        *((f"DLSSNR-AMD/{rel}", b"payload") for rel in updates.DLSSNR_REQUIRED_FILES),
                        ("DLSSNR-AMD/compat.json", json.dumps({
                            "component": "dlssnr", "layoutSchema": 2, "minLauncherVersion": "2.3.1-alpha1",
                        }).encode("utf-8")),
                        *extra_entries,
                    ]:
                        ti = _tf.TarInfo(rel)
                        ti.size = len(content)
                        tf.addfile(ti, _io.BytesIO(content))
                return tbuf.getvalue()
            linux_v012_ok = _mk_linux_tgz([])
            self.assertTrue(mgr_v238._stage_dlssnr_archive(linux_v012_ok, "0.1.2-alpha1", hashlib.sha256(linux_v012_ok).hexdigest(), "2026-12-26"))
            linux_v012_bad_int4 = _mk_linux_tgz([("DLSSNR-AMD/int4/dlssnr-int4-weights", b"bad")])
            with self.assertRaises(ValueError):
                mgr_v238._stage_dlssnr_archive(linux_v012_bad_int4, "0.1.2-alpha2", hashlib.sha256(linux_v012_bad_int4).hexdigest(), "2026-12-26")

            # Linux accepts shared manifest layoutSchema: 2 + minLauncherVersion: 2.3.1-alpha1 while
            # staging a Linux .tar.gz whose internal compat.json stays layoutSchema: 1.
            pkg_v231 = Package(pkg_root)
            pkg_v231.meta["version"] = "2.3.1-alpha1"
            mgr_v231 = updates.UpdateManager(d / "cache-v231", pkg_v231)
            linux_v011_tbuf = _io.BytesIO()
            with _tf.open(fileobj=linux_v011_tbuf, mode="w:gz") as tf:
                for rel, content in [
                    ("DLSSNR-AMD/install.sh", b"#!/bin/sh\necho 011m1\n"),
                    ("DLSSNR-AMD/dlssnr-amd/readme.txt", b"011m1"),
                    ("DLSSNR-AMD/optiscaler/asi/dlssnr-amd.asi", pe64),
                    ("DLSSNR-AMD/reshade/dlssnr_amd.addon64", pe64),
                    *((f"DLSSNR-AMD/{rel}", b"payload") for rel in updates.DLSSNR_REQUIRED_FILES),
                    ("DLSSNR-AMD/compat.json", json.dumps({
                        "component": "dlssnr", "layoutSchema": 1, "minLauncherVersion": "2.2.0-alpha2",
                    }).encode("utf-8")),
                ]:
                    ti = _tf.TarInfo(rel)
                    ti.size = len(content)
                    tf.addfile(ti, _io.BytesIO(content))
            linux_v011_bytes = linux_v011_tbuf.getvalue()
            linux_v011_sha = hashlib.sha256(linux_v011_bytes).hexdigest()
            shared_manifest = {
                "dlssnr": {
                    "version": "0.1.1m1",
                    "layoutSchema": 2,
                    "minLauncherVersion": "2.3.1-alpha1",
                    "updated": "2026-12-08",
                    "linux64Url": "https://github.com/TheAutomatic/DLSSNR-AMD/releases/download/v0.1.1m1/RedOtter-dlssnr-linux64-0.1.1m1.tar.gz",
                    "linux64Sha256": linux_v011_sha,
                }
            }
            mgr_v231._state["manifest"] = shared_manifest
            snap_v231 = mgr_v231.status()
            self.assertTrue(snap_v231["items"]["dlssnr"]["updateAvailable"])
            self.assertTrue(snap_v231["items"]["dlssnr"]["compatible"])
            orig_dl = mgr_v231._download_with_fallback
            mgr_v231._download_with_fallback = lambda *a, **kw: linux_v011_bytes
            try:
                self.assertTrue(mgr_v231._apply_one("dlssnr", "", None))
            finally:
                mgr_v231._download_with_fallback = orig_dl
            ov_v231 = mgr_v231.active_dlssnr_override()
            self.assertIsNotNone(ov_v231)
            self.assertEqual(ov_v231["version"], "0.1.1m1")

            mgr_direct = updates.UpdateManager(d / "cache-direct", pkg_v231)
            source = "https://github.com/TheAutomatic/DLSSNR-AMD"
            mgr_direct.set_sources("", {"dlssnr": source})
            slim_url = shared_manifest["dlssnr"]["linux64Url"]
            full_url = source + "/releases/download/v0.1.1m1/DLSSNR-AMD-0.1.1m1.tar.gz"
            mgr_direct._state["manifest"] = {"dlssnr": dict(
                shared_manifest["dlssnr"], source=source, linux64Sha256="",
                linux64FallbackUrl=full_url, linux64FallbackSha256=linux_v011_sha,
            )}
            transfer = updates.UpdateTransfer()
            activation_error = OSError("Activation failed.")
            with patch.object(mgr_direct, "_download_with_fallback", return_value=linux_v011_bytes) as download, \
                 patch.object(updates.os, "replace", side_effect=activation_error):
                with self.assertRaises(OSError) as raised:
                    mgr_direct._apply_one("dlssnr", "", None, transfer=transfer)
            self.assertIs(raised.exception, activation_error)
            self.assertEqual([call.args[0] for call in download.call_args_list], [slim_url])
            self.assertFalse(transfer.cancellable)

            with patch.object(mgr_direct, "_download_with_fallback", side_effect=[b"invalid tar", linux_v011_bytes]) as download:
                self.assertTrue(mgr_direct._apply_one("dlssnr", "", None, transfer=updates.UpdateTransfer()))
            self.assertEqual([call.args[0] for call in download.call_args_list], [slim_url, full_url])

            pkg_v230 = Package(pkg_root)
            pkg_v230.meta["version"] = "2.3.0-alpha1"
            mgr_v230 = updates.UpdateManager(d / "cache-v230", pkg_v230)
            mgr_v230._state["manifest"] = shared_manifest
            snap_v230 = mgr_v230.status()
            self.assertFalse(snap_v230["items"]["dlssnr"]["updateAvailable"])
            self.assertFalse(snap_v230["items"]["dlssnr"]["compatible"])
            with self.assertRaises(ValueError):
                mgr_v230._apply_one("dlssnr", "", None)

            bad_schema_zip = _io.BytesIO()
            with zipfile.ZipFile(bad_schema_zip, "w") as zf:
                zf.writestr("OptiScaler/plugins/OtterRR.asi", pe64)
                zf.writestr("OtterRR/shaders/ae.spv", b"NEWSPV")
                zf.writestr("compat.json", json.dumps({"component": "openrr", "layoutSchema": 3}))
            with self.assertRaises(ValueError):
                mgr._stage_openrr_archive(bad_schema_zip.getvalue(), "2.0.0", hashlib.sha256(bad_schema_zip.getvalue()).hexdigest(), "2026-12-08")

            mismatch_v2_zip = _io.BytesIO()
            with zipfile.ZipFile(mismatch_v2_zip, "w") as zf:
                zf.writestr("OptiScaler/plugins/openrr-amd.asi", pe64)
                zf.writestr("openrr-amd/shaders/ae.spv", b"NEWSPV")
                zf.writestr("compat.json", json.dumps({"component": "openrr", "layoutSchema": 2}))
            with self.assertRaises(ValueError):
                mgr._stage_openrr_archive(mismatch_v2_zip.getvalue(), "1.0.0-beta1", hashlib.sha256(mismatch_v2_zip.getvalue()).hexdigest(), "2026-12-08")

            bad_min_zip = _io.BytesIO()
            with zipfile.ZipFile(bad_min_zip, "w") as zf:
                zf.writestr("OptiScaler/plugins/openrr-amd.asi", pe64)
                zf.writestr("openrr-amd/shaders/ae.spv", b"NEWSPV")
                zf.writestr("compat.json", json.dumps({"component": "openrr", "layoutSchema": 1, "minLauncherVersion": "9.9.9"}))
            with self.assertRaises(ValueError):
                mgr._stage_openrr_archive(bad_min_zip.getvalue(), "0.2.0", hashlib.sha256(bad_min_zip.getvalue()).hexdigest(), "2026-12-02")

            # 3) Launcher tarball self-update refuses upstream install.sh and applies allowlisted files atomically
            bad_buf = _io.BytesIO()
            with _tf.open(fileobj=bad_buf, mode="w:gz") as tf:
                ti = _tf.TarInfo("install.sh")
                ti.size = 4
                tf.addfile(ti, _io.BytesIO(b"evil"))
            with self.assertRaises(ValueError):
                mgr.apply_launcher_tarball(bad_buf.getvalue(), "2.2.0")

            def launcher_tarball(app_code):
                buf = _io.BytesIO()
                with _tf.open(fileobj=buf, mode="w:gz") as tf:
                    for rel, content in [
                        ("launcher/__main__.py", b"# new\n"),
                        ("launcher/app.py", app_code),
                        ("launcher/updates.py", b"# new\n"),
                        ("launcher/web/app.js", b"// new\n"),
                        ("OptiScalerNR-Launcher.sh", b"#!/bin/sh\n# new\n"),
                        ("uninstall.sh", b"#!/bin/sh\n# new\n"),
                        ("VERSION", b"2.2.0\n"),
                    ]:
                        ti = _tf.TarInfo(rel)
                        ti.size = len(content)
                        tf.addfile(ti, _io.BytesIO(content))
                return buf.getvalue()

            with self.assertRaises(subprocess.CalledProcessError):
                mgr.apply_launcher_tarball(launcher_tarball(b"import missing_launcher_dependency\n"), "2.2.0")
            self.assertTrue((pkg_root / "launcher" / "__main__.py").is_file())

            transfer = updates.UpdateTransfer()
            original_version = (pkg_root / "VERSION").read_bytes()
            with patch.object(updates.subprocess, "run", side_effect=lambda *a, **kw: transfer.cancel()):
                with self.assertRaises(updates.DownloadCancelled):
                    mgr.apply_launcher_tarball(launcher_tarball(b"# new\n"), "2.2.0", transfer=transfer)
            self.assertEqual((pkg_root / "VERSION").read_bytes(), original_version)
            self.assertFalse(list(pkg_root.glob(".launcher-stage-*")))
            self.assertFalse(list(pkg_root.glob(".launcher-backup-*")))

            res = mgr.apply_launcher_tarball(launcher_tarball(b"# new\n"), "2.2.0")
            self.assertTrue(res["ok"])
            self.assertEqual((pkg_root / "VERSION").read_text(encoding="utf-8").strip(), "2.2.0")
            meta = json.loads((pkg_root / "OptiScaler-NR-package.json").read_text(encoding="utf-8"))
            self.assertEqual(meta["version"], "2.2.0")
            self.assertEqual(meta["upstreamVersion"], "0.1.0m8")
            self.assertIn("bundled", (pkg_root / "install.sh").read_text(encoding="utf-8"))
            self.assertTrue((pkg_root / res["backup"] / "launcher").is_dir())
            mgr.restore_launcher_backup(pkg_root, res["backup"])
            self.assertFalse((pkg_root / res["backup"]).exists())
            self.assertEqual(json.loads((pkg_root / "OptiScaler-NR-package.json").read_text())["version"], "2.1.1-alpha6")

            # Pre-swap --version smoke check rejects broken app.main() before touching live launcher/
            bad_ver_app = (
                b"def main(argv=None):\n"
                b"    print('broken')\n"
                b"    return 1\n"
            )
            with self.assertRaises(subprocess.CalledProcessError):
                mgr.apply_launcher_tarball(launcher_tarball(bad_ver_app), "2.3.0")
            self.assertEqual((pkg_root / "VERSION").read_bytes(), original_version)
            self.assertFalse(list(pkg_root.glob(".launcher-stage-*")))
            self.assertFalse(list(pkg_root.glob(".launcher-backup-*")))

            good_ver_app = (
                b"def main(argv=None):\n"
                b"    assert '--version' in (argv or [])\n"
                b"    print('RedOtter 2.3.0 (x86_64)')\n"
                b"    return 0\n"
            )
            res_v = mgr.apply_launcher_tarball(launcher_tarball(good_ver_app), "2.3.0")
            self.assertTrue(res_v["ok"])
            self.assertEqual((pkg_root / "VERSION").read_text(encoding="utf-8").strip(), "2.2.0")
            mgr.restore_launcher_backup(pkg_root, res_v["backup"])

    def test_optipatcher_live_rolling_freshness_guard_and_idle_row_force_check(self):
        import datetime as _dt
        from unittest import mock

        pe_buf = bytearray(4096)
        pe_buf[0:2] = b"MZ"
        struct.pack_into("<I", pe_buf, 0x3C, 0x80)
        pe_buf[0x80:0x84] = b"PE\x00\x00"
        struct.pack_into("<HHIIIHH", pe_buf, 0x84, 0x8664, 1, 0, 0, 0, 240, 0x2002)
        struct.pack_into("<H", pe_buf, 0x98, 0x020B)
        pe64_old = bytes(pe_buf)
        pe_buf_new = bytearray(pe_buf)
        pe_buf_new[-4:] = b"NEW1"
        pe64_new = bytes(pe_buf_new)
        sha_old = hashlib.sha256(pe64_old).hexdigest()
        sha_new = hashlib.sha256(pe64_new).hexdigest()

        # 1) Parse GitHub releases/tags/rolling JSON (valid + fail-closed cases)
        rolling_json = json.dumps({
            "tag_name": "rolling",
            "draft": False,
            "published_at": "2026-12-01T00:00:00Z",
            "assets": [{
                "name": "OptiPatcher.asi",
                "browser_download_url": updates.OPTIPATCHER_ROLLING_URL,
                "digest": f"sha256:{sha_new}",
                "updated_at": "2026-12-05T21:15:35Z",
            }],
        })
        parsed = updates.parse_optipatcher_rolling_release_json(rolling_json, "2.1.1-alpha4")
        self.assertIsNotNone(parsed)
        self.assertEqual(parsed["sha256"], sha_new)
        self.assertEqual(parsed["updated"], "2026-12-05")
        self.assertEqual(parsed["url"], updates.OPTIPATCHER_ROLLING_URL)
        self.assertEqual(parsed["source"], updates.OPTIPATCHER_LIVE_SOURCE_TAG)
        self.assertEqual(parsed["minLauncherVersion"], "2.1.1-alpha4")

        for bad_payload in (
            json.dumps({"tag_name": "rolling", "draft": True, "assets": [{"name": "OptiPatcher.asi", "browser_download_url": updates.OPTIPATCHER_ROLLING_URL, "digest": f"sha256:{sha_new}"}]}),
            json.dumps({"tag_name": "rolling", "draft": False, "assets": [{"name": "OptiPatcher.asi", "browser_download_url": updates.OPTIPATCHER_ROLLING_URL}]}),
            json.dumps({"tag_name": "rolling", "draft": False, "assets": [{"name": "OptiPatcher.asi", "browser_download_url": updates.OPTIPATCHER_ROLLING_URL, "digest": "sha256:badhex"}]}),
            json.dumps({"tag_name": "rolling", "draft": False, "assets": [{"name": "OptiPatcher.asi", "browser_download_url": "https://evil.example.com/OptiPatcher.asi", "digest": f"sha256:{sha_new}"}]}),
        ):
            self.assertIsNone(updates.parse_optipatcher_rolling_release_json(bad_payload))

        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            pkg_root = d / "pkg"
            (pkg_root / "optiscaler" / "release").mkdir(parents=True)
            (pkg_root / "optiscaler" / "asi").mkdir(parents=True)
            (pkg_root / "reshade").mkdir(parents=True)
            (pkg_root / "VERSION").write_text("2.3.1-alpha1\n", encoding="utf-8")
            (pkg_root / "OptiScaler-NR-package.json").write_text(json.dumps({
                "version": "2.3.1-alpha1", "arch": "x86_64", "bits": 64,
                "upstreamVersion": "0.1.1m1", "openrrVersion": "0.1.8plus2", "cameraFiltersVersion": "3.1.2",
            }), encoding="utf-8")
            (pkg_root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI")
            (pkg_root / "optiscaler" / "asi" / "openrr-amd.asi").write_bytes(pe64_old)
            (pkg_root / "optiscaler" / "asi" / "CameraFilters.asi").write_bytes(pe64_old)
            op_bundled = pkg_root / "optiscaler" / "asi" / "OptiPatcher.asi"
            op_bundled.write_bytes(pe64_old)
            # Set local bundled OptiPatcher.asi mtime to 2026-12-06 UTC (newer than static 2026-12-04 manifest)
            ts_dec06 = _dt.datetime(2026, 12, 6, 12, 0, 0, tzinfo=_dt.timezone.utc).timestamp()
            os.utime(op_bundled, (ts_dec06, ts_dec06))

            pkg = Package(pkg_root)
            mgr = updates.UpdateManager(d / "cache", pkg)

            static_manifest = {
                "schema": 1,
                "generated": "2026-12-05",
                "launcher": {"stable": {"version": "2.1.0", "tag": "v2.1.0"}},
                "openrr": {
                    "version": "0.1.8plus2",
                    "layoutSchema": 1,
                    "updated": "2026-12-05",
                    "url": "https://github.com/TheAutomatic/OtterRR/releases/download/v0.1.8plus2/OpenRR-v0.1.8plus2-OptiScaler.zip",
                    "sha256": "a" * 64,
                },
                "optipatcher": {
                    "version": "v0.42-rolling",
                    "updated": "2026-12-04",
                    "url": updates.OPTIPATCHER_ROLLING_URL,
                    "sha256": "b" * 64,
                    "minLauncherVersion": "2.1.1-alpha4",
                },
            }

            calls = []
            api_mode = {"mode": "live"}

            def fake_http(url, max_bytes, timeout=15.0, mirror="", etag="", proxy=None, allow_custom_origin=False, same_host_only=False):
                calls.append((url, etag))
                if url == updates.MANIFEST_URL:
                    return 200, json.dumps(static_manifest).encode("utf-8"), {"ETag": '"mf-1"'}
                if url == updates.OPTIPATCHER_ROLLING_API_URL:
                    if api_mode["mode"] == "live":
                        return 200, rolling_json.encode("utf-8"), {"ETag": '"op-etag-1"'}
                    if api_mode["mode"] == "304":
                        self.assertEqual(etag, '"op-etag-1"')
                        return 304, None, {"ETag": '"op-etag-1"'}
                    raise RuntimeError("HTTP 403 rate limit")
                if url == updates.OPTIPATCHER_ROLLING_URL:
                    return 200, pe64_new, {}
                raise RuntimeError(f"unexpected url: {url}")

            with mock.patch.object(updates, "_network_disabled", return_value=False), \
                 mock.patch.object(updates, "_http_get_bytes", side_effect=fake_http), \
                 mock.patch.object(updates, "_head_releases_latest_tag", return_value=None):
                # 2) Live rolling resolution overrides stale static manifest & caches ETag
                st1 = mgr.check(force=True)
                self.assertEqual(st1["state"], "ok")
                self.assertTrue(st1["items"]["optipatcher"]["updateAvailable"])
                self.assertEqual(st1["items"]["optipatcher"]["remoteSha"], sha_new[:12])
                self.assertEqual(st1["items"]["optipatcher"]["remoteUpdated"], "2026-12-05")

                # 3) Second check gets 304 from GitHub rolling API (0 quota) and keeps live digest even if manifest returned 200
                api_mode["mode"] = "304"
                st2 = mgr.check(force=True)
                self.assertTrue(st2["items"]["optipatcher"]["updateAvailable"])
                self.assertEqual(st2["items"]["optipatcher"]["remoteSha"], sha_new[:12])

                # 4) API failure falls back to static manifest; freshness guard suppresses false update (2026-12-04 < local 2026-12-06)
                api_mode["mode"] = "error"
                st3 = mgr.check(force=True)
                self.assertFalse(st3["items"]["optipatcher"]["updateAvailable"])
                self.assertEqual(st3["items"]["optipatcher"]["remoteUpdated"], "2026-12-04")

                # 5) Idle row "Check" forces a network re-check bypassing 6h cooldown and does NOT auto-apply when no update exists
                before_calls = len(calls)
                res_idle = mgr.apply("openrr")
                self.assertGreater(len(calls), before_calls)
                self.assertEqual(res_idle["updated"], [])
                self.assertEqual(res_idle["skipped"], ["openrr"])

                # 6) Idle optipatcher row click forces network re-check, resolves live rolling digest, downloads & verifies PE64 + SHA-256
                api_mode["mode"] = "live"
                before_calls = len(calls)
                res_op = mgr.apply("optipatcher")
                self.assertGreater(len(calls), before_calls)
                self.assertEqual(res_op["updated"], ["optipatcher"])
                self.assertEqual(res_op["status"]["items"]["optipatcher"]["localSha"], sha_new[:12])
                self.assertFalse(res_op["status"]["items"]["optipatcher"]["updateAvailable"])
                self.assertEqual(mgr.active_optipatcher_path().read_bytes(), pe64_new)

    def test_multi_source_sanitizers_selection_and_isolation(self):
        import io as _io
        import tarfile as _tf
        self.assertEqual(updates.sanitize_manifest_url(""), "")
        self.assertEqual(updates.sanitize_manifest_url("https://example.org/upd/manifest.json"), "https://example.org/upd/manifest.json")
        for bad_mf in (
            "http://example.org/manifest.json",
            "https://127.0.0.1/manifest.json",
            "https://user:pass@example.org/manifest.json",
            "https://example.org/../manifest.json",
        ):
            with self.assertRaises(ValueError):
                updates.sanitize_manifest_url(bad_mf)

        self.assertEqual(updates.sanitize_component_source("dlssnr", "gitlab"), "gitlab")
        self.assertEqual(updates.sanitize_component_source("dlssnr", "https://gitlab.com/mochizuki0323/DLSSNR-AMD.git"), "gitlab")
        self.assertEqual(updates.sanitize_component_source("dlssnr", "https://github.com/SomeFork/DLSSNR-AMD/"), "https://github.com/SomeFork/DLSSNR-AMD")
        self.assertEqual(updates.sanitize_component_source("cameraFilters", "upstream"), "upstream")
        self.assertEqual(updates.sanitize_component_source("cameraFilters", "https://github.com/D-PhoebeFOX/CameraFilters"), "upstream")
        self.assertEqual(updates.sanitize_component_source("cameraFilters", "theautomatic"), "https://github.com/TheAutomatic/CameraFilters")
        self.assertEqual(updates.sanitize_component_source("cameraFilters", "https://github.com/TheAutomatic/CameraFilters"), "https://github.com/TheAutomatic/CameraFilters")
        self.assertEqual(updates.resolve_component_repo_url("cameraFilters", "theautomatic"), "https://github.com/TheAutomatic/CameraFilters")
        with self.assertRaises(ValueError):
            updates.sanitize_component_source("openrr", "https://github.com/foo/bar")
        with self.assertRaises(ValueError):
            updates.sanitize_component_source("dlssnr", "https://example.com/foo/bar")

        # RedOtter-dlssnr-linux64-* preferred (case-insensitive), then legacy -launcher-x86_64, fallback to full; skip CJK & Windows
        ro_slim = {"name": "RedOtter-dlssnr-linux64-0.1.0m11.tar.gz", "url": "https://example.org/ro-slim.tar.gz", "sha256": ""}
        ro_slim_upper = {"name": "REDOTTER-DLSSNR-LINUX64-0.1.0m11.TAR.GZ", "url": "https://example.org/ro-slim-upper.tar.gz", "sha256": ""}
        slim = {"name": "DLSSNR-AMD-Vulkan-Linux-0.1.0-launcher-x86_64.tar.gz", "url": "https://example.org/slim.tar.gz", "sha256": ""}
        full = {"name": "DLSSNR-AMD-Vulkan-Linux-0.1.0-x86_64.tar.gz", "url": "https://example.org/full.tar.gz", "sha256": ""}
        cjk = {"name": "DLSSNR-AMD-lang-CJK-0.1.0.zip", "url": "https://example.org/cjk.zip", "sha256": ""}
        win = {"name": "DLSSNR-AMD-Vulkan-Windows-0.1.0-x86_64.zip", "url": "https://example.org/win.zip", "sha256": ""}
        i686 = {"name": "DLSSNR-AMD-Vulkan-Linux-0.1.0-i686.tar.gz", "url": "https://example.org/i686.tar.gz", "sha256": ""}
        sel_ro = updates._select_dlssnr_linux_asset([cjk, win, slim, full, ro_slim, i686], "x86_64")
        self.assertIsNotNone(sel_ro)
        self.assertEqual(sel_ro["url"], ro_slim["url"])
        self.assertTrue(sel_ro["isSlim"])
        self.assertEqual(sel_ro["fallback"], full)
        sel_ro_ci = updates._select_dlssnr_linux_asset([cjk, win, ro_slim_upper, full, i686], "x86_64")
        self.assertIsNotNone(sel_ro_ci)
        self.assertEqual(sel_ro_ci["url"], ro_slim_upper["url"])
        self.assertTrue(sel_ro_ci["isSlim"])
        self.assertEqual(sel_ro_ci["fallback"], full)
        sel_slim = updates._select_dlssnr_linux_asset([cjk, win, full, slim, i686], "x86_64")
        self.assertIsNotNone(sel_slim)
        self.assertEqual(sel_slim["url"], slim["url"])
        self.assertTrue(sel_slim["isSlim"])
        self.assertEqual(sel_slim["fallback"], full)
        sel_fallback = updates._select_dlssnr_linux_asset([cjk, win, full, i686], "x86_64")
        self.assertIsNotNone(sel_fallback)
        self.assertEqual(sel_fallback["url"], full["url"])
        self.assertFalse(sel_fallback["isSlim"])
        sel_32 = updates._select_dlssnr_linux_asset([cjk, win, ro_slim, full, slim, i686], "i686")
        self.assertIsNotNone(sel_32)
        self.assertEqual(sel_32["url"], i686["url"])

        # CameraFilters selector prefers win64/x64 zip and ignores linux/source archives
        cf_sel = updates._select_camera_filters_asset([
            {"name": "CameraFilters-v2.0.2-linux.tar.gz", "url": "https://github.com/a/b/c.tar.gz"},
            {"name": "CameraFilters-v2.0.2-win64.zip", "url": "https://github.com/a/b/cf-win64.zip"},
            {"name": "CameraFilters-source.zip", "url": "https://github.com/a/b/src.zip"},
        ])
        self.assertIsNotNone(cf_sel)
        self.assertEqual(cf_sel["url"], "https://github.com/a/b/cf-win64.zip")

        # CameraFilters 7z selector prefers win64/x64 .7z and ignores linux/source/.zip
        cf_sel7z = updates._select_camera_filters_7z_asset([
            {"name": "CameraFilters-v5.2.0-rc.1-win64.zip", "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/cf.zip"},
            {"name": "CameraFilters-v5.2.0-rc.1-linux.7z", "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/cf-linux.7z"},
            {"name": "CameraFilters-v5.2.0-rc.1-win64.7z", "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/cf-win64.7z"},
        ])
        self.assertIsNotNone(cf_sel7z)
        self.assertEqual(cf_sel7z["url"], "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/cf-win64.7z")

        if updates._find_7z_cli():
            with tempfile.TemporaryDirectory() as td7:
                t7 = Path(td7)
                src7 = t7 / "src" / "pkg"
                (src7 / "CameraFilters").mkdir(parents=True)
                (src7 / "CameraFilters.asi").write_bytes(b"ASI")
                (src7 / "CameraFilters" / "a.cfpak").write_bytes(b"CF")
                arc7 = t7 / "test.7z"
                subprocess.run([updates._find_7z_cli(), "a", "-t7z", "-bd", "-y", "--", str(arc7), "pkg"], cwd=str(t7 / "src"), check=True, stdout=subprocess.DEVNULL)
                out7 = t7 / "out"
                extracted = updates.safe_extract_7z(arc7.read_bytes(), out7, strip_single_root=True)
                self.assertEqual(sorted(extracted), ["CameraFilters.asi", "CameraFilters/a.cfpak"])
                self.assertEqual((out7 / "CameraFilters.asi").read_bytes(), b"ASI")

        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            pkg_root = d / "pkg"
            (pkg_root / "launcher" / "web").mkdir(parents=True)
            (pkg_root / "dlssnr-amd").mkdir(parents=True)
            (pkg_root / "optiscaler" / "asi").mkdir(parents=True)
            (pkg_root / "reshade").mkdir(parents=True)
            (pkg_root / "install.sh").write_text("#!/bin/sh\n", encoding="utf-8")
            (pkg_root / "VERSION").write_text("2.2.0\n", encoding="utf-8")
            (pkg_root / "OptiScaler-NR-package.json").write_text(json.dumps({
                "version": "2.2.0", "arch": "x86_64", "bits": 64,
                "upstreamVersion": "0.1.0m9", "cameraFiltersVersion": "1.1.2m1",
            }), encoding="utf-8")
            (pkg_root / "launcher" / "__main__.py").write_text("# x\n", encoding="utf-8")
            (pkg_root / "launcher" / "updates.py").write_text("# x\n", encoding="utf-8")
            (pkg_root / "launcher" / "web" / "app.js").write_text("// x\n", encoding="utf-8")

            pe_buf = bytearray(4096)
            pe_buf[0:2] = b"MZ"
            struct.pack_into("<I", pe_buf, 0x3C, 0x80)
            pe_buf[0x80:0x84] = b"PE\x00\x00"
            struct.pack_into("<HHIIIHH", pe_buf, 0x84, 0x8664, 1, 0, 0, 0, 240, 0x2002)
            struct.pack_into("<H", pe_buf, 0x98, 0x020B)
            pe64 = bytes(pe_buf)

            pkg = Package(pkg_root)
            mgr = updates.UpdateManager(d / "cache", pkg)
            # _validate_manifest accepts valid optional CameraFilters url7z + sha256_7z and drops untrusted url7z
            parsed_cf7z = mgr._validate_manifest({
                "schema": 1,
                "cameraFilters": {
                    "version": "5.2.0-rc.1",
                    "layoutSchema": 2,
                    "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.zip",
                    "sha256": "26419c5ac9f982b2f5a52af8eac3a4ee4126eb76ab191208c1fa9fddc80fdc7b",
                    "url7z": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.7z",
                    "sha256_7z": "fc674bb63ba8de9b29c387986c67d41b9c97ac9cf869abb367e173ad92e693a9",
                },
            }, updates.MANIFEST_URL)
            self.assertEqual(parsed_cf7z["cameraFilters"]["sha256_7z"], "fc674bb63ba8de9b29c387986c67d41b9c97ac9cf869abb367e173ad92e693a9")
            parsed_cf7z_bad = mgr._validate_manifest({
                "schema": 1,
                "cameraFilters": {
                    "version": "5.2.0-rc.1",
                    "layoutSchema": 2,
                    "url": "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v5.2.0-rc.1/CameraFilters-v5.2.0-rc.1-win64.zip",
                    "sha256": "26419c5ac9f982b2f5a52af8eac3a4ee4126eb76ab191208c1fa9fddc80fdc7b",
                    "url7z": "https://evil.example/cf.7z",
                    "sha256_7z": "fc674bb63ba8de9b29c387986c67d41b9c97ac9cf869abb367e173ad92e693a9",
                },
            }, updates.MANIFEST_URL)
            self.assertNotIn("url7z", parsed_cf7z_bad["cameraFilters"])
            self.assertNotIn("sha256_7z", parsed_cf7z_bad["cameraFilters"])
            tgz_buf = _io.BytesIO()
            with _tf.open(fileobj=tgz_buf, mode="w:gz") as tf:
                for rel, data in [
                    ("install.sh", b"#!/bin/sh\n"),
                    ("dlssnr-amd/shaders/a.spv", b"SPV"),
                    ("reshade/dlssnr_amd.addon64", pe64),
                    ("optiscaler/asi/dlssnr-amd.asi", pe64),
                    ("optiscaler/release/OptiScaler.dll", pe64),
                    *((rel, b"payload") for rel in updates.DLSSNR_REQUIRED_FILES),
                ]:
                    ti = _tf.TarInfo(rel)
                    ti.size = len(data)
                    tf.addfile(ti, _io.BytesIO(data))
            tgz_bytes = tgz_buf.getvalue()
            tgz_sha = hashlib.sha256(tgz_bytes).hexdigest()
            self.assertTrue(mgr._stage_dlssnr_archive(tgz_bytes, "0.1.0-hotfix", tgz_sha, "2026-12-04", source="gitlab"))
            ov = mgr.active_dlssnr_override()
            self.assertIsNotNone(ov)
            self.assertEqual(ov["version"], "0.1.0-hotfix")
            self.assertEqual(ov["source"], "gitlab")
            pointer_file = ov["path"].parent / "active.json"
            pointer = json.loads(pointer_file.read_text(encoding="utf-8"))
            legacy_pointer = dict(pointer)
            del legacy_pointer["bundledAtInstall"]
            pointer_file.write_text(json.dumps(legacy_pointer), encoding="utf-8")
            self.assertIsNotNone(mgr.active_dlssnr_override())
            mgr.sweep_stale_updates()
            self.assertIsNotNone(mgr.active_dlssnr_override())
            pointer_file.write_text(json.dumps(pointer), encoding="utf-8")
            pkg.meta["upstreamVersion"] = "0.1.0m10"
            self.assertIsNone(mgr.active_dlssnr_override())
            pkg.meta["upstreamVersion"] = "0.1.0m9"

            # Dual-repo (dlss-5-amd-project + RedOtter) and dual-archive transition allowlist
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/TheAutomatic/dlss-5-amd-project/releases/download/v2.3.5/OptiScalerNR-Launcher-Update-Linux.tar.gz",
            ))
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/OptiScalerNR-Launcher-Update-Linux.tar.gz",
            ))
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Linux.tar.gz",
            ))
            self.assertFalse(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/TheAutomatic/OtherRepo/releases/download/v2.4.0/RedOtter-Launcher-Update-Linux.tar.gz",
            ))
            self.assertFalse(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/evil/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Linux.tar.gz",
            ))
            self.assertFalse(updates._is_allowed_manifest_target_url(
                "launcherArchive",
                "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/Other.tar.gz",
            ))
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "launcherOverrides",
                "https://raw.githubusercontent.com/TheAutomatic/RedOtter/v2.0/assets/compatibility/launcher-overrides.json",
            ))
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "presetsOverlay",
                "https://raw.githubusercontent.com/TheAutomatic/RedOtter/v2.0/assets/updates/presets-overlay.json",
            ))
            self.assertTrue(updates._is_allowed_manifest_target_url(
                "launcher",
                "https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0",
            ))
            self.assertFalse(updates._is_allowed_manifest_target_url(
                "launcherOverrides",
                "https://raw.githubusercontent.com/evil/RedOtter/v2.0/assets/compatibility/launcher-overrides.json",
            ))
            self.assertEqual(
                updates._extract_launcher_tag_from_location("https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/v2.3.5"),
                "v2.3.5",
            )
            self.assertEqual(
                updates._extract_launcher_tag_from_location("https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0"),
                "v2.4.0",
            )
            self.assertIsNone(
                updates._extract_launcher_tag_from_location("https://github.com/evil/RedOtter/releases/tag/v2.4.0")
            )
            self.assertTrue(updates._is_allowed_launcher_latest_redirect("https://github.com/TheAutomatic/RedOtter/releases/latest"))
            self.assertFalse(updates._is_allowed_launcher_latest_redirect("https://github.com/evil/RedOtter/releases/latest"))

            # Official manifest accepts RedOtter release tag URL and new archive name
            renamed_doc = mgr._validate_manifest({
                "schema": 1,
                "launcher": {
                    "stable": {
                        "version": "2.4.0",
                        "tag": "v2.4.0",
                        "url": "https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0",
                        "linuxUpdateUrl": "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Linux.tar.gz",
                        "linuxUpdateSha256": "c" * 64,
                    }
                },
            })
            self.assertEqual(renamed_doc["launcher"]["stable"]["url"], "https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0")
            self.assertEqual(
                renamed_doc["launcher"]["stable"]["linuxUpdateUrl"],
                "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Linux.tar.gz",
            )

            # Custom manifest disables in-app launcher self-update even if linuxUpdateUrl is present
            mgr.set_sources("https://community.example.org/manifest.json", {"dlssnr": "gitlab"})
            custom_doc = mgr._validate_manifest({
                "schema": 1,
                "launcher": {
                    "stable": {
                        "version": "9.9.9",
                        "tag": "v9.9.9",
                        "url": "https://community.example.org/releases/v9.9.9",
                        "linuxUpdateUrl": "https://community.example.org/OptiScalerNR-Launcher-Update-Linux.tar.gz",
                        "linuxUpdateSha256": "a" * 64,
                    }
                },
            }, "https://community.example.org/manifest.json")
            self.assertNotIn("linuxUpdateUrl", custom_doc["launcher"]["stable"])
            mgr._state["manifest"] = custom_doc
            mgr._state["checkedAt"] = 1796350000
            st = mgr.status(include_prerelease=True)
            self.assertFalse(st["launcher"]["canSelfUpdate"])
            self.assertEqual(st["configuredManifestUrl"], "https://community.example.org/manifest.json")
            self.assertEqual(st["items"]["dlssnr"]["activeSource"], "gitlab")
            with self.assertRaises(ValueError):
                mgr.self_update_launcher(include_prerelease=True)

            # Custom manifest never leaks dlssnr.source from remote JSON
            no_leak_doc = mgr._validate_manifest({
                "schema": 1,
                "dlssnr": {
                    "version": "0.1.0-hotfix",
                    "source": "arbitrary-remote-tag",
                    "linux64Url": "https://community.example.org/dlssnr.tar.gz",
                    "linux64Sha256": "b" * 64,
                },
            }, "https://community.example.org/manifest.json")
            self.assertNotIn("source", no_leak_doc["dlssnr"])

            # Restart preserves cache & ETag when sources match; switching back to default clears ETag/checkedAt
            persist_cache = d / "persist-cache"
            (persist_cache).mkdir(parents=True)
            (persist_cache / "updates-state.json").write_text(json.dumps({
                "directMetadata": True,
                "checkedAt": 1796350000,
                "lastStatus": "ok",
                "manifestEtag": 'W/"etag-1"',
                "sourceManifestUrl": "",
                "sourceDlssnr": "gitlab",
                "sourceCameraFilters": "",
                "manifest": {"schema": 1, "launcher": {}},
            }), encoding="utf-8")
            mgr2 = updates.UpdateManager(persist_cache, pkg)
            mgr2.set_sources("", {"dlssnr": "gitlab", "cameraFilters": ""})
            self.assertEqual(mgr2._state["checkedAt"], 1796350000)
            self.assertEqual(mgr2._state["manifestEtag"], 'W/"etag-1"')
            mgr2.set_sources("", {"dlssnr": "", "cameraFilters": ""})
            self.assertEqual(mgr2._state["checkedAt"], 0)
            self.assertEqual(mgr2._state["manifestEtag"], "")

            # sweep_stale_updates removes orphan staging, non-active old dirs, and superseded <= bundled dirs,
            # while preserving active custom-source dirs
            sweep_cache = d / "sweep-cache"
            keep_sha = "1" * 12
            stale_sha = "2" * 12
            obs_sha = "3" * 12
            dnr_root = sweep_cache / "updates" / "dlssnr"
            (dnr_root / ".stage-deadbeef").mkdir(parents=True)
            (dnr_root / stale_sha).mkdir(parents=True)
            (dnr_root / keep_sha).mkdir(parents=True)
            (dnr_root / "active.json").write_text(json.dumps({
                "dir": keep_sha,
                "version": "0.1.0-hotfix",
                "sha256": "a" * 64,
                "source": "gitlab",
                "bundledAtInstall": "0.1.0m9",
            }), encoding="utf-8")
            orr_root = sweep_cache / "updates" / "openrr"
            (orr_root / obs_sha).mkdir(parents=True)
            (orr_root / "active.json").write_text(json.dumps({
                "dir": obs_sha,
                "version": "0.1.0",
                "sha256": "b" * 64,
            }), encoding="utf-8")
            pkg.meta["openrrVersion"] = "0.1.7.1plus6"
            mgr3 = updates.UpdateManager(sweep_cache, pkg)
            self.assertFalse((dnr_root / ".stage-deadbeef").exists())
            self.assertFalse((dnr_root / stale_sha).exists())
            self.assertTrue((dnr_root / keep_sha).exists())
            self.assertFalse(orr_root.exists())
            # Also verify idempotent re-run returns 0
            self.assertEqual(mgr3.sweep_stale_updates(), 0)


class TestLegacyModelMigration(unittest.TestCase):
    def test_only_nr_install_migrates_package_models(self):
        # This regression targets RedOtter's repository-only shell installer.
        # Packaged builds ship the unchanged upstream DLSSNR-AMD install.sh,
        # which has a different CLI and is exercised by E2E.test_packages.
        source = HERE.parents[1] / "install" / "install.sh"
        if HERE.parent.name != "linux" or HERE.parents[1].name != "tools" or not source.is_file():
            self.skipTest("Repository installer unavailable in packaged build")
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            pkg, game = root / "pkg", root / "game"
            old = pkg / "dlssnr-amd/CC_SMALL_FP8.bin"
            new = pkg / "components/dlssnr" / old.relative_to(pkg)
            data = b"test model"
            old.parent.mkdir(parents=True)
            new.parent.mkdir(parents=True)
            old.write_bytes(data)
            game.mkdir()
            (pkg / "OptiScaler").mkdir()
            (pkg / "OptiScaler.dll").write_bytes(b"proxy fixture")
            (pkg / "OptiScaler.ini").write_text("[Plugins]\n")
            (new.parent.parent / "dlssnr-amd-optiscaler.ini").write_text("[Network]\n")
            # Only pin our fixture hash in the disposable copy, like the package E2E.
            script = pkg / "install.sh"
            script.write_text(re.sub(r'^small_sha256="[0-9a-f]{64}"$',
                                     'small_sha256="' + hashlib.sha256(data).hexdigest() + '"',
                                     source.read_text(encoding="utf-8"), flags=re.M), encoding="utf-8")
            base = [str(game), "install", "--openrr", "off", "--optipatcher", "off",
                    "--proxy", "dxgi.dll", "--no-renodx", "--model", "CC_SMALL_FP8"]
            for args, migrate in ((["--help"], False), ([str(game), "logs"], False),
                                  ([str(game), "uninstall"], False), (base + ["--nr", "off"], False),
                                  (base + ["--nr", "on"], True)):
                with self.subTest(args=args):
                    result = subprocess.run(["bash", str(script), *args], env={**os.environ, "HOME": tmp},
                                            stdin=subprocess.DEVNULL, capture_output=True, timeout=60)
                    self.assertEqual(result.returncode, 0, result.stderr)
                    self.assertEqual((new if migrate else old).read_bytes(), data)
                    self.assertFalse((old if migrate else new).exists())


class TestDesktopEntry(unittest.TestCase):
    def test_install_remove(self):
        with tempfile.TemporaryDirectory() as td:
            old = os.environ.get("XDG_DATA_HOME")
            os.environ["XDG_DATA_HOME"] = td
            try:
                entry = write(Path(td) / "pkg dir" / "Opti$Scaler" / "OptiScalerNR-Launcher.sh")
                path = desktop.install_desktop(entry, HERE / "web" / "icon.svg", "1.0", "x86_64")
                text = path.read_text()
                self.assertIn('Exec="%s"' % str(entry).replace("$", "\\$"), text)
                self.assertTrue((Path(td) / "icons/hicolor/scalable/apps/optiscaler-nr-launcher.svg").is_file())
                self.assertEqual(len(desktop.remove_desktop()), 2)
            finally:
                if old is None:
                    os.environ.pop("XDG_DATA_HOME", None)
                else:
                    os.environ["XDG_DATA_HOME"] = old


# ------------------------------------------------------------------------------------------------
# end-to-end against real packages
# ------------------------------------------------------------------------------------------------
def hardlink_copy(src: Path, dst: Path) -> None:
    def link(s, d):
        try:
            os.link(s, d)
        except OSError:
            shutil.copy2(s, d)
    shutil.copytree(str(src), str(dst), symlinks=True, copy_function=link)


def replace_file(path: Path, data: bytes, mode: int = 0o755) -> None:
    """Never write through a hard link: unlink first so the original package stays untouched."""
    path.unlink()
    path.write_bytes(data)
    path.chmod(mode)


class TestAddons(unittest.TestCase):
    def test_pe64_and_extract_dlssd(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            pe64 = make_pe(d / "nvngx_dlssd.dll", 64, 4096)
            pe32 = make_pe(d / "bad32.dll", 32, 4096)
            self.assertTrue(addons.is_pe64_file(pe64))
            self.assertFalse(addons.is_pe64_file(pe32))

            out1 = d / "out1" / "nvngx_dlssd.dll"
            addons.extract_dlssd(pe64, out1)
            self.assertTrue(addons.is_pe64_file(out1))

            zp = d / "pack.zip"
            with zipfile.ZipFile(zp, "w") as z:
                z.writestr("sub/nvngx_dlssd.dll", pe64.read_bytes())
            out2 = d / "out2" / "nvngx_dlssd.dll"
            addons.extract_dlssd(zp, out2)
            self.assertEqual(out2.read_bytes(), pe64.read_bytes())

            with self.assertRaises(ValueError):
                addons.extract_dlssd(pe32, d / "out3" / "nvngx_dlssd.dll")

    def test_patch_optiscaler_ini(self):
        with tempfile.TemporaryDirectory() as td:
            ini = Path(td) / "OptiScaler.ini"
            ini.write_bytes(
                b"[Plugins]\r\nLoadAsiPlugins=auto\r\n"
                b"[Libraries]\r\nNvngxPath=OptiScaler\\plugins\\openrr-ngx-host.dll\r\n"
                b"[Menu]\r\nFGShortcutKey=auto\r\nUseHQFont=auto\r\nFontSize=auto\r\nTTFFontPath=auto\r\n"
                b"[Spoofing]\r\nDxgi=auto\r\nVulkan=auto\r\n"
            )
            font_path = r"Z:\games\test\openrr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf"
            addons.patch_optiscaler_ini(
                ini, want_nr=True, want_openrr=True, openrr_spoof="full", cjk_font_path=font_path
            )
            raw = ini.read_bytes().decode("utf-8")
            self.assertIn("\r\n", raw)
            self.assertEqual(library.ini_value(raw, "Plugins", "LoadAsiPlugins"), "true")
            self.assertEqual(library.ini_value(raw, "Libraries", "NvngxPath"), "auto")
            self.assertEqual(library.ini_value(raw, "Menu", "FGShortcutKey"), "-1")
            self.assertEqual(library.ini_value(raw, "Menu", "UseHQFont"), "true")
            self.assertEqual(library.ini_value(raw, "Menu", "TTFFontPath"), font_path)
            self.assertEqual(library.ini_value(raw, "Menu", "FontSize"), "16")
            self.assertEqual(library.ini_value(raw, "Spoofing", "Dxgi"), "true")
            self.assertEqual(library.ini_value(raw, "Spoofing", "Vulkan"), "true")
            self.assertEqual(library.ini_value(raw, "Spoofing", "VulkanExtensionSpoofing"), "true")

            # Custom user font and custom FontSize must not be overwritten.
            ini.write_bytes(
                b"[Menu]\nUseHQFont=true\nFontSize=20\nTTFFontPath=C:\\Windows\\Fonts\\msyh.ttc\n"
                b"[Spoofing]\nDxgi=true\nVulkan=true\nVulkanExtensionSpoofing=true\n"
            )
            addons.patch_optiscaler_ini(
                ini, want_nr=False, want_openrr=True, openrr_spoof="auto", cjk_font_path=font_path
            )
            raw2 = ini.read_bytes().decode("utf-8")
            self.assertEqual(library.ini_value(raw2, "Spoofing", "Dxgi"), "auto")
            self.assertEqual(library.ini_value(raw2, "Spoofing", "Vulkan"), "true")
            self.assertEqual(library.ini_value(raw2, "Spoofing", "VulkanExtensionSpoofing"), "true")
            self.assertEqual(library.ini_value(raw2, "Menu", "TTFFontPath"), r"C:\Windows\Fonts\msyh.ttc")
            self.assertEqual(library.ini_value(raw2, "Menu", "FontSize"), "20")

            addons.patch_optiscaler_ini(
                ini, want_nr=True, want_openrr=False, prior_openrr=True, cjk_font_path=font_path
            )
            raw3 = ini.read_bytes().decode("utf-8")
            self.assertEqual(library.ini_value(raw3, "Spoofing", "Dxgi"), "auto")
            self.assertEqual(library.ini_value(raw3, "Spoofing", "Vulkan"), "auto")
            self.assertEqual(library.ini_value(raw3, "Spoofing", "VulkanExtensionSpoofing"), "auto")

            # Dangling RedOtter-managed TTFFontPath must be repaired when another CJK font is active,
            # and reset to auto when no CJK font plugin is active (prevents OptiScaler ImGui assert).
            ini.write_bytes(
                b"[Menu]\nUseHQFont=true\nFontSize=16\n"
                b"TTFFontPath=Z:\\nonexistent\\game\\OtterRR\\lang\\fonts\\NotoSansCJKsc-Regular.ttf\n"
            )
            addons.patch_optiscaler_ini(ini, want_nr=True, want_openrr=False, cjk_font_path=None)
            raw_reset = ini.read_bytes().decode("utf-8")
            self.assertEqual(library.ini_value(raw_reset, "Menu", "TTFFontPath"), "auto")

            ini.write_bytes(
                b"[Menu]\nUseHQFont=true\nFontSize=16\n"
                b"TTFFontPath=Z:\\DeletedGame\\openrr-amd\\lang\\fonts\\NotoSansCJKsc-Regular.ttf\n"
            )
            new_font = r"Z:\games\test\dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf"
            addons.patch_optiscaler_ini(ini, want_nr=True, want_openrr=False, cjk_font_path=new_font)
            raw_repaired = ini.read_bytes().decode("utf-8")
            self.assertEqual(library.ini_value(raw_repaired, "Menu", "TTFFontPath"), new_font)

            # Non-Z: Wine drive path matching a RedOtter-managed folder name must be preserved
            # (cannot verify Wine dosdevices mappings from Linux without risking user overrides).
            wine_d_font = r"D:\Game\OptiScaler\fonts\custom.ttf"
            ini.write_bytes(("[Menu]\nUseHQFont=true\nTTFFontPath=" + wine_d_font + "\n").encode("utf-8"))
            addons.patch_optiscaler_ini(ini, want_nr=True, want_openrr=False, cjk_font_path=None)
            self.assertEqual(library.ini_value(ini.read_text(encoding="utf-8"), "Menu", "TTFFontPath"), wine_d_font)
            addons.patch_optiscaler_ini(ini, want_nr=True, want_openrr=False, cjk_font_path=new_font)
            self.assertEqual(library.ini_value(ini.read_text(encoding="utf-8"), "Menu", "TTFFontPath"), wine_d_font)

            # Existing real file via Z: path must be preserved even when cjk_font_path is None.
            real_font = Path(td) / "custom-user.ttf"
            real_font.write_bytes(b"TTF")
            wine_real = "Z:" + str(real_font.resolve()).replace("/", "\\")
            ini.write_text("[Menu]\nUseHQFont=true\nTTFFontPath=" + wine_real + "\n", encoding="utf-8")
            addons.patch_optiscaler_ini(ini, want_nr=True, want_openrr=False, cjk_font_path=None)
            self.assertEqual(library.ini_value(ini.read_text(encoding="utf-8"), "Menu", "TTFFontPath"), wine_real)

            # Chinese users get zh-CN in both plugin INIs; English users keep defaults.
            game = Path(td) / "game"
            (game / "dlssnr-amd").mkdir(parents=True)
            (game / "dlssnr-amd.ini").write_text("[NRControl]\nLanguage =\n", encoding="utf-8")
            (game / "openrr-amd.ini").write_text("[OpenRR]\nEnabled = true\n", encoding="utf-8")
            addons.apply_plugin_language(game, lang="en", want_nr=True, want_openrr=True)
            self.assertEqual(library.ini_value((game / "dlssnr-amd.ini").read_text(encoding="utf-8"), "NRControl", "Language"), "")
            self.assertIsNone(library.ini_value((game / "openrr-amd.ini").read_text(encoding="utf-8"), "OpenRR", "Language"))
            addons.apply_plugin_language(game, lang="zh", want_nr=True, want_openrr=True)
            self.assertEqual(library.ini_value((game / "dlssnr-amd.ini").read_text(encoding="utf-8"), "NRControl", "Language"), "zh-CN")
            self.assertEqual(library.ini_value((game / "openrr-amd.ini").read_text(encoding="utf-8"), "OpenRR", "Language"), "zh-CN")

    def test_openrr_vulkan_auto_exemption(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            ini = root / "OptiScaler.ini"
            ini.write_bytes(b"[Spoofing]\nDxgi=true\nVulkan=true\nVulkanExtensionSpoofing=auto\n")

            # auto + vulkan_auto=True -> Dxgi=auto, Vulkan=auto, VulkanExtensionSpoofing=true
            addons.patch_optiscaler_ini(
                ini, want_nr=False, want_openrr=True, openrr_spoof="auto", vulkan_auto=True
            )
            raw = ini.read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(raw, "Spoofing", "Dxgi"), "auto")
            self.assertEqual(library.ini_value(raw, "Spoofing", "Vulkan"), "auto")
            self.assertEqual(library.ini_value(raw, "Spoofing", "VulkanExtensionSpoofing"), "true")

            # full overrides vulkan_auto=True -> Dxgi=true, Vulkan=true, VulkanExtensionSpoofing=true
            addons.patch_optiscaler_ini(
                ini, want_nr=False, want_openrr=True, openrr_spoof="full", vulkan_auto=True
            )
            raw_full = ini.read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(raw_full, "Spoofing", "Dxgi"), "true")
            self.assertEqual(library.ini_value(raw_full, "Spoofing", "Vulkan"), "true")
            self.assertEqual(library.ini_value(raw_full, "Spoofing", "VulkanExtensionSpoofing"), "true")

            # Repo launcher-overrides.json lists TheGreatCircle.exe & DOOMTheDarkAges.exe
            exes = addons.load_openrr_vulkan_auto_exes()
            self.assertIn("TheGreatCircle.exe", exes)
            self.assertIn("DOOMTheDarkAges.exe", exes)

            # Case-insensitive detection in game_dir
            g_indiana = root / "Indiana"
            g_indiana.mkdir()
            (g_indiana / "thegreatcircle.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_vulkan_auto_exempt_exe(g_indiana), "thegreatcircle.exe")

            g_doom = root / "DOOM"
            g_doom.mkdir()
            (g_doom / "DOOMTheDarkAges.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_vulkan_auto_exempt_exe(g_doom), "DOOMTheDarkAges.exe")

            g_other = root / "Other"
            g_other.mkdir()
            (g_other / "Cyberpunk2077.exe").write_bytes(b"MZ")
            self.assertIsNone(addons.find_openrr_vulkan_auto_exempt_exe(g_other))

            # Package-bundled launcher-overrides.json takes precedence over repo/defaults
            pkg_root = root / "pkg"
            pkg_root.mkdir()
            (pkg_root / "launcher-overrides.json").write_text(
                json.dumps({"schema": 1, "revision": 2026120301, "openRrVulkanAutoExes": ["CustomIdTech.exe"]}),
                encoding="utf-8",
            )
            (g_other / "CustomIdTech.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_vulkan_auto_exempt_exe(g_other, pkg_root), "CustomIdTech.exe")
            self.assertIsNone(addons.find_openrr_vulkan_auto_exempt_exe(g_doom, pkg_root))

            # End-to-end apply_optiscaler_addons: exempted game gets Vulkan=auto under auto, Vulkan=true under full
            fake_pkg_root = root / "fake_pkg"
            (fake_pkg_root / "optiscaler" / "asi").mkdir(parents=True)
            (fake_pkg_root / "optiscaler" / "asi" / "openrr-amd.asi").write_bytes(b"OPENRR")
            (fake_pkg_root / "openrr-amd" / "shaders").mkdir(parents=True)
            (fake_pkg_root / "openrr-amd" / "shaders" / "ae.spv").write_bytes(b"SPV")
            (fake_pkg_root / "openrr-amd.ini").write_text("[OpenRR]\nEnabled = true\n", encoding="utf-8")
            here = Path(__file__).resolve()
            overrides_candidates = [here.parents[1] / "launcher-overrides.json"]
            if len(here.parents) > 3:
                overrides_candidates.append(here.parents[3] / "assets" / "compatibility" / "launcher-overrides.json")
            overrides_src = next((p for p in overrides_candidates if p.is_file()), None)
            self.assertIsNotNone(overrides_src, "launcher-overrides.json not found in package or repo checkout")
            (fake_pkg_root / "launcher-overrides.json").write_text(
                overrides_src.read_text(encoding="utf-8"),
                encoding="utf-8",
            )
            pkg = Package(fake_pkg_root)
            (g_doom / "OptiScaler" / "plugins").mkdir(parents=True)
            (g_doom / "OptiScaler.ini").write_text(
                "[Plugins]\nLoadAsiPlugins=auto\n[Spoofing]\nDxgi=auto\nVulkan=auto\nVulkanExtensionSpoofing=auto\n",
                encoding="utf-8",
            )
            logs = []
            rc = addons.apply_optiscaler_addons(
                pkg, g_doom, want_nr=False, want_openrr=True, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None, log=lambda s, m: logs.append(m),
            )
            self.assertEqual(rc, 0)
            doom_ini = (g_doom / "OptiScaler.ini").read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(doom_ini, "Spoofing", "Dxgi"), "auto")
            self.assertEqual(library.ini_value(doom_ini, "Spoofing", "Vulkan"), "auto")
            self.assertEqual(library.ini_value(doom_ini, "Spoofing", "VulkanExtensionSpoofing"), "true")
            self.assertTrue(any("DOOMTheDarkAges.exe" in ln for ln in logs))

            rc_full = addons.apply_optiscaler_addons(
                pkg, g_doom, want_nr=False, want_openrr=True, openrr_spoof="full",
                want_optipatcher=False, dlssd_path=None, log=lambda s, m: None,
            )
            self.assertEqual(rc_full, 0)
            doom_ini_full = (g_doom / "OptiScaler.ini").read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(doom_ini_full, "Spoofing", "Dxgi"), "true")
            self.assertEqual(library.ini_value(doom_ini_full, "Spoofing", "Vulkan"), "true")
            self.assertEqual(library.ini_value(doom_ini_full, "Spoofing", "VulkanExtensionSpoofing"), "true")

    def test_openrr_full_spoof_default(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            exes = addons.load_openrr_full_spoof_exes()
            self.assertIn("CrimsonDesert.exe", exes)

            g_cd = root / "CrimsonDesert"
            g_cd.mkdir()
            (g_cd / "CrimsonDesert.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_full_spoof_exe(g_cd), "CrimsonDesert.exe")

            g_cd_lower = root / "CrimsonDesertLower"
            g_cd_lower.mkdir()
            (g_cd_lower / "crimsondesert.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_full_spoof_exe(g_cd_lower), "crimsondesert.exe")

            g_other = root / "Other"
            g_other.mkdir()
            (g_other / "Cyberpunk2077.exe").write_bytes(b"MZ")
            self.assertIsNone(addons.find_openrr_full_spoof_exe(g_other))

            # Fast-path via exe_name skips directory scanning.
            self.assertEqual(
                addons.find_openrr_full_spoof_exe(None, exe_name="crimsondesert.exe"),
                "crimsondesert.exe",
            )
            self.assertIsNone(
                addons.find_openrr_full_spoof_exe(g_cd, exe_name="Cyberpunk2077.exe"),
            )

            # Package-bundled launcher-overrides.json takes precedence (including explicit empty list).
            pkg_root = root / "pkg"
            pkg_root.mkdir()
            (pkg_root / "launcher-overrides.json").write_text(
                json.dumps({"schema": 1, "revision": 2026122301, "openRrFullSpoofExes": ["CustomSpoofGame.exe"]}),
                encoding="utf-8",
            )
            (g_other / "CustomSpoofGame.exe").write_bytes(b"MZ")
            self.assertEqual(addons.find_openrr_full_spoof_exe(g_other, pkg_root), "CustomSpoofGame.exe")
            self.assertIsNone(addons.find_openrr_full_spoof_exe(g_cd, pkg_root))

            (pkg_root / "launcher-overrides.json").write_text(
                json.dumps({"schema": 1, "revision": 2026122302, "openRrFullSpoofExes": []}),
                encoding="utf-8",
            )
            self.assertIsNone(addons.find_openrr_full_spoof_exe(g_other, pkg_root))
            self.assertIsNone(addons.find_openrr_full_spoof_exe(g_cd, pkg_root))

            # server.App.public_game exposes defaultOpenrrSpoof for the web UI.
            app = App(Package(None), State(root / "state.json"), home=root)
            self.assertEqual(
                app.public_game({
                    "id": "steam:1", "source": "steam", "name": "Crimson Desert",
                    "folder": str(g_cd), "installDir": str(g_cd), "exe": "CrimsonDesert.exe",
                    "status": {"installed": False, "openrr": False, "openrrSpoof": "auto"},
                })["defaultOpenrrSpoof"],
                "full",
            )
            self.assertEqual(
                app.public_game({
                    "id": "steam:2", "source": "steam", "name": "Cyberpunk 2077",
                    "folder": str(g_other), "installDir": str(g_other), "exe": "Cyberpunk2077.exe",
                    "status": {"installed": False, "openrr": False, "openrrSpoof": "auto"},
                })["defaultOpenrrSpoof"],
                "auto",
            )
            # Fallback to folder scan when exe is absent.
            self.assertEqual(
                app.public_game({
                    "id": "steam:3", "source": "steam", "name": "Crimson Desert",
                    "folder": str(g_cd), "installDir": str(g_cd),
                    "status": {"installed": False, "openrr": False, "openrrSpoof": "auto"},
                })["defaultOpenrrSpoof"],
                "full",
            )

    def test_has_native_dlssd_ignores_plugin_dirs(self):
        with tempfile.TemporaryDirectory() as td:
            game = Path(td) / "Game"
            make_pe(game / "openrr-amd" / "nvngx_dlssd.dll", 64)
            make_pe(game / "OtterRR" / "nvngx_dlssd.dll", 64)
            make_pe(game / "opensr-amd" / "nvngx_dlssd.dll", 64)
            self.assertFalse(library.has_native_dlssd(game))
            make_pe(game / "Plugins" / "x86_64" / "nvngx_dlssd.dll", 64)
            self.assertTrue(library.has_native_dlssd(game))

    def test_otterrr_v2_upgrade_cleans_legacy_openrr_and_preserves_ini(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "pkg"
            game = Path(td) / "game"
            (root / "optiscaler" / "asi").mkdir(parents=True)
            (root / "optiscaler" / "asi" / "OtterRR.asi").write_bytes(b"OTTER_ASI")
            (root / "OtterRR" / "shaders").mkdir(parents=True)
            (root / "OtterRR" / "shaders" / "ae.spv").write_bytes(b"SPV2")
            (root / "OtterRR" / "lang").mkdir(parents=True)
            (root / "OtterRR" / "lang" / "zh-CN.txt").write_text("zh", encoding="utf-8")
            (root / "OtterRR" / "patches").mkdir(parents=True)
            (root / "OtterRR" / "patches" / "q3c.onrwdiff").write_bytes(b"PATCH")
            (root / "OtterRR.ini").write_text("[OtterRR]\nEnabled = true\nLanguage = English\n", encoding="utf-8")
            (root / "dlssnr-amd" / "lang" / "fonts").mkdir(parents=True)
            (root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf").write_bytes(b"FONT")

            # Legacy v1 OpenRR installation in game directory
            (game / "OptiScaler" / "plugins").mkdir(parents=True)
            (game / "OptiScaler" / "plugins" / "openrr-amd.asi").write_bytes(b"OLD_OPENRR")
            (game / "openrr-amd" / "shaders").mkdir(parents=True)
            (game / "openrr-amd" / "shaders" / "old.spv").write_bytes(b"OLD")
            make_pe(game / "openrr-amd" / "nvngx_dlssd.dll", 64, 4096)
            (game / "openrr-amd.ini").write_text("[OpenRR]\nUserKey = 42\nLanguage = English\n", encoding="utf-8")
            (game / "OptiScaler.ini").write_text(
                "[Plugins]\nLoadAsiPlugins=auto\n"
                "[Menu]\nUseHQFont=true\nFontSize=16\nTTFFontPath=openrr-amd\\lang\\fonts\\NotoSansCJKsc-Regular.ttf\n"
                "[Spoofing]\nDxgi=auto\nVulkan=auto\nVulkanExtensionSpoofing=auto\n",
                encoding="utf-8",
            )

            pkg = Package(root)
            self.assertTrue(pkg.has_openrr)
            self.assertTrue(pkg.openrr_is_v2)
            logs = []
            rc = addons.apply_optiscaler_addons(
                pkg, game, want_nr=False, want_openrr=True, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None, log=lambda s, m: logs.append((s, m)), lang="zh",
            )
            self.assertEqual(rc, 0, logs)
            self.assertTrue((game / "OptiScaler" / "plugins" / "OtterRR.asi").is_file())
            self.assertFalse((game / "OptiScaler" / "plugins" / "openrr-amd.asi").exists())
            self.assertFalse((game / "openrr-amd").exists())
            self.assertTrue((game / "OtterRR" / "shaders" / "ae.spv").is_file())
            self.assertTrue((game / "OtterRR" / "patches" / "q3c.onrwdiff").is_file())
            self.assertTrue((game / "OtterRR" / "nvngx_dlssd.dll").is_file())
            self.assertTrue((game / "OtterRR" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf").is_file())
            # Existing legacy openrr-amd.ini preserved (not shadowed by a fresh OtterRR.ini) and language updated
            self.assertFalse((game / "OtterRR.ini").exists())
            legacy_ini = (game / "openrr-amd.ini").read_text(encoding="utf-8")
            self.assertIn("UserKey = 42", legacy_ini)
            self.assertIn("Language = zh-CN", legacy_ini)
            # Stale OptiScaler.ini TTFFontPath refreshed from openrr-amd\... to OtterRR\...
            opti_ini = (game / "OptiScaler.ini").read_text(encoding="utf-8")
            ttf_val = library.ini_value(opti_ini, "Menu", "TTFFontPath") or ""
            self.assertTrue(ttf_val.endswith("\\OtterRR\\lang\\fonts\\NotoSansCJKsc-Regular.ttf"), ttf_val)
            self.assertNotIn("openrr-amd", ttf_val.lower())
            self.assertTrue(library.detect_install(game)["openrr"])

    def test_manifest_tracked_v1_to_v2_upgrade_preserves_dlssd_and_ini(self):
        with tempfile.TemporaryDirectory() as td:
            t = Path(td)
            pkg_root = t / "pkg"
            (pkg_root / "optiscaler" / "release" / "OptiScaler").mkdir(parents=True)
            (pkg_root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (pkg_root / "optiscaler" / "release" / "OptiScaler.ini").write_text(
                "[Plugins]\nLoadAsiPlugins=auto\n[Menu]\nUseHQFont=auto\nFontSize=auto\nTTFFontPath=auto\n"
                "[Spoofing]\nDxgi=auto\nVulkan=auto\nVulkanExtensionSpoofing=auto\n",
                encoding="utf-8",
            )
            (pkg_root / "optiscaler" / "asi").mkdir(parents=True)
            make_pe(pkg_root / "optiscaler" / "asi" / "OtterRR.asi", 64, 4096)
            (pkg_root / "OtterRR" / "shaders").mkdir(parents=True)
            (pkg_root / "OtterRR" / "shaders" / "ae.spv").write_bytes(b"SPV2")
            (pkg_root / "OtterRR" / "lang").mkdir(parents=True)
            (pkg_root / "OtterRR" / "lang" / "zh-CN.txt").write_text("zh", encoding="utf-8")
            (pkg_root / "OtterRR.ini").write_text("[OtterRR]\nEnabled = true\n", encoding="utf-8")
            (pkg_root / "dlssnr-amd" / "lang" / "fonts").mkdir(parents=True)
            (pkg_root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf").write_bytes(b"FONT")
            (pkg_root / "reshade").mkdir(parents=True)
            (pkg_root / "reshade" / "dlssnr_amd.addon64").write_bytes(b"ADDON64")
            (pkg_root / "rtx-remix-mc").mkdir(parents=True)
            make_pe(pkg_root / "rtx-remix-mc" / "remixbridge.dll", 64, 4096)
            # Fake install.sh whose `remove` wipes manifest-recorded files & dirs (just like real install.sh remove)
            install_sh = pkg_root / "install.sh"
            install_sh.write_text(
                "#!/usr/bin/env bash\n"
                "set -euo pipefail\n"
                "game=\"$1\"; action=\"${2:-}\"\n"
                "if [[ \"$action\" == \"remove\" && -f \"$game/dlssnr-amd-install.txt\" ]]; then\n"
                "  rm -rf -- \"$game/openrr-amd\" \"$game/OtterRR\" \"$game/openrr-amd.ini\" \"$game/OtterRR.ini\" \\\n"
                "            \"$game/OptiScaler\" \"$game/dxgi.dll\" \"$game/OptiScaler.dll\" \"$game/OptiScaler.ini\" \\\n"
                "            \"$game/dlssnr-amd-install.txt\"\n"
                "fi\n",
                encoding="utf-8",
            )
            install_sh.chmod(0o755)

            home = t / "home"
            home.mkdir()
            game = home / "GameV1"
            make_pe(game / "Game.exe", 64, 4096)
            (game / "OptiScaler" / "plugins").mkdir(parents=True)
            (game / "OptiScaler" / "plugins" / "openrr-amd.asi").write_bytes(b"OLD_ASI")
            dlssd_file = make_pe(game / "openrr-amd" / "nvngx_dlssd.dll", 64, 4096)
            dlssd_orig = dlssd_file.read_bytes() + b"DLSSD_V1_MIGRATE"
            dlssd_file.write_bytes(dlssd_orig)
            (game / "openrr-amd.ini").write_text("[OpenRR]\nUserCustom = 777\n", encoding="utf-8")
            (game / addons.MANIFEST).write_text(
                "# format=v2-per-file\nF dlssnr-amd-install.txt\nF OptiScaler/plugins/openrr-amd.asi\n"
                "F openrr-amd/nvngx_dlssd.dll\nD openrr-amd\nF openrr-amd.ini\n",
                encoding="utf-8",
            )

            # 1) OptiScaler GUI API route upgrades manifest-tracked v1 -> v2 (no package-cached nvngx_dlssd.dll!)
            fx = ServerFixture(pkg_root, home, t / "cfg" / "launcher.json")
            try:
                c = fx.client
                st, r = c.call("/api/library/add", {"path": str(game)})
                self.assertEqual(st, 200, r)
                gid = r["id"]
                st, r = c.call("/api/install", {
                    "id": gid, "route": "optiscaler", "nr": False, "openrr": True, "openrrSpoof": "auto",
                })
                self.assertEqual(st, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job)
                self.assertTrue((game / "OptiScaler" / "plugins" / "OtterRR.asi").is_file())
                self.assertFalse((game / "OptiScaler" / "plugins" / "openrr-amd.asi").exists())
                self.assertFalse((game / "openrr-amd").exists())
                self.assertTrue((game / "OtterRR" / "nvngx_dlssd.dll").is_file())
                self.assertEqual((game / "OtterRR" / "nvngx_dlssd.dll").read_bytes(), dlssd_orig)
                self.assertFalse((game / "OtterRR.ini").exists())
                self.assertIn("UserCustom = 777", (game / "openrr-amd.ini").read_text(encoding="utf-8"))
            finally:
                fx.close()

            # 2) RTX Remix MC route also preserves manifest-tracked v1 nvngx_dlssd.dll & openrr-amd.ini
            mc_sdk = t / "mc" / "remix-sdk"
            make_pe(mc_sdk / "d3d9.dll", 64, 4096)
            make_pe(mc_sdk / "remixbridge.dll", 64, 4096)
            (mc_sdk / "OptiScaler" / "plugins").mkdir(parents=True)
            (mc_sdk / "OptiScaler" / "plugins" / "openrr-amd.asi").write_bytes(b"OLD_MC_ASI")
            mc_dlssd = make_pe(mc_sdk / "openrr-amd" / "nvngx_dlssd.dll", 64, 4096)
            mc_dlssd_bytes = mc_dlssd.read_bytes() + b"MC_DLSSD_MIGRATE"
            mc_dlssd.write_bytes(mc_dlssd_bytes)
            (mc_sdk / "openrr-amd.ini").write_text("[OpenRR]\nMcCustom = 888\n", encoding="utf-8")
            (mc_sdk / addons.MANIFEST).write_text(
                "# format=v2-per-file\nF dlssnr-amd-install.txt\nF openrr-amd/nvngx_dlssd.dll\nD openrr-amd\nF openrr-amd.ini\n",
                encoding="utf-8",
            )
            mc_logs = []
            rc_mc = addons.install_rtx_remix_mc(
                Package(pkg_root), mc_sdk, want_nr=False, want_openrr=True, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None, log=lambda s, m: mc_logs.append((s, m)),
            )
            self.assertEqual(rc_mc, 0, mc_logs)
            self.assertTrue((mc_sdk / "OptiScaler" / "plugins" / "OtterRR.asi").is_file())
            self.assertFalse((mc_sdk / "openrr-amd").exists())
            self.assertEqual((mc_sdk / "OtterRR" / "nvngx_dlssd.dll").read_bytes(), mc_dlssd_bytes)
            self.assertFalse((mc_sdk / "OtterRR.ini").exists())
            self.assertIn("McCustom = 888", (mc_sdk / "openrr-amd.ini").read_text(encoding="utf-8"))

    def test_preserve_existing_user_files_on_install_and_uninstall(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "pkg"
            game = Path(td) / "game"
            (root / "optiscaler" / "release" / "OptiScaler" / "Licenses").mkdir(parents=True)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"NEW_OPTISCALER_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(
                b"[Plugins]\nLoadAsiPlugins=auto\n[Menu]\nUseHQFont=auto\nFontSize=auto\nTTFFontPath=auto\n"
                b"[Spoofing]\nDxgi=auto\nVulkan=auto\nVulkanExtensionSpoofing=auto\n"
            )
            (root / "optiscaler" / "release" / "OptiScaler" / "core.dll").write_bytes(b"NEW_OPTI_CORE")
            (root / "optiscaler" / "asi").mkdir(parents=True)
            (root / "optiscaler" / "asi" / "openrr-amd.asi").write_bytes(b"NEW_OPENRR")
            (root / "optiscaler" / "asi" / "OptiPatcher.asi").write_bytes(b"NEW_OPTIPATCHER")
            (root / "openrr-amd" / "shaders").mkdir(parents=True)
            (root / "openrr-amd" / "shaders" / "k.spv").write_bytes(b"SPV")
            (root / "openrr-amd" / "lang").mkdir(parents=True)
            (root / "openrr-amd" / "lang" / "zh-CN.txt").write_text("zh", encoding="utf-8")
            (root / "openrr-amd.ini").write_text("[OpenRR]\nEnabled = true\n", encoding="utf-8")

            # Pre-existing user installation & unrelated custom plugin
            (game / "OptiScaler" / "plugins").mkdir(parents=True)
            (game / "OptiScaler" / "plugins" / "OptiPatcher.asi").write_bytes(b"USER_OPTIPATCHER")
            (game / "OptiScaler" / "plugins" / "openrr-amd.asi").write_bytes(b"USER_OPENRR")
            (game / "OptiScaler" / "plugins" / "other-user.asi").write_bytes(b"USER_OTHER_PLUGIN")
            (game / "openrr-amd").mkdir(parents=True)
            (game / "openrr-amd" / "user-note.txt").write_text("keep-me", encoding="utf-8")
            (game / "openrr-amd.ini").write_text("[OpenRR]\nUserKey = 42\n", encoding="utf-8")
            (game / "dxgi.dll").write_bytes(b"USER_DXGI")
            (game / "OptiScaler.ini").write_text("[User]\nKeep=1\n", encoding="utf-8")
            (game / "OptiScaler.log").write_text("old-log\n", encoding="utf-8")

            pkg = Package(root)
            logs = []
            rc1 = addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t)))
            self.assertEqual(rc1, 0, logs)
            rc2 = addons.apply_optiscaler_addons(
                pkg, game, want_nr=False, want_openrr=True, openrr_spoof="auto",
                want_optipatcher=True, dlssd_path=None, log=lambda s, t: logs.append((s, t)), lang="en",
            )
            self.assertEqual(rc2, 0, logs)

            self.assertEqual((game / "OptiScaler" / "plugins" / "OptiPatcher.asi").read_bytes(), b"NEW_OPTIPATCHER")
            self.assertEqual((game / "OptiScaler" / "plugins" / "openrr-amd.asi").read_bytes(), b"NEW_OPENRR")
            self.assertEqual((game / "OptiScaler" / "plugins" / "other-user.asi").read_bytes(), b"USER_OTHER_PLUGIN")

            manifest_lines = [
                ln.strip() for ln in (game / addons.MANIFEST).read_text(encoding="utf-8").splitlines()
                if ln.strip() and not ln.strip().startswith("#")
            ]
            for rel in ("OptiScaler/plugins/OptiPatcher.asi", "OptiScaler/plugins/openrr-amd.asi", "openrr-amd", "openrr-amd.ini", "dxgi.dll", "OptiScaler.ini", "OptiScaler.log"):
                kind_f = "D " + rel if rel == "openrr-amd" else "F " + rel
                self.assertIn("B " + rel, manifest_lines)
                self.assertIn(kind_f, manifest_lines)
                self.assertLess(manifest_lines.index("B " + rel), manifest_lines.index(kind_f))
            self.assertNotIn("D OptiScaler", manifest_lines)
            self.assertNotIn("D OptiScaler/plugins", manifest_lines)

            # Replay upstream remove_installed in reverse order (tac)
            backup = game / addons.BACKUP_DIR
            for entry in reversed(manifest_lines):
                kind, rel = entry.split(" ", 1)
                target = game / rel
                if kind == "D":
                    shutil.rmtree(target, ignore_errors=True)
                elif kind == "F":
                    if target.is_dir() and not target.is_symlink():
                        shutil.rmtree(target, ignore_errors=True)
                    elif target.exists() or target.is_symlink():
                        target.unlink()
                elif kind == "M":
                    try:
                        target.rmdir()
                    except OSError:
                        pass
                elif kind == "B":
                    bak = backup / rel
                    if bak.exists() or bak.is_symlink():
                        target.parent.mkdir(parents=True, exist_ok=True)
                        shutil.move(str(bak), str(target))
            if (game / addons.MANIFEST).exists():
                (game / addons.MANIFEST).unlink()
            if backup.exists() and not any(backup.rglob("*")):
                shutil.rmtree(backup)

            self.assertEqual((game / "OptiScaler" / "plugins" / "OptiPatcher.asi").read_bytes(), b"USER_OPTIPATCHER")
            self.assertEqual((game / "OptiScaler" / "plugins" / "openrr-amd.asi").read_bytes(), b"USER_OPENRR")
            self.assertEqual((game / "OptiScaler" / "plugins" / "other-user.asi").read_bytes(), b"USER_OTHER_PLUGIN")
            self.assertEqual((game / "openrr-amd" / "user-note.txt").read_text(encoding="utf-8"), "keep-me")
            self.assertEqual((game / "openrr-amd.ini").read_text(encoding="utf-8"), "[OpenRR]\nUserKey = 42\n")
            self.assertEqual((game / "dxgi.dll").read_bytes(), b"USER_DXGI")
            self.assertEqual((game / "OptiScaler.ini").read_text(encoding="utf-8"), "[User]\nKeep=1\n")
            self.assertEqual((game / "OptiScaler.log").read_text(encoding="utf-8"), "old-log\n")

    def test_install_optiscaler_only_partial_failure_writes_manifest(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "pkg"
            game = Path(td) / "game"
            rel = root / "optiscaler" / "release"
            (rel / "OptiScaler").mkdir(parents=True)
            (rel / "OptiScaler.dll").write_bytes(b"NEW_OPTI")
            (rel / "OptiScaler.ini").write_text("[Log]\nLogLevel=2\n", encoding="utf-8")
            (rel / "OptiScaler" / "extra.dll").write_bytes(b"EXTRA")
            (root / "optiscaler" / "patch_ini.py").write_text("import sys\nsys.exit(7)\n", encoding="utf-8")

            game.mkdir(parents=True)
            (game / "dxgi.dll").write_bytes(b"ORIG_DXGI")
            (game / "OptiScaler.ini").write_text("[User]\nOrig=1\n", encoding="utf-8")

            pkg = Package(root)
            logs = []
            rc = addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t)))
            self.assertEqual(rc, 7)
            self.assertTrue((game / addons.MANIFEST).is_file(), "partial failure must still write manifest")

            manifest_lines = [
                ln.strip() for ln in (game / addons.MANIFEST).read_text(encoding="utf-8").splitlines()
                if ln.strip() and not ln.strip().startswith("#")
            ]
            self.assertIn("B dxgi.dll", manifest_lines)
            self.assertIn("F dxgi.dll", manifest_lines)
            self.assertIn("B OptiScaler.ini", manifest_lines)
            self.assertIn("F OptiScaler.ini", manifest_lines)

            backup = game / addons.BACKUP_DIR
            for entry in reversed(manifest_lines):
                kind, rel_p = entry.split(" ", 1)
                target = game / rel_p
                if kind == "D":
                    shutil.rmtree(target, ignore_errors=True)
                elif kind == "F":
                    if target.is_dir() and not target.is_symlink():
                        shutil.rmtree(target, ignore_errors=True)
                    elif target.exists() or target.is_symlink():
                        target.unlink()
                elif kind == "M":
                    try:
                        target.rmdir()
                    except OSError:
                        pass
                elif kind == "B":
                    bak = backup / rel_p
                    if bak.exists() or bak.is_symlink():
                        target.parent.mkdir(parents=True, exist_ok=True)
                        shutil.move(str(bak), str(target))
            if (game / addons.MANIFEST).exists():
                (game / addons.MANIFEST).unlink()
            if backup.exists() and not any(backup.rglob("*")):
                shutil.rmtree(backup)

            self.assertEqual((game / "dxgi.dll").read_bytes(), b"ORIG_DXGI")
            self.assertEqual((game / "OptiScaler.ini").read_text(encoding="utf-8"), "[User]\nOrig=1\n")
            self.assertFalse((game / "OptiScaler").exists())

    def test_rtx_remix_mc_detect_install_and_restore(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            root = d / "pkg"
            (root / "optiscaler" / "release" / "OptiScaler" / "Licenses").mkdir(parents=True)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(
                b"[Plugins]\r\nLoadAsiPlugins=auto\r\n"
                b"[Menu]\r\nUseHQFont=auto\r\nFontSize=auto\r\nTTFFontPath=auto\r\n"
                b"[Spoofing]\r\nDxgi=auto\r\nVulkan=auto\r\nVulkanExtensionSpoofing=auto\r\n"
            )
            (root / "optiscaler" / "release" / "OptiScaler" / "core.dll").write_bytes(b"OPTI_CORE")
            (root / "optiscaler" / "asi").mkdir(parents=True)
            (root / "optiscaler" / "asi" / "openrr-amd.asi").write_bytes(b"OPENRR_ASI")
            (root / "openrr-amd" / "shaders").mkdir(parents=True)
            (root / "openrr-amd" / "shaders" / "k.spv").write_bytes(b"SPV")
            (root / "openrr-amd.ini").write_text("[OpenRR]\nEnabled = true\n", encoding="utf-8")
            (root / "rtx-remix-mc").mkdir(parents=True)
            make_pe(root / "rtx-remix-mc" / "remixbridge.dll", 64, 4096)
            (root / "OptiScaler-NR-package.json").write_text(json.dumps({
                "version": "2.1.1-alpha5", "arch": "x86_64", "bits": 64,
                "upstreamVersion": "0.1.0m7", "openrrVersion": "0.1.7.1plus5",
                "rtxRemixMcVersion": "0.1.1-amd.3",
            }), encoding="utf-8")

            # Mock Bottles Wine prefix with .minecraft/remix-sdk
            home = d / "home"
            mc_dir = home / ".local" / "share" / "bottles" / "bottles" / "Minecraft" / "drive_c" / "users" / "steamuser" / "AppData" / "Roaming" / ".minecraft"
            sdk = mc_dir / "remix-sdk"
            sdk.mkdir(parents=True)
            (sdk / "d3d9.dll").write_bytes(b"NV_REMIX_D3D9")
            (sdk / "remixbridge.dll").write_bytes(b"ORIG_NV_REMIXBRIDGE")

            # Detection & scanning
            self.assertTrue(library.is_rtx_remix_mc_sdk(sdk))
            self.assertEqual(library.find_rtx_remix_mc_sdk(mc_dir), sdk)
            resolved, exe = library.resolve_game_folder(mc_dir)
            self.assertEqual(resolved, sdk)
            self.assertIsNone(exe)
            scanned = library.scan_rtx_remix_mc(home)
            self.assertEqual(len(scanned), 1)
            self.assertEqual(Path(scanned[0]["installDir"]), sdk)

            # Install using hot-updated remixbridge.dll override
            ov_dll = make_pe(d / "hot_remixbridge.dll", 64, 4096)
            hot_bytes = ov_dll.read_bytes() + b"AMD_REMIXBRIDGE_HOT"
            ov_dll.write_bytes(hot_bytes)
            pkg = Package(root)
            self.assertTrue(pkg.has_rtx_remix_mc)
            logs = []
            rc = addons.install_rtx_remix_mc(
                pkg, sdk,
                want_nr=False, want_openrr=True, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None,
                log=lambda s, t: logs.append((s, t)), lang="zh",
                rtx_mc_override={"dllPath": ov_dll, "version": "0.1.1-amd.4"},
            )
            self.assertEqual(rc, 0, logs)
            self.assertEqual((sdk / "OptiScaler.dll").read_bytes(), b"OPTI_DLL")
            self.assertFalse((sdk / "dxgi.dll").exists())
            self.assertEqual((sdk / "remixbridge.dll").read_bytes(), hot_bytes)
            self.assertEqual((sdk / addons.BACKUP_DIR / "remixbridge.dll").read_bytes(), b"ORIG_NV_REMIXBRIDGE")
            self.assertTrue((sdk / "OptiScaler" / "plugins" / "openrr-amd.asi").is_file())
            ini_raw = (sdk / "OptiScaler.ini").read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(ini_raw, "Plugins", "LoadAsiPlugins"), "true")
            self.assertEqual(library.ini_value(ini_raw, "Spoofing", "Vulkan"), "true")
            self.assertEqual(library.ini_value(ini_raw, "Spoofing", "VulkanExtensionSpoofing"), "true")

            st = library.detect_install(sdk)
            self.assertTrue(st["installed"])
            self.assertEqual(st["route"], "rtx-remix-mc")
            self.assertFalse(st["nr"])
            self.assertTrue(st["openrr"])

            # Replay manifest uninstall in reverse order -> original NVIDIA remixbridge.dll must be restored
            manifest_lines = [
                ln.strip() for ln in (sdk / addons.MANIFEST).read_text(encoding="utf-8").splitlines()
                if ln.strip() and not ln.strip().startswith("#")
            ]
            self.assertIn("B remixbridge.dll", manifest_lines)
            self.assertIn("F remixbridge.dll", manifest_lines)
            self.assertLess(manifest_lines.index("B remixbridge.dll"), manifest_lines.index("F remixbridge.dll"))
            backup = sdk / addons.BACKUP_DIR
            for entry in reversed(manifest_lines):
                kind, rel_p = entry.split(" ", 1)
                target = sdk / rel_p
                if kind == "D":
                    shutil.rmtree(target, ignore_errors=True)
                elif kind == "F":
                    if target.is_dir() and not target.is_symlink():
                        shutil.rmtree(target, ignore_errors=True)
                    elif target.exists() or target.is_symlink():
                        target.unlink()
                elif kind == "M":
                    try:
                        target.rmdir()
                    except OSError:
                        pass
                elif kind == "B":
                    bak = backup / rel_p
                    if bak.exists() or bak.is_symlink():
                        target.parent.mkdir(parents=True, exist_ok=True)
                        shutil.move(str(bak), str(target))
            if (sdk / addons.MANIFEST).exists():
                (sdk / addons.MANIFEST).unlink()
            if backup.exists() and not any(backup.rglob("*")):
                shutil.rmtree(backup)

            self.assertEqual((sdk / "remixbridge.dll").read_bytes(), b"ORIG_NV_REMIXBRIDGE")
            self.assertEqual((sdk / "d3d9.dll").read_bytes(), b"NV_REMIX_D3D9")
            self.assertFalse((sdk / "OptiScaler.dll").exists())
            self.assertFalse((sdk / "OptiScaler").exists())
            self.assertFalse((sdk / "openrr-amd").exists())

    def test_camera_filters_install_and_detect(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            root = d / "pkg"
            game = d / "game"
            (root / "optiscaler" / "release" / "OptiScaler").mkdir(parents=True)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(
                b"[Plugins]\r\nLoadAsiPlugins=auto\r\n"
                b"[Menu]\r\nUseHQFont=auto\r\nFontSize=auto\r\nTTFFontPath=auto\r\n"
            )
            (root / "optiscaler" / "asi").mkdir(parents=True)
            cf_bytes = make_pe(root / "optiscaler" / "asi" / "CameraFilters.asi", 64, 4096).read_bytes()
            (root / "dlssnr-amd" / "lang" / "fonts").mkdir(parents=True)
            (root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf").write_bytes(b"FONT")

            pkg = Package(root)
            self.assertTrue(pkg.has_camera_filters)
            logs = []
            rc1 = addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t)))
            self.assertEqual(rc1, 0, logs)
            rc2 = addons.apply_optiscaler_addons(
                pkg, game, want_nr=False, want_openrr=False, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None, log=lambda s, t: logs.append((s, t)),
                lang="en", want_camera_filters=True,
            )
            self.assertEqual(rc2, 0, logs)
            self.assertEqual((game / "OptiScaler" / "plugins" / "CameraFilters.asi").read_bytes(), cf_bytes)
            self.assertTrue((game / "OptiScaler" / "fonts" / "NotoSansCJKsc-Regular.ttf").is_file())
            ini_raw = (game / "OptiScaler.ini").read_text(encoding="utf-8")
            self.assertEqual(library.ini_value(ini_raw, "Plugins", "LoadAsiPlugins"), "true")
            self.assertEqual(library.ini_value(ini_raw, "Menu", "UseHQFont"), "true")
            self.assertIn("NotoSansCJKsc-Regular.ttf", library.ini_value(ini_raw, "Menu", "TTFFontPath") or "")
            st = library.detect_install(game)
            self.assertTrue(st["installed"])
            self.assertTrue(st["cameraFilters"])
            self.assertFalse(st["openrr"])
            self.assertFalse(st["nr"])

    def test_camera_filters_v5_companion_data_install_and_uninstall(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            root = d / "pkg"
            game = d / "game"
            (root / "optiscaler" / "release" / "OptiScaler").mkdir(parents=True)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(
                b"[Plugins]\r\nLoadAsiPlugins=auto\r\n"
                b"[Menu]\r\nUseHQFont=auto\r\nFontSize=auto\r\nTTFFontPath=auto\r\n"
            )
            (root / "optiscaler" / "asi").mkdir(parents=True)
            cf_bytes = make_pe(root / "optiscaler" / "asi" / "CameraFilters.asi", 64, 4096).read_bytes()
            cf_data = root / "optiscaler" / "asi" / "CameraFilters"
            (cf_data / "Native82" / "runtime").mkdir(parents=True)
            (cf_data / "GameHDR.cfpak").write_bytes(b"CFPAK-DATA")
            (cf_data / "Native82" / "catalog.ini").write_bytes(b"[Games]\n")
            (cf_data / "Native82" / "runtime" / "ReShade-Addons.dll").write_bytes(b"RSADDON")
            # Runtime/user state files in source must be skipped
            (cf_data / "should_skip.flag").write_bytes(b"SKIP")
            (cf_data / "CameraFilters.ini").write_bytes(b"[CameraFilters]\n")

            pkg = Package(root)
            logs = []
            self.assertEqual(addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t))), 0, logs)
            self.assertEqual(
                addons.apply_optiscaler_addons(
                    pkg, game, want_nr=False, want_openrr=False, openrr_spoof="auto",
                    want_optipatcher=False, dlssd_path=None, log=lambda s, t: logs.append((s, t)),
                    lang="en", want_camera_filters=True,
                ),
                0,
                logs,
            )
            dst_cf = game / "OptiScaler" / "plugins" / "CameraFilters"
            self.assertEqual((game / "OptiScaler" / "plugins" / "CameraFilters.asi").read_bytes(), cf_bytes)
            self.assertEqual((dst_cf / "GameHDR.cfpak").read_bytes(), b"CFPAK-DATA")
            self.assertEqual((dst_cf / "Native82" / "catalog.ini").read_bytes(), b"[Games]\n")
            self.assertEqual((dst_cf / "Native82" / "runtime" / "ReShade-Addons.dll").read_bytes(), b"RSADDON")
            self.assertFalse((dst_cf / "should_skip.flag").exists())
            self.assertFalse((dst_cf / "CameraFilters.ini").exists())

            manifest_text = (game / addons.MANIFEST).read_text(encoding="utf-8")
            self.assertIn("M OptiScaler/plugins/CameraFilters\n", manifest_text)
            self.assertIn("F OptiScaler/plugins/CameraFilters/GameHDR.cfpak\n", manifest_text)
            self.assertIn("F OptiScaler/plugins/CameraFilters/Native82/catalog.ini\n", manifest_text)

            # User-created .flag and .ini inside CameraFilters/ must survive uninstall while bundled files are removed
            (dst_cf / "user_keep.flag").write_bytes(b"USERFLAG")
            (dst_cf / "user_custom.ini").write_bytes(b"[Custom]\n")
            install_sh = next(
                (
                    cand for cand in (
                        Path(__file__).resolve().parents[1] / "install.sh",
                        Path(__file__).resolve().parents[2] / "install" / "install.sh",
                    )
                    if cand.is_file()
                ),
                None,
            )
            self.assertIsNotNone(install_sh, "install.sh not found in package or repository")
            proc = subprocess.run(["bash", str(install_sh), str(game), "remove"], capture_output=True, text=True)
            self.assertEqual(proc.returncode, 0, proc.stderr)
            self.assertFalse((game / "OptiScaler" / "plugins" / "CameraFilters.asi").exists())
            self.assertFalse((dst_cf / "GameHDR.cfpak").exists())
            self.assertFalse((dst_cf / "Native82").exists())
            self.assertEqual((dst_cf / "user_keep.flag").read_bytes(), b"USERFLAG")
            self.assertEqual((dst_cf / "user_custom.ini").read_bytes(), b"[Custom]\n")

            # Clean install (via camera_filters_override dataDir) + remove without user files removes CameraFilters/ and OptiScaler/ completely
            game2 = d / "game2"
            ov_root = d / "cf-override"
            (ov_root / "CameraFilters" / "Native82").mkdir(parents=True)
            ov_asi = make_pe(ov_root / "CameraFilters.asi", 64, 4096)
            (ov_root / "CameraFilters" / "GameHDR.cfpak").write_bytes(b"OV-CFPAK")
            (ov_root / "CameraFilters" / "Native82" / "catalog.ini").write_bytes(b"[Games]\n")
            cf_ov = {"asiPath": ov_asi, "dataDir": ov_root / "CameraFilters", "version": "5.1.0", "layoutSchema": 2}
            self.assertEqual(addons.install_optiscaler_only(pkg, game2, lambda s, t: logs.append((s, t))), 0, logs)
            self.assertEqual(
                addons.apply_optiscaler_addons(
                    pkg, game2, want_nr=False, want_openrr=False, openrr_spoof="auto",
                    want_optipatcher=False, dlssd_path=None, log=lambda s, t: logs.append((s, t)),
                    lang="en", want_camera_filters=True, camera_filters_override=cf_ov,
                ),
                0,
                logs,
            )
            dst_cf2 = game2 / "OptiScaler" / "plugins" / "CameraFilters"
            self.assertEqual((dst_cf2 / "GameHDR.cfpak").read_bytes(), b"OV-CFPAK")
            proc2 = subprocess.run(["bash", str(install_sh), str(game2), "remove"], capture_output=True, text=True)
            self.assertEqual(proc2.returncode, 0, proc2.stderr)
            self.assertFalse(dst_cf2.exists())
            self.assertFalse((game2 / "OptiScaler").exists())

    def test_rtx_remix_mc_camera_filters_v5_install_and_remove(self):
        install_sh = next(
            (
                cand for cand in (
                    Path(__file__).resolve().parents[1] / "install.sh",
                    Path(__file__).resolve().parents[2] / "install" / "install.sh",
                )
                if cand.is_file()
            ),
            None,
        )
        self.assertIsNotNone(install_sh, "install.sh not found in package or repository")
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            root = d / "pkg"
            mc_sdk = d / "remix-sdk"
            (root / "optiscaler" / "release" / "OptiScaler").mkdir(parents=True)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(
                b"[Plugins]\r\nLoadAsiPlugins=auto\r\n"
                b"[Spoofing]\r\nVulkan=auto\r\nVulkanExtensionSpoofing=auto\r\n"
                b"[Menu]\r\nUseHQFont=auto\r\nFontSize=auto\r\nTTFFontPath=auto\r\n"
            )
            (root / "rtx-remix-mc").mkdir(parents=True)
            make_pe(root / "rtx-remix-mc" / "remixbridge.dll", 64, 4096)
            (root / "optiscaler" / "asi").mkdir(parents=True)
            cf_bytes = make_pe(root / "optiscaler" / "asi" / "CameraFilters.asi", 64, 4096).read_bytes()
            cf_data = root / "optiscaler" / "asi" / "CameraFilters"
            (cf_data / "Native82").mkdir(parents=True)
            (cf_data / "GameHDR.cfpak").write_bytes(b"MC-CFPAK")
            (cf_data / "Native82" / "catalog.ini").write_bytes(b"[Games]\n")
            mc_sdk.mkdir(parents=True)
            (mc_sdk / "d3d9.dll").write_bytes(b"REMIX_D3D9")
            (mc_sdk / "remixbridge.dll").write_bytes(b"ORIG_NV_BRIDGE")

            ov_root = d / "cf-override"
            (ov_root / "CameraFilters" / "Native82").mkdir(parents=True)
            ov_asi = make_pe(ov_root / "CameraFilters.asi", 64, 4096)
            ov_bytes = ov_asi.read_bytes() + b"MC_OV"
            ov_asi.write_bytes(ov_bytes)
            (ov_root / "CameraFilters" / "GameHDR.cfpak").write_bytes(b"MC-OV-CFPAK")
            (ov_root / "CameraFilters" / "Native82" / "catalog.ini").write_bytes(b"[Games]\n")
            cf_ov = {"asiPath": ov_asi, "dataDir": ov_root / "CameraFilters", "version": "5.1.1", "layoutSchema": 2}

            pkg = Package(root)
            logs = []
            rc = addons.install_rtx_remix_mc(
                pkg, mc_sdk, want_nr=False, want_openrr=False, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None, log=lambda s, t: logs.append((s, t)),
                lang="en", want_camera_filters=True, camera_filters_override=cf_ov,
            )
            self.assertEqual(rc, 0, logs)
            dst_cf = mc_sdk / "OptiScaler" / "plugins" / "CameraFilters"
            self.assertEqual((mc_sdk / "OptiScaler" / "plugins" / "CameraFilters.asi").read_bytes(), ov_bytes)
            self.assertNotEqual((mc_sdk / "OptiScaler" / "plugins" / "CameraFilters.asi").read_bytes(), cf_bytes)
            self.assertEqual((dst_cf / "GameHDR.cfpak").read_bytes(), b"MC-OV-CFPAK")
            self.assertEqual((dst_cf / "Native82" / "catalog.ini").read_bytes(), b"[Games]\n")
            manifest_text = (mc_sdk / addons.MANIFEST).read_text(encoding="utf-8")
            self.assertIn("M OptiScaler/plugins/CameraFilters\n", manifest_text)
            self.assertIn("F OptiScaler/plugins/CameraFilters/GameHDR.cfpak\n", manifest_text)
            proc = subprocess.run(["bash", str(install_sh), str(mc_sdk), "remove"], capture_output=True, text=True)
            self.assertEqual(proc.returncode, 0, proc.stderr)
            self.assertFalse((mc_sdk / "OptiScaler" / "plugins" / "CameraFilters.asi").exists())
            self.assertFalse(dst_cf.exists())
            self.assertEqual((mc_sdk / "remixbridge.dll").read_bytes(), b"ORIG_NV_BRIDGE")

    def test_optiscaler_custom_dir_preserved_on_reinstall_and_uninstall(self):
        install_sh = next(
            (
                cand for cand in (
                    Path(__file__).resolve().parents[1] / "install.sh",
                    Path(__file__).resolve().parents[2] / "install" / "install.sh",
                )
                if cand.is_file()
            ),
            None,
        )
        self.assertIsNotNone(install_sh, "install.sh not found in package or repository")
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            root = d / "pkg"
            game = d / "game"
            opti_src = root / "optiscaler" / "release" / "OptiScaler"
            (opti_src / "D3D12_OptiScaler").mkdir(parents=True)
            (opti_src / "custom").mkdir(parents=True)
            pkg_install_sh = root / "install.sh"
            shutil.copy2(install_sh, pkg_install_sh)
            (root / "optiscaler" / "release" / "OptiScaler.dll").write_bytes(b"OPTI_DLL")
            (root / "optiscaler" / "release" / "OptiScaler.ini").write_bytes(b"[Plugins]\r\nLoadAsiPlugins=auto\r\n")
            (opti_src / "amd_fidelityfx_upscaler_dx12.dll").write_bytes(b"FFX-V1")
            (opti_src / "D3D12_OptiScaler" / "D3D12Core.dll").write_bytes(b"D3D12-V1")
            (opti_src / "custom" / "Custom Plugins README.txt").write_bytes(b"BUNDLED-README")

            pkg = Package(root)
            logs = []
            self.assertEqual(addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t))), 0, logs)
            self.assertEqual((game / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").read_bytes(), b"FFX-V1")
            self.assertEqual((game / "OptiScaler" / "custom" / "Custom Plugins README.txt").read_bytes(), b"BUNDLED-README")

            # Place user custom providers inside OptiScaler/custom/ and overwrite-reinstall.
            user_rr = game / "OptiScaler" / "custom" / "MyRR" / "dlssd" / "nvngx_dlssd.dll"
            user_rr.parent.mkdir(parents=True)
            user_rr.write_bytes(b"USER-CUSTOM-RR")
            user_note = game / "OptiScaler" / "custom" / "user_note.txt"
            user_note.write_bytes(b"KEEP-ME")

            (opti_src / "amd_fidelityfx_upscaler_dx12.dll").write_bytes(b"FFX-V2")
            self.assertEqual(addons.install_optiscaler_only(pkg, game, lambda s, t: logs.append((s, t))), 0, logs)
            self.assertEqual((game / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").read_bytes(), b"FFX-V2")
            self.assertEqual(user_rr.read_bytes(), b"USER-CUSTOM-RR")
            self.assertEqual(user_note.read_bytes(), b"KEEP-ME")

            # Full uninstall (v2 manifest) removes owned files + bundled README, preserves user custom files.
            proc = subprocess.run(["bash", str(pkg_install_sh), str(game), "remove"], capture_output=True, text=True)
            self.assertEqual(proc.returncode, 0, proc.stderr)
            self.assertFalse((game / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").exists())
            self.assertFalse((game / "OptiScaler" / "D3D12_OptiScaler").exists())
            self.assertFalse((game / "OptiScaler" / "custom" / "Custom Plugins README.txt").exists())
            self.assertEqual(user_rr.read_bytes(), b"USER-CUSTOM-RR")
            self.assertEqual(user_note.read_bytes(), b"KEEP-ME")

            # Clean install without user custom files removes OptiScaler/custom and OptiScaler completely.
            game2 = d / "game2"
            self.assertEqual(addons.install_optiscaler_only(pkg, game2, lambda s, t: logs.append((s, t))), 0, logs)
            proc2 = subprocess.run(["bash", str(pkg_install_sh), str(game2), "remove"], capture_output=True, text=True)
            self.assertEqual(proc2.returncode, 0, proc2.stderr)
            self.assertFalse((game2 / "OptiScaler").exists())

            # Legacy manifest (D OptiScaler) uninstall preserves user custom files and removes bundled README.
            game3 = d / "game3"
            (game3 / "OptiScaler" / "custom" / "MyRR" / "dlssd").mkdir(parents=True)
            (game3 / "dlssnr-amd-install.txt").write_text("D OptiScaler\n", encoding="utf-8")
            (game3 / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").write_bytes(b"LEGACY-FFX")
            (game3 / "OptiScaler" / "custom" / "Custom Plugins README.txt").write_bytes(b"LEGACY-README")
            legacy_user_rr = game3 / "OptiScaler" / "custom" / "MyRR" / "dlssd" / "nvngx_dlssd.dll"
            legacy_user_rr.write_bytes(b"LEGACY-USER-RR")
            proc3 = subprocess.run(["bash", str(pkg_install_sh), str(game3), "remove"], capture_output=True, text=True)
            self.assertEqual(proc3.returncode, 0, proc3.stderr)
            self.assertFalse((game3 / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").exists())
            self.assertFalse((game3 / "OptiScaler" / "custom" / "Custom Plugins README.txt").exists())
            self.assertEqual(legacy_user_rr.read_bytes(), b"LEGACY-USER-RR")

            # Legacy manifest with README-only custom dir removes OptiScaler completely.
            game4 = d / "game4"
            (game4 / "OptiScaler" / "custom").mkdir(parents=True)
            (game4 / "dlssnr-amd-install.txt").write_text("D OptiScaler\n", encoding="utf-8")
            (game4 / "OptiScaler" / "amd_fidelityfx_upscaler_dx12.dll").write_bytes(b"LEGACY-FFX")
            (game4 / "OptiScaler" / "custom" / "Custom Plugins README.txt").write_bytes(b"LEGACY-README")
            proc4 = subprocess.run(["bash", str(pkg_install_sh), str(game4), "remove"], capture_output=True, text=True)
            self.assertEqual(proc4.returncode, 0, proc4.stderr)
            self.assertFalse((game4 / "OptiScaler").exists())


def _lspci_without_gpu():
    """True when lspci exists but lists no VGA / Display / 3D controller (GPU-less CI virtual machines)."""
    if not shutil.which("lspci"):
        return False
    try:
        out = subprocess.run(["lspci", "-nnk"], capture_output=True, text=True, timeout=20).stdout
    except Exception:
        return False
    return not re.search(r"VGA|Display|3D controller", out)


def fixture_model_pack(entries: list[tuple[bytes, bytes]]) -> bytes:
    """Encode a small NRMODEL1 pack without any trained or proprietary weights."""
    offset = 16 + sum(4 + len(name) + 16 for name, _ in entries)
    index = bytearray()
    for name, data in entries:
        index += struct.pack("<I", len(name)) + name + struct.pack("<QQ", offset, len(data))
        offset += len(data)
    return b"NRMODEL1" + struct.pack("<II", len(entries), 0) + bytes(index) + b"".join(data for _, data in entries)


def fixture_model_and_delta(pkg: Path, family: str, marker: int) -> tuple[bytes, bytes | None]:
    """Make a synthetic base and matching NRXDIFF1 input in the disposable package copy."""
    name = b"fixture_weight"
    data = bytes([marker]) * 65536
    other = bytes([marker ^ 0x5A]) * len(data)
    extra_name = b"performance/" + name
    extra = bytes([marker ^ 0xC3]) * len(data)
    base = fixture_model_pack([(name, data)])
    optimized = fixture_model_pack([(name, other), (extra_name, extra)])
    model_dir = pkg / "dlssnr-amd"
    # Refuse a pre-existing file rather than truncate a possible hard link
    # into the source package (this E2E requires a clean distribution).
    with (model_dir / (family + ".bin")).open("xb") as f:
        f.write(base)

    opt = family + "_OPTIMIZED"
    delta = pkg / opt / (opt + ".delta")
    if not delta.is_file():
        return base, None
    delta_entries = [(name, bytes(a ^ b for a, b in zip(data, other))),
                     (extra_name, bytes(a ^ b for a, b in zip(data, extra)))]
    raw = b"NRXDIFF1" + struct.pack("<I", len(delta_entries))
    for key, value in delta_entries:
        raw += struct.pack("<I", len(key)) + key + struct.pack("<Q", len(value)) + value
    # The package is hard-link-copied: always replace, never truncate upstream paths.
    replace_file(delta, raw, 0o644)
    sidecar = delta.parent / (opt + ".bin.sha256")
    replace_file(sidecar, (hashlib.sha256(optimized).hexdigest() + "  " + opt + ".bin\n").encode("ascii"), 0o644)
    rdna3_delta = pkg / opt / "rdna3" / (opt + ".delta")
    if rdna3_delta.is_file():
        replace_file(rdna3_delta, raw, 0o644)
        rdna3_sidecar = rdna3_delta.parent / (opt + ".bin.sha256")
        replace_file(rdna3_sidecar, (hashlib.sha256(optimized).hexdigest() + "  " + opt + ".bin\n").encode("ascii"), 0o644)
    return base, optimized


class E2E(unittest.TestCase):
    def test_packages(self):
        if not PACKAGES:
            self.skipTest("no package folder (run from an extracted package or pass --package)")
        for src in PACKAGES:
            with self.subTest(package=str(src)):
                self.run_package(Path(src))

    def run_package(self, src: Path):
        print("\n[e2e] package %s" % src, flush=True)
        src_install = (src / "install.sh").read_bytes()
        work = Path(tempfile.mkdtemp(prefix="nr-e2e-", dir=os.environ.get("NR_E2E_TMP")))
        saved_env = {k: os.environ.get(k) for k in ("HOME", "XDG_CONFIG_HOME", "XDG_CACHE_HOME", "XDG_DATA_HOME")}
        fixtures = []
        try:
            home = work / "home"
            home.mkdir()
            os.environ.update(HOME=str(home), XDG_CONFIG_HOME=str(work / "cfg"), XDG_CACHE_HOME=str(work / "cache"),
                              XDG_DATA_HOME=str(work / "data"))
            pkg = work / "pkg"
            hardlink_copy(src, pkg)
            meta = Package(pkg)
            bits = meta.bits
            routes = [r for r, v in meta.routes().items() if v["available"]]
            self.assertEqual("optiscaler" in routes, bits == 64)
            self.assertEqual("rtx-remix-mc" in routes, bits == 64)
            self.assertEqual(meta.has_openrr, bits == 64)
            self.assertEqual(meta.has_opensr, bits == 64)
            self.assertEqual(meta.has_camera_filters, bits == 64)
            self.assertEqual(meta.has_optipatcher, bits == 64)
            self.assertEqual(meta.has_rtx_remix_mc, bits == 64)

            g64 = home / "Games" / "Game 64"
            make_pe(g64 / "Game64.exe", 64, 200000)
            write(g64 / "Game64_Data" / "level0.dat", "level")
            write(g64 / "readme.txt", "hello")
            g32 = home / "Games" / "Game 32"
            make_pe(g32 / "Game32.exe", 32, 150000)
            write(g32 / "data.pak", "pak")
            own = g64 if bits == 64 else g32
            other = g32 if bits == 64 else g64
            orig = {own: snapshot(own), other: snapshot(other)}
            state_path = work / "cfg" / "optiscaler-nr" / "launcher.json"

            def start():
                fx = ServerFixture(pkg, home, state_path)
                fixtures.append(fx)
                c = fx.client
                for folder in (own, other):
                    status, r = c.call("/api/library/add", {"path": str(folder)})
                    self.assertEqual(status, 200, r)
                ids = {}
                for g in c.call("/api/games")[1]["games"]:
                    ids[Path(g["folder"])] = g
                return fx, c, ids

            # --- 1. no model in the package: refused by the API, and install.sh's own message surfaced
            fx, c, ids = start()
            gid = ids[own]["id"]
            status, r = c.call("/api/install", {"id": gid, "route": "reshade-feeder"})
            self.assertEqual((status, r["error"]), (400, "model_required"))
            status, r = c.call("/api/install", {"id": gid, "route": "reshade-feeder", "skipModelCheck": True})
            self.assertEqual(status, 200, r)
            job = c.wait_job(r["job"]["id"])
            self.assertEqual(job["state"], "failed")
            self.assertIn("no model file", job["result"]["error"])
            self.assertEqual(snapshot(own), orig[own])
            print("[e2e]   no-model install refused: %s" % job["result"]["error"].splitlines()[0], flush=True)

            # --- 1b. x86_64: OpenRR-only install works WITHOUT nvngx_dlssnr.dll, and uninstall restores cleanly
            if bits == 64:
                dummy_dlssd = make_pe(work / "nvngx_dlssd.dll", 64, 8192)
                status, r = c.call("/api/install", {
                    "id": gid, "route": "optiscaler", "nr": False, "openrr": True,
                    "openrrSpoof": "auto", "optipatcher": True, "dlssd": str(dummy_dlssd),
                })
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(gid))[1]["game"]
                self.assertTrue(g["status"]["installed"])
                self.assertEqual(g["status"]["route"], "optiscaler")
                self.assertFalse(g["status"]["nr"])
                self.assertTrue(g["status"]["openrr"])
                self.assertTrue(g["status"]["optipatcher"])
                self.assertEqual(g["status"]["openrrSpoof"], "auto")
                openrr_v2 = (pkg / "optiscaler" / "asi" / "OtterRR.asi").is_file()
                rr_asi_name = "OtterRR.asi" if openrr_v2 else "openrr-amd.asi"
                rr_dir_name = "OtterRR" if openrr_v2 else "openrr-amd"
                self.assertTrue((own / "OptiScaler" / "plugins" / rr_asi_name).is_file())
                self.assertTrue((own / "OptiScaler" / "plugins" / "OptiPatcher.asi").is_file())
                self.assertTrue((own / rr_dir_name / "nvngx_dlssd.dll").is_file())
                self.assertFalse((own / rr_dir_name / "aco").exists())
                opti_ini_raw = (own / "OptiScaler.ini").read_text(encoding="utf-8", errors="replace")
                self.assertEqual(library.ini_value(opti_ini_raw, "Spoofing", "Dxgi"), "auto")
                self.assertEqual(library.ini_value(opti_ini_raw, "Spoofing", "Vulkan"), "true")
                self.assertEqual(library.ini_value(opti_ini_raw, "Spoofing", "VulkanExtensionSpoofing"), "true")
                self.assertEqual(library.ini_value(opti_ini_raw, "Menu", "UseHQFont"), "true")
                self.assertEqual(library.ini_value(opti_ini_raw, "Menu", "FontSize"), "16")
                self.assertIn("NotoSansCJKsc-Regular.ttf", library.ini_value(opti_ini_raw, "Menu", "TTFFontPath") or "")
                self.assertTrue(c.call("/api/info")[1]["dlssd"]["cached"])
                self.check_manifest(own)
                p = subprocess.run(["bash", str(pkg / "uninstall.sh"), str(own)], stdin=subprocess.DEVNULL,
                                   capture_output=True, text=True)
                self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
                self.assertEqual(snapshot(own), orig[own], "OpenRR-only uninstall did not restore game folder")
                print("[e2e]   optiscaler (OpenRR-only + OptiPatcher) install -> remove OK", flush=True)

                # --- 1b2. x86_64: CameraFilters-only install works WITHOUT nvngx_dlssnr.dll, and uninstall restores cleanly
                status, r = c.call("/api/install", {
                    "id": gid, "route": "optiscaler", "nr": False, "openrr": False, "cameraFilters": True,
                })
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(gid))[1]["game"]
                self.assertTrue(g["status"]["installed"])
                self.assertEqual(g["status"]["route"], "optiscaler")
                self.assertFalse(g["status"]["nr"])
                self.assertFalse(g["status"]["openrr"])
                self.assertTrue(g["status"]["cameraFilters"])
                self.assertTrue((own / "OptiScaler" / "plugins" / "CameraFilters.asi").is_file())
                opti_ini_raw = (own / "OptiScaler.ini").read_text(encoding="utf-8", errors="replace")
                self.assertEqual(library.ini_value(opti_ini_raw, "Plugins", "LoadAsiPlugins"), "true")
                self.check_manifest(own)
                p = subprocess.run(["bash", str(pkg / "uninstall.sh"), str(own)], stdin=subprocess.DEVNULL,
                                   capture_output=True, text=True)
                self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
                self.assertEqual(snapshot(own), orig[own], "CameraFilters-only uninstall did not restore game folder")
                print("[e2e]   optiscaler (CameraFilters-only) install -> remove OK", flush=True)

                request = {"id": gid, "route": "optiscaler", "nr": False, "opensr": True}
                status, r = c.call("/api/install", request)
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(gid))[1]["game"]
                self.assertTrue(g["status"]["opensr"])
                self.assertFalse(g["status"]["nr"])
                self.assertTrue((own / "OptiScaler/plugins/opensr-amd.asi").is_file())
                self.assertTrue(any((own / "opensr-amd/shaders-gfx11").glob("*.spv")))
                ini = (own / "OptiScaler.ini").read_text(encoding="utf-8", errors="replace")
                self.assertEqual(library.ini_value(ini, "Plugins", "LoadAsiPlugins"), "true")
                self.assertEqual(library.ini_value(ini, "Upscalers", "Dx12Upscaler"), "OpenSR")
                dlss = make_pe(own / "opensr-amd/nvngx_dlss.dll", 64)
                original_dll = dlss.read_bytes()
                status, r = c.call("/api/install", request)
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                self.assertEqual(dlss.read_bytes(), original_dll)
                shared_dlss = make_pe(home / "nvngx_dlss.dll", 64)
                link_target = Path(os.path.relpath(shared_dlss, dlss.parent))
                dlss.unlink()
                dlss.symlink_to(link_target)
                status, r = c.call("/api/install", request)
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                self.assertEqual(dlss.readlink(), link_target)
                self.assertEqual(dlss.read_bytes(), original_dll)
                self.check_manifest(own)
                p = subprocess.run(["bash", str(pkg / "uninstall.sh"), str(own)], stdin=subprocess.DEVNULL,
                                   capture_output=True, text=True)
                self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
                self.assertEqual(snapshot(own), orig[own], "OpenSR-only uninstall did not restore game folder")
                print("[e2e]   optiscaler (OpenSR-only) install -> reinstall -> remove OK", flush=True)

                # --- 1c. x86_64: RTX Remix Minecraft (experimental) install & lossless uninstall
                mc_sdk = home / "Games" / "Minecraft" / ".minecraft" / "remix-sdk"
                make_pe(mc_sdk / "d3d9.dll", 64, 4096)
                orig_bridge = make_pe(mc_sdk / "remixbridge.dll", 64, 4096).read_bytes()
                orig_mc = snapshot(mc_sdk)
                status, r = c.call("/api/library/add", {"path": str(mc_sdk.parent)})
                self.assertEqual(status, 200, r)
                mc_g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(r["id"]))[1]["game"]
                self.assertTrue(mc_g["isRtxRemixMc"])
                self.assertEqual(Path(mc_g["folder"]), mc_sdk)
                status, r = c.call("/api/install", {
                    "id": mc_g["id"], "route": "rtx-remix-mc", "nr": False, "openrr": True,
                    "openrrSpoof": "auto", "optipatcher": False,
                })
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job["result"])
                mc_ref = c.call("/api/game?refresh=1&id=" + urllib.request.quote(mc_g["id"]))[1]["game"]
                self.assertTrue(mc_ref["status"]["installed"])
                self.assertEqual(mc_ref["status"]["route"], "rtx-remix-mc")
                self.assertTrue((mc_sdk / "OptiScaler.dll").is_file())
                self.assertFalse((mc_sdk / "dxgi.dll").exists())
                self.assertNotEqual((mc_sdk / "remixbridge.dll").read_bytes(), orig_bridge)
                self.assertEqual((mc_sdk / addons.BACKUP_DIR / "remixbridge.dll").read_bytes(), orig_bridge)
                self.check_manifest(mc_sdk)
                status, r = c.call("/api/uninstall", {"id": mc_g["id"]})
                self.assertEqual(status, 200, r)
                job = c.wait_job(r["job"]["id"])
                self.assertEqual(job["state"], "done", job)
                self.assertTrue(job["result"]["removed"])
                self.assertEqual(snapshot(mc_sdk), orig_mc, "RTX Remix MC uninstall did not restore remix-sdk")
                c.call("/api/library/remove", {"id": mc_g["id"]})
                print("[e2e]   rtx-remix-mc (experimental) install -> remove OK", flush=True)

            fx.close()

            # --- 2. Valid but entirely synthetic model packs and deltas in the
            # disposable copy. The official delta_weights.py and checksum gates
            # still run, including addition of a new entry to the pack.
            families = ("CC_SILVER_AARDWOLD", "CC_SMALL_FP8")
            original_delta_hashes = {
                file: hashlib.sha256(file.read_bytes()).hexdigest()
                for family in families
                for file in (src / (family + "_OPTIMIZED")).rglob("*")
                if file.is_file()
            }
            dummy_aard, expected_aard = fixture_model_and_delta(pkg, families[0], 0x11)
            dummy_small, expected_small = fixture_model_and_delta(pkg, families[1], 0x22)
            expected_optimized = {family + "_OPTIMIZED.bin": blob
                                  for family, blob in zip(families, (expected_aard, expected_small))
                                  if blob is not None}
            text = src_install.decode("utf-8")
            text, n1 = re.subn(r"^model_sha256=[0-9a-f]{64}$", "model_sha256=" + hashlib.sha256(dummy_aard).hexdigest(), text, flags=re.M)
            text, n2 = re.subn(r"^(small(?:_fp8)?_sha256)=[0-9a-f]{64}$", r"\1=" + hashlib.sha256(dummy_small).hexdigest(), text, flags=re.M)
            self.assertEqual((n1, n2), (1, 1))
            replace_file(pkg / "install.sh", text.encode("utf-8"))
            self.assertEqual((src / "install.sh").read_bytes(), src_install, "the source package must stay untouched")

            fx, c, ids = start()
            info = c.call("/api/info")[1]
            self.assertTrue(info["model"]["complete"], info["model"])
            gid, oid = ids[own]["id"], ids[other]["id"]
            self.assertFalse(ids[own]["bitsMismatch"])
            self.assertTrue(ids[other]["bitsMismatch"])

            if bits == 32:
                status, r = c.call("/api/install", {"id": gid, "route": "optiscaler"})
                self.assertEqual((status, r["error"]), (400, "route_unavailable"))
                status, r = c.call("/api/install", {"id": gid, "route": "rtx-remix-mc"})
                self.assertEqual((status, r["error"]), (400, "route_unavailable"))
                status, r = c.call("/api/install", {"id": gid, "route": "reshade-feeder", "openrr": True})
                self.assertEqual((status, r["error"]), (400, "openrr_unavailable"))
                status, r = c.call("/api/updates/apply", {"target": "rtxRemixMc"})
                self.assertEqual((status, r["error"]), (400, "rtx_mc_unavailable"))
                p = subprocess.run(["bash", str(pkg / "install.sh"), str(own), "optiscaler", "--model", "CC_SMALL_FP8"],
                                   stdin=subprocess.DEVNULL, capture_output=True, text=True)
                self.assertEqual(p.returncode, 1)
                self.assertIn("only in the 64-bit package", p.stderr)
                self.assertEqual(snapshot(own), orig[own])
                print("[e2e]   i686: optiscaler, openrr & rtx-remix-mc refused (API 400 + installer: %s)" % p.stderr.strip(), flush=True)

            expected_launch = {"optiscaler": LAUNCH_DXGI, "reshade-feeder": LAUNCH_DXGI,
                               "reshade-feeder-vulkan": LAUNCH_VK, "reshade-feeder-dx9": LAUNCH_VK}
            regular_routes = [r for r in routes if r != "rtx-remix-mc"]
            for i, route in enumerate(regular_routes):
                t0 = time.time()
                extra = {"openrr": True, "openrrSpoof": "full", "optipatcher": True} if (route == "optiscaler" and bits == 64) else {}
                job = self.install(c, gid, route, "CC_SMALL_FP8", "renodx", **extra)
                g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(gid))[1]["game"]
                self.assertTrue(g["status"]["installed"])
                self.assertEqual(g["status"]["route"], route)
                self.assertEqual(g["status"]["model"], "CC_SMALL_FP8")
                self.assertEqual(g["status"]["style"], "renodx")
                for name, expected in expected_optimized.items():
                    self.assertEqual((own / "dlssnr-amd" / name).read_bytes(), expected,
                                     "upstream optimized weights do not match fixture: " + name)
                if route == "optiscaler" and bits == 64:
                    openrr_v2 = (pkg / "optiscaler" / "asi" / "OtterRR.asi").is_file()
                    rr_dir_name = "OtterRR" if openrr_v2 else "openrr-amd"
                    rr_ini_name = "OtterRR.ini" if openrr_v2 else "openrr-amd.ini"
                    self.assertTrue(g["status"]["nr"])
                    self.assertTrue(g["status"]["openrr"])
                    self.assertTrue(g["status"]["optipatcher"])
                    self.assertEqual(g["status"]["openrrSpoof"], "full")
                    self.assertTrue((own / rr_dir_name / "nvngx_dlssd.dll").is_file())
                    self.assertTrue((own / rr_ini_name).is_file())
                self.assertEqual(g["record"]["launch"], expected_launch[route])
                self.assertEqual(job["result"]["launch"], expected_launch[route])
                self.check_manifest(own)
                # reinstall: other network and style (and disable OpenRR on optiscaler)
                job = self.install(c, gid, route, "CC_SILVER_AARDWOLD", "wilsjo2")
                g = c.call("/api/game?refresh=1&id=" + urllib.request.quote(gid))[1]["game"]
                self.assertEqual((g["status"]["route"], g["status"]["model"], g["status"]["style"]),
                                 (route, "CC_SILVER_AARDWOLD", "wilsjo2"))
                if route == "optiscaler" and bits == 64:
                    self.assertFalse(g["status"]["openrr"])
                    self.assertFalse((own / "openrr-amd").exists())
                    self.assertFalse((own / "OtterRR").exists())
                self.assertIn("Found a previous installation, removing it first.", [ln["t"] for ln in job["lines"]])
                self.check_manifest(own)
                for name, expected in expected_optimized.items():
                    self.assertEqual((own / "dlssnr-amd" / name).read_bytes(), expected)
                # remove: alternate between the launcher API and uninstall.sh
                if i % 2 == 0:
                    status, r = c.call("/api/uninstall", {"id": gid})
                    self.assertEqual(status, 200, r)
                    job = c.wait_job(r["job"]["id"])
                    self.assertEqual(job["state"], "done", job)
                    self.assertTrue(job["result"]["removed"])
                    how = "API"
                else:
                    p = subprocess.run(["bash", str(pkg / "uninstall.sh"), str(own)], stdin=subprocess.DEVNULL,
                                       capture_output=True, text=True)
                    self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
                    self.assertIn("Uninstalled from", p.stdout)
                    how = "uninstall.sh"
                self.assertEqual(snapshot(own), orig[own], "game folder not restored after %s (%s)" % (route, how))
                st = json.loads(state_path.read_text())
                self.assertNotIn(str(own), st["installs"])
                print("[e2e]   %-22s install -> status -> reinstall -> remove (%s) OK  %.1fs" % (route, how, time.time() - t0), flush=True)

            # logs
            status, r = c.call("/api/logs", {"id": gid})
            job = c.wait_job(r["job"]["id"])
            if job["state"] == "failed" and _lspci_without_gpu():
                # Upstream install.sh runs under `set -euo pipefail`; on a GPU-less host that has lspci (CI VMs),
                # `lspci | grep VGA` matches nothing and aborts collect_logs. Real systems always list a GPU.
                print("[e2e]   logs: skipped (lspci present but no display adapter on this host)", flush=True)
            else:
                self.assertEqual(job["state"], "done", job)
                self.assertTrue(Path(job["result"]["logs"]).is_file())
                Path(job["result"]["logs"]).unlink()
            self.assertEqual(snapshot(own), orig[own])

            # wrong-bitness game: installs with the installer's warning; then uninstall.sh --all removes both
            self.install(c, gid, "reshade-feeder", None, "renodx")
            job = self.install(c, oid, "reshade-feeder-vulkan", None, "renodx")
            self.assertTrue(any("DLLs of the other bitness will not load" in ln["t"] for ln in job["lines"]))
            st = json.loads(state_path.read_text())
            self.assertEqual(sorted(st["installs"]), sorted([str(own), str(other)]))
            p = subprocess.run(["bash", str(pkg / "uninstall.sh"), "--all"], stdin=subprocess.DEVNULL, capture_output=True, text=True)
            self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
            self.assertEqual(snapshot(own), orig[own])
            self.assertEqual(snapshot(other), orig[other])
            self.assertEqual(json.loads(state_path.read_text())["installs"], {})
            print("[e2e]   uninstall.sh --all restored both game folders", flush=True)
            fx.close()
            p = subprocess.run(["bash", str(pkg / "uninstall.sh"), "--purge-settings", "--desktop"], capture_output=True, text=True)
            self.assertEqual(p.returncode, 0, p.stderr)
            self.assertFalse(state_path.parent.exists())
            self.assertEqual((src / "install.sh").read_bytes(), src_install)
            for file, digest in original_delta_hashes.items():
                self.assertEqual(hashlib.sha256(file.read_bytes()).hexdigest(), digest, "E2E changed source " + str(file))
            self.assertFalse((src / "dlssnr-amd" / "CC_SILVER_AARDWOLD.bin").exists())
            self.assertFalse((src / "dlssnr-amd" / "CC_SMALL_FP8.bin").exists())
            self.assertFalse((src / "openrr-amd" / "nvngx_dlssd.dll").exists())
            self.assertFalse((src / "OtterRR" / "nvngx_dlssd.dll").exists())
        finally:
            for fx in fixtures:
                try:
                    fx.close()
                except Exception:
                    pass
            for k, v in saved_env.items():
                if v is None:
                    os.environ.pop(k, None)
                else:
                    os.environ[k] = v
            shutil.rmtree(str(work), ignore_errors=True)

    def install(self, c, gid, route, model, style, **extra):
        payload = {"id": gid, "route": route, "model": model, "style": style, "lumenite": False}
        payload.update(extra)
        status, r = c.call("/api/install", payload)
        self.assertEqual(status, 200, r)
        job = c.wait_job(r["job"]["id"])
        if job["state"] != "done":
            print("\n".join(ln["t"] for ln in job["lines"][-30:]))
        self.assertEqual(job["state"], "done", job["result"])
        return job

    def check_manifest(self, folder: Path):
        entries = library.read_manifest(folder)
        self.assertIn("dlssnr-amd-install.txt", entries)
        for e in entries:
            if e.rstrip("/") in library.RUNTIME_FILES:  # logs written by the game at run time
                continue
            self.assertTrue((folder / e.rstrip("/")).exists(), "manifest entry missing: %s" % e)


class TestAntiCheatDetector(unittest.TestCase):
    def test_all_13_engines_order_depth_and_negatives(self):
        cases = [
            ("Easy Anti-Cheat", "EasyAntiCheat/"),
            ("Easy Anti-Cheat", "start_protected_game.exe"),
            ("Easy Anti-Cheat", "Game/Binaries/Win64/Client-Win64-Shipping_EAC_EOS.exe"),
            ("BattlEye", "Game/Binaries/Win64/BattlEye/"),
            ("BattlEye", "BEService_x64.exe"),
            ("BattlEye", "DayZ_BE.exe"),
            ("Riot Vanguard", "live/VALORANT.exe"),
            ("nProtect GameGuard", "GameGuard/GameMon64.des"),
            ("XIGNCODE3", "XIGNCODE/x3.xem"),
            ("Ricochet", "atvi-randgrid_sr.sys"),
            ("ACE", "AntiCheatExpert/"),
            ("ACE", "SGuardSvc64.exe"),
            ("mhyprot", "mhyprot3.sys"),
            ("FACEIT", "FACEIT AC/"),
            ("FACEIT", "faceitclient.exe"),
            ("EA Javelin", "EAAntiCheat.GameServiceLauncher.exe"),
            ("PunkBuster", "pb/PnkBstrA.exe"),
            ("NetEase Anti-Cheat", "NeacSafe64.sys"),
            ("EQU8", "EQU8/equ8_helper.dll"),
        ]
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            for idx, (expected, rel) in enumerate(cases):
                g = base / f"case_{idx}"
                target = g / rel.rstrip("/")
                if rel.endswith("/"):
                    target.mkdir(parents=True)
                else:
                    write(target, "x")
                write(g / "Game.exe", "x")
                self.assertEqual(library.detect_anti_cheats(g), [expected], rel)

            clean = base / "clean"
            write(clean / "Game.exe", "x")
            write(clean / "data" / "textures.pak", "x")
            write(clean / "BE" / "readme.txt", "x")
            write(clean / "pb" / "config.cfg", "x")
            self.assertEqual(library.detect_anti_cheats(clean), [])

            multi = base / "multi"
            (multi / "BattlEye").mkdir(parents=True)
            (multi / "EasyAntiCheat").mkdir(parents=True)
            self.assertEqual(library.detect_anti_cheats(multi), ["Easy Anti-Cheat", "BattlEye"])

            shallow = base / "depth_ok"
            (shallow / "a" / "b" / "c" / "BattlEye").mkdir(parents=True)
            self.assertEqual(library.detect_anti_cheats(shallow), ["BattlEye"])
            too_deep = base / "depth_deep"
            (too_deep / "a" / "b" / "c" / "d" / "BattlEye").mkdir(parents=True)
            self.assertEqual(library.detect_anti_cheats(too_deep), [])

            outside = base / "outside"
            (outside / "EasyAntiCheat").mkdir(parents=True)
            write(outside / "Game.exe", "x")
            self.assertEqual(library.detect_anti_cheats(clean, outside / "Game.exe"), ["Easy Anti-Cheat"])

            linked = base / "linked"
            linked.mkdir()
            (linked / "sub").symlink_to(outside)
            self.assertEqual(library.detect_anti_cheats(linked), [])

            self.assertEqual(library.detect_anti_cheats(base / "does-not-exist"), [])

            # enrich() populates antiCheat on library entries
            make_pe(multi / "Game.exe", 64)
            entry = library.enrich({"id": "manual:ac", "source": "manual", "name": "AC Game", "installDir": str(multi), "art": {}})
            self.assertEqual(entry["antiCheat"], ["Easy Anti-Cheat", "BattlEye"])


class TestV250Parity(unittest.TestCase):
    @staticmethod
    def _make_remixbridge_pe64(path: Path, exports: list[str], extra: bytes = b"") -> Path:
        buf = bytearray(0x600)
        buf[0:2] = b"MZ"
        pe_off = 0x80
        struct.pack_into("<I", buf, 0x3C, pe_off)
        buf[pe_off:pe_off + 4] = b"PE\x00\x00"
        struct.pack_into("<HH", buf, pe_off + 4, 0x8664, 1)
        struct.pack_into("<H", buf, pe_off + 20, 0xF0)
        opt_off = pe_off + 24
        struct.pack_into("<H", buf, opt_off, 0x020B)
        struct.pack_into("<I", buf, opt_off + 108, 16)
        struct.pack_into("<II", buf, opt_off + 112, 0x1000, 0x200)
        sec_off = opt_off + 0xF0
        buf[sec_off:sec_off + 8] = b".rdata\x00\x00"
        struct.pack_into("<IIII", buf, sec_off + 8, 0x400, 0x1000, 0x400, 0x200)
        exp_off = 0x200
        struct.pack_into("<I", buf, exp_off + 24, len(exports))
        struct.pack_into("<I", buf, exp_off + 32, 0x1040)
        names_table_off = 0x240
        str_off = 0x280
        for idx, name in enumerate(exports):
            encoded = name.encode("ascii") + b"\x00"
            rva = 0x1000 + (str_off - 0x200)
            struct.pack_into("<I", buf, names_table_off + idx * 4, rva)
            buf[str_off:str_off + len(encoded)] = encoded
            str_off += len(encoded)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(bytes(buf) + extra)
        return path

    @staticmethod
    def _make_mc_jar(mods_dir: Path, filename: str, version: str) -> Path:
        mods_dir.mkdir(parents=True, exist_ok=True)
        jar = mods_dir / filename
        with zipfile.ZipFile(jar, "w") as zf:
            zf.writestr("fabric.mod.json", json.dumps({"schemaVersion": 1, "id": "rtx-remix-renderer", "version": version}))
        return jar

    @staticmethod
    def _make_stub_pkg(root: Path, rtx_mc_ver: str = "0.2.0-amd.1") -> Path:
        write(root / "VERSION", "2.5.0\n")
        write(root / "install.sh", "#!/usr/bin/env bash\nexit 0\n")
        (root / "install.sh").chmod(0o755)
        write(root / "dlssnr-amd" / "readme.txt", "stub\n")
        make_pe(root / "optiscaler" / "release" / "OptiScaler.dll", 64)
        write(root / "optiscaler" / "release" / "OptiScaler.ini", "[Plugins]\nLoadAsiPlugins = true\n[Menu]\nShortcutKey = auto\n")
        (root / "optiscaler" / "release" / "OptiScaler" / "plugins").mkdir(parents=True, exist_ok=True)
        make_pe(root / "optiscaler" / "asi" / "dlssnr-amd.asi", 64)
        make_pe(root / "optiscaler" / "asi" / "OtterRR.asi", 64)
        write(root / "OtterRR" / "shaders" / "ae.spv", "SPV")
        make_pe(root / "optiscaler" / "asi" / "CameraFilters.asi", 64)
        write(root / "CameraFilters" / "readme.txt", "cf")
        make_pe(root / "rtx-remix-mc" / "remixbridge.dll", 64)
        write(root / "rtx-remix-mc" / "VERSION", rtx_mc_ver + "\n")
        write(root / "ini" / "dlssnr-amd-optiscaler.ini", "[NRControl]\nMenuKey = End\n[RenoDX]\nNRToggleKey = F6\nNRScreenshotKey = F5\n[Network]\nHotkey = Ctrl+F11\n[Preprocess]\nHotkey = Ctrl+F10\n")
        return root

    def test_rtx_remix_mc_version_inspection(self):
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            # 1) marker 0.1.0 -> legacy_01x
            mc1 = base / "mc1"
            sdk1 = mc1 / "remix-sdk"
            sdk1.mkdir(parents=True)
            write(mc1 / ".rtx-remix-version", "0.1.0|abc123\n")
            r1 = library.inspect_rtx_remix_mc_version(sdk1, "0.2.0-amd.1")
            self.assertEqual((r1["warningKind"], r1["detectedVersion"]), ("legacy_01x", "0.1.0"))

            # 2) JAR 0.1.1 without marker -> legacy_01x
            mc2 = base / "mc2"
            sdk2 = mc2 / "remix-sdk"
            sdk2.mkdir(parents=True)
            self._make_mc_jar(mc2 / "mods", "rtx-remix-renderer-0.1.1.jar", "0.1.1")
            r2 = library.inspect_rtx_remix_mc_version(sdk2, "0.2.0-amd.1")
            self.assertEqual((r2["warningKind"], r2["detectedVersion"]), ("legacy_01x", "0.1.1"))

            # 3) PE64 legacy 0.1.x fallback (no marker, no jar)
            mc3 = base / "mc3"
            sdk3 = mc3 / "remix-sdk"
            self._make_remixbridge_pe64(sdk3 / "remixbridge.dll", ["Java_com_nvidia_rtxremix_RemixBridge_initialize"])
            r3 = library.inspect_rtx_remix_mc_version(sdk3, "0.2.0-amd.1")
            self.assertTrue(r3["peLegacy01x"])
            self.assertEqual((r3["warningKind"], r3["detectedVersion"]), ("legacy_01x", "0.1.x"))

            # 4) Patched PE64 containing OptiScaler.dll is skipped (not flagged as legacy)
            mc4 = base / "mc4"
            sdk4 = mc4 / "remix-sdk"
            self._make_remixbridge_pe64(
                sdk4 / "remixbridge.dll",
                ["Java_com_nvidia_rtxremix_RemixBridge_initialize"],
                extra=b"OptiScaler.dll",
            )
            r4 = library.inspect_rtx_remix_mc_version(sdk4, "0.2.0-amd.1")
            self.assertFalse(r4["peLegacy01x"])
            self.assertEqual(r4["warningKind"], "")

            # 5) Unlaunched upgrade: 0.2.0 over 0.1.1, and 0.2.1 over 0.2.0
            mc5 = base / "mc5"
            sdk5 = mc5 / "remix-sdk"
            sdk5.mkdir(parents=True)
            write(mc5 / ".rtx-remix-version", "0.1.1\n")
            self._make_mc_jar(mc5 / "mods", "rtx-remix-renderer-0.2.0.jar", "0.2.0")
            r5 = library.inspect_rtx_remix_mc_version(sdk5, "0.2.0-amd.1")
            self.assertEqual((r5["warningKind"], r5["modVersion"], r5["markerVersion"]), ("unlaunched_upgrade", "0.2.0", "0.1.1"))

            mc6 = base / "mc6"
            sdk6 = mc6 / "remix-sdk"
            sdk6.mkdir(parents=True)
            write(mc6 / ".rtx-remix-version", "0.2.0\n")
            self._make_mc_jar(mc6 / "mods", "rtx-remix-renderer-0.2.1.jar", "0.2.1")
            r6 = library.inspect_rtx_remix_mc_version(sdk6, "0.2.0-amd.1")
            self.assertEqual(r6["warningKind"], "unlaunched_upgrade")

            # 6) Matching 0.2.0 / 0.2.1 / 0.3.0 -> clean
            for ver in ("0.2.0", "0.2.1", "0.3.0"):
                mc_ok = base / f"mc_ok_{ver}"
                sdk_ok = mc_ok / "remix-sdk"
                sdk_ok.mkdir(parents=True)
                write(mc_ok / ".rtx-remix-version", ver + "\n")
                self._make_mc_jar(mc_ok / "mods", f"rtx-remix-renderer-{ver}.jar", ver)
                self.assertEqual(library.inspect_rtx_remix_mc_version(sdk_ok, "0.2.0-amd.1")["warningKind"], "")

            # 7) Fail-open when marker missing on 0.3.0
            mc_fo = base / "mc_fo"
            sdk_fo = mc_fo / "remix-sdk"
            sdk_fo.mkdir(parents=True)
            self._make_mc_jar(mc_fo / "mods", "rtx-remix-renderer-0.3.0.jar", "0.3.0")
            self.assertEqual(library.inspect_rtx_remix_mc_version(sdk_fo, "0.2.0-amd.1")["warningKind"], "")

    def test_sharecode_roundtrip_and_real_presets(self):
        nr_ini = (
            "[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n"
            "[RenoDX]\nEnabled = 1\nStrength = 0.75\n"
            "[Layer0]\nEnabled = 1\nBlend = 0.5\n"
        ).encode("utf-8")
        cf_ini = (
            "[CameraFilters]\nExposure = 0.25\nContrast = 1.1\nSaturation = 1.05\n"
        ).encode("utf-8")

        # NR only (MZ5/MZ6), CF only (MZ6), NR + CF combined (MZ6)
        c_nr = sharecode.encode(nr_ini, None, game="Cyberpunk2077", note="NR test")
        d_nr = sharecode.decode(c_nr)
        self.assertTrue(d_nr.has_dlssnr)
        self.assertFalse(d_nr.has_camera_filters)
        self.assertEqual(d_nr.note, "NR test")

        c_cf = sharecode.encode(None, cf_ini, game="Cyberpunk2077", note="CF only")
        d_cf = sharecode.decode(c_cf)
        self.assertEqual(d_cf.version, 6)
        self.assertFalse(d_cf.has_dlssnr)
        self.assertTrue(d_cf.has_camera_filters)
        self.assertEqual(d_cf.community_kind, "camerafilters-mz6")

        c_both = sharecode.encode(nr_ini, cf_ini, game="Cyberpunk2077", note="Both")
        d_both = sharecode.decode(c_both)
        self.assertEqual(d_both.version, 6)
        self.assertTrue(d_both.has_dlssnr and d_both.has_camera_filters)
        self.assertEqual(d_both.community_kind, "dlssnr-cf-mz6")
        self.assertIn("Exposure", sharecode.build_cf_ini_text(d_both))
        self.assertTrue(sharecode.summary(d_both, zh=True))
        self.assertTrue(sharecode.summary(d_both, zh=False))

        # CRC corruption rejected
        bad_crc = c_both[:-1] + ("0" if c_both[-1] != "0" else "1")
        with self.assertRaises(sharecode.CodeError):
            sharecode.decode(bad_crc)

        # Legacy MZ1-MZ3 rejected
        for legacy in ("MZ1:AAAA-0000", "MZ2:AAAA-0000", "MZ3:AAAA-0000"):
            with self.assertRaises(sharecode.CodeError):
                sharecode.decode(legacy)

        # Decode every real preset in bundled community presets.json and check kind match
        comm_dir = community.bundled_community_dir()
        self.assertIsNotNone(comm_dir)
        presets_doc = json.loads((comm_dir / "presets.json").read_text(encoding="utf-8"))
        self.assertGreaterEqual(len(presets_doc["presets"]), 1)
        for p in presets_doc["presets"]:
            dec = sharecode.decode(p["code"])
            self.assertTrue(
                community._matches_kind_and_code(p["kind"], dec),
                f"preset id={p.get('id')} kind={p.get('kind')} failed kind match",
            )

    def test_community_catalog_overrides_and_validation(self):
        with tempfile.TemporaryDirectory() as td:
            cache_dir = Path(td) / "cache"
            with patch.object(updates, "_http_get_bytes", side_effect=OSError("offline")):
                cat = community.load_catalog(cache_dir, manifest=None, force=True)
            self.assertTrue(cat["enabled"])
            self.assertGreaterEqual(len(cat["presets"]), 18)

            target = next((p for p in cat["presets"] if p.get("id") == "9"), None)
            self.assertIsNotNone(target)
            self.assertEqual(target["canonicalGame"], "wuwa")
            self.assertEqual(target["gameNameZh"], "鸣潮")
            self.assertEqual(target["gameNameEn"], "Wuthering Waves")

            by_q = community.filter_presets(cat["presets"], query="鸣潮", zh=True)
            self.assertTrue(any(p["id"] == target["id"] for p in by_q))
            by_kind = community.filter_presets(cat["presets"], kind=target["kind"], zh=False)
            self.assertTrue(all(p["kind"] == target["kind"] for p in by_kind))
            by_exe = community.filter_presets(cat["presets"], game_exe=target["exe"], zh=False)
            self.assertTrue(any(p["id"] == target["id"] for p in by_exe))
            if target["tags"]:
                by_tag = community.filter_presets(cat["presets"], tag=target["tags"][0], zh=False)
                self.assertTrue(all(target["tags"][0] in p["tags"] for p in by_tag))

            self.assertIsNotNone(community.find_duplicate(cat["presets"], target["fingerprint"], target["exe"]))
            self.assertIsNone(community.find_duplicate(cat["presets"], "00000000deadbeef", "nonexistent"))

            self.assertEqual(community.validate_https_url("https://nr.klang.top", relay=True), "https://nr.klang.top")
            self.assertIsNone(community.validate_https_url("http://nr.klang.top", relay=True))
            self.assertIsNone(community.validate_https_url("https://user:pass@nr.klang.top", relay=False))
            self.assertIsNone(community.validate_https_url("https://nr.klang.top:8443", relay=True))
            self.assertIsNone(community.validate_https_url("https://nr.klang.top?x=1", relay=True))
            self.assertIsNone(community.validate_https_url("https://nr.klang.top#frag", relay=False))

    def test_profiles_crud_validation_and_optiscaler_repair(self):
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            store = profiles.ProfileStore(base / "state")
            game = base / "game"
            game.mkdir()
            valid_font = game / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf"
            valid_font.parent.mkdir(parents=True)
            valid_font.write_bytes(b"TTF")
            valid_wine = addons._to_wine_path(valid_font)

            nr_txt = "[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n[RenoDX]\nEnabled = 1\n"
            cf_txt = "[CameraFilters]\nExposure = 0.2\n"
            opti_txt = (
                "[Plugins]\nLoadAsiPlugins = false\n"
                "[Menu]\nTTFFontPath = Z:\\nonexistent\\missing.ttf\n"
                "[Upscalers]\nDx12Upscaler = auto\n"
            )
            write(game / "dlssnr-amd.ini", nr_txt)
            write(game / "CameraFilters.ini", cf_txt)
            write(game / "OptiScaler.ini", opti_txt)

            # CRUD for all 3 kinds
            for kind, raw in (("dlssnr", nr_txt), ("camerafilters", cf_txt), ("optiscaler", opti_txt)):
                saved = store.save_from_game(kind, game, "base")
                self.assertIn(saved, store.list_profiles(kind))
                self.assertEqual(store.read_profile(kind, saved).decode("utf-8"), raw)
                imp = store.import_bytes(kind, raw.encode("utf-8"), "imported")
                self.assertIn(imp, store.list_profiles(kind))
                renamed = store.rename_profile(kind, imp, "renamed")
                self.assertIn(renamed, store.list_profiles(kind))
                self.assertNotIn(imp, store.list_profiles(kind))
                store.delete_profile(kind, renamed)
                self.assertNotIn(renamed, store.list_profiles(kind))

            # Cross-kind, [Preset], and oversized rejections
            with self.assertRaises(profiles.ProfileError) as cm1:
                store.import_bytes("dlssnr", cf_txt.encode("utf-8"), "wrong")
            self.assertEqual(cm1.exception.code, "wrongkind")
            with self.assertRaises(profiles.ProfileError) as cm2:
                store.import_bytes("camerafilters", b"[Preset]\nName=Warm\nExposure=0.5\n", "preset")
            self.assertEqual(cm2.exception.code, "wrongkind")
            with self.assertRaises(profiles.ProfileError) as cm3:
                store.import_bytes("dlssnr", b"[Network]\n" + b"a" * profiles.MAX_INI_BYTES, "huge")
            self.assertEqual(cm3.exception.code, "size")

            # Apply repairs LoadAsiPlugins=true, repairs dangling TTFFontPath, and creates .bak-*
            res = store.apply_profile("optiscaler", game, "base")
            self.assertTrue(res["backup"].startswith("OptiScaler.ini.bak-"))
            self.assertTrue((game / res["backup"]).is_file())
            patched = (game / "OptiScaler.ini").read_text(encoding="utf-8")
            self.assertIn("LoadAsiPlugins = true", patched)
            self.assertIn(f"TTFFontPath = {valid_wine}", patched)

            # Preserves valid Wine Z:\ font path
            keep_txt = f"[Plugins]\nLoadAsiPlugins = true\n[Menu]\nTTFFontPath = {valid_wine}\n"
            store.import_bytes("optiscaler", keep_txt.encode("utf-8"), "keepfont")
            store.apply_profile("optiscaler", game, "keepfont")
            self.assertIn(f"TTFFontPath = {valid_wine}", (game / "OptiScaler.ini").read_text(encoding="utf-8"))

    def test_hotkeys_canonicalize_and_update(self):
        self.assertEqual(hotkeys.canonicalize_hotkey("control + shift + f10"), "Ctrl+Shift+F10")
        self.assertEqual(hotkeys.canonicalize_hotkey("alt+end"), "Alt+End")
        self.assertIsNone(hotkeys.canonicalize_hotkey("Ctrl+Shift"))
        self.assertIsNone(hotkeys.canonicalize_hotkey("Ctrl+A+B"))

        orig = "; header comment\n[RenoDX]\n; keep me\nNRToggleKey = F6\n"
        updated = hotkeys.update_ini_text(orig, {"RenoDX|NRToggleKey": "F7", "Network|Hotkey": "Ctrl+F12"})
        self.assertIn("; header comment", updated)
        self.assertIn("; keep me", updated)
        self.assertIn("NRToggleKey = F7", updated)
        self.assertIn("[Network]\nHotkey = Ctrl+F12", updated)

        with tempfile.TemporaryDirectory() as td:
            g = Path(td)
            write(g / "OptiScaler.ini", "[Menu]\nShortcutKey = 0x24\n")
            self.assertEqual(hotkeys.read_optiscaler_menu_key(g), "Home")
            write(g / "OptiScaler.ini", "[Menu]\nShortcutKey = auto\n")
            self.assertEqual(hotkeys.read_optiscaler_menu_key(g), "Insert")
            write(g / "OptiScaler.ini", "[Menu]\nShortcutKey = false\n")
            self.assertEqual(hotkeys.read_optiscaler_menu_key(g), "")

    def test_cf_tools_feedback_and_presets_ini(self):
        known = cf_tools.extract_hlsl_crcs(["tonemap_0xdeadbeef.hlsl", "bloom_0x12345678.hlsl"])
        report = "\n".join([
            "CameraFilters 5.1.1 feedback-v1",
            "begin backend_state=ok",
            "00000001 draw DEADBEEF 1 1 0 42",
            "00000002 dispatch 0000AAAA 1 1 0 10",
            "created_ps CAFEBABE 1",
            "end backend_state=ok rows=2 presents=12 unknown=0 dropped=0 created_ps_dropped=0 reason=0",
        ])
        res = cf_tools.analyze_feedback(report, zh=True, known_crcs=known)
        self.assertEqual(res["totalCalls"], 52)
        self.assertEqual(res["createdOnly"], 1)
        self.assertEqual(res["matchedCrcs"], 1)
        self.assertEqual(res["unseenCrcs"], 1)
        self.assertFalse(res["incomplete"])
        self.assertTrue(res["topCrcs"][0]["matched"])

        with self.assertRaises(ValueError):
            cf_tools.analyze_feedback("not a feedback report")
        with self.assertRaises(ValueError):
            cf_tools.analyze_feedback("CameraFilters 5.1.1 feedback-v1\n" + "x" * (cf_tools.MAX_FEEDBACK_BYTES + 1))

        ini_text = "[Preset]\nName=Cinema\nExposure=0.5\nContrast=1.2\n"
        rows = cf_tools.parse_presets_ini(ini_text)
        self.assertEqual(len(rows), 1)
        self.assertEqual(rows[0]["Name"], "Cinema")
        with self.assertRaises(ValueError):
            cf_tools.parse_presets_ini("[Preset]\nName=Bad\nExposure=9.9\n")
        with self.assertRaises(ValueError):
            cf_tools.parse_presets_ini("[Preset]\nName=Bad\nUnknownSlider=1\n")

        with tempfile.TemporaryDirectory() as td:
            p = Path(td) / "presets.ini"
            p.write_text(ini_text, encoding="utf-8")
            next_rows = cf_tools.append_preset(p, ini_text, {"Name": "Warm", "Temperature": "0.3"})
            self.assertEqual([r["Name"] for r in next_rows], ["Cinema", "Warm"])
            self.assertTrue((Path(td) / "presets.ini.bak").is_file())
            self.assertEqual((Path(td) / "presets.ini.bak").read_text(encoding="utf-8"), ini_text)

    def test_proxy_wiki_relocation_and_detection(self):
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            pkg_root = self._make_stub_pkg(base / "pkg")
            compat_dir = base / "pkg"
            write(compat_dir / "proxy-profiles.json", json.dumps({
                "schema": 1, "revision": 10, "reviewed": "2026-12-01",
                "proxies": list(proxy_wiki.PROXY_NAMES),
                "profiles": [{
                    "id": "cyberpunk-2077",
                    "names": ["Cyberpunk 2077"],
                    "pathSegments": ["Cyberpunk2077"],
                    "preferred": "winmm.dll",
                    "alternatives": ["version.dll"],
                    "notesEn": "Wiki says winmm",
                    "notesZh": "Wiki 建议 winmm",
                    "optiPatcher": True,
                    "sourceFormat": "wiki",
                }],
            }))
            write(compat_dir / "launcher-overrides.json", json.dumps({
                "schema": 1, "revision": 1, "reviewed": "2026-12-02",
                "profiles": [{
                    "id": "cp-override",
                    "names": ["Cyberpunk 2077"],
                    "preferred": "dbghelp.dll",
                    "alternatives": ["winmm.dll"],
                    "notesEn": "Override dbghelp",
                    "notesZh": "覆盖为 dbghelp",
                }],
            }))
            advisor = proxy_wiki.ProxyAdvisor(base / "cache", pkg_root=pkg_root)
            rec = advisor.recommend({"name": "Cyberpunk 2077", "folder": "/g/Cyberpunk 2077", "exe": "Cyberpunk2077.exe"})
            self.assertTrue(rec["matched"])
            self.assertTrue(rec["isOverride"])
            self.assertEqual(rec["preferred"], "dbghelp.dll")
            self.assertTrue(rec["optiPatcher"])  # inherited from wiki match

            # parse_wiki_markdown parses table rows and drop-guard rejects drastic shrinkage
            md = "\n".join([
                "| Game | Compat | OptiPatcher | Notes |",
                "| --- | --- | --- | --- |",
                "| [Alpha](https://github.com/optiscaler/OptiScaler/wiki/Alpha) | \u2705 | \u2728 | Use winmm.dll; do not use dxgi.dll. |",
                "| Beta | \u274C | | Broken |",
            ])
            parsed = proxy_wiki.parse_wiki_markdown(md, seed_doc={"revision": 5, "profiles": []})
            self.assertEqual(len(parsed["profiles"]), 1)
            self.assertEqual(parsed["profiles"][0]["preferred"], "winmm.dll")
            self.assertTrue(parsed["profiles"][0]["optiPatcher"])
            with self.assertRaises(ValueError):
                proxy_wiki.parse_wiki_markdown(
                    md,
                    seed_doc={
                        "revision": 5,
                        "profiles": [{"id": f"w{i}", "sourceFormat": "wiki"} for i in range(10)],
                    },
                )

            # install_optiscaler_only with non-dxgi proxy
            pkg = Package(pkg_root)
            g_only = base / "g_only"
            g_only.mkdir()
            logs_only: list[tuple[str, str]] = []
            rc = addons.install_optiscaler_only(pkg, g_only, lambda k, m: logs_only.append((k, m)), proxy="winmm.dll")
            self.assertEqual(rc, 0)
            self.assertTrue((g_only / "winmm.dll").is_file())
            self.assertFalse((g_only / "dxgi.dll").exists())
            self.assertTrue(any('WINEDLLOVERRIDES="winmm=n,b" %command%' in m for _, m in logs_only))
            self.assertEqual(library.detect_install(g_only)["proxy"], "winmm.dll")

            # apply_optiscaler_addons relocation restores backed-up original dxgi.dll and updates manifest atomically
            g_reloc = base / "g_reloc"
            g_reloc.mkdir()
            (g_reloc / "OptiScaler" / "plugins").mkdir(parents=True)
            write(g_reloc / "OptiScaler.ini", "[Plugins]\nLoadAsiPlugins = true\n")
            write(g_reloc / "dxgi.dll", "OPTISCALER_DLL")
            write(g_reloc / addons.BACKUP_DIR / "dxgi.dll", "ORIG_GAME_DXGI")
            write(g_reloc / library.MANIFEST, "\n".join([
                "# format=v2-per-file",
                "F " + library.MANIFEST,
                "B dxgi.dll",
                "F dxgi.dll",
                "F OptiScaler.ini",
                "M OptiScaler",
            ]) + "\n")
            logs_reloc: list[tuple[str, str]] = []
            rc2 = addons.apply_optiscaler_addons(
                pkg, g_reloc, want_nr=False, want_openrr=False, openrr_spoof="auto",
                want_optipatcher=False, dlssd_path=None,
                log=lambda k, m: logs_reloc.append((k, m)),
                proxy="winmm.dll",
            )
            self.assertEqual(rc2, 0)
            self.assertEqual((g_reloc / "dxgi.dll").read_text(encoding="utf-8"), "ORIG_GAME_DXGI")
            self.assertEqual((g_reloc / "winmm.dll").read_text(encoding="utf-8"), "OPTISCALER_DLL")
            mf_lines = (g_reloc / library.MANIFEST).read_text(encoding="utf-8").splitlines()
            self.assertIn("F winmm.dll", mf_lines)
            self.assertNotIn("F dxgi.dll", mf_lines)
            self.assertNotIn("B dxgi.dll", mf_lines)
            self.assertTrue(any('WINEDLLOVERRIDES="winmm=n,b" %command%' in m for _, m in logs_reloc))
            self.assertEqual(library.detect_install(g_reloc)["proxy"], "winmm.dll")

            # Foreign winhttp.dll detection
            g_for = base / "g_for"
            make_pe(g_for / "Game.exe", 64)
            write(g_for / "winhttp.dll", "OTHER_MOD")
            self.assertEqual(library.detect_install(g_for)["foreign"], "winhttp.dll")

    def test_diagnostics_classify_triage_and_pack(self):
        self.assertEqual(diagnostics.classify_amd_pci("0x7550"), "rdna4")
        self.assertEqual(diagnostics.classify_amd_pci("0x744c"), "rdna3")
        self.assertEqual(diagnostics.classify_amd_pci("0x73bf"), "rdna2")
        self.assertEqual(diagnostics.classify_gpu_name("AMD Radeon RX 9070 XT"), "rdna4")
        self.assertEqual(diagnostics.classify_gpu_name("AMD Radeon RX 7900 XTX"), "rdna3")
        self.assertEqual(diagnostics.classify_gpu_name("AMD Radeon RX 6800 XT"), "rdna2")
        self.assertEqual(diagnostics.parse_mesa_version("Mesa 26.3.1 (git-abc)"), ("26.3.1", (26, 3, 1)))

        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            g = base / "mc_game"
            (g / "OptiScaler" / "plugins").mkdir(parents=True)
            write(g / "OptiScaler" / "plugins" / "OtterRR.asi", "asi")
            write(g / "d3d9.dll", "d3d9")
            write(g / "remixbridge.dll", "rb")
            write(g / "OptiScaler.ini", "[Plugins]\nLoadAsiPlugins = false\n[Spoofing]\nVulkanExtensionSpoofing = false\n")
            home_str = str(Path.home())
            write(g / "OptiScaler.log", f"INFO path={home_str}/Games/mc\n")

            hw_bad = {"cpu": "Ryzen", "memoryGb": 32, "primaryGpu": "RX 6800", "arch": "rdna2", "mesaVersion": "25.2.0", "mesaMeetsOpenRr": False}
            tri = diagnostics.triage_game_logs(g, hw_bad)
            codes = {f["code"] for f in tri["findings"]}
            for expected in ("rdna2_unsupported", "mesa_too_old", "missing_dlssd", "load_asi_disabled", "mc_vulkan_spoof_missing"):
                self.assertIn(expected, codes)

            # Healthy game
            g_ok = base / "ok_game"
            (g_ok / "OptiScaler" / "plugins").mkdir(parents=True)
            write(g_ok / "OptiScaler.ini", "[Plugins]\nLoadAsiPlugins = true\n")
            hw_ok = {"cpu": "Ryzen", "memoryGb": 32, "primaryGpu": "RX 9070 XT", "arch": "rdna4", "mesaVersion": "26.3.0", "mesaMeetsOpenRr": True}
            self.assertEqual([f["code"] for f in diagnostics.triage_game_logs(g_ok, hw_ok)["findings"]], ["healthy"])

            # Diagnostic ZIP scrubbing
            zp = diagnostics.pack_diagnostic_zip(g, base / "out", hw_bad)
            self.assertTrue(zp.is_file() and zp.name.startswith("RedOtter-logs-"))
            zp_zh = diagnostics.pack_diagnostic_zip(g, base / "out", hw_bad, lang="zh")
            self.assertTrue(zp_zh.is_file() and zp_zh.name.startswith("红水獭日志包-"))
            with zipfile.ZipFile(zp, "r") as zf:
                log_txt = zf.read("logs/OptiScaler.log").decode("utf-8")
                self.assertIn("/home/<user_redacted>", log_txt)
                if home_str != "/":
                    self.assertNotIn(home_str, log_txt)

    def test_app_js_cf_mc_and_fg_notice_copy(self):
        app_js = (HERE / "web" / "app.js").read_text(encoding="utf-8")
        m = re.search(r"const defCameraFilters = ([^;]+);", app_js)
        self.assertIsNotNone(m)
        self.assertNotIn("!isRtxMc", m.group(1))
        self.assertIn("XeFG（近期社区推荐）：", app_js)
        self.assertIn("XeFG (community picks):", app_js)
        self.assertIn("因原生 DLSSG 帧生成自身质量问题，相关项目不做推荐。", app_js)
        self.assertIn("https://github.com/FakeMichau/dlssg-to-xefg", app_js)
        self.assertIn("https://github.com/Overclockers/XeFG-Native-ACO", app_js)

    def test_v250_http_routes(self):
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            pkg_root = self._make_stub_pkg(base / "pkg")
            home = base / "home"
            home.mkdir()
            (home / "Downloads").mkdir()
            fx = ServerFixture(pkg_root, home, base / "state.json")
            try:
                c = fx.client
                # Add a normal OptiScaler game
                game = home / "Games" / "Demo"
                make_pe(game / "Demo.exe", 64)
                write(game / "dlssnr-amd.ini", "[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n[RenoDX]\nEnabled = 1\n")
                write(game / "CameraFilters.ini", "[CameraFilters]\nExposure = 0.3\n")
                write(game / "OptiScaler.ini", "[Plugins]\nLoadAsiPlugins = true\n[Menu]\nShortcutKey = auto\n")
                st, r = c.call("/api/library/add", {"path": str(game)})
                self.assertEqual(st, 200, r)
                gid = r["id"]

                # Sharecode export / preview / apply
                st, exp = c.call("/api/sharecode/export", {"id": gid, "includeNr": True, "includeCf": True, "note": "route"})
                self.assertEqual((st, exp["ok"], exp["kind"]), (200, True, "dlssnr-cf-mz6"))
                st, prev = c.call("/api/sharecode/preview", {"id": gid, "code": exp["code"]})
                self.assertEqual((st, prev["ok"], prev["version"]), (200, True, 6))
                st, app_sc = c.call("/api/sharecode/apply", {"id": gid, "code": exp["code"]})
                self.assertEqual((st, app_sc["ok"]), (200, True))

                # Profiles CRUD + export
                st, ps = c.call("/api/profiles/save", {"id": gid, "kind": "dlssnr", "name": "p1"})
                self.assertEqual((st, ps["ok"]), (200, True))
                st, pl = c.call(f"/api/profiles?id={urllib.parse.quote(gid)}")
                self.assertEqual(st, 200)
                self.assertIn("p1", pl["profiles"]["dlssnr"])
                st, raw_exp = c.call("/api/profiles/export?kind=dlssnr&name=p1", raw=True)
                self.assertEqual(st, 200)
                self.assertIn(b"[Network]", raw_exp)
                st, pr = c.call("/api/profiles/rename", {"kind": "dlssnr", "name": "p1", "newName": "p2"})
                self.assertEqual((st, pr["name"]), (200, "p2"))
                st, pa = c.call("/api/profiles/apply", {"id": gid, "kind": "dlssnr", "name": "p2"})
                self.assertEqual((st, pa["ok"]), (200, True))
                st, pi = c.call("/api/profiles/import", {"kind": "camerafilters", "name": "cf1", "content": "[CameraFilters]\nExposure = 0.1\n"})
                self.assertEqual((st, pi["ok"]), (200, True))
                st, pd = c.call("/api/profiles/delete", {"kind": "dlssnr", "name": "p2"})
                self.assertEqual((st, pd["ok"]), (200, True))

                # Hotkeys GET / POST
                st, hk = c.call(f"/api/hotkeys?id={urllib.parse.quote(gid)}")
                self.assertEqual((st, hk["ok"], hk["optiMenuKey"]), (200, True, "Insert"))
                st, hks = c.call("/api/hotkeys", {"id": gid, "updates": {"RenoDX|NRToggleKey": "F7"}})
                self.assertEqual((st, hks["ok"]), (200, True))

                # CF feedback & presets GET / import / export
                fb_txt = "CameraFilters 5.1.1 feedback-v1\nbegin backend_state=ok\n00000001 draw DEADBEEF 1 1 0 5\nend backend_state=ok rows=1 presents=1 unknown=0 dropped=0 created_ps_dropped=0 reason=0\n"
                st, fb = c.call("/api/cf/feedback", {"text": fb_txt, "lang": "zh"})
                self.assertEqual((st, fb["ok"], fb["totalCalls"]), (200, True, 5))
                presets_file = home / "wine" / "presets.ini"
                presets_file.parent.mkdir(parents=True)
                init_snap = "[Preset]\nName=Base\nExposure=0\n"
                presets_file.write_text(init_snap, encoding="utf-8")
                st, cg = c.call(f"/api/cf/presets?id={urllib.parse.quote(gid)}&path={urllib.parse.quote(str(presets_file))}")
                self.assertEqual((st, cg["ok"], len(cg["presets"])), (200, True, 1))
                st, ci = c.call("/api/cf/presets/import", {
                    "path": str(presets_file),
                    "snapshot": cg["snapshot"],
                    "text": "[Preset]\nName=Added\nContrast=1.1\n",
                })
                self.assertEqual((st, ci["ok"], len(ci["presets"])), (200, True, 2))
                st, ce = c.call(f"/api/cf/presets/export?path={urllib.parse.quote(str(presets_file))}&name=Added", raw=True)
                self.assertEqual(st, 200)
                self.assertIn(b"Name=Added", ce)

                # Proxy recommend & diagnostics triage / pack
                st, prc = c.call(f"/api/proxy/recommend?id={urllib.parse.quote(gid)}")
                self.assertEqual((st, prc["ok"]), (200, True))
                self.assertIn("winmm.dll", prc["proxyNames"])
                st, tri = c.call(f"/api/diagnostics/triage?id={urllib.parse.quote(gid)}")
                self.assertEqual((st, tri["ok"]), (200, True))
                st, pk = c.call("/api/diagnostics/pack", {"id": gid})
                self.assertEqual((st, pk["ok"]), (200, True))
                self.assertTrue(Path(pk["path"]).is_file())

                # RTX Remix MC 409 legacy_01x and unlaunched_upgrade + forceRtxMcVersion
                mc_legacy = home / "mc_legacy"
                (mc_legacy / "remix-sdk").mkdir(parents=True)
                make_pe(mc_legacy / "remix-sdk" / "d3d9.dll", 64)
                make_pe(mc_legacy / "remix-sdk" / "remixbridge.dll", 64)
                write(mc_legacy / ".rtx-remix-version", "0.1.1\n")
                st, r_leg = c.call("/api/library/add", {"path": str(mc_legacy / "remix-sdk")})
                self.assertEqual(st, 200, r_leg)
                leg_id = r_leg["id"]
                st, err_leg = c.call("/api/install", {"id": leg_id, "route": "rtx-remix-mc"})
                self.assertEqual((st, err_leg["error"]), (409, "rtx_mc_legacy_version"))
                st, ok_leg = c.call("/api/install", {"id": leg_id, "route": "rtx-remix-mc", "forceRtxMcVersion": True})
                self.assertEqual(st, 200, ok_leg)
                job_leg = c.wait_job(ok_leg["job"]["id"])
                self.assertEqual(job_leg["exitCode"], 0, job_leg)

                mc_unl = home / "mc_unl"
                (mc_unl / "remix-sdk").mkdir(parents=True)
                make_pe(mc_unl / "remix-sdk" / "d3d9.dll", 64)
                make_pe(mc_unl / "remix-sdk" / "remixbridge.dll", 64)
                write(mc_unl / ".rtx-remix-version", "0.1.1\n")
                self._make_mc_jar(mc_unl / "mods", "rtx-remix-renderer-0.2.0.jar", "0.2.0")
                st, r_unl = c.call("/api/library/add", {"path": str(mc_unl / "remix-sdk")})
                self.assertEqual(st, 200, r_unl)
                unl_id = r_unl["id"]
                st, err_unl = c.call("/api/install", {"id": unl_id, "route": "rtx-remix-mc"})
                self.assertEqual((st, err_unl["error"]), (409, "rtx_mc_unlaunched_upgrade"))
                st, ok_unl = c.call("/api/install", {"id": unl_id, "route": "rtx-remix-mc", "forceRtxMcVersion": True})
                self.assertEqual(st, 200, ok_unl)
                job_unl = c.wait_job(ok_unl["job"]["id"])
                self.assertEqual(job_unl["exitCode"], 0, job_unl)
            finally:
                fx.close()

    def test_review_regressions(self):
        # 1) community.load_catalog & proxy_wiki.refresh_from_wiki unpack (status, body, headers) correctly
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)
            nr_ini = b"[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n[RenoDX]\nEnabled = 1\n"
            code = sharecode.encode(nr_ini, None, game="TestGame", note="ok")
            remote_presets = {
                "schema": 1,
                "presets": [
                    {
                        "id": "1",
                        "kind": sharecode.decode(code).community_kind,
                        "exe": "TestGame",
                        "game": "TestGame",
                        "gameName": "TestGame",
                        "code": code,
                        "tags": "not-a-list",
                        "useCount": "invalid",
                    }
                ],
            }
            def fake_get(url, *args, **kwargs):
                if url.endswith("presets.json"):
                    return 200, json.dumps(remote_presets).encode("utf-8"), {"Content-Type": "application/json"}
                return 200, b"{}", {}
            with patch.object(updates, "_http_get_bytes", side_effect=fake_get):
                cat = community.load_catalog(base / "cache", manifest=None, force=True)
            self.assertEqual(len(cat["presets"]), 1)
            self.assertEqual(cat["presets"][0]["tags"], [])
            self.assertEqual(cat["presets"][0]["useCount"], 0)

            md = "| Game | Compat | OptiPatcher | Notes |\n| --- | --- | --- | --- |\n| Gamma | \u2705 | \u2728 | Use version.dll |\n"
            advisor = proxy_wiki.ProxyAdvisor(base / "wiki_cache", pkg_root=None)
            advisor._doc = {"schema": 1, "revision": 1, "reviewed": "2026-12-01", "proxies": list(proxy_wiki.PROXY_NAMES), "profiles": []}
            with patch.object(updates, "_http_get_bytes", return_value=(200, md.encode("utf-8"), {"Content-Type": "text/plain"})):
                ref = advisor.refresh_from_wiki()
            self.assertTrue(ref["ok"])
            self.assertEqual(advisor.recommend({"name": "Gamma"})["preferred"], "version.dll")

            # 2) community.publish_preset works against real updates._open_https_once signature + sends POST body
            captured = {}
            class _FakeResp:
                status = 200
                headers = {"Content-Type": "application/json"}
                def __init__(self):
                    self._buf = io.BytesIO(json.dumps({"status": "accepted", "relayId": "rid-123"}).encode("utf-8"))
                def read1(self, n):
                    return self._buf.read(n)
                def close(self):
                    pass
            class _FakeOpener:
                def open(self, req, timeout=None):
                    captured["url"] = req.full_url
                    captured["method"] = req.get_method()
                    captured["data"] = req.data
                    return _FakeResp()
            with patch.object(updates.urllib.request, "build_opener", return_value=_FakeOpener()), \
                 patch.object(updates, "_host_is_private_or_internal", return_value=False):
                rid = community.publish_preset(
                    "https://nr.klang.top",
                    sharecode.decode(code).community_kind,
                    "TestGame",
                    "TestGame",
                    code,
                    {"cpu": "Ryzen", "gpu": "RX 9070 XT", "memoryGb": 32},
                    ["balanced"],
                    {"launcher": "2.5.0", "dlssnr": "0.1.2m7", "cameraFilters": "5.1.1"},
                )
            self.assertEqual(rid, "rid-123")
            self.assertEqual(captured["method"], "POST")
            self.assertEqual(captured["url"], "https://nr.klang.top/api/presets")
            self.assertIsInstance(captured["data"], bytes)
            self.assertIn(b'"code"', captured["data"])

            # 3) _request_via_proxy_tunnel includes Content-Length + body bytes
            sent = bytearray()
            class _FakeSock:
                def settimeout(self, t):
                    pass
                def close(self):
                    pass
                def sendall(self, data):
                    sent.extend(data)
                def recv(self, n):
                    return b""
            class _TlsSock(_FakeSock):
                def do_handshake(self):
                    pass
            class _TlsCtx:
                minimum_version = None
                def wrap_socket(self, sock, server_hostname=None, do_handshake_on_connect=False):
                    return _TlsSock()
            with patch.object(updates.socket, "create_connection", return_value=_FakeSock()), \
                 patch.object(updates.ssl, "create_default_context", return_value=_TlsCtx()), \
                 patch.object(updates, "_http_connect_handshake"), \
                 patch.object(updates, "_read_http_response", return_value=(200, {}, b"ok")):
                updates._request_via_proxy_tunnel(
                    "https://nr.klang.top/api/presets", "POST", {"Content-Type": "application/json"},
                    1024, 5.0, {"mode": "http", "host": "127.0.0.1", "port": 8080}, body=b'{"a":1}',
                )
            self.assertIn(b"Content-Length: 7\r\n", bytes(sent))
            self.assertTrue(bytes(sent).endswith(b'\r\n\r\n{"a":1}'))

            # 4) diagnostics PCI classification fixes & REMIXAPI non-error line not flagged
            self.assertEqual(diagnostics.classify_amd_pci("0x164D"), "rdna2")
            self.assertEqual(diagnostics.classify_amd_pci("0x1681"), "rdna2")
            self.assertEqual(diagnostics.classify_amd_pci("0x7420"), "rdna2")
            g_ok = base / "mc_ok"
            g_ok.mkdir()
            write(g_ok / "OptiScaler.log", "INFO REMIXAPI initialized OK\nINFO remixbridge version 0.2.0 loaded\n")
            hw_ok = {"arch": "rdna4", "mesaMeetsOpenRr": True}
            self.assertEqual([f["code"] for f in diagnostics.triage_game_logs(g_ok, hw_ok)["findings"]], ["healthy"])

            # 5) ProfileStore case-only rename collision check on case-sensitive POSIX
            store = profiles.ProfileStore(base / "pstate")
            store.import_bytes("dlssnr", nr_ini, "MyProf")
            store.import_bytes("dlssnr", nr_ini, "myprof")
            has_both = (store._dir("dlssnr") / "MyProf.ini").exists() and (store._dir("dlssnr") / "myprof.ini").exists()
            if has_both:
                with self.assertRaises(profiles.ProfileError) as cm:
                    store.rename_profile("dlssnr", "MyProf", "myprof")
                self.assertEqual(cm.exception.code, "exists")

            # 6) rtxRemixMc schema 2 archive missing compat.json is rejected
            pkg_root = self._make_stub_pkg(base / "rtx_pkg")
            mgr = updates.UpdateManager(base / "ucache", Package(pkg_root))
            pe64 = (pkg_root / "rtx-remix-mc" / "remixbridge.dll").read_bytes()
            zbuf = io.BytesIO()
            with zipfile.ZipFile(zbuf, "w") as zf:
                zf.writestr("remixbridge.dll", pe64)
            zbytes = zbuf.getvalue()
            with self.assertRaises(ValueError):
                mgr._stage_rtx_mc_archive(
                    zbytes, "0.2.0-amd.2", hashlib.sha256(zbytes).hexdigest(), "2026-12-31", expected_layout_schema=2,
                )

            # 7) /api/cf/feedback accepts > 1 MB JSON body
            home = base / "fb_home"
            home.mkdir()
            fx = ServerFixture(pkg_root, home, base / "fb_state.json")
            try:
                filler = "\n".join(["# " + ("x" * 3800)] * 320)  # ~1.2 MB, each line < 4096 chars
                big_report = (
                    "CameraFilters 5.1.1 feedback-v1\nbegin backend_state=ok\n"
                    "00000001 draw DEADBEEF 1 1 0 1\n"
                    + filler
                    + "\nend backend_state=ok rows=1 presents=10 unknown=0 dropped=0 created_ps_dropped=0 reason=0\n"
                )
                self.assertGreater(len(big_report.encode("utf-8")), 1 << 20)
                st, fb = fx.client.call("/api/cf/feedback", {"text": big_report, "lang": "en"})
                self.assertEqual((st, fb["ok"], fb["rows"]), (200, True, 1))
            finally:
                fx.close()

    def test_v250_release_blockers_and_config_safety(self):
        with tempfile.TemporaryDirectory() as td:
            base = Path(td)

            # 1) UTF-16LE BOM hotkeys round-trip + invalid encoding refused without modifying file
            g_hk = base / "hk_game"
            g_hk.mkdir()
            nr_text = "; 注释\r\n[RenoDX]\r\nNRToggleKey = F6\r\n[Network]\r\nModel = CC_SMALL_FP8_OPTIMIZED\r\n"
            nr_utf16 = b"\xff\xfe" + nr_text.encode("utf-16-le")
            (g_hk / "dlssnr-amd.ini").write_bytes(nr_utf16)
            (g_hk / "OptiScaler.ini").write_bytes(b"\xff\xfe" + "[Menu]\r\nShortcutKey = 0x24\r\n".encode("utf-16-le"))

            hk_info = hotkeys.read_hotkeys(g_hk, None)
            self.assertEqual(hk_info["values"]["RenoDX|NRToggleKey"], "F6")
            self.assertEqual(hk_info["optiMenuKey"], "Home")

            hotkeys.save_hotkeys(g_hk, None, {"RenoDX|NRToggleKey": "F7"})
            saved_bytes = (g_hk / "dlssnr-amd.ini").read_bytes()
            self.assertTrue(saved_bytes.startswith(b"\xff\xfe"))
            saved_text = saved_bytes[2:].decode("utf-16-le")
            self.assertNotIn("\ufffd", saved_text)
            self.assertIn("NRToggleKey = F7", saved_text)
            self.assertIn("Model = CC_SMALL_FP8_OPTIMIZED", saved_text)
            self.assertIn("; 注释", saved_text)

            bad_bytes = b"\x80\x81\xff"
            (g_hk / "dlssnr-amd.ini").write_bytes(bad_bytes)
            with self.assertRaises(ValueError):
                hotkeys.save_hotkeys(g_hk, None, {"RenoDX|NRToggleKey": "F8"})
            self.assertEqual((g_hk / "dlssnr-amd.ini").read_bytes(), bad_bytes)

            # 2) NR + CF combined sharecode rolls back dlssnr-amd.ini if CameraFilters.ini replace fails
            g_sc = base / "sc_game"
            g_sc.mkdir()
            nr_orig = b"[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n[RenoDX]\nEnabled = 1\nStrength = 0.5\n"
            cf_orig = b"[CameraFilters]\nExposure = 0.1\n"
            nr_new_src = b"[Network]\nModel = CC_SMALL_FP8_OPTIMIZED\n[RenoDX]\nEnabled = 1\nStrength = 0.9\n"
            cf_new_src = b"[CameraFilters]\nExposure = 0.8\n"
            combo_code = sharecode.encode(nr_new_src, cf_new_src, game="Combo", note="rb")
            (g_sc / "dlssnr-amd.ini").write_bytes(nr_orig)
            (g_sc / "CameraFilters.ini").write_bytes(cf_orig)

            real_replace = os.replace
            def fail_cf_replace(src, dst):
                if Path(dst).name == "CameraFilters.ini":
                    raise PermissionError("simulated CF lock")
                return real_replace(src, dst)

            with patch.object(sharecode.os, "replace", side_effect=fail_cf_replace):
                with self.assertRaises(PermissionError):
                    sharecode.apply_share_code_to_game(g_sc, combo_code)
            self.assertEqual((g_sc / "dlssnr-amd.ini").read_bytes(), nr_orig)
            self.assertEqual((g_sc / "CameraFilters.ini").read_bytes(), cf_orig)
            self.assertFalse(any(p.name.endswith(".tmp") for p in g_sc.iterdir()))

            # 3) publish_preset accepts detect_linux_hardware() primaryGpu key
            captured = {}
            class _FakeResp:
                status = 200
                headers = {"Content-Type": "application/json"}
                def __init__(self):
                    self._buf = io.BytesIO(json.dumps({"status": "accepted", "relayId": "rid-gpu"}).encode("utf-8"))
                def read1(self, n):
                    return self._buf.read(n)
                def close(self):
                    pass
            class _FakeOpener:
                def open(self, req, timeout=None):
                    captured["payload"] = json.loads(req.data.decode("utf-8"))
                    return _FakeResp()
            nr_code = sharecode.encode(nr_orig, None, game="GpuGame", note="gpu")
            with patch.object(updates.urllib.request, "build_opener", return_value=_FakeOpener()), \
                 patch.object(updates, "_host_is_private_or_internal", return_value=False):
                rid = community.publish_preset(
                    "https://nr.klang.top",
                    sharecode.decode(nr_code).community_kind,
                    "GpuGame",
                    "GpuGame",
                    nr_code,
                    {"cpu": "Ryzen 7", "primaryGpu": "AMD Radeon RX 9070 XT", "memoryGb": 32},
                    ["balanced"],
                    {"launcher": "2.5.0", "dlssnr": "0.1.2m7", "cameraFilters": "5.1.1"},
                )
            self.assertEqual(rid, "rid-gpu")
            self.assertEqual(captured["payload"]["hardware"]["gpu"], "AMD Radeon RX 9070 XT")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--package", action="append", default=[], help="package folder for the end-to-end test (repeatable)")
    ap.add_argument("--unit-only", action="store_true")
    ap.add_argument("-v", "--verbose", action="store_true")
    args, rest = ap.parse_known_args()
    if not args.unit_only:
        PACKAGES.extend(Path(p).resolve() for p in args.package)
        if not PACKAGES:
            own = find_package(None)
            if own and is_package_root(own):
                PACKAGES.append(own)
    suite = unittest.TestLoader().loadTestsFromModule(sys.modules[__name__])
    result = unittest.TextTestRunner(verbosity=2 if args.verbose else 1).run(suite)
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
