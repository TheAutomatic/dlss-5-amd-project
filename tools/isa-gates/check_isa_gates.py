#!/usr/bin/env python3
"""Unified CPU-only AMDGPU ISA disassembly gate runner.

Runs the 5 MIT-licensed RDNA 3/4 static ISA scanners (WMMA hazard, call-boundary gap,
partial-EXEC WMMA/permlane, and divergent permlane source) against .s listings,
AMDGPU ELF binaries (.co/.hsaco/.elf/.o), or ACO pipeline records (.nrp/.osra).

Usage:
  python3 -B tools/isa-gates/check_isa_gates.py [--objdump PATH] [--json] <path>...
"""
from __future__ import annotations

import argparse
import contextlib
import io
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))

import exec_mask_scan  # noqa: E402
import haz_hazscan  # noqa: E402
import haz_maskscan  # noqa: E402
import permsrc_scan  # noqa: E402
import scan_call_gap  # noqa: E402

_RECORD_MAGICS = (b"NRPAL001", b"NRPAL002", b"OSRACO01")
_SCAN_EXTS = {".s", ".asm", ".nrp", ".osra", ".co", ".hsaco"}
_SYM_RE = re.compile(r"^([0-9a-fA-F]+)\s+<([^>]+)>:\s*$")
_INST_RE = re.compile(r"^\s+([^/]+?)\s*//\s*([0-9a-fA-F]+):")
_BR_RE = re.compile(r"^(s_branch|s_cbranch_\S+)\s+(-?\d+|0x[0-9a-fA-F]+)\s*$")


def find_objdump(explicit: str | None = None) -> str | None:
    for cand in ([explicit] if explicit else []) + [
        "llvm-objdump", "llvm-objdump-21", "llvm-objdump-20", "llvm-objdump-19", "llvm-objdump-18",
    ]:
        if cand and shutil.which(cand):
            return shutil.which(cand)
    return None


def wrap_code_elf64(code: bytes, mach: int = 0x4E) -> bytes:
    """Wrap raw AMDGPU machine code in a minimal ELF64 object for llvm-objdump."""
    shstr = b"\x00.text\x00.shstrtab\x00"
    shstr_off = 64 + len(code)
    pad = (8 - (shstr_off + len(shstr)) % 8) % 8
    sh_off = shstr_off + len(shstr) + pad
    ehdr = struct.pack(
        "<16sHHIQQQIHHHHHH",
        b"\x7fELF\x02\x01\x01\x40\x00" + b"\x00" * 7,
        1, 224, 1, 0, 0, sh_off, mach or 0x4E, 64, 0, 0, 64, 3, 2,
    )
    sh_text = struct.pack("<IIQQQQIIQQ", 1, 1, 6, 0, 64, len(code), 0, 0, 4, 0)
    sh_str = struct.pack("<IIQQQQIIQQ", 7, 3, 0, 0, shstr_off, len(shstr), 0, 0, 1, 0)
    return ehdr + code + shstr + (b"\x00" * pad) + (b"\x00" * 64) + sh_text + sh_str


def parse_aco_record_elf(raw: bytes) -> bytes:
    """Extract executable ISA bytes from an NRPAL001/NRPAL002/OSRACO01 record as ELF64."""
    if len(raw) < 96 or raw[:8] not in _RECORD_MAGICS:
        raise ValueError("Not an NRPAL001/NRPAL002/OSRACO01 binary record.")
    exec_sz = struct.unpack_from("<I", raw, 36)[0]
    n_inlines, code_sz, mach = struct.unpack_from("<III", raw, 68)
    off = 96 + 8 * n_inlines
    if n_inlines > 32 or exec_sz == 0 or exec_sz > code_sz or off + code_sz != len(raw):
        raise ValueError("Invalid ACO record size fields.")
    return wrap_code_elf64(raw[off:off + exec_sz], mach=mach or 0x4E)


def disasm_to_listing(disasm: str) -> str:
    """Normalize llvm-objdump -d output into compiler-style .s listings with CFG labels."""
    funcs: list[tuple[str, list[tuple[int, str]]]] = []
    cur_name, cur_insts = None, []
    for ln in disasm.splitlines():
        m = _SYM_RE.match(ln)
        if m:
            if cur_name is not None:
                funcs.append((cur_name, cur_insts))
            raw_name = m.group(2)
            cur_name = re.sub(r"[^A-Za-z0-9_.$]", "_", raw_name)
            if not cur_name or not re.match(r"^[A-Za-z_]", cur_name):
                cur_name = "fn_" + cur_name.lstrip(".")
            cur_insts = []
            continue
        if cur_name is None:
            continue
        im = _INST_RE.match(ln)
        if not im:
            continue
        text, addr = im.group(1).strip(), int(im.group(2), 16)
        if text.startswith("."):
            continue
        cur_insts.append((addr, text))
    if cur_name is not None:
        funcs.append((cur_name, cur_insts))

    out: list[str] = []
    for fi, (name, insts) in enumerate(funcs):
        out.append(f"{name}: ; @{name}")
        targets: set[int] = set()
        rewritten: list[tuple[int, str]] = []
        for addr, text in insts:
            bm = _BR_RE.match(text)
            if bm:
                imm = int(bm.group(2), 0)
                if imm >= 0x8000:
                    imm -= 0x10000
                tgt = addr + 4 + imm * 4
                targets.add(tgt)
                rewritten.append((addr, f"{bm.group(1)} .LBB_{fi}_{tgt:x}"))
            else:
                rewritten.append((addr, text))
        for addr, text in rewritten:
            if addr in targets:
                out.append(f".LBB_{fi}_{addr:x}:")
            if " :: " in text:
                for sub in text.split(" :: "):
                    out.append("\t" + sub.strip())
            else:
                out.append("\t" + text)
        out.append(f".Lfunc_end{fi}:")
    return "\n".join(out) + ("\n" if out else "")


