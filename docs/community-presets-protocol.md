# RedOtter Community Presets Protocol (Control Plane + Relay)

This document defines the upstream contract between the RedOtter launcher client, the GitHub-hosted SSOT control plane, and an optional community relay node (for regions/users without direct GitHub access).

## 1. Discovery & Kill-Switch (`assets/updates/manifest.json`)

The launcher MUST NOT hardcode any third-party preset service URL. Read `communityPresets` from `manifest.json`:

```json
"communityPresets": {
  "schema": 1,
  "enabled": false,
  "indexUrls": [
    "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/presets.json"
  ],
  "relayEndpoint": "",
  "relayStatus": "disabled",
  "githubSubmitUrl": "https://github.com/TheAutomatic/dlss-5-amd-project/issues/new?template=community-preset.yml",
  "minLauncherVersion": "2.3.3"
}
```

- **`enabled: false` (or block absent)**: Hide the top-bar "Shared Presets / 参数分享" entry.
- **`indexUrls`**: Ordered read-only JSON index URLs. Try in order and fall back to the next URL on network/HTTP error.
- **`relayEndpoint`**: Optional HTTPS (standard port 443) community relay base URL for direct submission & usage count sync. Empty string means relay is disabled or tripped by the automated watchdog; hide direct relay submission and fall back cleanly to `githubSubmitUrl`.
- **`githubSubmitUrl`**: GitHub Issue Form URL. Clients can prefill fields via query parameters: `title`, `game`, `game_name`, `code`, `launcher_version`, `cpu`, `gpu`, `memory_gb`, `tags`.

## 2. Preset Index Schema (`assets/community/presets.json`)

Compatible with `PresetList` (`{"presets": [...]}`):

```json
{
  "schema": 1,
  "generated": "2026-12-16T00:00:00Z",
  "nextId": 1,
  "presets": [
    {
      "id": "1",
      "game": "Cyberpunk2077",
      "gameName": "Cyberpunk 2077",
      "code": "MZ5:1|Cyberpunk2077||...;XXXX",
      "createdAt": "2026-12-16T00:00:00Z",
      "hardware": {
        "cpu": "AMD Ryzen 7 9800X3D",
        "gpu": "AMD Radeon RX 9070 XT",
        "memoryGb": 32
      },
      "tags": ["quality", "natural"],
      "launcherVersion": "2.3.3",
      "useCount": 0,
      "source": "github"
    }
  ]
}
```

## 3. Automated Control Plane & Moderation

- **GitHub Submission**: Issues labeled `community-preset` (via `.github/ISSUE_TEMPLATE/community-preset.yml`) are validated by `.github/workflows/sync-community-presets.yml` (`tools/community/sync_community_presets.py`) and merged into `assets/community/presets.json`.
- **Relay Ingestion (Pull Model)**: When `assets/community/relay-config.json` has `relayEndpoint` set (HTTPS port 443 only), the hourly workflow pulls `GET <relayEndpoint>/api/presets`, validates every `MZ5` payload, deduplicates by `(game, sha256(code))`, and archives into the GitHub SSOT. No GitHub write token is ever shared with the relay.
- **Auto Circuit Breaker**: After `maxConsecutiveFailures` (default 3) consecutive relay failures, the workflow automatically clears `manifest.json`'s `communityPresets.relayEndpoint` (`relayStatus: "degraded"`) until the relay recovers.
- **Moderation**: Adding an ID, code SHA-256, issue number, or relay ID to `assets/community/blocklist.json` permanently removes it from `presets.json` on the next sync.
