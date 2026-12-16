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

    def test_merge_dedup_id_stability_and_blocklist(self) -> None:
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
        merged1 = scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [c1, c2], {})
        self.assertEqual(len(merged1["presets"]), 2)
        # External useCount from inbox is always ignored (forced to 0) to prevent spoofing
        for p in merged1["presets"]:
            self.assertEqual(p["useCount"], 0)
        # Re-syncing preserves existing archived useCount and ignores inflated candidate useCount
        merged1["presets"][0]["useCount"] = 5
        target_game = merged1["presets"][0]["game"]
        c1_spoof = dict(c1, useCount=999999)
        merged2 = scp.merge_presets(merged1, [c1_spoof], {})
        kept = [p for p in merged2["presets"] if p["game"] == target_game][0]
        self.assertEqual(kept["useCount"], 5)

        # Surge protection aborts when new presets exceed max_new_per_sync
        with self.assertRaises(scp.ValidationError):
            scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [c1, c2], {}, max_new_per_sync=1)

        merged3 = scp.merge_presets(merged2, [], {"blockedPresetIds": ["1"], "blockedRelayIds": ["sub2.json"]})
        self.assertEqual(merged3["presets"], [])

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
