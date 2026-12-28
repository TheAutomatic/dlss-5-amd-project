#!/usr/bin/env python3
"""Unit tests for tools/isa-gates/check_isa_gates.py and the 5 MIT AMDGPU ISA scanners."""
from __future__ import annotations

import struct
import sys
import tempfile
import unittest
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))

import check_isa_gates as gates  # noqa: E402


class TestIsaGates(unittest.TestCase):
    def test_wmma_ab_hazard_positive_and_negative(self):
        bad = """
bad_fn: ; @bad_fn
\tv_wmma_f32_16x16x16_f16 v[0:7], v[8:15], v[16:23], v[0:7]
\tv_wmma_f32_16x16x16_f16 v[24:31], v[0:7], v[16:23], v[24:31]
\ts_endpgm
.Lfunc_end0:
"""
        r_bad = gates.scan_listing_text(bad)
        self.assertFalse(r_bad["passed"])
        self.assertEqual(r_bad["wmma_hazard"], 1)

        good_valu = """
good_valu: ; @good_valu
\tv_wmma_f32_16x16x16_f16 v[0:7], v[8:15], v[16:23], v[0:7]
\tv_nop
\tv_wmma_f32_16x16x16_f16 v[24:31], v[0:7], v[16:23], v[24:31]
\ts_endpgm
.Lfunc_end0:
"""
        r_good = gates.scan_listing_text(good_valu)
        self.assertTrue(r_good["passed"])
        self.assertEqual(r_good["wmma_hazard"], 0)

        # Accumulator C overlap without A/B overlap is legal in hardware (not a hazard).
        good_c_only = """
good_c_only: ; @good_c_only
\tv_wmma_f32_16x16x16_f16 v[0:7], v[8:15], v[16:23], v[0:7]
\tv_wmma_f32_16x16x16_f16 v[0:7], v[24:31], v[32:39], v[0:7]
\ts_endpgm
.Lfunc_end0:
"""
        r_c = gates.scan_listing_text(good_c_only)
        self.assertTrue(r_c["passed"])
        self.assertEqual(r_c["wmma_hazard"], 0)

    def test_wmma_call_boundary_gap(self):
        bad = """
callee: ; @callee
\tv_wmma_f32_16x16x16_f16 v[0:7], v[8:15], v[16:23], v[0:7]
\ts_setpc_b64 s[30:31]
.Lfunc_end0:
caller: ; @caller
\ts_swappc_b64 s[30:31], s[4:5]
\tv_wmma_f32_16x16x16_f16 v[0:7], v[0:7], v[16:23], v[0:7]
\ts_endpgm
.Lfunc_end1:
"""
        r_bad = gates.scan_listing_text(bad)
        self.assertFalse(r_bad["passed"])
        self.assertTrue(r_bad["call_gap_bug"])
        self.assertEqual(r_bad["wmma_return"], 1)
        self.assertEqual(r_bad["wmma_call"], 1)

        fixed = bad.replace("\ts_setpc_b64", "\tv_nop\n\ts_setpc_b64")
        r_fixed = gates.scan_listing_text(fixed)
        self.assertTrue(r_fixed["passed"])
        self.assertFalse(r_fixed["call_gap_bug"])
        self.assertEqual(r_fixed["wmma_return"], 0)

    def test_partial_exec_wmma_positive_and_negative(self):
        bad = """
masked_wmma: ; @masked_wmma
\ts_and_saveexec_b32 s4, vcc_lo
\tv_wmma_f32_16x16x16_fp8_fp8 v[0:7], v[8:9], v[10:11], 0
\ts_or_b32 exec_lo, exec_lo, s4
\ts_endpgm
.Lfunc_end0:
"""
        r_bad = gates.scan_listing_text(bad)
        self.assertFalse(r_bad["passed"])
        self.assertEqual(r_bad["masked_wmma"], 1)

        good = """
full_wmma: ; @full_wmma
\ts_and_saveexec_b32 s4, vcc_lo
\tv_add_f32_e32 v8, v8, v9
\ts_or_b32 exec_lo, exec_lo, s4
\tv_wmma_f32_16x16x16_fp8_fp8 v[0:7], v[8:9], v[10:11], 0
\ts_endpgm
.Lfunc_end0:
"""
        r_good = gates.scan_listing_text(good)
        self.assertTrue(r_good["passed"])
        self.assertEqual(r_good["masked_wmma"], 0)

    def test_divergent_permlane_source_positive_and_negative(self):
        bad = """
bad_perm: ; @bad_perm
\ts_and_saveexec_b32 s4, vcc_lo
\tv_mov_b32_e32 v2, v1
\tv_permlane16_b32 v3, v2, s0, s1 fi:1
\ts_or_b32 exec_lo, exec_lo, s4
\ts_endpgm
.Lfunc_end0:
"""
        r_bad = gates.scan_listing_text(bad)
        self.assertFalse(r_bad["passed"])
        self.assertEqual(r_bad["permsrc_inside"], 1)

        good = """
good_perm: ; @good_perm
\tv_mov_b32_e32 v2, v1
\ts_and_saveexec_b32 s4, vcc_lo
\tv_mov_b32_e32 v2, v2
\tv_permlane16_b32 v3, v2, s0, s1 fi:1
\ts_or_b32 exec_lo, exec_lo, s4
\ts_endpgm
.Lfunc_end0:
"""
        r_good = gates.scan_listing_text(good)
        self.assertTrue(r_good["passed"])
        self.assertEqual(r_good["permsrc_inside"], 0)

        # ACO restores full EXEC with s_mov_b32 exec_lo, -1; permlane after restore is full-EXEC.
        aco_restored = """
aco_restored: ; @aco_restored
\tv_cmpx_le_i32_e32 0, v5
\ts_mov_b32 exec_lo, -1
\tv_mov_b32_e32 v2, v1
\tv_permlanex16_b32 v3, v2, s0, s1 op_sel:[1,1]
\ts_endpgm
.Lfunc_end0:
"""
        r_aco = gates.scan_listing_text(aco_restored)
        self.assertTrue(r_aco["passed"])
        self.assertEqual(r_aco["masked_permlane"], 0)
        self.assertEqual(r_aco["permsrc_inside"], 0)

    def test_disasm_normalizer_and_nrp_wrapper(self):
        disasm = """
sample.o:\tfile format elf64-amdgpu

Disassembly of section .text:

0000000000000000 <.text>:
\ts_and_saveexec_b32 s4, vcc_lo                              // 000000000000: BE84246A
\ts_cbranch_execz 2                                          // 000000000004: BFA50002 <.text+0x10>
\tv_dual_mov_b32 v1, 0 :: v_dual_mov_b32 v2, 1               // 000000000008: CA100080 02010081
\ts_or_b32 exec_lo, exec_lo, s4                              // 000000000010: 887E047E
\tv_wmma_f32_16x16x16_fp8_fp8 v[0:7], v[8:9], v[10:11], 0    // 000000000014: CC464000 1A021508
\ts_endpgm                                                   // 00000000001C: BFB00000
"""
        listing = gates.disasm_to_listing(disasm)
        self.assertIn("fn_text: ; @fn_text", listing)
        self.assertIn("s_cbranch_execz .LBB_0_10", listing)
        self.assertIn(".LBB_0_10:", listing)
        self.assertIn("\tv_dual_mov_b32 v1, 0", listing)
        self.assertIn("\tv_dual_mov_b32 v2, 1", listing)
        res = gates.scan_listing_text(listing)
        self.assertTrue(res["passed"])
        self.assertEqual(res["masked_wmma"], 0)

        # Synthetic NRPAL002 header + 4-byte s_endpgm payload
        code = struct.pack("<I", 0xBFB00000)
        hdr = bytearray(96)
        hdr[0:8] = b"NRPAL002"
        struct.pack_into("<I", hdr, 36, len(code))
        struct.pack_into("<III", hdr, 68, 0, len(code), 0x4E)
        elf = gates.parse_aco_record_elf(bytes(hdr) + code)
        self.assertTrue(elf.startswith(b"\x7fELF\x02\x01\x01\x40"))
        self.assertIn(code, elf)

        with tempfile.TemporaryDirectory() as td:
            sfile = Path(td) / "clean.s"
            sfile.write_text(listing, encoding="utf-8")
            self.assertEqual(gates.main([str(sfile)]), 0)


if __name__ == "__main__":
    unittest.main()
