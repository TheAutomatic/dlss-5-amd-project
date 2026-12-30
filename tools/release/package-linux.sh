#!/usr/bin/env bash
# Build the RedOtter (previously OptiScalerNR) Linux release packages.
#
#   bash tools/release/package-linux.sh [--version V] [--arch x86_64|i686|all] [--out DIR] [--cache DIR] [--jobs N]
#
# For each architecture: download Mochizuki's pinned upstream DLSSNR-AMD Linux release (and the CJK
# language pack) - see "mochizukiLinux" in tools/build/upstream-pins.json -, verify their SHA-256,
# extract them, merge the language pack into dlssnr-amd/lang/, overlay OpenRR (x86_64, without
# Windows-only aco/) and OptiPatcher (x86_64), plus the launcher, uninstall.sh, licences and package
# metadata, refuse proprietary files, and write
#   <out>/RedOtter-Linux-<arch>-<version>.tar.gz (+ .sha256)
# with a single top-level folder RedOtter-Linux-<arch>-<version>/.
#
# Upstream install.sh is shipped unmodified: it is the authoritative installer, the launcher drives it.
# Defaults: version from ./VERSION, both architectures, out = dist/, cache = cache/linux/, jobs = nproc.
# --cache may point at a folder with already downloaded archives under any name: they are matched by
# SHA-256, so nothing is downloaded twice. Needs bash, curl, tar, gzip (or pigz), python3, sha256sum.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
version="" arch="all" out="$repo/dist" cache="$repo/cache/linux"
jobs="${JOBS:-}"
gzip_level="${GZIP_LEVEL:-6}"
while [[ $# -gt 0 ]]; do
    case "$1" in
        --version) version=${2:?--version needs a value}; shift 2;;
        --arch) arch=${2:?--arch needs a value}; shift 2;;
        --out) out=${2:?--out needs a folder}; shift 2;;
        --cache) cache=${2:?--cache needs a folder}; shift 2;;
        --jobs|-j) jobs=${2:?--jobs needs a positive integer}; shift 2;;
        -h|--help) sed -n '2,17p' "$0" | sed 's/^# \{0,1\}//'; exit 0;;
        *) echo "unknown argument: $1" >&2; exit 2;;
    esac
done
[[ -n "$version" ]] || version=$(tr -d ' \t\r\n' < "$repo/VERSION")
[[ "$version" =~ ^[0-9A-Za-z._-]+$ ]] || { echo "invalid version: $version" >&2; exit 1; }
if [[ -z "$jobs" ]]; then
    jobs=$(nproc 2>/dev/null || getconf _NPROCESSORS_ONLN 2>/dev/null || echo 2)
fi
[[ "$jobs" =~ ^[1-9][0-9]*$ ]] || { echo "invalid --jobs / JOBS value: $jobs" >&2; exit 2; }
[[ "$gzip_level" =~ ^[1-9]$ ]] || { echo "invalid GZIP_LEVEL (expected 1-9): $gzip_level" >&2; exit 2; }

case "$arch" in
    all) arches=(x86_64 i686);;
    x86_64|i686) arches=("$arch");;
    *) echo "--arch takes x86_64, i686 or all" >&2; exit 2;;
esac
for tool in curl tar gzip python3 sha256sum; do
    command -v "$tool" > /dev/null || { echo "$tool is required" >&2; exit 1; }
done
sevenz=""
for candidate in 7z 7zz 7za; do
    if command -v "$candidate" > /dev/null 2>&1; then
        sevenz="$candidate"
        break
    fi
done
for a in "${arches[@]}"; do
    if [[ "$a" == x86_64 && -z "$sevenz" ]]; then
        echo "7z (or 7zz) is required to unpack the pinned official OptiScaler archive for x86_64" >&2
        exit 1
    fi
done
have_pigz=0
if command -v pigz > /dev/null 2>&1; then
    have_pigz=1
fi

mkdir -p -- "$out" "$cache"
out=$(cd -- "$out" && pwd)
cache=$(cd -- "$cache" && pwd)
pins="$repo/tools/build/upstream-pins.json"

# pin_root <json path...>: one value from upstream-pins.json
pin_root() {
    python3 - "$pins" "$@" <<'PY'
import json, sys
node = json.load(open(sys.argv[1], encoding="utf-8"))
for key in sys.argv[2:]:
    node = node[key]
print(node if not isinstance(node, bool) else ("true" if node else "false"))
PY
}

# pin <json path...>: one value from upstream-pins.json -> mochizukiLinux
pin() { pin_root mochizukiLinux "$@"; }

sha() { sha256sum -- "$1" | cut -d' ' -f1; }

is_pe64() {
    python3 - "$1" <<'PY'
import struct, sys
data = open(sys.argv[1], "rb").read()
if len(data) < 4096 or data[:2] != b"MZ":
    sys.exit(1)
(pe_off,) = struct.unpack_from("<I", data, 0x3C)
if pe_off + 6 > len(data) or data[pe_off:pe_off+4] != b"PE\x00\x00":
    sys.exit(1)
(machine,) = struct.unpack_from("<H", data, pe_off + 4)
sys.exit(0 if machine == 0x8664 else 1)
PY
}

