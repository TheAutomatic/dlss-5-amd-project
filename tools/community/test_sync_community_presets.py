#!/usr/bin/env python3
"""Unit tests for tools/community/sync_community_presets.py."""
from __future__ import annotations

import base64
import json
import tempfile
import unittest
from pathlib import Path

import sync_community_presets as scp


def make_mz5(game: str = "Cyberpunk2077", note: str = "", lines: list[str] | None = None) -> str:
    if lines is None:
        lines = ["G\tRenoDX\tNRIntensity\t0.85", "L\t1\tEnabled\t1"]
    b64 = base64.b64encode("\n".join(lines).encode("utf-8")).decode("ascii")
    payload = f"1|{game}|{note}|{b64}"
    crc = f"{scp.crc16_ccitt(payload):04X}"
    return f"MZ5:{payload};{crc}"


def make_mz6(game: str = "Cyberpunk2077", note: str = "", lines: list[str] | None = None) -> str:
    if lines is None:
        lines = ["G\tRenoDX\tNRIntensity\t0.85", "C\tCameraFilters\tEnable\t1", "C\tCameraFilters\tSaturation\t1.2"]
    b64 = base64.b64encode("\n".join(lines).encode("utf-8")).decode("ascii")
    payload = f"1|{game}|{note}|{b64}"
    crc = f"{scp.crc16_ccitt(payload):04X}"
    return f"MZ6:{payload};{crc}"


