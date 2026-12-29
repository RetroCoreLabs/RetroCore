//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // Reports about the swapper's tables and cells, for finding faults.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>Non-faulting virtual read for diagnostics; false when nothing is mapped there.</summary>
        /// <summary>
        /// Snapshot the capability tables AT a page fault, exactly once per run.
        /// </summary>
        /// <remarks>
        /// Deliberately taken here and not at a stage boundary: a dump run after the
        /// program stops describes whatever domain is current THEN, which measured
        /// 2026-08-25 as a different capability for the same segment than the fault saw.
        /// </remarks>
        private string DumpCapsOnce(CpuND500 c)
        {
            _capsDumpedAtFirstFault = true;
            try
            {
                // Uses the (char)10 overload on purpose: the dump separates lines with a
                // bare LF, and spelling that as a two-character escape in this file has
                // already been mangled into a real line break twice.
                return " | CAPS-AT-FAULT: " + c.DumpCapabilityTables().Replace((char)10, ' ');
            }
            catch (System.Exception ex)
            {
                // A diagnostic must never turn a measurable failure into a crash.
                return " | CAPS-AT-FAULT: unavailable (" + ex.GetType().Name + ")";
            }
        }

        /// <summary>The twelve words B+0x00..B+0x2C as " | LOCALS@B: +00=... +04=...". See the call site.</summary>
        private string LocalsAtB(uint b)
        {
            // B=0 before the program has set up its frame (a fault at the entry point): nothing to
            // show, and reading address 0 is the Address Zero condition.
            if (b == 0) return " | LOCALS@B: (B=0)";
            var sb = new System.Text.StringBuilder(" | LOCALS@B:", 200);
            for (uint off = 0; off <= 0x2C; off += 4)
            {
                sb.Append(" +").Append(off.ToString("X2")).Append('=');
                if (TryReadInspect(b + off, out uint v)) sb.Append(v.ToString("X8"));
                else sb.Append('?');
            }
            return sb.ToString();
        }

        private bool TryReadInspect(uint virtualAddress, out uint value)
        {
            value = 0;
            try
            {
                if (!cpu.TryTranslateDataForInspection(virtualAddress, out uint physical)) return false;
                value = cpu.ReadPhysicalWord32ForInspection(physical);
                return true;
            }
            catch { return false; }
        }

        private void AppendSwapperFnCells(System.Text.StringBuilder sb, uint msgByteAddress)
        {
            if (msgByteAddress != 0)
                sb.Append(" | X5CPU=").Append(servicer.Messages.ReadMessageX5Cpu(msgByteAddress));
            else
                sb.Append(" | X5CPU=?");
            AppendOneCell(sb, " FN@0x240B0=", SwapperFnCellVirtual);
            AppendOneCell(sb, " DISP@0x240B8=", SwapperDispatchCellVirtual);
            // idx-24 (create/define segment descriptor) SWMSG params, valid ONLY when FN/DISP = 0x18
            // [Ronny 2026-09-12: is a psn14 descriptor reset delivered at connect?]. The relayed param
            // block is at 0x080240BC; the installer (1000006134) reads PSN = halfword @ +0o20 (0x240CC),
            // word0/size = word @ +0o22 (0x240CE), STATE = halfword @ +0o36 (0x240DA). PSN/STATE are the
            // HIGH halfword of their 32-bit read (big-endian). So on a FN=0x18 restart these say WHICH
            // PSN the create is for and the size it would install (word0=0 = growable reset for a 0-page
            // output; 0x80 = still stale). Noise on non-24 restarts - filter to FN@0x240B0=0x18 lines.
            // DECODED via the canonical SintranSwmsgDecode (2026-09-14): PSN and STATE are the
            // BIG-ENDIAN halfword = HIGH 16 bits of the 32-bit read. The old code printed the whole
            // 32-bit word and flagged it (!OUT-OF-RANGE) - that mislabelled garbage read as "STATE is
            // unreadable" for a week. Trust these ONLY on FN@0x240B0=0x18 lines (the record holds the
            // relayed idx-24 install params only then; other restarts show stale bytes). Decode-only.
            AppendDecodedPsnCell(sb, " idx24.PSN@0x240CC=", 0x080240CCu);
            AppendOneCell(sb, " idx24.word0@0x240CE=", 0x080240CEu);
            AppendDecodedStateCell(sb, " idx24.STATE@0x240DA=", 0x080240DAu);
            AppendSegmentDescriptor(sb);
        }

        // ND500_SEGDESC_PSN=<decimal psn>: parsed once; -1 = off.
        private static readonly int SegDescPsn = ParseSegDescPsn();

        private static int ParseSegDescPsn()
        {
            string e = Environment.GetEnvironmentVariable("ND500_SEGDESC_PSN");
            return int.TryParse(e, out int p) && p >= 0 && p < 4096 ? p : -1;
        }

        /// <summary>
        /// Opt-in (ND500_SEGDESC_PSN): append the swapper's 100-byte descriptor for one physical
        /// segment - 25 words at 0x08038000 + psn*100 (swapper `by3 laddr $1000700000+` with
        /// index psn*0o144, 1000042205-1000042214).
        /// </summary>
        /// <remarks>
        /// Added 2026-09-19 for LINKER-B01 (T1.8). LINKER's segment 1 is its output file A:DOM
        /// (SINTRAN: "Original read write data expandable", 0 pages). Its heap-grow loop reads a
        /// never-written page, and the swapper answers 22B. The fork that decides it is in this
        /// descriptor: STATE = getbf r.4 bits (1000042437), byte 5 flags (1000043114), and byte 24B
        /// bit 1 at 1000021533 - clear sends a read to the file-index lookup (a hole -> 22B), set
        /// takes the per-page bitmap path that looks like allocate-on-touch. Printed on every swapper
        /// restart so the value can be followed from the define-segment message onward. Only
        /// meaningful while the swapper is the mapped process (it is, on a RESTART line).
        /// </remarks>
        // ND500_SWAPDUMP=<hex va>:<hex bytes> and ND500_PHYSDUMP=<hex pa>:<hex bytes>: one region each,
        // parsed once; length 0 = off.
        private static readonly (uint Addr, uint Len) SwapDump = ParseDumpSpec("ND500_SWAPDUMP");
        private static readonly (uint Addr, uint Len) PhysDump = ParseDumpSpec("ND500_PHYSDUMP");

        private static (uint, uint) ParseDumpSpec(string name)
        {
            string e = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(e)) return (0, 0);
            int colon = e.IndexOf(':');
            if (colon <= 0) return (0, 0);
            var hex = System.Globalization.NumberStyles.HexNumber;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!uint.TryParse(e.Substring(0, colon).Trim().Replace("0x", "").Replace("0X", ""), hex, inv, out uint a)) return (0, 0);
            if (!uint.TryParse(e.Substring(colon + 1).Trim().Replace("0x", "").Replace("0X", ""), hex, inv, out uint n)) return (0, 0);
            return (a, n > 0x400 ? 0x400u : n);
        }

        /// <summary>
        /// Opt-in region dumps on the swapper RESTART line: ND500_SWAPDUMP (swapper-virtual, read
        /// through the inspection translation) and ND500_PHYSDUMP (ND-500 physical).
        /// </summary>
        /// <remarks>
        /// Added 2026-09-19 for LINKER-B01 (T1.8). For page 5 of LINKER's output file the swapper
        /// holds two records that disagree: its cached file-index block (0x080137A8, read at
        /// 1000014131) says 0 = hole, while the table 1000020324 reads by DMOF (frame 0xF64) says
        /// 0x0CC5. Dumping both at the fault shows whether the cached block is stale after the
        /// LALLOPAGE for page 4.
        /// </remarks>
        private void AppendRegionDumps(System.Text.StringBuilder sb)
        {
            if (SwapDump.Len > 0)
            {
                sb.Append($" | SWAPDUMP @0x{SwapDump.Addr:X8}:");
                for (uint off = 0; off < SwapDump.Len; off += 4)
                {
                    sb.Append(' ');
                    if (TryReadInspect(SwapDump.Addr + off, out uint v)) sb.Append(v.ToString("X8"));
                    else sb.Append('?');
                }
            }
            if (PhysDump.Len > 0)
            {
                sb.Append($" | PHYSDUMP @0x{PhysDump.Addr:X8}:");
                for (uint off = 0; off < PhysDump.Len; off += 4)
                {
                    sb.Append(' ');
                    try { sb.Append(cpu.ReadPhysicalWord32ForInspection(PhysDump.Addr + off).ToString("X8")); }
                    catch { sb.Append('?'); }
                }
            }
        }

        private void AppendSegmentDescriptor(System.Text.StringBuilder sb)
        {
            AppendRegionDumps(sb);
            if (SegDescPsn < 0) return;
            uint baseVa = 0x08038000u + (uint)SegDescPsn * 100u;
            sb.Append($" | SEGDESC psn={SegDescPsn} @0x{baseVa:X8}:");
            for (uint off = 0; off < 100; off += 4)
            {
                sb.Append(' ');
                if (TryReadInspect(baseVa + off, out uint v)) sb.Append(v.ToString("X8"));
                else sb.Append('?');
            }
        }

        // Read the big-endian PSN halfword (HIGH 16 bits of the 32-bit read) and print it as a PSN.
        // Decode-only; see Sintran/SintranSwmsgDecode.cs.
        private void AppendDecodedPsnCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                ushort psn = (ushort)((cpu.ReadPhysicalWord32ForInspection(physical) >> 16) & 0xFFFF);
                sb.Append($"0x{psn:X4}(PSN={psn})");
            }
            else
            {
                sb.Append("unmapped");
            }
        }

        // Read the big-endian STATE halfword and decode the 4-bit STATE nibble + grow-set membership
        // via the canonical SintranSwmsgDecode, so the harness prints the correctly-located, DECODED
        // STATE instead of a mislabelled 32-bit word. STATE=(word>>10)&0xF; the grow set is {8,9,10}
        // (post-indexed bi, counted from the left). Decode-only, no behaviour change.
        private void AppendDecodedStateCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                ushort stateWord = (ushort)((cpu.ReadPhysicalWord32ForInspection(physical) >> 16) & 0xFFFF);
                int state = RetroCore.CPU.ND500.Sintran.SintranSwmsgDecode.StateFromInstallWord(stateWord);
                bool grow = RetroCore.CPU.ND500.Sintran.SintranSwmsgDecode.IsGrowPermitted(state);
                sb.Append($"0x{stateWord:X4}(STATE={state} grow={grow})");
            }
            else
            {
                sb.Append("unmapped");
            }
        }

        private void AppendOneCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                uint v = cpu.ReadPhysicalWord32ForInspection(physical);
                sb.Append($"0x{v:X8}");
                // Flag out-of-range immediately: the whole point of this log is to separate
                // "a legal work order" from "an error code sitting in a function-code cell",
                // and 0..28 is the swapper's own bound (comp2 [0x240B8],$34 at 1000101303).
                if (v > 0x1C)
                    sb.Append("(!OUT-OF-RANGE)");
            }
            else
            {
                sb.Append("unmapped");
            }
        }

        /// <summary>
        /// MON call from the running process: read the parameter values from
        /// CPU virtual memory at the operand addresses (32-bit each, matching
        /// the MOCALL record's VALUES array) and write+answer the MOCALL stop
        /// record. True = the CPU-side hook parks the CPU awaiting restart.
        /// </summary>
        /// <summary>
        /// Read ND-500 DATA memory a byte at a time through the MMU - see
        /// <see cref="INd500ProcessHost.TryReadDataBytes"/> for why this exists.
        /// </summary>
        /// <remarks>
        /// Translated PER BYTE on purpose. A monitor call's text buffer is an arbitrary byte
        /// range that may straddle a page boundary, and this whole chain of defects started with
        /// a structure that straddled one (the ENTT trap frame at trapFrameBase+216). Translating
        /// once for the range would work until the first buffer that crosses a page and then fail
        /// in a way that looks like a formatting bug. The buffers are at most 4000B bytes and
        /// there are tens of calls per run, so the cost is irrelevant next to being right.
        ///
        /// TryTranslateDataForInspection never traps and never throws: an untranslatable byte
        /// makes this return false and the servicer then leaves the message's buffer untouched,
        /// which is the same as the behaviour before this existed.
        ///
        /// ND-500 is BIG ENDIAN, so byte 0 of a word is the most significant.
        /// </remarks>
        /// <summary>
        /// The BYTES AT THE TRAPPING PC, so a trap says what the CPU was actually looking at.
        /// </summary>
        /// <remarks>
        /// A trap number plus an address names a place, not a cause. "TRAP 43B pc=0x08009D2E"
        /// was true, agreed with the machine's own "program address 1 116456B", and still left
        /// the question open, because dozens of instruction handlers raise 43B and the program
        /// bytes were never shown. Eight bytes BEFORE the PC are included as well: an
        /// instruction-sequence rule is about the instruction BEFORE this one, so a dump that
        /// starts at the PC cannot show the thing the rule is complaining about.
        ///
        /// Uses the data-side inspection translate, which never traps and never throws. Code
        /// and data share a segment here, but instruction memory has its own MMU side, so a
        /// miss is expected sometimes and is reported as a miss rather than as zeroes - a
        /// hole that reads as 00 bytes is exactly how a damaged read passes for a real one.
        /// </remarks>
        private string DumpCodeAt(uint pc)
        {
            const int before = 8;
            const int total = 24;
            uint start = pc >= before ? pc - before : 0;

            // INSTRUCTION SIDE, NOT DATA SIDE. The first version of this used the data-side
            // inspection translate and printed "(untranslatable)" for every single trap - a
            // clean, honest, useless result. The ND-500 has separate I and D MMU sides, so a
            // code address translated as data misses by design. TryTranslateForInspection takes
            // isInstruction and never traps or throws either way.
            var sb = new System.Text.StringBuilder(128);
            sb.Append($"CODE@0x{start:X8}:");
            int got = 0;
            for (int k = 0; k < total; k++)
            {
                uint va = start + (uint)k;
                // Mark the trapping PC itself so the preceding bytes are unmistakably prior.
                sb.Append(va == pc ? " >" : " ");
                if (cpu.TryTranslateForInspection(va, true, out uint pa))
                {
                    sb.Append(cpu.ReadPhysical8ForInspection(pa).ToString("X2"));
                    got++;
                }
                else
                {
                    // A HOLE IS PRINTED AS A HOLE. Filling it with 00 is how an unreadable
                    // byte passes for a real zero byte and a decode built on it looks sound.
                    sb.Append("??");
                }
            }
            if (got == 0) sb.Append("  (nothing translatable - the page is not resident)");
            return sb.ToString();
        }
    }
}
