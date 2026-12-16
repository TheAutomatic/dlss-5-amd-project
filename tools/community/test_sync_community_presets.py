#!/usr/bin/env python3
"""Unit tests for tools/community/sync_community_presets.py."""
from __future__ import annotations

import base64
import unittest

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

        # Tampered CRC
        bad_crc = code[:-1] + ("0" if code[-1] != "0" else "1")
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(bad_crc, "Cyberpunk2077")

        # Non-empty note rejected
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(make_mz5("Cyberpunk2077", note="buy my stuff"), "Cyberpunk2077")

        # Game tag mismatch rejected
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code(code, "AlanWake2")

        # Legacy MZ3 rejected
        with self.assertRaises(scp.ValidationError):
            scp.validate_share_code("MZ3:abc;0000", "Cyberpunk2077")

    def test_sanitize_text_strips_controls_and_bidi(self) -> None:
        dirty = "Cyberpunk\u202e 2077\x00\t  RTX\n"
        self.assertEqual(scp.sanitize_text(dirty, 120), "Cyberpunk 2077 RTX")
        self.assertEqual(len(scp.sanitize_text("A" * 200, 40)), 40)

    def test_parse_issue_form(self) -> None:
        code = make_mz5("Cyberpunk2077")
        body = (
            "### Game Tag (Executable Name without .exe) / 游戏标识\n\nCyberpunk2077.exe\n\n"
            "### Game Display Name / 游戏名称\n\nCyberpunk 2077\n\n"
            f"### MZ5 Share Code / MZ5 分享码\n\n```\n{code}\n```\n\n"
            "### RedOtter Version / 启动器版本\n\n2.3.3\n\n"
            "### CPU Model / 处理器型号\n\nAMD Ryzen 7 9800X3D\n\n"
            "### GPU Model / 显卡型号\n\nAMD Radeon RX 9070 XT\n\n"
            "### System RAM (GiB) / 内存容量 (GiB)\n\n32\n\n"
            "### Tags (comma-separated, max 3) / 标签（逗号分隔，最多 3 个）\n\nquality, natural, unknown, vivid, cool\n"
        )
        parsed = scp.parse_issue_form(body)
        cand = scp.normalize_candidate(
            {
                "game": parsed["game"],
                "gameName": parsed["game_name"],
                "code": parsed["code"],
                "launcherVersion": parsed["launcher_version"],
                "tags": parsed["tags"],
                "hardware": {
                    "cpu": parsed["cpu"],
                    "gpu": parsed["gpu"],
                    "memoryGb": parsed["memory_gb"],
                },
                "useCount": 5,
                "issueNumber": 101,
            },
            "github",
        )
        self.assertEqual(cand["game"], "Cyberpunk2077")
        self.assertEqual(cand["tags"], ["quality", "natural", "vivid"])
        self.assertEqual(cand["hardware"]["memoryGb"], 32)
        self.assertEqual(cand["useCount"], 5)

    def test_merge_dedup_id_stability_and_blocklist(self) -> None:
        code1 = make_mz5("Cyberpunk2077", lines=["G\tRenoDX\tNRIntensity\t0.85"])
        code2 = make_mz5("AlanWake2", lines=["G\tRenoDX\tNRIntensity\t0.70"])
        c1 = scp.normalize_candidate(
            {"game": "Cyberpunk2077", "gameName": "Cyberpunk 2077", "code": code1, "createdAt": "2026-12-15T01:00:00Z", "useCount": 2, "issueNumber": 10},
            "github",
        )
        c2 = scp.normalize_candidate(
            {"game": "AlanWake2", "gameName": "Alan Wake 2", "code": code2, "createdAt": "2026-12-15T02:00:00Z", "useCount": 7, "relayId": "r-9"},
            "relay",
        )
        merged1 = scp.merge_presets({"schema": 1, "nextId": 1, "presets": []}, [c1, c2], {})
        self.assertEqual(len(merged1["presets"]), 2)
        id_map = {p["game"]: p["id"] for p in merged1["presets"]}
        self.assertEqual(id_map["Cyberpunk2077"], "1")
        self.assertEqual(id_map["AlanWake2"], "2")

        # Re-sync with higher useCount preserves ID and updates count
        c1_updated = dict(c1, useCount=12)
        merged2 = scp.merge_presets(merged1, [c1_updated], {})
        cp = [p for p in merged2["presets"] if p["game"] == "Cyberpunk2077"][0]
        self.assertEqual(cp["id"], "1")
        self.assertEqual(cp["useCount"], 12)

        # Blocklist strips blocked issue and relay ID
        merged3 = scp.merge_presets(merged2, [], {"blockedIssueNumbers": [10], "blockedRelayIds": ["r-9"]})
        self.assertEqual(merged3["presets"], [])

    def test_relay_circuit_breaker_trips_and_recovers(self) -> None:
        manifest = {"communityPresets": {"enabled": True}}
        relay_cfg = {
            "relayEndpoint": "https://relay.example.com",
            "mirrorIndexUrl": "https://relay.example.com/api/presets",
            "maxConsecutiveFailures": 2,
            "consecutiveFailures": 0,
        }
        scp.update_relay_circuit_breaker(manifest, relay_cfg, True)
        self.assertEqual(manifest["communityPresets"]["relayEndpoint"], "https://relay.example.com")
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")
        self.assertEqual(manifest["communityPresets"]["indexUrls"][0], "https://relay.example.com/api/presets")

        # 1st failure: not tripped yet
        scp.update_relay_circuit_breaker(manifest, relay_cfg, False)
        self.assertEqual(relay_cfg["consecutiveFailures"], 1)
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")

        # 2nd failure: trips circuit breaker
        scp.update_relay_circuit_breaker(manifest, relay_cfg, False)
        self.assertEqual(manifest["communityPresets"]["relayEndpoint"], "")
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "degraded")
        self.assertEqual(manifest["communityPresets"]["indexUrls"], [scp.CANONICAL_INDEX_URL])

        # Recovery restores relay
        scp.update_relay_circuit_breaker(manifest, relay_cfg, True)
        self.assertEqual(relay_cfg["consecutiveFailures"], 0)
        self.assertEqual(manifest["communityPresets"]["relayEndpoint"], "https://relay.example.com")
        self.assertEqual(manifest["communityPresets"]["relayStatus"], "healthy")

    def test_relay_endpoint_rejects_non_standard_port(self) -> None:
        with self.assertRaises(scp.ValidationError):
            scp.validate_https_endpoint("https://klang.top:9999", allow_empty=False)
        self.assertEqual(
            scp.validate_https_endpoint("https://presets.example.com/", allow_empty=False),
            "https://presets.example.com",
        )


if __name__ == "__main__":
    unittest.main()
