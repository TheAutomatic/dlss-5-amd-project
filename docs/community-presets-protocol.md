# RedOtter Community Presets Protocol (Control Plane + Relay)

This document defines the upstream contract between the RedOtter launcher client, the GitHub-hosted SSOT control plane, and the HTTPS 443 submission relay (community relay behind Cloudflare or Cloudflare Worker inbox).

## 1. Discovery & Kill-Switch (`assets/updates/manifest.json`)

The launcher MUST NOT hardcode any third-party preset service URL. Read `communityPresets` from `manifest.json`:

```json
"communityPresets": {
  "schema": 1,
  "enabled": false,
  "indexUrls": [
    "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/presets.json"
  ],
  "tagsUrl": "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/tags.json",
  "relayEndpoint": "",
  "relayStatus": "disabled",
  "minLauncherVersion": "2.3.3"
}
```

- **`enabled: false` (or block absent)**: Hide the top-bar "Shared Presets / 参数分享" entry.
- **`indexUrls`**: Ordered read-only JSON index URLs. Try in order and fall back on network/HTTP error.
- **`tagsUrl`**: Canonical tag catalog (`assets/community/tags.json`, grouped bilingual tags including `other`). Clients should fall back to built-in defaults if offline, and dynamically render newly added tags from `tagsUrl` without requiring a launcher update.
- **`relayEndpoint`**: Optional HTTPS (standard port 443 only) submission & usage-count endpoint. Empty string means relay is disabled or tripped by the automated watchdog; disable publishing gracefully while keeping browsing/applying from `indexUrls` functional.

## 2. Preset Index Schema (`assets/community/presets.json`)

Backward-compatible with `PresetList` (`{"presets": [...]}`), with explicit `dlssnr` version tracking, `exe`-based grouping, and forward-compatible `kind` / `versions` fields for future CameraFilters presets:

```json
{
  "schema": 1,
  "generated": "2026-12-16T00:00:00Z",
  "nextId": 1,
  "presets": [
    {
      "id": "1",
      "kind": "dlssnr-mz5",
      "exe": "Cyberpunk2077",
      "game": "Cyberpunk2077",
      "gameName": "Cyberpunk 2077",
      "code": "MZ5:1|Cyberpunk2077||...;XXXX",
      "createdAt": "2026-12-16T00:00:00Z",
      "hardware": {
        "cpu": "AMD Ryzen 7 9800X3D",
        "gpu": "AMD Radeon RX 9070 XT",
        "memoryGb": 32
      },
      "tags": ["quality", "cinematic", "other"],
      "launcherVersion": "2.3.3",
      "versions": {
        "launcher": "2.3.3",
        "dlssnr": "0.1.1sp5",
        "cameraFilters": ""
      },
      "useCount": 0,
      "source": "relay"
    }
  ]
}
```

- **`kind`**: Currently `"dlssnr-mz5"`. Reserved for future `"camerafilters-v1"` / `"bundle-v1"` presets; clients MUST ignore entries whose `kind` they do not support.
- **`exe` & `game`**: `exe` is the original executable tag from the share code; `game` is the canonical grouping key after applying `assets/community/game-aliases.json`.
- **`versions`**: Tracks exact `launcher`, `dlssnr`, and (reserved) `cameraFilters` versions so users can verify compatibility even when plugins update independently of the launcher.

## 3. Automated Control Plane, Aliasing & Moderation

- **Zero-Moderation-Risk Tag Catalog (`assets/community/tags.json`)**: No free-text `Note` allowed; users pick up to 3 tags from grouped built-in tags (including `other` / `其他`). Maintainers can add new tags via GitHub PR/Issue without shipping a new launcher binary.
- **Exe Grouping & Name Unification (`assets/community/game-aliases.json`)**: Editing `game-aliases.json` triggers the workflow to immediately unify `game` grouping and `gameName` / `gameNameZh` / `gameNameEn` across all archived presets.
- **Moderation (`assets/community/blocklist.json`)**: Adding a preset ID, code SHA-256, or relay ID immediately removes it from `presets.json` on push.
- **Auto Circuit Breaker (`assets/community/relay-config.json`)**: After `maxConsecutiveFailures` consecutive relay failures, the hourly workflow clears `manifest.json`'s `communityPresets.relayEndpoint` (`relayStatus: "degraded"`) until the relay recovers.
