"""OptiScaler injection proxy advisor & Wiki compatibility parser for Linux RedOtter.

Mirrors ProxyRecommendations.cs matching and markdown parsing behavior using stdlib only.
"""
from __future__ import annotations

import datetime
import json
import os
import re
import threading
import urllib.parse
from pathlib import Path
from typing import Optional

from . import updates

PROXY_NAMES = ("dxgi.dll", "d3d12.dll", "winmm.dll", "winhttp.dll", "wininet.dll", "dbghelp.dll", "version.dll")
WIKI_COMPAT_URL = "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md"
WIKI_PAGE_URL = "https://github.com/optiscaler/OptiScaler/wiki/Compatibility-List"
_MAX_DOC_BYTES = 1024 * 1024

_EDITION_SUFFIXES = (
    "definitiveedition", "remastered", "completeedition", "gotyedition", "deluxeedition",
    "enhancededition", "ultimatesedition", "directorscut", "gameoftheyearedition", "goty",
)
_COMMENT_RE = re.compile(r"<!--.*?-->", re.DOTALL)
_LINK_RE = re.compile(r"\[([^\]]*)\]\(((?:[^()]|\([^()]*\))+)\)")
_SEPARATOR_RE = re.compile(r"^:?-+:?$")
_PROXY_RE = re.compile(r"\b(dxgi|winmm|version|d3d12|winhttp|wininet|dbghelp)(\.dll)?\b", re.IGNORECASE)
_SHORT_LEAD_RE = re.compile(r"(?:use|using|as|install|installing|rename|renamed|works|working|filename|filenames|name)\s+$", re.IGNORECASE)
_BEFORE_NEG = (
    "do not use", "don't use", "dont use", "does not use", "doesn't use", "not use", "never use",
    "avoid using", "avoid", "cannot use", "can't use", "cant use", "cannot work", "can't work",
    "cannot hook", "can't hook", "couldn't", "unusable", "broken", "blocked", "banned",
    "incompatible", "unsupported", "instead of", "no need", "not needed",
)
_AFTER_NEG = (
    "does not work", "doesn't work", "doesnt work", "not working", "won't work", "wont work",
    "crashes", "crash", "crashing", "is broken", "are broken", "unusable", "fails", "instead of",
    "cannot be used", "can't be used", "not supported", "does not function",
)
_WORKING_MARK = "\u2705"
_PARTIAL_MARK = "\u2796"
_BROKEN_MARK = "\u274C"
_OPTIPATCHER_MARK = "\u2728"
_PROXY_SET = frozenset(PROXY_NAMES)


def _norm_id(value: Optional[str]) -> str:
    return re.sub(r"[^a-z0-9\u4e00-\u9fff]+", "", (value or "").lower())


def _strip_edition(norm: str) -> str:
    for suf in _EDITION_SUFFIXES:
        if norm.endswith(suf) and len(norm) > len(suf) + 1:
            return norm[:-len(suf)]
    return norm


def _validate_doc(doc: object) -> Optional[dict]:
    if not isinstance(doc, dict):
        return None
    if doc.get("schema") != 1:
        return None
    profiles = doc.get("profiles")
    if not isinstance(profiles, list) or len(profiles) > 1500:
        return None
    rev = int(doc.get("revision") or 0)
    if rev < 1:
        return None
    reviewed = str(doc.get("reviewed") or "").strip()
    if not re.match(r"^\d{4}-\d{2}-\d{2}$", reviewed):
        return None
    return doc


def _read_json_file(path: Path) -> Optional[dict]:
    try:
        if not path.is_file() or path.is_symlink() or path.stat().st_size > _MAX_DOC_BYTES:
            return None
        return _validate_doc(json.loads(path.read_text(encoding="utf-8")))
    except (OSError, ValueError, TypeError):
        return None


def _profile_optipatcher(profile: dict) -> bool:
    if "optiPatcher" in profile and profile["optiPatcher"] is not None:
        return bool(profile["optiPatcher"])
    return " · OptiPatcher supported · " in str(profile.get("notesEn") or "")


def _split_row(line: str) -> list[str]:
    cells: list[str] = []
    buf: list[str] = []
    body = line[1:] if line.startswith("|") else line
    i = 0
    while i < len(body):
        ch = body[i]
        if ch == "\\" and i + 1 < len(body) and body[i + 1] == "|":
            buf.append("|")
            i += 2
            continue
        if ch == "|":
            cells.append("".join(buf).strip())
            buf.clear()
            i += 1
            continue
        buf.append(ch)
        i += 1
    tail = "".join(buf).strip()
    if tail:
        cells.append(tail)
    elif cells and not cells[-1]:
        cells.pop()
    return cells