class CommunityPresetsSyncTests(unittest.TestCase):
    def test_validate_mz5_valid_and_rejects_bad_inputs(self) -> None:
        code = make_mz5("Cyberpunk2077")
        norm, tag = scp.validate_share_code(code, "cyberpunk2077")
        self.assertEqual(norm, code)
        self.assertEqual(tag, "Cyberpunk2077")

        bad_crc = code[:-1] + ("0" if code[-1] != "0" else "1")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(bad_crc, "Cyberpunk2077")

        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(make_mz5("Cyberpunk2077", note="promo link"), "Cyberpunk2077")

        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(code, "AlanWake2")

        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code("MZ3:abc;0000", "Cyberpunk2077")

    def test_validate_mz6_kinds_and_security_guards(self) -> None:
        combined = make_mz6(
            "Cyberpunk2077",
            lines=[
                "G\tRenoDX\tNRIntensity\t0.85",
                "C\tCameraFilters\tEnable\t1",
                "C\tCameraFilters\tSaturation\t1.25",
                "C\tCameraFilters\tCasEnable\ttrue",
            ],
        )
        norm, tag = scp.validate_share_code(combined, "cyberpunk2077", expected_kind="dlssnr-cf-mz6")
        self.assertEqual(norm, combined)
        self.assertEqual(tag, "Cyberpunk2077")

        cf_only = make_mz6(
            "AlanWake2",
            lines=["C\tCameraFilters\tEnable\t1", "C\tCameraFilters\tContrast\t1.10"],
        )
        norm_cf, tag_cf = scp.validate_share_code(cf_only, "AlanWake2", expected_kind="camerafilters-mz6")
        self.assertEqual(norm_cf, cf_only)
        self.assertEqual(tag_cf, "AlanWake2")

        # Reject C row inside MZ5
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85", "C\tCameraFilters\tEnable\t1"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        # Reject disallowed keys (including diagnostic keys)
        for bad_key in ("Language", "CjkFontPath", "AutoApplyPreset", "LutPath", "ShaderDump", "ShaderHotReload", "PerfLog", "GpuTiming", "HdrHistogram", "DebugView", "HudDebug"):
            with self.assertRaises(scp.ValidationError):
                scp.validate_share_code(
                    make_mz6("Cyberpunk2077", lines=[f"C\tCameraFilters\t{bad_key}\t1"]),
                    "Cyberpunk2077",
                    expected_kind="camerafilters-mz6",
                )
        # Reject non-numeric/bool values, full-width Unicode digits, and decimal overflow
        for bad_val in ("http://evil", "\uff14", "9" * 32):
            with self.assertRaises(scp.ValidationError):
                scp.validate_share_code(
                    make_mz6("Cyberpunk2077", lines=[f"C\tCameraFilters\tSaturation\t{bad_val}"]),
                    "Cyberpunk2077",
                    expected_kind="camerafilters-mz6",
                )
        # Reject duplicate C keys
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz6("Cyberpunk2077", lines=["C\tCameraFilters\tSaturation\t1.1", "C\tCameraFilters\tsaturation\t1.2"]),
                "Cyberpunk2077",
                expected_kind="camerafilters-mz6",
            )
        # Reject control chars, duplicate G/L keys, Unicode layer numbers, and 0.1.1 keys in MZ5
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["G\tNetwork\tModel\tSMALL\r"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["G\tNetwork\tModel\tSMALL\x00"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["G\tNetwork\tModel\tSMALL", "G\tNetwork\tmodel\tORIGINAL"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["L\t1\tIntensity\t0.5", "L\t1\tintensity\t0.8"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["L\t\u00b2\tEnabled\t1"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(
                make_mz5("Cyberpunk2077", lines=["G\tNetwork\tStyle Grade Acceleration\t1"]),
                "Cyberpunk2077",
                expected_kind="dlssnr-mz5",
            )
        # Accept pure NR MZ6 carrying 0.1.1 keys
        nr_mz6 = make_mz6("Cyberpunk2077", lines=["G\tNetwork\tStyle Grade Acceleration\t1", "G\tRenoDX\tNRSpatialCenterX\t0.5"])
        self.assertEqual(scp.validate_share_code(nr_mz6, "Cyberpunk2077", expected_kind="dlssnr-mz6")[1], "Cyberpunk2077")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(nr_mz6, "Cyberpunk2077", expected_kind="dlssnr-mz5")
        # Reject kind/payload mismatches
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(combined, "Cyberpunk2077", expected_kind="camerafilters-mz6")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(cf_only, "AlanWake2", expected_kind="dlssnr-cf-mz6")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(make_mz6("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85"]), "Cyberpunk2077", expected_kind="dlssnr-cf-mz6")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(combined, "Cyberpunk2077", expected_kind="dlssnr-mz5")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(combined, "Cyberpunk2077", expected_kind="dlssnr-mz6")

        cand_cf = scp.normalize_candidate(
            {"kind": "camerafilters-mz6", "game": "AlanWake2", "gameName": "Alan Wake 2", "code": cf_only},
            "inbox",
        )
        self.assertEqual(cand_cf["kind"], "camerafilters-mz6")

    def test_tags_catalog_and_other_option(self) -> None:
        tags_path = Path(__file__).resolve().parents[2] / "assets" / "community" / "tags.json"
        tags_doc = json.loads(tags_path.read_text(encoding="utf-8"))
        allowed, max_tags = scp.load_allowed_tags(tags_doc)
        self.assertEqual(max_tags, 3)
        self.assertIn("other", allowed)
        self.assertIn("cinematic", allowed)
        self.assertIn("shadow-lift", allowed)
        self.assertEqual(
            scp.sanitize_tags(["quality", "cinematic", "unknown", "other", "hdr"], allowed, max_tags),
            ["quality", "cinematic", "other"],
        )

    def test_load_inbox_candidates_single_wrapped_and_invalid(self) -> None:
        code1 = make_mz5("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85"])
        code2 = make_mz5("AlanWake2", lines=["G\tRenoDX\tNRIntensity\t0.70"])
        with tempfile.TemporaryDirectory() as tmp:
            inbox = Path(tmp)
            sub = inbox / "submissions" / "2026-12"
            sub.mkdir(parents=True)
            (sub / "sub1.json").write_text(
                json.dumps({
                    "game": "Cyberpunk2077",
                    "gameName": "Cyberpunk 2077",
                    "code": code1,
                    "versions": {"launcher": "2.3.3", "dlssnr": "0.1.1sp5"},
                    "tags": ["quality", "cinematic"],
                }),
                encoding="utf-8",
            )
            (sub / "batch.json").write_text(
                json.dumps({"presets": [{"id": "b-1", "game": "AlanWake2", "code": code2}]}),
                encoding="utf-8",
            )
            (sub / "bad.json").write_text("{not valid json", encoding="utf-8")
            (sub / "bad_code.json").write_text(
                json.dumps({"game": "Cyberpunk2077", "code": make_mz5("Cyberpunk2077", note="spam")}),
                encoding="utf-8",
            )
            (sub / "huge_ver.json").write_text(
                json.dumps({"game": "Cyberpunk2077", "code": "MZ" + ("9" * 5000) + ":1|Cyberpunk2077||;0000"}),
                encoding="utf-8",
            )

            items = scp.load_inbox_candidates(inbox, "submissions")
            self.assertEqual(len(items), 2)
            by_game = {x["game"]: x for x in items}
            self.assertEqual(by_game["Cyberpunk2077"]["versions"]["dlssnr"], "0.1.1sp5")
            self.assertEqual(by_game["Cyberpunk2077"]["relayId"], "2026-12/sub1.json")
            self.assertEqual(by_game["AlanWake2"]["relayId"], "b-1")

    def test_game_aliases_unify_exe_and_display_name(self) -> None:
        code = make_mz5("b1-Win64-Shipping")
        cand = scp.normalize_candidate(
            {"game": "b1-Win64-Shipping", "gameName": "BMW test", "code": code, "createdAt": "2026-12-16T00:00:00Z"},
            "inbox",
        )
        aliases = {
            "schema": 1,
            "aliases": {
                "b1-Win64-Shipping": {
                    "canonicalExe": "b1-Win64-Shipping",
                    "displayName": "Black Myth: Wukong",
                    "displayNameZh": "黑神话：悟空",
                    "displayNameEn": "Black Myth: Wukong",
                }
            },
        }
        merged = scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [cand], {}, aliases)
        p = merged["presets"][0]
        self.assertEqual(p["exe"], "b1-Win64-Shipping")
        self.assertEqual(p["game"], "b1-Win64-Shipping")
        self.assertEqual(p["gameName"], "Black Myth: Wukong")
        self.assertEqual(p["gameNameZh"], "黑神话：悟空")
        self.assertEqual(p["gameNameEn"], "Black Myth: Wukong")

    def test_shipped_game_aliases_normalize_real_titles(self) -> None:
        aliases_path = Path(__file__).resolve().parents[2] / "assets" / "community" / "game-aliases.json"
        aliases = json.loads(aliases_path.read_text(encoding="utf-8"))
        for exe, expected_zh, expected_en, expected_canon in (
            ("ZenlessZoneZero", "绝区零", "Zenless Zone Zero", "ZenlessZoneZero"),
            ("SB-Win64-Shipping", "剑星", "Stellar Blade", "SB-Win64-Shipping"),
            ("PBZ", "影之刃零", "Phantom Blade Zero", "PBZ"),
            ("PBZ-Win64-Shipping", "影之刃零", "Phantom Blade Zero", "PBZ"),
            ("ForzaHorizon6_loader", "极限竞速：地平线 6", "Forza Horizon 6", "ForzaHorizon6"),
            ("FallenDoll", "堕落玩偶", "Fallen Doll", "FallenDoll-Win64-Shipping"),
            ("FallenDollLauncher", "堕落玩偶", "Fallen Doll", "FallenDoll-Win64-Shipping"),
            ("SandFall-Win64-Shipping", "光与影：33号远征队", "Clair Obscur: Expedition 33", "SandFall-Win64-Shipping"),
            ("SandFall-WinGDK-Shipping", "光与影：33号远征队", "Clair Obscur: Expedition 33", "SandFall-Win64-Shipping"),
            ("DevilMayCry5", "鬼泣 5", "Devil May Cry 5", "DevilMayCry5"),
            ("SWGR-Win64-Shipping", "星球大战：银河赛车手", "STAR WARS: Galactic Racer", "SWGR-Win64-Shipping"),
            ("yysls", "燕云十六声", "Where Winds Meet", "wwm"),
            ("YuanShen", "原神", "Genshin Impact", "GenshinImpact"),
            ("SilverPalaceClient-Win64-Shipping", "白银之城", "Silver Palace", "SilverPalaceClient-Win64-Shipping"),
            ("AI-LIMIT", "无限机兵", "AI LIMIT", "AI-LIMIT"),
        ):
            rec = {"exe": exe, "game": exe, "gameName": exe}
            scp.apply_game_alias(rec, aliases)
            self.assertEqual(rec["game"], expected_canon)
            self.assertEqual(rec["gameNameZh"], expected_zh)
            self.assertEqual(rec["gameNameEn"], expected_en)
        # Ensure generic engine/bridge names are never aliased to a specific game
        for generic in ("Client-Win64-Shipping", "Game", "Launcher", "NvRemixBridge"):
            self.assertNotIn(generic.lower(), {k.lower() for k in aliases["aliases"]})

    def test_preset_overrides_and_name_aliases(self) -> None:
        aliases_path = Path(__file__).resolve().parents[2] / "assets" / "community" / "game-aliases.json"
        aliases = json.loads(aliases_path.read_text(encoding="utf-8"))

        # Per-preset override maps #9 to Wuthering Waves while preserving exe
        rec9 = {
            "id": "9",
            "exe": "Client-Win64-Shipping",
            "game": "Client-Win64-Shipping",
            "gameName": "Client-Win64-Shipping",
            "relayId": "2d0e21b1-0af3-51da-8de4-d90aa2024141",
        }
        scp.apply_game_alias(rec9, aliases)
        self.assertEqual(rec9["exe"], "Client-Win64-Shipping")
        self.assertEqual(rec9["game"], "wuwa")
        self.assertEqual(rec9["gameName"], "Wuthering Waves")
        self.assertEqual(rec9["gameNameZh"], "鸣潮")
        self.assertEqual(rec9["gameNameEn"], "Wuthering Waves")

        # nameAliases resolve generic exe submissions by game title
        for title in ("Wuthering Waves", "鸣潮", "Wuthering Waves Game"):
            rec = {"exe": "Client-Win64-Shipping", "game": "Client-Win64-Shipping", "gameName": title}
            scp.apply_game_alias(rec, aliases)
            self.assertEqual(rec["exe"], "Client-Win64-Shipping")
            self.assertEqual(rec["game"], "wuwa")
            self.assertEqual(rec["gameNameZh"], "鸣潮")

        # Unrecognized generic exe, unknown non-generic EXEs (even with whitelisted title),
        # rejected nicknames on generic EXEs, and malicious substring attempts are ALL quarantined.
        other = {"exe": "Client-Win64-Shipping", "game": "Client-Win64-Shipping", "gameName": "Other UE Game"}
        self.assertFalse(scp.apply_game_alias(other, aliases))

        spam_a = {"exe": "a", "game": "a", "gameName": "badword1"}
        spam_a_spoof = {"exe": "a", "game": "a", "gameName": "鸣潮"}
        spam_b = {"exe": "b", "game": "b", "gameName": "Foo: Bar/Baz"}
        bypass = {"exe": "Client-Win64-Shipping", "game": "Client-Win64-Shipping", "gameName": "badword鸣潮"}
        for rec in (spam_a, spam_a_spoof, spam_b, bypass):
            self.assertFalse(scp.apply_game_alias(rec, aliases), rec)

        # User-rejected nicknames on generic EXEs must NOT be auto-published server-side
        for exe, nick in (
            ("Game", "ZZZ"),
            ("Client-Win64-Shipping", "WuWa"),
            ("Client-Win64-Shipping", "鸣朝"),
            ("Game", "黑猴"),
            ("Game", "老头环"),
            ("Game", "暗黑4"),
            ("Game", "RDR2"),
        ):
            rec = {"exe": exe, "game": exe, "gameName": nick}
            self.assertFalse(scp.apply_game_alias(rec, aliases), f"nickname should require review: {exe}/{nick}")

        # Accepted canonical/official names on generic EXEs DO auto-publish
        for exe, official, expected_canon, expected_zh in (
            ("Game", "Zenless Zone Zero", "ZenlessZoneZero", "绝区零"),
            ("Game", "绝区零", "ZenlessZoneZero", "绝区零"),
            ("Client-Win64-Shipping", "Wuthering Waves", "wuwa", "鸣潮"),
            ("Client-Win64-Shipping", "鸣潮", "wuwa", "鸣潮"),
            ("Game", "Diablo 4", "Diablo IV", "暗黑破坏神 4"),
            ("Game", "暗黑破坏神 IV", "Diablo IV", "暗黑破坏神 4"),
            ("Game", "剑星", "SB-Win64-Shipping", "剑星"),
        ):
            rec = {"exe": exe, "game": exe, "gameName": official}
            self.assertTrue(scp.apply_game_alias(rec, aliases), f"canonical should pass: {exe}/{official}")
            self.assertEqual(rec["game"], expected_canon)
            self.assertEqual(rec["gameNameZh"], expected_zh)

        # Fail-closed when whitelist is missing or empty
        for empty_doc in (None, {}, {"schema": 1, "aliases": {}}):
            sample = {"exe": "Cyberpunk2077", "game": "Cyberpunk2077", "gameName": "Cyberpunk 2077"}
            self.assertFalse(scp.apply_game_alias(sample, empty_doc))

        # Ambiguous display names shared across distinct canonicalExe entries are quarantined
        ambiguous_aliases = {
            "schema": 1,
            "aliases": {
                "Foo": {"canonicalExe": "Foo", "displayName": "Shared Title", "displayNameZh": "同名", "displayNameEn": "Shared Title"},
                "Bar": {"canonicalExe": "Bar", "displayName": "Shared Title", "displayNameZh": "同名", "displayNameEn": "Shared Title"},
            },
        }
        amb_rec = {"exe": "Game", "game": "Game", "gameName": "Shared Title"}
        self.assertFalse(scp.apply_game_alias(amb_rec, ambiguous_aliases))

    def test_generic_exe_dedup_and_strict_whitelist_quarantine(self) -> None:
        aliases_path = Path(__file__).resolve().parents[2] / "assets" / "community" / "game-aliases.json"
        aliases = json.loads(aliases_path.read_text(encoding="utf-8"))
        shared_code = make_mz5("Client-Win64-Shipping", lines=["G\tRenoDX\tNRIntensity\t0.90"])

        # Same generic EXE + same share code, two DIFFERENT whitelisted games -> BOTH must be kept
        c_wuwa = scp.normalize_candidate(
            {"game": "Client-Win64-Shipping", "gameName": "鸣潮", "code": shared_code, "createdAt": "2026-12-27T01:00:00Z", "relayId": "r-wuwa"},
            "inbox",
        )
        c_nte = scp.normalize_candidate(
            {"game": "Client-Win64-Shipping", "gameName": "异环", "code": shared_code, "createdAt": "2026-12-27T02:00:00Z", "relayId": "r-nte"},
            "inbox",
        )
        c_other = scp.normalize_candidate(
            {"game": "Client-Win64-Shipping", "gameName": "Other UE Game", "code": shared_code, "createdAt": "2026-12-27T03:00:00Z", "relayId": "r-other"},
            "inbox",
        )
        c_spam = scp.normalize_candidate(
            {"game": "a", "gameName": "badword", "code": make_mz5("a"), "createdAt": "2026-12-27T04:00:00Z", "relayId": "r-spam"},
            "inbox",
        )
        c_bypass = scp.normalize_candidate(
            {"game": "Client-Win64-Shipping", "gameName": "badword鸣潮", "code": shared_code, "createdAt": "2026-12-27T05:00:00Z", "relayId": "r-bypass"},
            "inbox",
        )
        pending: list[dict[str, object]] = []
        merged = scp.merge_presets(
            {"schema": 1, "nextId": 1, "presets": []},
            [c_wuwa, c_nte, c_other, c_spam, c_bypass],
            {},
            aliases,
            pending_out=pending,
        )
        self.assertEqual(len(merged["presets"]), 2)
        by_relay = {p["relayId"]: p for p in merged["presets"]}
        self.assertEqual(by_relay["r-wuwa"]["game"], "wuwa")
        self.assertEqual(by_relay["r-nte"]["game"], "HT-Win64-Shipping")
        self.assertEqual({p["relayId"] for p in pending}, {"r-other", "r-spam", "r-bypass"})

        # Once a quarantined game is added to game-aliases.json, the next sync publishes it automatically
        promoted_aliases = dict(aliases)
        promoted_aliases["nameAliases"] = list(aliases["nameAliases"]) + [
            {
                "canonicalExe": "OtherUE",
                "displayName": "Other UE Game",
                "displayNameZh": "其他虚幻游戏",
                "displayNameEn": "Other UE Game",
                "names": ["Other UE Game"],
            }
        ]
        pending_after: list[dict[str, object]] = []
        resynced = scp.merge_presets(
            merged,
            [c_wuwa, c_nte, c_other, c_spam, c_bypass],
            {},
            promoted_aliases,
            pending_out=pending_after,
        )
        self.assertEqual(len(resynced["presets"]), 3)
        by_relay_after = {p["relayId"]: p for p in resynced["presets"]}
        self.assertEqual(by_relay_after["r-other"]["game"], "OtherUE")
        self.assertEqual(by_relay_after["r-other"]["gameNameZh"], "其他虚幻游戏")
        self.assertEqual({p["relayId"] for p in pending_after}, {"r-spam", "r-bypass"})

    def test_numeral_and_nfkc_folding_and_zero_collisions(self) -> None:
        # Diablo IV variants fold identically to "暗黑4" / "diablo4"
        for variant in ("暗黑4", "暗黑 4", "暗黑 IV", "暗黑IV", "暗黑四", "暗黑 ４"):
            self.assertEqual(scp.normalize_name_key(variant), "暗黑4", variant)
        self.assertEqual(scp.normalize_name_key("Diablo 4"), scp.normalize_name_key("Diablo IV"))
        self.assertEqual(scp.normalize_name_key("Dark Souls 3"), scp.normalize_name_key("DARK SOULS III"))
        self.assertEqual(scp.normalize_name_key("Final Fantasy 7 Rebirth"), scp.normalize_name_key("FINAL FANTASY VII REBIRTH"))
        self.assertEqual(scp.normalize_name_key("Final Fantasy 16"), scp.normalize_name_key("FINAL FANTASY XVI"))
        self.assertEqual(scp.normalize_name_key("Witcher III"), scp.normalize_name_key("Witcher 3"))
        self.assertEqual(scp.normalize_name_key("巫师三"), scp.normalize_name_key("巫师 3"))
        self.assertEqual(scp.normalize_name_key("GTA 5"), scp.normalize_name_key("GTA V"))
        self.assertEqual(scp.normalize_name_key("剑网三"), scp.normalize_name_key("剑网 3"))

        # Guard cases that must NOT be mangled
        for raw, expected in (
            ("AI LIMIT", "ailimit"),
            ("I Am Alive", "iamalive"),
            ("Resident Evil Village", "residentevilvillage"),
            ("燕云十六声", "燕云十六声"),
            ("二重螺旋", "二重螺旋"),
            ("只狼：影逝二度", "只狼影逝二度"),
            ("Control_DX12", "controldx12"),
        ):
            self.assertEqual(scp.normalize_name_key(raw), expected, raw)

        # Verify shipped aliases fold compact Roman & CJK edition suffixes and have zero collisions
        self.assertEqual(scp.normalize_name_key("生化危机四重制版"), "生化危机4重制版")
        self.assertEqual(scp.normalize_name_key("FFVII Rebirth"), "ff7rebirth")

        aliases_path = Path(__file__).resolve().parents[2] / "assets" / "community" / "game-aliases.json"
        aliases = json.loads(aliases_path.read_text(encoding="utf-8"))
        for variant in ("Diablo 4", "暗黑破坏神 IV", "暗黑破坏神 4", "暗黑破坏神四"):
            rec = {"exe": "Game", "game": "Game", "gameName": variant}
            self.assertTrue(scp.apply_game_alias(rec, aliases), variant)
            self.assertEqual(rec["game"], "Diablo IV", variant)
            self.assertEqual(rec["gameNameZh"], "暗黑破坏神 4", variant)
        for unique_exe in ("Diablo IV", "RDR2", "PBZ", "ZenlessZoneZero", "YuanShen"):
            rec = {"exe": unique_exe, "game": unique_exe, "gameName": unique_exe}
            self.assertTrue(scp.apply_game_alias(rec, aliases), unique_exe)

        seen: dict[str, str] = {}
        for k, rule in aliases["aliases"].items():
            self.assertNotIn(k.lower(), scp.GENERIC_EXE_TAGS)
            canon = rule["canonicalExe"].lower()
            for nm in [rule.get("displayName", ""), rule.get("displayNameZh", ""), rule.get("displayNameEn", "")] + list(rule.get("nicknames", [])):
                nk = scp.normalize_name_key(nm)
                if not nk:
                    continue
                if nk in seen:
                    self.assertEqual(seen[nk], canon, f"collision for {nm!r} ({nk}): {seen[nk]} vs {canon}")
                seen[nk] = canon
        for rule in aliases.get("nameAliases", []):
            canon = rule["canonicalExe"].lower()
            for nm in [rule.get("displayName", ""), rule.get("displayNameZh", ""), rule.get("displayNameEn", "")] + list(rule.get("names", [])) + list(rule.get("nicknames", [])):
                nk = scp.normalize_name_key(nm)
                if not nk:
                    continue
                if nk in seen:
                    self.assertEqual(seen[nk], canon, f"collision for {nm!r} ({nk}): {seen[nk]} vs {canon}")
                seen[nk] = canon

    def test_main_fail_closed_and_redacted_pending_logs(self) -> None:
        import io
        from contextlib import redirect_stdout, redirect_stderr

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "assets" / "community").mkdir(parents=True)
            (root / "assets" / "updates").mkdir(parents=True)
            presets_path = root / "assets" / "community" / "presets.json"
            existing = {"schema": 1, "generated": "2026-12-27T00:00:00Z", "nextId": 1, "presets": []}
            presets_path.write_text(json.dumps(existing), encoding="utf-8")
            (root / "assets" / "updates" / "manifest.json").write_text(json.dumps({"schema": 1}), encoding="utf-8")

            # Missing game-aliases.json -> non-zero exit & presets.json untouched
            err = io.StringIO()
            with redirect_stderr(err):
                rc = scp.main(["--repo-root", str(root), "--skip-inbox", "--skip-relay-probe"])
            self.assertNotEqual(rc, 0)
            self.assertEqual(json.loads(presets_path.read_text(encoding="utf-8")), existing)

            # Empty aliases -> non-zero exit
            (root / "assets" / "community" / "game-aliases.json").write_text(
                json.dumps({"schema": 1, "aliases": {}}), encoding="utf-8"
            )
            with redirect_stderr(io.StringIO()):
                rc2 = scp.main(["--repo-root", str(root), "--skip-inbox", "--skip-relay-probe"])
            self.assertNotEqual(rc2, 0)

            # Valid whitelist + pending submission -> stdout prints relayId only, NEVER exe or gameName
            (root / "assets" / "community" / "game-aliases.json").write_text(
                json.dumps({
                    "schema": 1,
                    "aliases": {
                        "Cyberpunk2077": {
                            "canonicalExe": "Cyberpunk2077",
                            "displayName": "Cyberpunk 2077",
                            "displayNameZh": "赛博朋克 2077",
                            "displayNameEn": "Cyberpunk 2077",
                        }
                    },
                }),
                encoding="utf-8",
            )
            inbox = root / "inbox"
            sub = inbox / "submissions"
            sub.mkdir(parents=True)
            (sub / "bad.json").write_text(
                json.dumps({
                    "relayId": "relay-secret-123",
                    "exe": "SecretBadExe",
                    "game": "SecretBadExe",
                    "gameName": "SecretBadTitle",
                    "code": make_mz5("SecretBadExe"),
                }),
                encoding="utf-8",
            )
            out = io.StringIO()
            with redirect_stdout(out):
                rc3 = scp.main(["--repo-root", str(root), "--inbox-dir", str(inbox), "--skip-relay-probe"])
            self.assertEqual(rc3, 0)
            printed = out.getvalue()
            self.assertIn("relay-secret-123", printed)
            self.assertNotIn("SecretBadExe", printed)
            self.assertNotIn("SecretBadTitle", printed)
            self.assertEqual(json.loads(presets_path.read_text(encoding="utf-8"))["presets"], [])

    def test_merge_dedup_id_stability_and_blocklist(self) -> None:
        aliases = {
            "schema": 1,
            "aliases": {
                "Cyberpunk2077": {"canonicalExe": "Cyberpunk2077", "displayName": "Cyberpunk 2077", "displayNameZh": "赛博朋克 2077", "displayNameEn": "Cyberpunk 2077"},
                "AlanWake2": {"canonicalExe": "AlanWake2", "displayName": "Alan Wake 2", "displayNameZh": "心灵杀手 2", "displayNameEn": "Alan Wake 2"},
                "DevilMayCry5": {"canonicalExe": "DevilMayCry5", "displayName": "Devil May Cry 5", "displayNameZh": "鬼泣 5", "displayNameEn": "Devil May Cry 5"},
            },
        }
        code1 = make_mz5("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85"])
        code2 = make_mz5("AlanWake2", lines=["G\tRenoDX\tNRIntensity\t0.70"])
        c1 = scp.normalize_candidate(
            {"game": "Cyberpunk2077", "gameName": "Cyberpunk 2077", "code": code1, "createdAt": "2026-12-15T01:00:00Z", "useCount": 2, "relayId": "sub1.json"},
            "inbox",
        )
        c2 = scp.normalize_candidate(
            {"game": "AlanWake2", "gameName": "Alan Wake 2", "code": code2, "createdAt": "2026-12-15T02:00:00Z", "useCount": 7, "relayId": "sub2.json"},
            "inbox",
        )
        merged1 = scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [c1, c2], {}, aliases)
        self.assertEqual(len(merged1["presets"]), 2)
        # External useCount from inbox is always ignored (forced to 0) to prevent spoofing
        for p in merged1["presets"]:
            self.assertEqual(p["useCount"], 0)
        # Re-syncing preserves existing archived useCount and ignores inflated candidate useCount
        merged1["presets"][0]["useCount"] = 5
        target_game = merged1["presets"][0]["game"]
        c1_spoof = dict(c1, useCount=999999)
        merged2 = scp.merge_presets(merged1, [c1_spoof], {}, aliases)
        kept = [p for p in merged2["presets"] if p["game"] == target_game][0]
        self.assertEqual(kept["useCount"], 5)

        # Surge protection aborts when new presets exceed max_new_per_sync
        with self.assertRaises(scp.ValidationError):
            scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [c1, c2], {}, aliases, max_new_per_sync=1)

        merged3 = scp.merge_presets(merged2, [], {"blockedPresetIds": ["1"], "blockedRelayIds": ["sub2.json"]}, aliases)
        self.assertEqual(merged3["presets"], [])

    def test_merge_skips_blocked_future_preset_ids_without_dropping_candidate(self) -> None:
        aliases = {
            "schema": 1,
            "aliases": {
                "Cyberpunk2077": {"canonicalExe": "Cyberpunk2077", "displayName": "Cyberpunk 2077", "displayNameZh": "赛博朋克 2077", "displayNameEn": "Cyberpunk 2077"},
                "AlanWake2": {"canonicalExe": "AlanWake2", "displayName": "Alan Wake 2", "displayNameZh": "心灵杀手 2", "displayNameEn": "Alan Wake 2"},
                "DevilMayCry5": {"canonicalExe": "DevilMayCry5", "displayName": "Devil May Cry 5", "displayNameZh": "鬼泣 5", "displayNameEn": "Devil May Cry 5"},
            },
        }
        code1 = make_mz5("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85"])
        code2 = make_mz5("AlanWake2", lines=["G\tRenoDX\tNRIntensity\t0.70"])
        code3 = make_mz5("DevilMayCry5", lines=["G\tRenoDX\tNRIntensity\t0.65"])
        c1 = scp.normalize_candidate({"game": "Cyberpunk2077", "code": code1, "createdAt": "2026-12-15T01:00:00Z"}, "inbox")
        c2 = scp.normalize_candidate({"game": "AlanWake2", "code": code2, "createdAt": "2026-12-15T02:00:00Z"}, "inbox")
        c3 = scp.normalize_candidate({"game": "DevilMayCry5", "code": code3, "createdAt": "2026-12-15T03:00:00Z"}, "inbox")
        merged = scp.merge_presets(
            {"schema": 1, "nextId": 3, "presets": []},
            [c1, c2, c3],
            {"blockedPresetIds": ["1", "2", "5"]},
            aliases,
        )
        self.assertEqual(len(merged["presets"]), 3)
        self.assertEqual(sorted(p["id"] for p in merged["presets"]), ["3", "4", "6"])
        self.assertEqual(merged["nextId"], 7)

    def test_relay_circuit_breaker_trips_and_recovers(self) -> None:
        manifest = {"communityPresets": {"enabled": True}}
        relay_cfg = {
            "relayEndpoint": "https://relay.example.com",
            "mirrorIndexUrl": "https://relay.example.com/presets.json",
            "maxConsecutiveFailures": 2,
            "consecutiveFailures": 0,
        }
        scp.update_relay_circuit_breaker(manifest, relay_cfg, True)
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")
        scp.update_relay_circuit_breaker(manifest, relay_cfg, False)
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")
        scp.update_relay_circuit_breaker(manifest, relay_cfg, False)
        self.assertEqual(manifest["communityPresets"]["relayEndpoint"], "")
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "degraded")
        scp.update_relay_circuit_breaker(manifest, relay_cfg, True)
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")


if __name__ == "__main__":
    unittest.main()
