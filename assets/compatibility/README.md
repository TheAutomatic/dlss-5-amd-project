# Proxy recommendations

`proxy-profiles.json` is generated data, bundled and embedded in the launcher. Proxy
names describe the host's supported system aliases. Profile recommendations are
separate from the user's per-game choice and never modify game files.

## Where the data comes from

The seed is generated from the live
[OptiScaler compatibility list](https://github.com/optiscaler/OptiScaler/wiki/Compatibility-List)
(700+ tested games, including the *Upscaler mods support* and *Luma Unreal Engine*
sub-tables) by the launcher's own C# parser, merged over the hand-reviewed records in
`curated-profiles.json`. To regenerate after a Wiki change:

```powershell
powershell -File tools/compat/update-wiki-profiles.ps1
```

The generator downloads `Compatibility-List.md`, runs
`ProxyRecommendations.ParseWikiCompatibilityMarkdown` (the same code path the launcher
uses for a live refresh), validates the result and writes the pretty-printed seed.
Bundled rows for `[Broken]` games are skipped; rows that mention a proxy DLL inside a
negative phrase ("Do NOT use dxgi.dll", "d3d12.dll does not work") or a Linux-only
instruction never become the Windows `preferred` proxy.

`curated-profiles.json` holds the reviewed layer: this fork's tested games and popular
Chinese releases with aliases (`names`), install-folder and executable identities
(`pathSegments`, e.g. `b1-Win64-Shipping`, `Client-Win64-Shipping`, `yysls`),
subpage-verified proxy guidance and `upstreamVersion`. Curated records keep their
guidance when the live Wiki refresh merges over them; all other rows are regenerated
from the Wiki table (`sourceFormat: "wiki"`).

When adding curated records, inspect the game's wiki detail page and preserve its
source URL, conditions, exact names/path segments and upstream version when supplied.
Do not infer an injection alias solely from an API import or a passing mention.
Increase the numeric revision for each published data change. Never add commands,
downloadable DLLs or automatic INI edits to these files.

## Launcher-specific overrides (`launcher-overrides.json`)

`launcher-overrides.json` is an independent embedded profile layer evaluated **before**
both the bundled `proxy-profiles.json` and any live-refreshed `%LOCALAPPDATA%` cache.
Because CI and in-app Wiki refreshes only regenerate `proxy-profiles.json`, entries in
`launcher-overrides.json` (`sourceFormat: "override"`) are never overwritten by upstream
Wiki updates. Use it when this fork's packaging differs from upstream release assumptions
(for example, unsigned OptiScaler nightly builds where `winmm.dll` or `version.dll` is
required instead of `dxgi.dll`). Matched games are labeled in the launcher UI as
launcher-recommended (`启动器推荐` / `Launcher recommended`) rather than Wiki-recommended.

Two executable-name lists in `launcher-overrides.json` also control OtterRR's default
OptiScaler spoofing behavior across Windows, Linux, and CLI installers (and can be
hot-updated alongside `profiles` via `assets/updates/manifest.json`):

- `openRrVulkanAutoExes`: games exempted to `Vulkan=auto` under default OtterRR `auto`
  spoofing so OptiScaler `CheckQuirks` can handle Vulkan spoofing (for example, idTech RT
  titles such as `TheGreatCircle.exe` and `DOOMTheDarkAges.exe`).
- `openRrFullSpoofExes`: games whose OtterRR **Force global GPU spoofing** toggle
  (`openRrSpoof`) defaults to checked / `full` (`Dxgi=true`, `Vulkan=true`,
  `VulkanExtensionSpoofing=true`) when the user has not explicitly saved or passed a
  choice (for example, `CrimsonDesert.exe`). Users can still uncheck/override it per game.

## Live refresh

Clicking "更新推荐资料" / "Refresh recommendations" fetches
`https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md`,
parses the Markdown table in C# (auto-detecting a JSON payload fallback), merges it
over the bundled seed and caches the validated document under
`%LOCALAPPDATA%\OptScalerNR\Launcher\compatibility\proxy-profiles.json` together with
the server ETag (a `304` reply reports `not-modified`). The download is capped at
1 MiB with a 45-second deadline; failures keep the bundled data. Set
`OPTSCALERNR_WIKI_URL` to override the endpoint (used by hermetic tests); both Wiki
Markdown and the JSON document format are accepted.