def _is_negated(clause: str, start: int, end: int) -> bool:
    before = clause[max(0, start - 36):start].lower()
    after = clause[end:min(len(clause), end + 28)].lower()
    if any(cue in before for cue in _BEFORE_NEG):
        return True
    if any(after.lstrip(" ,.;:`").startswith(cue) for cue in _AFTER_NEG):
        return True
    return False


def _extract_proxies(notes: str) -> list[str]:
    found: list[str] = []
    clean = re.sub(r"<br\s*/?>", ". ", notes or "", flags=re.IGNORECASE)
    clean = _LINK_RE.sub(lambda m: m.group(1), clean)
    for clause in re.split(r"[;\n]|(?<=\.)\s+", clean):
        for m in _PROXY_RE.finditer(clause):
            stem = m.group(1).lower()
            has_dll = bool(m.group(2))
            if not has_dll and not _SHORT_LEAD_RE.search(clause[:m.start()]):
                continue
            if _is_negated(clause, m.start(), m.end()):
                continue
            dll = stem + ".dll"
            if dll in _PROXY_SET and dll not in found:
                found.append(dll)
    return found


def _slugify(title: str, used: set[str]) -> str:
    base = re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-") or "game"
    cand = base
    idx = 2
    while cand in used:
        cand = f"{base}-{idx}"
        idx += 1
    used.add(cand)
    return cand


def parse_wiki_markdown(markdown: str, seed_doc: Optional[dict] = None) -> dict:
    """Parse OptiScaler Compatibility-List.md and merge with non-wiki seed profiles."""
    text = _COMMENT_RE.sub("", markdown or "").replace("\r\n", "\n").replace("\r", "\n")
    notes_col = -1
    patcher_col = -1
    rows: list[dict] = []
    for raw in text.split("\n"):
        line = raw.strip()
        if not line or line.startswith("#") or not line.startswith("|"):
            continue
        cells = _split_row(line)
        if not cells:
            continue
        if all(not c or _SEPARATOR_RE.match(c) for c in cells) and any(c for c in cells):
            continue
        if cells[0].strip().lower() in ("game", "game name") and any("notes" in c.lower() for c in cells):
            notes_col = -1
            patcher_col = -1
            for i, c in enumerate(cells):
                cl = c.lower()
                if notes_col < 0 and "notes" in cl:
                    notes_col = i
                elif "optipatcher" in cl:
                    patcher_col = i
            continue
        if notes_col < 2 or len(cells) <= notes_col:
            continue
        title_cell = cells[0]
        url = WIKI_PAGE_URL
        lm = _LINK_RE.search(title_cell)
        if lm:
            title_cell = lm.group(1)
            target = lm.group(2).strip()
            if target and not target.startswith("#"):
                cand = target if target.lower().startswith("http") else ("https://github.com/optiscaler/OptiScaler/wiki/" + target)
                parsed = urllib.parse.urlsplit(cand)
                if parsed.scheme == "https" and (parsed.hostname or "").lower() == "github.com":
                    url = cand
        title = re.sub(r"\s+", " ", title_cell.replace("**", "").replace("`", "")).strip()
        if not title:
            continue
        compat = cells[1] if len(cells) > 1 else ""
        if _BROKEN_MARK in compat or (_WORKING_MARK not in compat and _PARTIAL_MARK not in compat):
            continue
        notes_raw = re.sub(r"<br\s*/?>", " ", cells[notes_col], flags=re.IGNORECASE)
        notes_clean = re.sub(r"\s+", " ", _LINK_RE.sub(lambda m: m.group(1), notes_raw)).strip()[:2800]
        opti_p = patcher_col >= 0 and patcher_col < len(cells) and _OPTIPATCHER_MARK in cells[patcher_col]
        rows.append({"title": title, "url": url, "notes": notes_clean, "optiPatcher": opti_p})

    prev_wiki = 0
    profiles: list[dict] = []
    used_ids: set[str] = set()
    by_name: dict[str, dict] = {}
    if isinstance(seed_doc, dict):
        for src in seed_doc.get("profiles") or ():
            if not isinstance(src, dict) or not src.get("id"):
                continue
            if str(src.get("sourceFormat") or "").lower() == "wiki":
                prev_wiki += 1
                continue
            pid = str(src["id"])
            if pid.lower() in used_ids:
                continue
            used_ids.add(pid.lower())
            cloned = dict(src)
            profiles.append(cloned)
            for nm in list(cloned.get("names") or ()) + list(cloned.get("pathSegments") or ()):
                nk = _norm_id(nm)
                if nk:
                    by_name[nk] = cloned
                    by_name[_strip_edition(nk)] = cloned

    if prev_wiki > 0 and len(rows) * 2 < prev_wiki:
        raise ValueError(f"Wiki compatibility table parsed to too few rows ({len(rows)} vs previous {prev_wiki}).")

    for row in rows:
        tk = _norm_id(row["title"])
        existing = by_name.get(tk) or by_name.get(_strip_edition(tk))
        proxies = _extract_proxies(row["notes"])
        preferred = proxies[0] if proxies else "dxgi.dll"
        alts = proxies[1:] if len(proxies) > 1 else []
        if existing is not None:
            if row["optiPatcher"] and not existing.get("optiPatcher"):
                existing["optiPatcher"] = True
            continue
        pid = _slugify(row["title"], used_ids)
        seg = re.sub(r'[\\/:*?"<>|]+', "", row["title"]).strip()
        note_text = row["notes"] or f"Wiki list: OptiScaler works as {preferred}."
        if row["optiPatcher"] and " · OptiPatcher supported · " not in note_text:
            note_text = ("OptiPatcher supported · " + note_text)[:2800]
        rec = {
            "id": pid,
            "names": [row["title"]],
            "pathSegments": [seg] if seg else [],
            "preferred": preferred,
            "alternatives": alts,
            "notesEn": note_text,
            "notesZh": note_text,
            "optiPatcher": row["optiPatcher"],
            "source": row["url"],
            "sourceFormat": "wiki",
            "upstreamVersion": None,
        }
        profiles.append(rec)
        if tk:
            by_name[tk] = rec

    today = datetime.date.today().isoformat()
    base_rev = int((seed_doc or {}).get("revision") or 1)
    rev = max(base_rev, int(datetime.date.today().strftime("%Y%m%d01")))
    return {
        "schema": 1,
        "revision": rev,
        "reviewed": today,
        "proxies": list(PROXY_NAMES),
        "profiles": profiles,
    }