# fetch <name> <url> <sha256>: print the path of a verified copy in the cache (download if needed)
fetch() {
    local name=$1 url=$2 want=$3 f part
    if [[ -f "$cache/$name" && "$(sha "$cache/$name")" == "$want" ]]; then
        echo "$cache/$name"; return
    fi
    # any file in the cache with the right checksum (e.g. downloaded earlier under another name)
    for f in "$cache"/*; do
        [[ -f "$f" ]] || continue
        case "$f" in *.part|*.part.*) continue;; esac
        if [[ "$(sha "$f")" == "$want" ]]; then echo "$f"; return; fi
    done
    part="$cache/$name.part.$$.$BASHPID"
    echo "Downloading $name ..." >&2
    if ! curl -fL --retry 3 --retry-delay 2 --connect-timeout 30 -o "$part" "$url" >&2; then
        rm -f -- "$part"
        exit 1
    fi
    if [[ "$(sha "$part")" != "$want" ]]; then
        rm -f -- "$part"
        echo "SHA-256 mismatch for $name (expected $want); refusing to package." >&2
        exit 1
    fi
    mv -f -- "$part" "$cache/$name"
    echo "$cache/$name"
}

# OptiPatcher uses a rolling upstream release URL (matching Windows fetch-upstream.ps1).
# When allowRollingRefresh is true, always try a fresh download first and only fall back to a
# cached valid PE64 file if downloading fails. When false, require pinnedSha256 match.
fetch_optipatcher() {
    local name url want rolling part
    name=$(pin_root optipatcher fileName)
    url=$(pin_root optipatcher url)
    want=$(pin_root optipatcher pinnedSha256)
    rolling=$(pin_root optipatcher allowRollingRefresh)
    if [[ "$rolling" != "true" ]]; then
        if [[ -f "$cache/$name" && "$(sha "$cache/$name")" == "$want" ]] && is_pe64 "$cache/$name"; then
            echo "$cache/$name"; return
        fi
        part="$cache/$name.part.$$.$BASHPID"
        echo "Downloading $name ..." >&2
        if ! curl -fL --retry 3 --retry-delay 2 --connect-timeout 30 -o "$part" "$url" >&2; then
            rm -f -- "$part"
            exit 1
        fi
        if [[ "$(sha "$part")" != "$want" ]] || ! is_pe64 "$part"; then
            rm -f -- "$part"
            echo "OptiPatcher verification failed (not matching pinned SHA-256 or valid PE64)." >&2
            exit 1
        fi
        mv -f -- "$part" "$cache/$name"
        echo "$cache/$name"
        return
    fi

    part="$cache/$name.part.$$.$BASHPID"
    echo "Downloading $name (rolling refresh) ..." >&2
    if curl -fL --retry 3 --retry-delay 2 --connect-timeout 30 -o "$part" "$url" >&2 && is_pe64 "$part"; then
        if [[ "$(sha "$part")" != "$want" ]]; then
            echo "Note: OptiPatcher rolling binary updated (validated PE64, sha256=$(sha "$part"))." >&2
        fi
        mv -f -- "$part" "$cache/$name"
        echo "$cache/$name"
        return
    fi
    rm -f -- "$part"
    if [[ -f "$cache/$name" ]] && is_pe64 "$cache/$name"; then
        echo "Warning: OptiPatcher rolling download failed; falling back to cached PE64 (sha256=$(sha "$cache/$name"))." >&2
        echo "$cache/$name"
        return
    fi
    echo "OptiPatcher rolling download failed and no valid cached PE64 copy is available." >&2
    exit 1
}

compress_stream() {
    local threads=$1
    if [[ "$have_pigz" -eq 1 ]]; then
        pigz -n "-$gzip_level" -p "$threads"
    else
        gzip -n "-$gzip_level"
    fi
}

decompress_file() {
    local src=$1 threads=$2
    if [[ "$have_pigz" -eq 1 ]]; then
        pigz -dc -p "$threads" -- "$src"
    else
        gzip -dc -- "$src"
    fi
}

# Same pattern as the Windows package guard in .github/workflows/release.yml: NVIDIA DLLs, extracted
# model weights and other user-supplied/proprietary files must never be published.
forbidden='^(nvngx.*\.dll|dlssnr_amd_pass.*\.dll|dlssnr_on_amd_weights\.bin|dlssnr(-int4|-small)?\.bin|CC_(SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_RDNA4|SMALL_FP8_OPTIMIZED_INT4|SMALL_FP8_OPTIMIZED_INT4_SINK|SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_RDNA4|SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|pipeline\.cache|version\.dll|dlssnr_on_amd_setup\.exe)$'

upstream_version=$(pin version)
upstream_release_url=$(pin releaseUrl)
openrr_version=$(pin_root openrr version)
opensr_version=$(pin_root opensr version)
camera_filters_version=$(pin_root cameraFilters version)
optiscaler_version=$(pin_root optiscaler version)
rtx_mc_version=$(pin_root rtxRemixMc version)
redrt_version=$(pin_root redrt version)
epoch=${SOURCE_DATE_EPOCH:-$(git -C "$repo" log -1 --format=%ct 2> /dev/null || date +%s)}
work=$(mktemp -d "${TMPDIR:-/tmp}/optiscaler-nr-linux.XXXXXX")

active_pids=()
cleanup() {
    local pid
    if [[ ${#active_pids[@]} -gt 0 ]]; then
        for pid in "${active_pids[@]}"; do
            kill "$pid" 2>/dev/null || true
        done
        for pid in "${active_pids[@]}"; do
            wait "$pid" 2>/dev/null || true
        done
    fi
    rm -rf -- "$work"
}
trap cleanup EXIT

# 1. Pre-fetch all required upstream archives concurrently (heaviest first, bounded by JOBS).
fetch_keys=()
fetch_kinds=()
fetch_names=()
fetch_urls=()
fetch_shas=()

for a in "${arches[@]}"; do
    fetch_keys+=("arch_$a")
    fetch_kinds+=("pinned")
    fetch_names+=("$(pin archives "$a" archiveName)")
    fetch_urls+=("$(pin archives "$a" archiveUrl)")
    fetch_shas+=("$(pin archives "$a" archiveSha256)")
done
for a in "${arches[@]}"; do
    if [[ "$a" == x86_64 ]]; then
        fetch_keys+=("optiscaler")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root optiscaler archiveName)")
        fetch_urls+=("$(pin_root optiscaler archiveUrl)")
        fetch_shas+=("$(pin_root optiscaler archiveSha256)")
        opti_lic_sha=$(pin_root optiscaler licenseSha256)
        fetch_keys+=("optiscaler_lic")
        fetch_kinds+=("pinned")
        fetch_names+=("OptiScaler_LICENSE_${opti_lic_sha:0:12}.txt")
        fetch_urls+=("$(pin_root optiscaler licenseUrl)")
        fetch_shas+=("$opti_lic_sha")
        fetch_keys+=("openrr")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root openrr archiveName)")
        fetch_urls+=("$(pin_root openrr archiveUrl)")
        fetch_shas+=("$(pin_root openrr archiveSha256)")
        fetch_keys+=("opensr")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root opensr archiveName)")
        fetch_urls+=("$(pin_root opensr archiveUrl)")
        fetch_shas+=("$(pin_root opensr archiveSha256)")
        fetch_keys+=("camera_filters")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root cameraFilters archiveName)")
        fetch_urls+=("$(pin_root cameraFilters archiveUrl)")
        fetch_shas+=("$(pin_root cameraFilters archiveSha256)")
        fetch_keys+=("rtx_mc")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root rtxRemixMc archiveName)")
        fetch_urls+=("$(pin_root rtxRemixMc archiveUrl)")
        fetch_shas+=("$(pin_root rtxRemixMc archiveSha256)")
        fetch_keys+=("redrt")
        fetch_kinds+=("pinned")
        fetch_names+=("$(pin_root redrt archiveName)")
        fetch_urls+=("$(pin_root redrt archiveUrl)")
        fetch_shas+=("$(pin_root redrt archiveSha256)")
        fetch_keys+=("optipatcher")
        fetch_kinds+=("optipatcher")
        fetch_names+=("")
        fetch_urls+=("")
        fetch_shas+=("")
        break
    fi
done
fetch_keys+=("lang")
fetch_kinds+=("pinned")
fetch_names+=("$(pin langArchiveName)")
fetch_urls+=("$(pin langArchiveUrl)")
fetch_shas+=("$(pin langArchiveSha256)")

fetch_pids=()
fetch_logs=()
fetch_done=()
fetch_rcs=()
active_fetch=0
fetch_failed=0

reap_finished_fetches() {
    local j rc
    for j in "${!fetch_pids[@]}"; do
        [[ "${fetch_done[$j]}" -eq 1 ]] && continue
        if ! kill -0 "${fetch_pids[$j]}" 2>/dev/null; then
            rc=0
            wait "${fetch_pids[$j]}" || rc=$?
            fetch_done[$j]=1
            fetch_rcs[$j]=$rc
            active_fetch=$((active_fetch - 1))
            if [[ "$rc" -ne 0 && "$fetch_failed" -eq 0 ]]; then
                fetch_failed=$rc
            fi
        fi
    done
}

for i in "${!fetch_keys[@]}"; do
    key="${fetch_keys[$i]}"
    kind="${fetch_kinds[$i]}"
    logf="$work/fetch-$key.log"
    outf="$work/fetch-$key.path"
    if [[ "$jobs" -le 1 ]]; then
        if [[ "$kind" == "optipatcher" ]]; then
            fetch_optipatcher > "$outf"
        else
            fetch "${fetch_names[$i]}" "${fetch_urls[$i]}" "${fetch_shas[$i]}" > "$outf"
        fi
        continue
    fi
    while [[ "$active_fetch" -ge "$jobs" ]]; do
        reap_finished_fetches
        if [[ "$fetch_failed" -ne 0 ]]; then
            break
        fi
        [[ "$active_fetch" -ge "$jobs" ]] && sleep 0.1
    done
    if [[ "$fetch_failed" -ne 0 ]]; then
        break
    fi
    fetch_logs+=("$logf")
    fetch_done+=(0)
    fetch_rcs+=(0)
    (
        if [[ "$kind" == "optipatcher" ]]; then
            fetch_optipatcher > "$outf"
        else
            fetch "${fetch_names[$i]}" "${fetch_urls[$i]}" "${fetch_shas[$i]}" > "$outf"
        fi
    ) 2> "$logf" &
    pid=$!
    fetch_pids+=("$pid")
    active_pids+=("$pid")
    active_fetch=$((active_fetch + 1))
done
if [[ ${#fetch_pids[@]} -gt 0 ]]; then
    for i in "${!fetch_pids[@]}"; do
        if [[ "${fetch_done[$i]}" -eq 0 ]]; then
            if [[ "$fetch_failed" -ne 0 ]]; then
                kill "${fetch_pids[$i]}" 2>/dev/null || true
            fi
            rc=0
            wait "${fetch_pids[$i]}" || rc=$?
            fetch_done[$i]=1
            fetch_rcs[$i]=$rc
            if [[ "$rc" -ne 0 && "$fetch_failed" -eq 0 ]]; then
                fetch_failed=$rc
            fi
        fi
        if [[ -s "${fetch_logs[$i]}" ]]; then
            cat "${fetch_logs[$i]}" >&2
        fi
    done
    active_pids=()
    if [[ "$fetch_failed" -ne 0 ]]; then
        exit "$fetch_failed"
    fi
fi

lang_zip=$(cat "$work/fetch-lang.path")
optiscaler_7z=""
optiscaler_lic=""
openrr_zip=""
opensr_zip=""
camera_filters_zip=""
rtx_mc_zip=""
redrt_tgz=""
optipatcher_asi=""
if [[ -f "$work/fetch-optiscaler.path" ]]; then
    optiscaler_7z=$(cat "$work/fetch-optiscaler.path")
fi
if [[ -f "$work/fetch-optiscaler_lic.path" ]]; then
    optiscaler_lic=$(cat "$work/fetch-optiscaler_lic.path")
fi
if [[ -f "$work/fetch-openrr.path" ]]; then
    openrr_zip=$(cat "$work/fetch-openrr.path")
fi
if [[ -f "$work/fetch-opensr.path" ]]; then
    opensr_zip=$(cat "$work/fetch-opensr.path")
fi
if [[ -f "$work/fetch-camera_filters.path" ]]; then
    camera_filters_zip=$(cat "$work/fetch-camera_filters.path")
fi
if [[ -f "$work/fetch-rtx_mc.path" ]]; then
    rtx_mc_zip=$(cat "$work/fetch-rtx_mc.path")
fi
if [[ -f "$work/fetch-redrt.path" ]]; then
    redrt_tgz=$(cat "$work/fetch-redrt.path")
fi
if [[ -f "$work/fetch-optipatcher.path" ]]; then
    optipatcher_asi=$(cat "$work/fetch-optipatcher.path")
fi

# 2. Build each architecture in an isolated staging dir (x86_64 scheduled first).
build_arch() {
    local a=$1 arch_jobs=$2
    local name="RedOtter-Linux-$a-$version"
    local stage_root="$work/stage-$a"
    local stage="$stage_root/$name"
    local tgz upstream_install_sha tarball
    tgz=$(cat "$work/fetch-arch_$a.path")

    echo "== $name (DLSSNR-AMD $upstream_version$([[ "$a" == x86_64 ]] && echo ", OptiScaler $optiscaler_version, OpenSR $opensr_version, OpenRR $openrr_version, CameraFilters $camera_filters_version, RTX-MC $rtx_mc_version, RedRT $redrt_version" || true); jobs=$arch_jobs, $([[ "$have_pigz" -eq 1 ]] && echo "pigz -$gzip_level" || echo "gzip -$gzip_level"))"

    # Validate members (refuse absolute paths, .. components, device nodes, escaping links)
    # via fast streaming decompression before extracting anything.
    decompress_file "$tgz" "$arch_jobs" | python3 -c '
import posixpath, sys, tarfile
with tarfile.open(fileobj=sys.stdin.buffer, mode="r|") as t:
    for m in t:
        n = m.name
        if n.startswith("/") or ".." in n.split("/") or m.isdev():
            sys.exit("unsafe member in upstream archive: %s" % n)
        if (m.issym() or m.islnk()) and (m.linkname.startswith("/") or ".." in posixpath.normpath(posixpath.join(posixpath.dirname(n), m.linkname)).split("/")):
            sys.exit("unsafe link in upstream archive: %s -> %s" % (n, m.linkname))
'

    mkdir -p -- "$stage"
    # --touch (-m): do not restore archive mtimes (blocked utimensat in some sandboxes); final tarballs set --mtime
    decompress_file "$tgz" "$arch_jobs" | tar -C "$stage" --no-same-owner --touch -xf -
    [[ -f "$stage/install.sh" && -d "$stage/dlssnr-amd" ]] || { echo "unexpected upstream layout in $tgz" >&2; exit 1; }
    upstream_install_sha=$(sha "$stage/install.sh")

    # CJK language pack: lang/* -> dlssnr-amd/lang/
    python3 - "$lang_zip" "$stage/dlssnr-amd" <<'PY'
import os, sys, zipfile, shutil
src, dest = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        n = info.filename
        if n.endswith("/"):
            continue
        if n.startswith("/") or ".." in n.split("/") or not n.startswith("lang/"):
            sys.exit("unexpected entry in the language pack: %s" % n)
        target = os.path.join(dest, *n.split("/"))
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with z.open(info) as r, open(target, "wb") as w:
            shutil.copyfileobj(r, w)
PY

    # DLSSNR defaults: Neural Rendering off at first start ([RenoDX] NeuralUplift = 0); the player can
    # switch it on in game (NR Control -> Neural Rendering, or NRToggleKey). Keep upstream comments intact.
    python3 - "$stage/ini/dlssnr-amd-optiscaler-renodx.ini" "$stage/ini/dlssnr-amd-optiscaler.ini" <<'PY'
import re, sys
for path in sys.argv[1:]:
    raw = open(path, "rb").read().decode("utf-8", errors="surrogateescape")
    nl = "\r\n" if "\r\n" in raw else "\n"
    lines = raw.split(nl)
    sec = None
    hits = 0
    for i, line in enumerate(lines):
        m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
        if m:
            sec = m.group(1).casefold()
            continue
        if sec == "renodx":
            e = re.match(r"^(\s*NeuralUplift\s*=\s*)(\S*)(.*)$", line, re.I)
            if e:
                lines[i] = e.group(1) + "0" + e.group(3)
                hits += 1
    if hits != 1:
        sys.exit("unexpected [RenoDX] NeuralUplift count in %s: %d" % (path, hits))
    open(path, "wb").write(nl.join(lines).encode("utf-8", errors="surrogateescape"))
PY

    # Official OptiScaler nightly (Plugin API v3 for OpenRR v0.1.7.1plus+) + OpenRR + RTX Remix MC + OptiPatcher
    # for 64-bit OptiScaler routes (Linux Wine / Proton, Mesa RADV >= 26.3).
    # Windows-only openrr-amd/aco/ (amdxc64.dll D3D12 ELFs) is omitted on Linux.
    if [[ "$a" == x86_64 ]]; then
        opti_stage="$work/optiscaler-release-$a"
        rm -rf -- "$opti_stage"
        mkdir -p -- "$opti_stage"
        "$sevenz" x -y "-o$opti_stage" -- "$optiscaler_7z" > /dev/null
        python3 - "$pins" "$opti_stage" <<'PY'
import hashlib, json, os, sys
pins_path, root = sys.argv[1], sys.argv[2]
manifest = json.load(open(pins_path, encoding="utf-8"))["optiscaler"]["files"]
actual = set()
for dirpath, _, files in os.walk(root):
    for fn in files:
        full = os.path.join(dirpath, fn)
        rel = os.path.relpath(full, root).replace("\\", "/")
        actual.add(rel)
        if rel not in manifest:
            sys.exit(f"unexpected file in OptiScaler archive: {rel}")
        got = hashlib.sha256(open(full, "rb").read()).hexdigest()
        if got != manifest[rel].lower():
            sys.exit(f"SHA-256 mismatch in OptiScaler archive for {rel}: expected {manifest[rel]}, got {got}")
missing = sorted(set(manifest.keys()) - actual)
if missing:
    sys.exit("missing files in OptiScaler archive: " + ", ".join(missing))
PY
        rm -rf -- "$stage/optiscaler/release"
        mv -- "$opti_stage" "$stage/optiscaler/release"
        # Safe Linux spoofing defaults: only DXGI spoofing + AmdSpoofing.asi; Vulkan/VulkanExtension
        # break DLSSNR's RDNA detection and the extra layers broke high RT presets on yysls/PBZ.
        python3 - "$stage/optiscaler/release/OptiScaler.ini" <<'PY'
import re, sys
p = sys.argv[1]
raw = open(p, "rb").read().decode("utf-8", errors="surrogateescape")
nl = "\r\n" if "\r\n" in raw else "\n"
lines = raw.split(nl)
want = {
    "Dxgi": "true",
    "DxgiFactoryWrapping": "false",
    "Vulkan": "false",
    "VulkanExtensionSpoofing": "false",
    "StreamlineSpoofing": "false",
    "SpoofHAGS": "false",
    "Registry": "false",
    "User32": "false",
    "D3DFeatureLevel": "false",
    "UEIntelAtomics": "false",
}
sec = None
seen = set()
for i, line in enumerate(lines):
    m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
    if m:
        sec = m.group(1).casefold()
        continue
    if sec == "spoofing":
        e = re.match(r"^(\s*)([A-Za-z0-9_]+)(\s*)=", line)
        if e and e.group(2) in want:
            lines[i] = f"{e.group(1)}{e.group(2)}{e.group(3)}={want[e.group(2)]}"
            seen.add(e.group(2))
missing = [k for k in want if k not in seen]
if missing:
    start = next((i for i, l in enumerate(lines) if re.match(r"^\s*\[Spoofing\]\s*$", l.lstrip("\ufeff"), re.I)), None)
    if start is None:
        if lines and lines[-1] != "":
            lines.append("")
        lines.append("[Spoofing]")
        end = len(lines)
    else:
        end = next((i for i in range(start + 1, len(lines)) if re.match(r"^\s*\[", lines[i])), len(lines))
    lines[end:end] = [f"{k}={want[k]}" for k in missing]
open(p, "wb").write(nl.join(lines).encode("utf-8", errors="surrogateescape"))
PY
        cp -- "$optiscaler_lic" "$stage/optiscaler/OptiScaler_LICENSE.txt"
        opti_url=$(pin_root optiscaler archiveUrl)
        opti_sha=$(pin_root optiscaler archiveSha256)
        opti_lic_url=$(pin_root optiscaler licenseUrl)
        opti_commit=$(python3 -c 'import re,sys; m=re.search(r"OptiScaler/([0-9a-fA-F]{7,40})/LICENSE", sys.argv[1]); print(m.group(1) if m else "")' "$opti_lic_url")
        cat > "$stage/optiscaler/OptiScaler_SOURCE.txt" <<EOF
Component: OptiScaler
License: GNU General Public License v3.0 (see OptiScaler_LICENSE.txt)
Upstream Repository: https://github.com/optiscaler/OptiScaler
Bundled Pinned Version: $optiscaler_version
Pinned Commit: ${opti_commit:-(see tools/build/upstream-pins.json)}
Archive URL: $opti_url
Archive SHA-256: $opti_sha

Notice: Unmodified official OptiScaler binaries are distributed as an
independent aggregate strictly under GPL-3.0 with no additional restrictions
imposed by this project.
EOF

        python3 - "$openrr_zip" "$stage" <<'PY'
import os, sys, zipfile, shutil
src, stage = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        n = info.filename
        if n.endswith("/"):
            continue
        parts = n.split("/")
        if n.startswith("/") or ".." in parts:
            sys.exit("unsafe entry in OtterRR/OpenRR archive: %s" % n)
        if n == "OptiScaler/plugins/OtterRR.asi":
            target = os.path.join(stage, "optiscaler", "asi", "OtterRR.asi")
        elif n == "OtterRR.ini":
            target = os.path.join(stage, "OtterRR.ini")
        elif n.startswith("OtterRR/"):
            if len(parts) >= 2 and parts[1] == "aco":
                continue
            # Deduplicate CJK font (~13 MB saved): dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf is
            # kept as the single canonical copy and copied into OtterRR/lang/fonts/ at install time.
            if n == "OtterRR/lang/fonts/NotoSansCJKsc-Regular.ttf" and os.path.isfile(
                os.path.join(stage, "dlssnr-amd", "lang", "fonts", "NotoSansCJKsc-Regular.ttf")
            ):
                continue
            target = os.path.join(stage, *parts)
        elif n == "OptiScaler/plugins/openrr-amd.asi":
            target = os.path.join(stage, "optiscaler", "asi", "openrr-amd.asi")
        elif n == "openrr-amd.ini":
            target = os.path.join(stage, "openrr-amd.ini")
        elif n.startswith("openrr-amd/"):
            if len(parts) >= 2 and parts[1] == "aco":
                continue
            # Deduplicate CJK font (~13 MB saved): dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf is
            # kept as the single canonical copy and copied into openrr-amd/lang/fonts/ at install time.
            if n == "openrr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf" and os.path.isfile(
                os.path.join(stage, "dlssnr-amd", "lang", "fonts", "NotoSansCJKsc-Regular.ttf")
            ):
                continue
            target = os.path.join(stage, *parts)
        else:
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with z.open(info) as r, open(target, "wb") as w:
            shutil.copyfileobj(r, w)
PY

        python3 - "$opensr_zip" "$stage" <<'PY'
import shutil, sys, zipfile
from pathlib import Path, PurePosixPath

src, stage = sys.argv[1], Path(sys.argv[2])
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        name = PurePosixPath(info.filename.replace("\\", "/"))
        if name.is_absolute() or ".." in name.parts:
            sys.exit(f"unsafe entry in OpenSR archive: {name}")
        if info.is_dir():
            continue
        if name == PurePosixPath("OptiScaler/plugins/opensr-amd.asi"):
            target = stage / "optiscaler/asi/opensr-amd.asi"
        elif name.parts and name.parts[0] == "opensr-amd":
            if len(name.parts) >= 2 and name.parts[1] == "aco":
                continue
            if name == PurePosixPath("opensr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf"):
                if (stage / "dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf").is_file():
                    continue
            target = stage / name
        else:
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        with z.open(info) as r, target.open("wb") as w:
            shutil.copyfileobj(r, w)
licenses = stage / "licenses"
licenses.mkdir(exist_ok=True)
for license_file in (stage / "opensr-amd").glob("OpenSR_*"):
    if license_file.is_file():
        shutil.copy2(license_file, licenses / license_file.name)
PY
        if ! is_pe64 "$stage/optiscaler/asi/opensr-amd.asi"; then
            echo "OpenSR archive missing valid x86_64 opensr-amd.asi" >&2
            return 1
        fi

        # CameraFilters (CameraFilters.asi + optional v5 CameraFilters/ data + licenses)
        python3 - "$camera_filters_zip" "$stage" <<'PY'
import os, re, shutil, sys, zipfile
src, stage = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        n = info.filename.replace("\\", "/")
        if n.endswith("/"):
            continue
        parts = n.split("/")
        if n.startswith("/") or ".." in parts:
            sys.exit("unsafe entry in CameraFilters archive: %s" % n)
        # Keep the v5 sidecar tree alongside CameraFilters.asi, including its own licenses.
        m_side = re.match(r"^(?:OptiScaler/plugins/|plugins/)?(CameraFilters/(.+))$", n, re.IGNORECASE)
        if m_side:
            sub = m_side.group(2)
            sub_parts = sub.split("/")
            if ":" in sub or any(p in ("", ".", "..") or p.strip(". ") == "" for p in sub_parts):
                sys.exit("unsafe CameraFilters sidecar entry: %s" % n)
            side_target = os.path.join(stage, "optiscaler", "asi", "CameraFilters", *sub_parts)
            os.makedirs(os.path.dirname(side_target), exist_ok=True)
            with z.open(info) as r, open(side_target, "wb") as w:
                shutil.copyfileobj(r, w)
            if not re.match(r"^(LICENSE|THIRD_PARTY_NOTICES\.md|CREDITS\.md)$", sub, re.IGNORECASE):
                continue
        leaf = os.path.basename(n)
        in_third_party = "/third_party/" in ("/" + n.lower())
        if leaf.lower() == "camerafilters.asi":
            target = os.path.join(stage, "optiscaler", "asi", "CameraFilters.asi")
        elif leaf == "LICENSE" and not in_third_party:
            target = os.path.join(stage, "licenses", "CameraFilters_LICENSE.txt")
        elif leaf == "THIRD_PARTY_NOTICES.md" and not in_third_party:
            target = os.path.join(stage, "licenses", "CameraFilters_THIRD_PARTY_NOTICES.md")
        elif leaf == "CREDITS.md" and not in_third_party:
            target = os.path.join(stage, "licenses", "CameraFilters_CREDITS.md")
        else:
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with z.open(info) as r, open(target, "wb") as w:
            shutil.copyfileobj(r, w)
PY

        # RTX Remix for Minecraft AMD patch (remixbridge.dll + licenses, verified against upstream-pins.json)
        python3 - "$pins" "$rtx_mc_zip" "$stage" <<'PY'
import hashlib, json, os, sys, zipfile
pins_path, src, stage = sys.argv[1], sys.argv[2], sys.argv[3]
manifest = json.load(open(pins_path, encoding="utf-8"))["rtxRemixMc"]["files"]
dest_map = {
    "remixbridge.dll": os.path.join(stage, "rtx-remix-mc", "remixbridge.dll"),
    "LICENSE": os.path.join(stage, "licenses", "RTX-Remix-Minecraft-AMD-Patch_LICENSE.txt"),
    "NOTICE": os.path.join(stage, "licenses", "RTX-Remix-Minecraft-AMD-Patch_NOTICE.txt"),
    "THIRD_PARTY_LICENSES/NVIDIA-rtx-remix-minecraft-Apache-2.0.txt": os.path.join(stage, "licenses", "NVIDIA-rtx-remix-minecraft-Apache-2.0.txt"),
    "THIRD_PARTY_LICENSES/NVIDIA-remix-c-api-MIT.txt": os.path.join(stage, "licenses", "NVIDIA-remix-c-api-MIT.txt"),
}
seen = set()
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        n = info.filename.replace("\\", "/")
        if n.endswith("/"):
            continue
        if n.startswith("/") or ".." in n.split("/"):
            sys.exit("unsafe entry in RTX Remix MC archive: %s" % n)
        if n not in manifest:
            continue
        data = z.read(info)
        got = hashlib.sha256(data).hexdigest()
        if got != manifest[n].lower():
            sys.exit(f"SHA-256 mismatch in RTX Remix MC archive for {n}: expected {manifest[n]}, got {got}")
        seen.add(n)
        if n in dest_map:
            os.makedirs(os.path.dirname(dest_map[n]), exist_ok=True)
            with open(dest_map[n], "wb") as w:
                w.write(data)
missing = sorted(set(manifest.keys()) - seen)
if missing:
    sys.exit("missing files in RTX Remix MC archive: " + ", ".join(missing))
PY
        cp -- "$optipatcher_asi" "$stage/optiscaler/asi/OptiPatcher.asi"

        # XeFGUnlock.asi: standalone ASI plugin (this project's build, GPL-3.0) that applies OptiScaler's
        # XeFG MFG unlock + >2X pacing patches to the bundled libxess_fg.dll in memory at runtime.
        cp -- "$repo/tools/linux/xefg-unlock/XeFGUnlock.asi" "$stage/optiscaler/asi/XeFGUnlock.asi"

        # RedRT Vulkan layer (this fork: Mesa RADV + RDNA3 adaptation; user-level layer payload).
        mkdir -p -- "$stage/redrt"
        python3 - "$redrt_tgz" "$stage" <<'PY'
import os, shutil, sys, tarfile
src, stage = sys.argv[1], sys.argv[2]
root = os.path.join(stage, "redrt")
os.makedirs(root, exist_ok=True)
with tarfile.open(src, "r:gz") as t:
    for m in t:
        n = m.name.replace("\\", "/")
        if n.startswith("/") or ".." in n.split("/") or not (m.isfile() or m.isdir()):
            sys.exit("unsafe member in RedRT archive: %s" % m.name)
        rel = n
        while rel.startswith("./"):
            rel = rel[2:]
        rel = rel.rstrip("/")
        if not rel or rel == ".":
            continue
        parts = rel.split("/")
        if any(p in ("", ".", "..") for p in parts):
            sys.exit("unsafe path in RedRT archive: %s" % n)
        target = os.path.join(root, *parts)
        if m.isdir():
            os.makedirs(target, exist_ok=True)
            continue
        if not os.path.abspath(target).startswith(os.path.abspath(root) + os.sep):
            sys.exit("escaping path in RedRT archive: %s" % n)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with t.extractfile(m) as r, open(target, "wb") as w:
            shutil.copyfileobj(r, w)
PY
        cp -- "$stage/redrt/LICENSE" "$stage/licenses/RedRT_LICENSE.txt"
        cp -- "$stage/redrt/NOTICE" "$stage/licenses/RedRT_NOTICE.txt"
    fi

    # our overlay
    cp -r -- "$repo/tools/linux/launcher" "$stage/launcher"
    find "$stage/launcher" -name '__pycache__' -type d -prune -exec rm -rf {} +
    cp -- "$repo/tools/linux/OptiScalerNR-Launcher.sh" "$repo/tools/linux/uninstall.sh" "$stage/"
    cp -- "$repo/tools/linux/README-Linux.md" "$stage/README-Linux.md"
    cp -- "$repo/assets/compatibility/launcher-overrides.json" "$stage/launcher-overrides.json"
    cp -- "$repo/LICENSE" "$repo/NOTICE" "$repo/FORK_NOTICE.md" "$stage/"
    mkdir -p -- "$stage/licenses"
    cp -- "$repo/assets/licenses/Mochizuki_MIT.txt" "$stage/licenses/Mochizuki_MIT.txt"
    cp -- "$repo/FORK_NOTICE.md" "$stage/licenses/FORK_NOTICE.md"
    if [[ "$a" == x86_64 ]]; then
        optipatcher_url=$(pin_root optipatcher url)
        optipatcher_sha=$(sha "$stage/optiscaler/asi/OptiPatcher.asi")
        cat > "$stage/licenses/OptiPatcher_SOURCE.txt" <<EOF
Component: OptiPatcher (OptiPatcher.asi)
License: GNU General Public License v3.0 (full text in optiscaler/OptiScaler_LICENSE.txt)
Upstream Repository / Corresponding Source: https://github.com/optiscaler/OptiPatcher
Download URL: $optipatcher_url
Staged File SHA-256: $optipatcher_sha

Notice: Unmodified OptiPatcher.asi is distributed as an independent aggregate
strictly under GPL-3.0 with no additional restrictions imposed by this project.
EOF
        xefg_asi_sha=$(sha "$stage/optiscaler/asi/XeFGUnlock.asi")
        cat > "$stage/licenses/XeFGUnlock_SOURCE.txt" <<EOF
Component: XeFGUnlock.asi (standalone XeFG multi-frame unlock + >2X pacing ASI plugin)
License: GNU General Public License v3.0 (full text in optiscaler/OptiScaler_LICENSE.txt)
Origin / Corresponding Source: ported from OptiScaler commit bb1619ec
  "XeFG: unlock multi frame generation and fix >2X pacing" (OptiScaler/proxies/XeFGUnlock.h + XeFGPacing.h)
  https://github.com/optiscaler/OptiScaler
Base project (PolyForm Noncommercial 1.0.0): https://github.com/TheAutomatic/dlss-5-amd-project
This fork's corresponding source: https://github.com/mochuan-dev/dlss-5-amd-project
  (tools/linux/xefg-unlock/ - XeFGUnlock.cpp, XeFGUnlockPatches.h, XeFGPacing.h, XeFGStub.h, build.sh, LICENSE)
Staged File SHA-256: $xefg_asi_sha

Notice: Patches the already-mapped Intel libxess_fg.dll in memory at runtime; the DLL on disk is
never modified. Settings live in OptiScaler.ini [XeFG] UnlockMFG / MaxInterpolatedFrames (capped at
5 = 6X, so the in-game XeFG slider offers 2X..6X) / ExtraPacing. On a byte mismatch every patch is
rolled back and XeFG keeps its stock 2X behaviour.
EOF
    fi
    printf '%s\n' "$version" > "$stage/VERSION"
    python3 - "$stage/OptiScaler-NR-package.json" "$a" "$version" "$upstream_version" "$upstream_release_url" "$openrr_version" "$opensr_version" "$camera_filters_version" "$optiscaler_version" "$rtx_mc_version" "$redrt_version" <<'PY'
import json, sys
path, arch, version, upstream, url, openrr_ver, opensr_ver, cf_ver, opti_ver, rtx_mc_ver, redrt_ver = sys.argv[1:]
is64 = arch != "i686"
meta = {
    "schema": 1,
    "name": "RedOtter (Linux)",
    "arch": arch,
    "bits": 64 if is64 else 32,
    "version": version,
    "upstream": "DLSSNR-AMD (TheAutomatic / Mochizuki)",
    "upstreamVersion": upstream,
    "upstreamRelease": url,
    "optiscalerVersion": opti_ver if is64 else None,
    "openrrVersion": openrr_ver if is64 else None,
    "opensrVersion": opensr_ver if is64 else None,
    "cameraFiltersVersion": cf_ver if is64 else None,
    "rtxRemixMcVersion": rtx_mc_ver if is64 else None,
    "redrtVersion": redrt_ver if is64 else None,
    "optipatcher": is64,
    "xefgUnlock": is64,
    "routes": (["optiscaler", "rtx-remix-mc"] if is64 else []) + ["reshade-feeder", "reshade-feeder-vulkan", "reshade-feeder-dx9"],
}
open(path, "w", encoding="utf-8").write(json.dumps(meta, indent=2) + "\n")
PY

    # permissions: keep upstream's exec bits (install.sh checks int4/dlssnr-int4-weights with -x),
    # make everything world-readable and nothing group/world-writable; our entry scripts executable
    chmod -R u+rwX,go+rX,go-w "$stage"
    chmod 755 "$stage/install.sh" "$stage/OptiScalerNR-Launcher.sh" "$stage/uninstall.sh"
    find "$stage/launcher" -type f -exec chmod 644 {} +

    # sanity: single Python pass checks required components and refuses forbidden/proprietary files
    python3 - "$stage" "$a" "$forbidden" <<'PY'
import json, os, re, sys
stage, arch, forbidden_re = sys.argv[1], sys.argv[2], re.compile(sys.argv[3], re.I)
compat_path = os.path.join(stage, "compat.json")
compat_schema = 1
if os.path.isfile(compat_path):
    try:
        compat_schema = int(json.load(open(compat_path, encoding="utf-8")).get("layoutSchema") or 1)
    except Exception as exc:
        sys.exit(f"Invalid compat.json in Linux stage: {exc}")
if compat_schema >= 2:
    if os.path.exists(os.path.join(stage, "int4")):
        sys.exit("Linux layoutSchema 2+ package must not contain retired int4/ directory")
    if arch == "x86_64":
        for req_delta in (
            "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta",
            "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta",
        ):
            if not os.path.isfile(os.path.join(stage, req_delta)):
                sys.exit(f"Linux layoutSchema 2+ x86_64 package missing {req_delta}")
required = [
    "install.sh", "README.txt", "OptiScalerNR-Launcher.sh", "uninstall.sh", "README-Linux.md",
    "launcher-overrides.json", "LICENSE", "NOTICE", "VERSION", "OptiScaler-NR-package.json", "licenses/Mochizuki_MIT.txt",
    "launcher/__main__.py", "launcher/server.py", "launcher/addons.py", "launcher/presets.py", "launcher/updates.py",
    "launcher/web/index.html", "launcher/web/app.js", "launcher/web/app.css",
    "dlssnr-amd/lang/zh-CN.txt", "dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf",
    "reshade/ReShade.ini", "vulkan/winevulkan.dll", "ini/dlssnr-amd-addon.ini", "model-tools/extract_model.sh",
]
if arch == "x86_64":
    required += [
        "optiscaler/release/OptiScaler.dll", "optiscaler/asi/dlssnr-amd.asi", "reshade/dlssnr_amd.addon64",
        "optiscaler/asi/opensr-amd.asi", "opensr-amd/shaders/blk_dec0.spv",
        "opensr-amd/shaders-gfx11/blk_dec0.spv", "opensr-amd/shaders-gfx11/rdna3.txt",
        "opensr-amd/lang/zh-CN.txt", "opensr-amd/OpenSR_LICENSE.txt",
        "licenses/OpenSR_LICENSE.txt", "licenses/OpenSR_NOTICE.txt",
        "licenses/OpenSR_MIT-PERMISSION.md", "licenses/OpenSR_THIRD_PARTY.md",
        "optiscaler/asi/CameraFilters.asi", "optiscaler/asi/OptiPatcher.asi",
        "opensr-amd/shaders", "opensr-amd/shaders-gfx11",
        "optiscaler/asi/XeFGUnlock.asi", "licenses/XeFGUnlock_SOURCE.txt",
        "licenses/FORK_NOTICE.md",
        "licenses/OptiPatcher_SOURCE.txt", "licenses/CameraFilters_LICENSE.txt",
        "rtx-remix-mc/remixbridge.dll", "licenses/RTX-Remix-Minecraft-AMD-Patch_LICENSE.txt",
        "licenses/RTX-Remix-Minecraft-AMD-Patch_NOTICE.txt",
        "redrt/redrt_layer.so", "redrt/profiles/rtx-remix-universal.toml",
        "redrt/profiles/rtx-remix-universal-radv.toml", "redrt/VERSION",
        "redrt/LICENSE", "redrt/NOTICE", "licenses/RedRT_LICENSE.txt", "licenses/RedRT_NOTICE.txt",
        "launcher/redrt.py",
    ]
    has_rr_v2 = os.path.isfile(os.path.join(stage, "optiscaler", "asi", "OtterRR.asi"))
    has_rr_v1 = os.path.isfile(os.path.join(stage, "optiscaler", "asi", "openrr-amd.asi"))
    if has_rr_v2 == has_rr_v1:
        if has_rr_v2 and has_rr_v1:
            sys.exit("x86_64 Linux package mixes OtterRR.asi (layoutSchema 2) and legacy openrr-amd.asi (layoutSchema 1)")
        sys.exit("REQUIRED COMPONENT MISSING: optiscaler/asi/OtterRR.asi (or legacy optiscaler/asi/openrr-amd.asi)")
    if has_rr_v2:
        required += [
            "optiscaler/asi/OtterRR.asi", "OtterRR.ini",
            "OtterRR/shaders/ae.spv", "OtterRR/shaders-gfx11/ae.spv", "OtterRR/lang/zh-CN.txt",
            "OtterRR/OtterRR_LICENSE.txt", "OtterRR/OtterRR_THIRD_PARTY.md",
        ]
        if not os.path.isdir(os.path.join(stage, "OtterRR", "patches")):
            sys.exit("REQUIRED COMPONENT MISSING: OtterRR/patches/")
    else:
        required += [
            "optiscaler/asi/openrr-amd.asi", "openrr-amd.ini",
            "openrr-amd/shaders/ae.spv", "openrr-amd/shaders-gfx11/ae.spv", "openrr-amd/lang/zh-CN.txt",
            "openrr-amd/OpenRR_LICENSE.txt",
        ]
    if os.path.isdir(os.path.join(stage, "OtterRR", "aco")) or os.path.isdir(os.path.join(stage, "openrr-amd", "aco")):
        sys.exit("x86_64 Linux package unexpectedly contains Windows-only OtterRR/aco/ or openrr-amd/aco/")
    if os.path.isdir(os.path.join(stage, "opensr-amd", "aco")):
        sys.exit("x86_64 Linux package unexpectedly contains Windows-only opensr-amd/aco/")
    if os.path.exists(os.path.join(stage, "OtterRR", "lang", "fonts", "NotoSansCJKsc-Regular.ttf")):
        sys.exit("x86_64 Linux package unexpectedly duplicates OtterRR/lang/fonts/NotoSansCJKsc-Regular.ttf")
    if os.path.exists(os.path.join(stage, "openrr-amd", "lang", "fonts", "NotoSansCJKsc-Regular.ttf")):
        sys.exit("x86_64 Linux package unexpectedly duplicates openrr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf")
    if not os.path.isfile(os.path.join(stage, "optiscaler", "asi", "opensr-amd.asi")) or not os.path.isdir(os.path.join(stage, "opensr-amd")):
        sys.exit("REQUIRED COMPONENT MISSING: OpenSR (optiscaler/asi/opensr-amd.asi + opensr-amd/)")
    redrt_so = os.path.join(stage, "redrt", "redrt_layer.so")
    try:
        with open(redrt_so, "rb") as _rf:
            _eh = _rf.read(20)
    except OSError:
        _eh = b""
    if len(_eh) < 20 or _eh[:4] != b"\x7fELF" or int.from_bytes(_eh[18:20], "little") != 0x3E:
        sys.exit("REQUIRED COMPONENT INVALID: redrt/redrt_layer.so is not an x86_64 ELF")
else:
    required += ["reshade/dlssnr_amd.addon32"]
    if os.path.isdir(os.path.join(stage, "optiscaler")):
        sys.exit("i686 package unexpectedly contains optiscaler/")
    if os.path.isdir(os.path.join(stage, "OtterRR")) or os.path.isdir(os.path.join(stage, "openrr-amd")):
        sys.exit("i686 package unexpectedly contains OtterRR/ or openrr-amd/")
    if os.path.isdir(os.path.join(stage, "opensr-amd")):
        sys.exit("i686 package unexpectedly contains opensr-amd/")
    if os.path.isdir(os.path.join(stage, "rtx-remix-mc")):
        sys.exit("i686 package unexpectedly contains rtx-remix-mc/")
    if os.path.isdir(os.path.join(stage, "redrt")):
        sys.exit("i686 package unexpectedly contains redrt/")

for rel in required:
    if not os.path.exists(os.path.join(stage, rel)):
        sys.exit(f"REQUIRED COMPONENT MISSING: {rel}")

# XeFGUnlock.asi patches libxess_fg.dll 1.3.1.78 in memory at U1..U5 (see tools/linux/xefg-unlock); fail the
# build if the bundled provider is a different build so the unlock cannot silently die.
if arch == "x86_64":
    import struct
    fg_path = os.path.join(stage, "optiscaler", "release", "OptiScaler", "libxess_fg.dll")
    fg_data = open(fg_path, "rb").read()
    fg_pe = struct.unpack_from("<I", fg_data, 0x3C)[0]
    fg_nsec = struct.unpack_from("<H", fg_data, fg_pe + 6)[0]
    fg_optsz = struct.unpack_from("<H", fg_data, fg_pe + 20)[0]
    fg_sec = fg_pe + 24 + fg_optsz
    fg_text = None
    for _i in range(fg_nsec):
        _o = fg_sec + _i * 40
        _vsize, _vaddr, _rsize, _rptr = struct.unpack_from("<IIII", fg_data, _o + 8)
        if fg_data[_o:_o + 8].rstrip(b"\0") == b".text":
            fg_text = (_vaddr, _vsize, _rptr)
            break
    if fg_text is None:
        sys.exit("libxess_fg.dll has no .text section")

    def _fg_at(rva, n):
        if not (fg_text[0] <= rva < fg_text[0] + fg_text[1]):
            return b""
        off = fg_text[2] + (rva - fg_text[0])
        return fg_data[off:off + n]

    for _name, _rva, _want in (
        ("U1", 0x20DA4F, bytes.fromhex("0F85CC000000")),
        ("U2", 0x1A5DE4, bytes.fromhex("7409")),
        ("U3", 0x1A517D, bytes.fromhex("BB03000000")),
        ("U4", 0x1A45C2, bytes.fromhex("C7876C01000001000000")),
        ("U5", 0x20973B, bytes.fromhex("B801000000")),
    ):
        if _fg_at(_rva, len(_want)) != _want:
            sys.exit("libxess_fg.dll does not match XeFGUnlock.asi patch site %s (unexpected provider build)" % _name)

bad = []
for root, _, files in os.walk(stage):
    for fn in files:
        if forbidden_re.match(fn):
            bad.append(os.path.relpath(os.path.join(root, fn), stage))
if bad:
    for p in sorted(bad):
        print(f"FORBIDDEN: {p}", file=sys.stderr)
    sys.exit("Refusing to package: proprietary/user-supplied files found.")
PY

    if [[ "$(sha "$stage/install.sh")" != "$upstream_install_sha" ]]; then
        echo "install.sh differs from upstream" >&2; exit 1
    fi

    # deterministic-ish archive: sorted names, fixed owner and mtime, no gzip timestamp
    tarball="$out/$name.tar.gz"
    rm -f -- "$tarball" "$tarball.sha256"
    tar --sort=name --owner=0 --group=0 --numeric-owner --mtime="@$epoch" --format=gnu \
        -C "$stage_root" -cf - "$name" | compress_stream "$arch_jobs" > "$tarball.part.$$"
    mv -f -- "$tarball.part.$$" "$tarball"
    (cd -- "$out" && sha256sum -- "$name.tar.gz" > "$name.tar.gz.sha256")
    echo "   $(du -h -- "$tarball" | cut -f1)  $tarball"
    echo "   sha256 $(cut -d' ' -f1 "$tarball.sha256")"
    rm -rf -- "$stage_root"
}

if [[ "${#arches[@]}" -eq 1 || "$jobs" -le 1 ]]; then
    for a in "${arches[@]}"; do
        build_arch "$a" "$jobs"
    done
else
    arch_keys=()
    arch_pids=()
    arch_logs=()
    i686_jobs=$(( jobs / 4 ))
    [[ "$i686_jobs" -ge 1 ]] || i686_jobs=1
    x64_jobs=$(( jobs - i686_jobs ))
    [[ "$x64_jobs" -ge 1 ]] || x64_jobs=1
    for a in "${arches[@]}"; do
        if [[ "$a" == x86_64 ]]; then
            per_jobs=$x64_jobs
        else
            per_jobs=$i686_jobs
        fi
        logf="$work/build-$a.log"
        arch_keys+=("$a")
        arch_logs+=("$logf")
        ( build_arch "$a" "$per_jobs" ) > "$logf" 2>&1 &
        pid=$!
        arch_pids+=("$pid")
        active_pids+=("$pid")
    done
    # Print logs to stdout in deterministic arch order while propagating failure
    failed=0
    for i in "${!arch_pids[@]}"; do
        rc=0
        wait "${arch_pids[$i]}" || rc=$?
        if [[ -s "${arch_logs[$i]}" ]]; then
            cat "${arch_logs[$i]}"
        fi
        if [[ "$rc" -ne 0 && "$failed" -eq 0 ]]; then
            failed=$rc
        fi
    done
    active_pids=()
    if [[ "$failed" -ne 0 ]]; then
        exit "$failed"
    fi
fi

# Build compact launcher-only self-update archive (~80 KB): NEVER includes upstream install.sh!
launcher_stage="$work/launcher-update"
mkdir -p -- "$launcher_stage/launcher/web"
cp -- "$repo/tools/linux/launcher"/*.py "$launcher_stage/launcher/"
cp -- "$repo/tools/linux/launcher/web"/* "$launcher_stage/launcher/web/"
cp -- "$repo/tools/linux/OptiScalerNR-Launcher.sh" "$launcher_stage/OptiScalerNR-Launcher.sh"
cp -- "$repo/tools/linux/uninstall.sh" "$launcher_stage/uninstall.sh"
printf '%s\n' "$version" > "$launcher_stage/VERSION"
chmod 0644 "$launcher_stage/launcher"/*.py "$launcher_stage/launcher/web"/* "$launcher_stage/VERSION"
chmod 0755 "$launcher_stage/OptiScalerNR-Launcher.sh" "$launcher_stage/uninstall.sh"
rm -rf -- "$launcher_stage/launcher/__pycache__"

launcher_tgz="$out/OptiScalerNR-Launcher-Update-Linux.tar.gz"
rm -f -- "$launcher_tgz" "$launcher_tgz.sha256"
tar --sort=name --owner=0 --group=0 --numeric-owner --mtime="@$epoch" --format=gnu \
    -C "$launcher_stage" -cf - launcher OptiScalerNR-Launcher.sh uninstall.sh VERSION \
    | compress_stream 1 > "$launcher_tgz.part.$$"
mv -f -- "$launcher_tgz.part.$$" "$launcher_tgz"
(cd -- "$out" && sha256sum -- "OptiScalerNR-Launcher-Update-Linux.tar.gz" > "OptiScalerNR-Launcher-Update-Linux.tar.gz.sha256")
echo "   $(du -h -- "$launcher_tgz" | cut -f1)  $launcher_tgz"
echo "   sha256 $(cut -d' ' -f1 "$launcher_tgz.sha256")"
rm -rf -- "$launcher_stage"