def load_listing(path: Path, objdump: str | None) -> str:
    raw = path.read_bytes()
    if raw[:4] == b"\x7fELF" or raw[:8] in _RECORD_MAGICS:
        if not objdump:
            raise RuntimeError(f"llvm-objdump is required to disassemble {path.name}")
        elf_path = path
        tmp_path: Path | None = None
        try:
            if raw[:8] in _RECORD_MAGICS:
                fd, name = tempfile.mkstemp(suffix=".o")
                os.close(fd)
                tmp_path = Path(name)
                tmp_path.write_bytes(parse_aco_record_elf(raw))
                elf_path = tmp_path
            proc = subprocess.run([objdump, "-d", str(elf_path)], capture_output=True, text=True, check=True)
            return disasm_to_listing(proc.stdout)
        finally:
            if tmp_path is not None:
                tmp_path.unlink(missing_ok=True)
    return raw.decode("utf-8", errors="replace")


def scan_listing_text(text: str) -> dict:
    lines = text.split("\n")
    funcs_l = list(haz_maskscan.functions(lines))
    wmma_hazard = wmma_return = wmma_call = 0
    masked_wmma_h = masked_permlane = 0
    for _, body in funcs_l:
        for k, _, _ in haz_hazscan.scan(body):
            if k == "HAZARD":
                wmma_hazard += 1
            elif k == "RETURN":
                wmma_return += 1
            elif k == "CALL":
                wmma_call += 1
        for _, opc, _ in haz_maskscan.scan(body):
            if haz_maskscan.MATRIX.match(opc):
                masked_wmma_h += 1
            elif haz_maskscan.PERMUTE.match(opc):
                masked_permlane += 1

    masked_wmma_e = sum(len(exec_mask_scan.scan(body)) for _, body in exec_mask_scan.functions(text))

    fd, tmp = tempfile.mkstemp(suffix=".s")
    os.close(fd)
    try:
        Path(tmp).write_text(text, encoding="utf-8")
        buf1, buf2 = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(buf1):
            scan_call_gap.main(tmp)
        with contextlib.redirect_stdout(buf2):
            permsrc_scan.main(tmp)
    finally:
        Path(tmp).unlink(missing_ok=True)

    call_gap_bug = "VERDICT bug_present=yes" in buf1.getvalue()
    permsrc_raw = sum(int(m.group(1)) for m in re.finditer(r"^SUMMARY\s+\S+\s+inside=(\d+)", buf2.getvalue(), re.M))
    # permsrc_scan is a linear heuristic that only tracks s_or_b* EXEC restores;
    # intersect with CFG-accurate haz_maskscan (masked_permlane > 0) so ACO's
    # `s_mov_b32 exec_lo, -1` full-EXEC restores do not trigger false positives.
    permsrc_inside = permsrc_raw if masked_permlane > 0 else 0
    masked_wmma = max(masked_wmma_h, masked_wmma_e)
    passed = (wmma_hazard == 0 and not call_gap_bug and masked_wmma == 0 and permsrc_inside == 0)
    return {
        "functions": len(funcs_l),
        "wmma_hazard": wmma_hazard,
        "wmma_return": wmma_return,
        "wmma_call": wmma_call,
        "call_gap_bug": call_gap_bug,
        "masked_wmma": masked_wmma,
        "masked_permlane": masked_permlane,
        "permsrc_inside": permsrc_inside,
        "passed": passed,
    }


def collect_targets(paths: list[str]) -> list[Path]:
    out: list[Path] = []
    for raw in paths:
        p = Path(raw)
        if p.is_dir():
            out.extend(sorted(f for f in p.rglob("*") if f.is_file() and f.suffix.lower() in _SCAN_EXTS))
        elif p.is_file():
            out.append(p)
        else:
            raise FileNotFoundError(f"Path not found: {raw}")
    return out


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Run offline AMDGPU ISA hazard & EXEC-mask gates.")
    ap.add_argument("paths", nargs="+", help=".s, .nrp, .osra, ELF (.co/.hsaco), or directories to scan")
    ap.add_argument("--objdump", default=None, help="Explicit llvm-objdump binary path")
    ap.add_argument("--json", action="store_true", help="Emit JSON summary")
    args = ap.parse_args(argv)

    objdump = find_objdump(args.objdump)
    targets = collect_targets(args.paths)
    results = []
    failed = 0
    for path in targets:
        listing = load_listing(path, objdump)
        res = scan_listing_text(listing)
        res["file"] = str(path)
        results.append(res)
        if not res["passed"]:
            failed += 1
        if not args.json:
            status = "PASS" if res["passed"] else "FAIL"
            print(
                f"[{status}] {path.name}: funcs={res['functions']} wmma_haz={res['wmma_hazard']} "
                f"call_gap={'yes' if res['call_gap_bug'] else 'no'} masked_wmma={res['masked_wmma']} "
                f"permsrc_inside={res['permsrc_inside']} masked_permlane={res['masked_permlane']}"
            )
    if args.json:
        print(json.dumps({"files": len(results), "failed": failed, "results": results}, indent=2))
    else:
        print(f"ISA GATES SUMMARY: {len(results) - failed}/{len(results)} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
