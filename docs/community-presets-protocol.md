# RedOtter Community Presets Protocol (Control Plane + Private Inbox + Relay)

This document defines the upstream contract between the RedOtter launcher client, the stateless HTTPS 443 submission relay (e.g., Tencent Cloud HK SCF), the private GitHub inbox repo (`TheAutomatic/RedOtter-Community-Inbox`), and the main-repo SSOT control plane.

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
  "aliasesUrl": "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/game-aliases.json",
  "relayEndpoint": "",
  "relayStatus": "disabled",
  "minLauncherVersion": "2.3.3"
}
```

- **`enabled: false` (or block absent)**: Hide the top-bar "Shared Presets / 参数分享" entry.
- **`indexUrls`**: Ordered read-only JSON index URLs. Try in order and fall back on network/HTTP error.
- **`tagsUrl`**: Canonical tag catalog (`assets/community/tags.json`, grouped bilingual tags including `other`). Clients fall back to built-in defaults if offline and dynamically render newly added tags without requiring a launcher update.
- **`aliasesUrl`**: Canonical game whitelist & nickname catalog (`assets/community/game-aliases.json`). Clients load it dynamically for local exact/regex/fuzzy title confirmation (falling back to a built-in subset when offline).
- **`relayEndpoint`**: Optional HTTPS (standard port 443 only) submission endpoint. Empty string means relay is disabled or tripped by the automated watchdog; disable publishing gracefully while keeping browsing/applying from `indexUrls` functional.

## 2. Private Inbox Contract (`TheAutomatic/RedOtter-Community-Inbox`)

- **Write path (Relay -> Inbox)**: The stateless relay validates rate limits + basic schema and commits each accepted submission as a JSON file under `submissions/` (e.g. `submissions/2026-12/<uuid>.json`) using a fine-grained PAT scoped ONLY to `Contents: Write` on `RedOtter-Community-Inbox`.
  - **Important**: Do NOT trigger one GitHub commit per preset usage count (`useCount`) hit; high-frequency usage counts should either be aggregated/batched separately or omitted in v1 to avoid GitHub API write contention.
- **Read path (Main Repo Actions -> Inbox)**: `.github/workflows/sync-community-presets.yml` checks out `TheAutomatic/RedOtter-Community-Inbox` with a read-only token (`secrets.COMMUNITY_INBOX_READ_TOKEN`), validates every submission in `submissions/**/*.json`, and builds `assets/community/presets.json`.
- **Optional instant trigger**: `RedOtter-Community-Inbox` can dispatch `workflow_dispatch` on `sync-community-presets.yml` upon push (using a minimal `Actions: Write` PAT on the main repo, zero `Contents` permission) so new presets appear within ~30–60 seconds.

## 3. Preset Index Schema (`assets/community/presets.json`)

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
      "source": "inbox"
    }
  ]
}
```

## 4. Decoupled Relay Health Watchdog & Moderation

- **Health Probe (`assets/community/relay-config.json`)**: `sync-community-presets.yml` independently probes `GET <relayEndpoint><healthPath>` (default `/health`, expecting HTTP 2xx). After `maxConsecutiveFailures` (default 3) consecutive failures, it clears `manifest.json`'s `communityPresets.relayEndpoint` (`relayStatus: "degraded"`) without affecting inbox archiving.
- **Exe Grouping & Name Unification (`assets/community/game-aliases.json`)**: Editing `game-aliases.json` triggers the workflow to immediately unify `game` grouping and `gameName` / `gameNameZh` / `gameNameEn`. Besides exact `aliases` keyed by unique exe name (generic engine names such as `Client-Win64-Shipping` are excluded), the file also supports:
  - `nameAliases`: array of `{canonicalExe, displayName, displayNameZh, displayNameEn, names[]}` rules matched by normalized game title when an exe is generic or unlisted (display names from `aliases` are also indexed as fallback when unambiguous).
  - `presetOverrides`: map keyed by `relayId` (or `"id:<presetId>"`) for single-submission curation without polluting generic exe aliases.
  - Strict whitelist quarantine (fail-closed): `sync_community_presets.py` requires a valid non-empty `game-aliases.json` (`schema: 1`) and aborts without touching `presets.json` if missing or invalid. Non-matching submissions remain in the private inbox and are NEVER written to public `presets.json`. Public Actions logs print only `[pending] count=<N>` and `relayIds` (never raw `exe` or `gameName`).
  - Arbitrary filenames cannot leak publicly: exact canonical name matching applies ONLY to generic engine exes (`Client-Win64-Shipping`, `Game`, etc.); unlisted non-generic exes (e.g. `a.exe`) stay in private review even if `gameName` matches a known title.
  - Server-side matching indexes ONLY canonical/official names (`displayName*` and `nameAliases[*].names`, never `nicknames`, never substring/fuzzy), so user-rejected nickname suggestions (`ZZZ`, `WuWa`, `鸣朝`, etc.) remain in private review without requiring any relay changes. Client-side regex/fuzzy suggestions run locally inside the launcher before submission.
  - For generic engine exes, deduplication includes the resolved `game` key (`(exe, game, code_sha256)`) so identical parameter codes submitted for different whitelisted games do not collapse into one entry.
- **Moderation (`assets/community/blocklist.json`)**: Adding a preset ID, code SHA-256, or `relayId` (inbox submission filename) immediately strips it from `presets.json`.