def _match_core(doc: Optional[dict], game: dict) -> Optional[dict]:
    if not isinstance(doc, dict):
        return None
    profiles = doc.get("profiles") or ()
    name = str(game.get("name") or "")
    display = str(game.get("displayName") or name)
    folder = str(game.get("folder") or "")
    exe = str(game.get("exe") or "")
    path_parts = [seg for seg in re.split(r"[\\/]+", f"{folder}/{exe}") if seg]
    primary = _norm_id(name)
    disp_norm = _norm_id(display)

    for p in profiles:
        if not isinstance(p, dict):
            continue
        for cand in p.get("names") or ():
            cs = str(cand)
            if cs.lower() in (name.lower(), display.lower()):
                return p
            ck = _norm_id(cs)
            if ck and ck in (primary, disp_norm):
                return p

    p_strip = _strip_edition(primary)
    d_strip = _strip_edition(disp_norm)
    if p_strip or d_strip:
        for p in profiles:
            if not isinstance(p, dict):
                continue
            for cand in p.get("names") or ():
                ck = _strip_edition(_norm_id(str(cand)))
                if ck and ck in (p_strip, d_strip):
                    return p

    for p in profiles:
        if not isinstance(p, dict):
            continue
        for seg in p.get("pathSegments") or ():
            ss = str(seg)
            sk = _norm_id(ss)
            sk_strip = _strip_edition(sk)
            for actual in path_parts:
                if actual.lower() == ss.lower():
                    return p
                trimmed = actual[:-4] if actual.lower().endswith(".exe") else actual
                if trimmed.lower() == ss.lower():
                    return p
                ak = _norm_id(actual)
                tk = _norm_id(trimmed)
                if len(sk) > 1 and sk in (ak, tk):
                    return p
                if len(sk_strip) > 2 and sk_strip == _strip_edition(ak):
                    return p
    return None


