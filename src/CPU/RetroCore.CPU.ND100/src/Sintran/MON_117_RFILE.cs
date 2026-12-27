//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100.Sintran
{
    public partial class SintranLayer
    {
        /// <summary>Decode of the most recent MON 117B RFILE, captured for the MONALL trail.
        /// Set by <see cref="MON_117_RFILE_TRACE"/>.</summary>
        internal string LastRfileDecode = "";

        /// <summary>
        /// MON 117B RFILE trace decoder (CONVERT-DOM NO SUCH PAGE debug, 2026-09-10).
        ///
        /// RFILE reads a random record from a file. Its call format (ND-100 Reference Manual /
        /// FORTRAN library, ND-06.014 / ND-210523):
        ///     RFILE(&lt;file no&gt;, &lt;return flag&gt;, &lt;core address&gt;, &lt;block no&gt;, &lt;no. of words&gt;)
        /// The 5 arguments are a parameter list pointed to by the A register. The two we want are
        /// the BLOCK NUMBER (arg 4) and the WORD COUNT (arg 5): comparing block+count to the source
        /// segment file's real page count is what tells whether CONVERT-DOM over-reads by one
        /// page/chunk on a complete file. We dump the first 6 words of the list so the exact field
        /// alignment (a 1- vs 2-word core address) can be read off directly rather than assumed.
        ///
        /// The param list can sit under either page table (a process on the ALTERNATIVE table threw
        /// a CPUException on the standard read), so read through whichever resolves - same fix as
        /// the ABSTR tracer.
        /// </summary>
        internal bool MON_117_RFILE_TRACE()
        {
            uint p = _regs.generalRegisters[_regs.PIL].A; // address of the RFILE parameter list

            uint RE(uint a)
            {
                try { return (uint)_ndcpu.ReadVirtualMemory(a, CpuND100.PageTable.StandardPageTable); }
                catch { return (uint)_ndcpu.ReadVirtualMemory(a, CpuND100.PageTable.AlternativePageTable); }
            }

            // ND-100 RFILE passes its 5 args BY REFERENCE: the param list at A holds 5 POINTERS,
            // each pointing at the actual arg value. So deref once to get the value. Dump both the
            // pointer and the dereferenced value for each of the 5 args.
            var sb = new System.Text.StringBuilder(128);
            sb.Append($"RFILE paramList@0x{p:X4}:");
            string[] argName = { "file#", "retflag", "coreAddr", "block#", "nwords" };
            uint[] val = new uint[5];
            for (uint i = 0; i < 5; i++)
            {
                try
                {
                    uint ptr = RE(p + i);
                    uint v = RE(ptr);
                    val[i] = v;
                    sb.Append($" {argName[i]}=[0x{ptr:X4}]={v}(0x{v:X4})");
                }
                catch (Exception ex) { sb.Append($" [{argName[i]} deref threw: {ex.Message}]"); }
            }
            // block# and nwords are the over-read tell. A 1024-byte block, 2-bytes/word: the read
            // spans file bytes [block*1024 .. block*1024 + nwords*2). Compare its last page to the
            // source file's real pages (PSEG 2, DSEG/LINK 3).
            uint startByte = val[3] * 1024;
            uint endByte = startByte + val[4] * 2;
            sb.Append($"  | reads bytes [{startByte}..{endByte}) => pages [{startByte / 2048}..{(endByte + 2047) / 2048})");

            LastRfileDecode = sb.ToString();
            return true;
        }
    }
}