class ProxyAdvisor:
    """Thread-safe lookup and Wiki refresh for OptiScaler injection proxy recommendations."""

    def __init__(self, cache_dir: Path, pkg_root: Optional[Path] = None):
        self._lock = threading.Lock()
        self.cache_dir = Path(cache_dir) / "compatibility"
        self.cache_file = self.cache_dir / "proxy-profiles.json"
        self.pkg_root = Path(pkg_root) if pkg_root else None
        self._doc = self._load_base_doc()
        self._overrides = self._load_overrides_doc()

    def _repo_compat_dir(self) -> Optional[Path]:
        here = Path(__file__).resolve()
        if len(here.parents) > 3:
            cand = here.parents[3] / "assets" / "compatibility"
            if cand.is_dir():
                return cand
        return None

    def _load_base_doc(self) -> dict:
        bundled = None
        if self.pkg_root:
            bundled = _read_json_file(self.pkg_root / "proxy-profiles.json")
        if bundled is None:
            repo_dir = self._repo_compat_dir()
            if repo_dir:
                bundled = _read_json_file(repo_dir / "proxy-profiles.json")
        cached = _read_json_file(self.cache_file)
        if cached and (bundled is None or int(cached.get("revision") or 0) >= int(bundled.get("revision") or 0)):
            return cached
        return bundled or {"schema": 1, "revision": 1, "reviewed": "", "proxies": list(PROXY_NAMES), "profiles": []}

    def _load_overrides_doc(self) -> Optional[dict]:
        if self.pkg_root:
            ov = _read_json_file(self.pkg_root / "launcher-overrides.json")
            if ov:
                return ov
        repo_dir = self._repo_compat_dir()
        if repo_dir:
            return _read_json_file(repo_dir / "launcher-overrides.json")
        return None

    def _profile_count_unlocked(self) -> int:
        ids: set[str] = set()
        for src in (self._doc, self._overrides):
            if isinstance(src, dict):
                for p in src.get("profiles") or ():
                    if isinstance(p, dict) and p.get("id"):
                        ids.add(str(p["id"]).lower())
        return len(ids)

    def recommend(self, game: Optional[dict]) -> dict:
        with self._lock:
            doc = self._doc
            ov = self._overrides
            count = self._profile_count_unlocked()
            reviewed = str(doc.get("reviewed") or "")
        if not isinstance(game, dict):
            return {
                "matched": False, "id": "", "preferred": "dxgi.dll", "alternatives": [],
                "notesZh": "", "notesEn": "", "optiPatcher": False, "source": WIKI_PAGE_URL,
                "isOverride": False, "profileCount": count, "reviewed": reviewed,
            }
        ov_match = _match_core(ov, game)
        wiki_match = _match_core(doc, game)
        chosen = ov_match or wiki_match
        if chosen is None:
            return {
                "matched": False, "id": "", "preferred": "dxgi.dll", "alternatives": [],
                "notesZh": "", "notesEn": "", "optiPatcher": False, "source": WIKI_PAGE_URL,
                "isOverride": False, "profileCount": count, "reviewed": reviewed,
            }
        is_ov = ov_match is not None
        pref = str(chosen.get("preferred") or "dxgi.dll").lower()
        if pref not in _PROXY_SET:
            pref = "dxgi.dll"
        alts = [
            str(a).lower() for a in (chosen.get("alternatives") or ())
            if str(a).lower() in _PROXY_SET and str(a).lower() != pref
        ]
        if is_ov and ("optiPatcher" not in chosen or chosen.get("optiPatcher") is None):
            opti_p = _profile_optipatcher(wiki_match) if wiki_match else False
        else:
            opti_p = _profile_optipatcher(chosen)
        return {
            "matched": True,
            "id": str(chosen.get("id") or ""),
            "preferred": pref,
            "alternatives": alts,
            "notesZh": str(chosen.get("notesZh") or chosen.get("notesEn") or ""),
            "notesEn": str(chosen.get("notesEn") or chosen.get("notesZh") or ""),
            "optiPatcher": opti_p,
            "source": str(chosen.get("source") or WIKI_PAGE_URL),
            "isOverride": is_ov,
            "profileCount": count,
            "reviewed": reviewed,
        }

    def refresh_from_wiki(self, proxy: Optional[dict] = None, mirror: str = "") -> dict:
        status, body, _ = updates._http_get_bytes(
            WIKI_COMPAT_URL,
            max_bytes=_MAX_DOC_BYTES,
            timeout=25.0,
            mirror=mirror,
            proxy=proxy,
            allow_custom_origin=False,
        )
        if status != 200 or not body:
            raise RuntimeError(f"Failed to download OptiScaler Wiki compatibility list (HTTP {status}).")
        md = body.decode("utf-8", errors="replace")
        with self._lock:
            seed = self._doc
        parsed = parse_wiki_markdown(md, seed_doc=seed)
        self.cache_dir.mkdir(parents=True, exist_ok=True)
        tmp = self.cache_file.with_name(f".{self.cache_file.name}.{os.getpid()}.tmp")
        try:
            tmp.write_text(json.dumps(parsed, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
            os.replace(tmp, self.cache_file)
        finally:
            if tmp.exists():
                try:
                    tmp.unlink()
                except OSError:
                    pass
        with self._lock:
            self._doc = parsed
            count = self._profile_count_unlocked()
            reviewed = str(parsed.get("reviewed") or "")
        return {"ok": True, "profileCount": count, "reviewed": reviewed}
