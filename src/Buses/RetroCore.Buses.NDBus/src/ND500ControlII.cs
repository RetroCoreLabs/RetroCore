//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND500ControlII.cs
// PURPOSE: PCB 5015 "CONTROL II" - the ND-500 side of the ND-100/ND-500 bus
//          interface (design doc section 2, Phase 3). Owns the 5015 registers
//          (DATA-IN-1/2, DATA-OUT, WA, BREAK, CSCNT, TAG-IN/TAG-OUT), the
//          writable control store (8K x 144-bit stored as 16K x 9 parts to
//          cover every observed WA), and the ND-500 CPU attach point.
//
// AUTHORITY: register semantics from the byte-verified carve
// (E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
// section 10.1 - the full 16-code TAG-IN table) and the live CS-load trace
// (2026-07-16). The ND500 microcode's own use of the card is disassembled
// in E:\Dev\Ronny\ND500UC\docs\MC\CONT-STORE-10611.md (TAG access library
// 007540-007613, UNLOCK at 007775/011404).
//
// DATA PATHS (TMP sections 3.12/3.13):
//   ND-100 -> 5015: value -> 3022 DATAX -> DBU pairs; a TAG-IN strobe tells
//     the 5015 which register clocks the DBU value in (DICLK1/2, WACLK,
//     BRKCLK, CNTCLK, TGCLK).
//   5015 -> ND-100: a source is enabled onto the internal CDB bus
//     (DIEN = DATA-IN, WAR = WA, BRKR = BREAK, CNTR = CSCNT), DUCLK clocks
//     CDB into DATA-OUT, DUEN/EOUTEN enable DATA-OUT onto the cable, and the
//     3022's CLKD5 strobe latches it into the 3022 DATA register (read in
//     test mode). A CSCNT read (bit 1) latches the addressed control-store
//     part directly into DATA-OUT (the trace-proven verify path).
//
// The STATUS command's third word is the WA register read back this way
// (WRTAG 12B WAR + DUCLK, masked 37777B - carve 2026-08-10, RSTAT).
// ============================================================================

using System;
using RetroCore.CPU.ND500;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// PCB 5015 CONTROL II - the ND-500 side interface card. Driven by TAG-IN
    /// strobes from the 3022 over the <see cref="ND500InterfaceLink"/>; the
    /// attached ND-500 CPU's TAG writes travel the other way (TAG-OUT).
    /// </summary>
    public sealed class ND500ControlII
    {
        /// <summary>
        /// TAG-IN strobe codes (carve 10.1, octal in comments). Bits 0-3 of
        /// the TAG-IN value; bit 5 (040) is the return-TAG flag handled on
        /// the 3022 before the strobe reaches the 5015.
        /// </summary>
        public enum TagInCode
        {
            None = 0,        // 0  - not used
            DICLK1 = 1,      // 1  - clock DATA-IN-1 register
            DICLK2 = 2,      // 2  - clock DATA-IN-2 register
            DUCLK = 3,       // 3  - clock DATA-OUT register (from CDB)
            WACLK = 4,       // 4  - clock control-store write-address (WA)
            BRKCLK = 5,      // 5  - clock BREAK register
            TGCLK = 6,       // 6  - clock TAG-OUT register
            CNTCLK = 7,      // 7  - clock CSCNT register (load/read side effects)
            DIEN = 8,        // 10 - enable DATA-IN register to CDB bus
            DUEN = 9,        // 11 - enable DATA-OUT register (least significant)
            WAR = 10,        // 12 - read WA register (enable onto CDB)
            BRKR = 11,       // 13 - read BREAK register (enable onto CDB)
            CNTR = 12,       // 14 - read CSCNT register (enable onto CDB)
            RESBRK = 13,     // 15 - reset break
            DUNL = 14,       // 16 - unlock (5015-side; NOT the 3022 lock)
            EOUTEN = 15      // 17 - enable data line driver
        }

        // ── Control store ──
        // 144-bit micro words as 9 x 16-bit parts CS8..CS0 (part index 0 = CS8,
        // 8 = CS0). Sized 16K words to cover every WA observed in live traces
        // (up to $38E3) even though the ND500 store is 8K.
        public const int CS_WORDS = 16384;
        public const int CS_PARTS_PER_WORD = 9;
        private readonly ushort[] csStore = new ushort[CS_WORDS * CS_PARTS_PER_WORD];

        // ── 5015 registers ──
        private ushort dataIn1;          // DATA-IN-1 (clocked from DBU by DICLK1)
        private ushort dataIn2;          // DATA-IN-2 (clocked from DBU by DICLK2)
        private ushort dataOut;          // DATA-OUT (LS half; CDB via DUCLK, or a CS part via CSCNT read)
        private ushort waRegister;       // control-store write address
        private ushort breakRegister;    // BREAK (CS data staging)
        private ushort cscntRegister;    // CSCNT (bit0 load, bit1 read, bits 2-5 part select)
        private ushort tagOutRegister;   // TAG-OUT (clockable from the ND-100 side via TGCLK, test use)
        private ushort cdb;              // internal CDB bus (source enabled by DIEN/WAR/BRKR/CNTR)
        private bool dataOutEnabled;     // DUEN/EOUTEN seen since the last 3022 CLKD5

        /// <summary>The cable this card is plugged into (TAG-OUT travels through it).</summary>
        public ND500InterfaceLink? Link;

        // ── CPU attach ──
        private IND500Cpu? nd500Cpu;

        /// <summary>The attached ND-500 CPU (real CpuND500 or SimulatedND500), if any.</summary>
        public IND500Cpu? AttachedCpu => nd500Cpu;

        /// <summary>
        /// Attach the ND-500 CPU to this card (design Phase 3: the CPU hangs
        /// off the 5015, not the 3022). Subscribes to the CPU's TAG writes and
        /// forwards them over the link as TAG-OUT (carve 10.2).
        /// </summary>
        public void AttachCpu(IND500Cpu? cpu)
        {
            if (nd500Cpu != null)
            {
                nd500Cpu.TagWritten -= OnCpuWritesTag;
            }

            nd500Cpu = cpu;

            if (nd500Cpu != null)
            {
                nd500Cpu.TagWritten += OnCpuWritesTag;
            }
        }

        void OnCpuWritesTag(ushort tagValue)
        {
            tagOutRegister = tagValue;
            Link?.TagOut(tagValue);
        }

        /// <summary>
        /// MSTR.CLR discrete from the cable. On the real machine this restarts
        /// the microprogram at control store address 0; the register file and
        /// control store are untouched.
        /// </summary>
        public void OnMasterClear()
        {
            // The 5015 registers themselves are not specified to clear on
            // MCLR (the CS-load protocol relies on WA surviving strobes);
            // only the data-out enable is dropped so a stale verify latch
            // cannot leak into a post-clear DATA read.
            dataOutEnabled = false;
        }

        /// <summary>
        /// A TAG-IN strobe from the 3022 (carve 10.1). <paramref name="dbuValue"/>
        /// is the 3022's DATAX register carried on the DBU pairs - the value a
        /// clock strobe loads.
        /// </summary>
        public void OnTagIn(int code, ushort dbuValue)
        {
            switch ((TagInCode)(code & 0x0F))
            {
                case TagInCode.DICLK1:
                    dataIn1 = dbuValue;
                    break;

                case TagInCode.DICLK2:
                    dataIn2 = dbuValue;
                    break;

                case TagInCode.DUCLK:
                    // Clock the CDB bus into DATA-OUT (the WA/BREAK/CSCNT
                    // read-back path: WAR/BRKR/CNTR first, then DUCLK)
                    dataOut = cdb;
                    break;

                case TagInCode.WACLK:
                    waRegister = dbuValue;
                    break;

                case TagInCode.BRKCLK:
                    breakRegister = dbuValue;
                    break;

                case TagInCode.TGCLK:
                    tagOutRegister = dbuValue;
                    break;

                case TagInCode.CNTCLK:
                {
                    // CSCNT bit0 = LOAD (store BREAK at [WA, part]), bit1 =
                    // READ (latch [WA, part] into DATA-OUT), bits 2-5 = part
                    // select (0-8 = CS8..CS0). Trace-proven 2026-07-16.
                    ushort cnt = dbuValue;
                    cscntRegister = cnt;
                    int part = (cnt >> 2) & 0x0F;
                    if (part < CS_PARTS_PER_WORD && waRegister < CS_WORDS)
                    {
                        int index = waRegister * CS_PARTS_PER_WORD + part;
                        if ((cnt & 0x0001) != 0)
                        {
                            csStore[index] = breakRegister;     // LOAD
                            // Count every LOAD strobe and track the highest WA
                            // written, so the 3022 side can tell "SINTRAN has
                            // (re)loaded the store since the last micro-start"
                            // and sync an attached microword engine (milestone
                            // 16 gate 1 - SINTRAN's own CS load must reach the
                            // engine, ND500-5015-MICROCODE-INTEGRATION.md §5).
                            ControlStoreLoadCount++;
                            if (waRegister > ControlStoreMaxLoadedWa)
                                ControlStoreMaxLoadedWa = waRegister;
                        }
                        if ((cnt & 0x0002) != 0)
                            dataOut = csStore[index];           // READ -> DATA-OUT
                    }
                    break;
                }

                case TagInCode.DIEN:
                    cdb = dataIn1;               // DATA-IN onto the CDB bus
                    break;

                case TagInCode.DUEN:
                    dataOutEnabled = true;       // DATA-OUT (LS) onto the cable
                    break;

                case TagInCode.WAR:
                    cdb = waRegister;            // WA onto CDB (RSTAT third word: WAR + DUCLK)
                    break;

                case TagInCode.BRKR:
                    cdb = breakRegister;         // BREAK onto CDB
                    break;

                case TagInCode.CNTR:
                    cdb = cscntRegister;         // CSCNT onto CDB
                    break;

                case TagInCode.RESBRK:
                    breakRegister = 0;
                    break;

                case TagInCode.DUNL:
                    // 5015-side unlock discrete. A previous 3022-inline version
                    // wrongly cleared the 3022 interface lock here (carve 10.3
                    // cleanup) - the 3022 lock is only released by UNLC5 /
                    // TAG-OUT 5 reset-activate. Latch-only.
                    break;

                case TagInCode.EOUTEN:
                    dataOutEnabled = true;       // enable the data line driver
                    break;
            }
        }

        /// <summary>
        /// The 3022's CLKD5 strobe: latch the enabled DATA-OUT off the cable.
        /// Returns true and the value when DATA-OUT was enabled (DUEN/EOUTEN)
        /// since the last clock; the enable is consumed.
        /// </summary>
        public bool TryClockDataOut(out ushort value)
        {
            if (dataOutEnabled)
            {
                value = dataOut;
                dataOutEnabled = false;
                return true;
            }
            value = 0;
            return false;
        }

        /// <summary>Read one raw control-store part (part 0 = CS8 ... 8 = CS0).</summary>
        public ushort ReadControlStorePart(int word, int part)
        {
            if (word < 0 || word >= CS_WORDS) throw new ArgumentOutOfRangeException(nameof(word));
            if (part < 0 || part >= CS_PARTS_PER_WORD) throw new ArgumentOutOfRangeException(nameof(part));
            return csStore[word * CS_PARTS_PER_WORD + part];
        }

        /// <summary>
        /// Total CNTCLK LOAD strobes since power-on. A change since the last
        /// micro-start means SINTRAN has written new control-store content
        /// that a micro-start must make live (the 3022 syncs an attached
        /// microword engine off this counter).
        /// </summary>
        public long ControlStoreLoadCount { get; private set; }

        /// <summary>Highest WA a LOAD strobe has written (diagnostic - live traces
        /// show WAs up to $38E3, beyond the ND500 8K store).</summary>
        public ushort ControlStoreMaxLoadedWa { get; private set; }

        /// <summary>The WA register (exposed for STATUS/RSTAT plumbing and tests).</summary>
        public ushort WaRegister => waRegister;

        /// <summary>The BREAK register (exposed for tests).</summary>
        public ushort BreakRegister => breakRegister;

        /// <summary>The CSCNT register (exposed for tests).</summary>
        public ushort CscntRegister => cscntRegister;

        /// <summary>The TAG-OUT register as last written (CPU or TGCLK).</summary>
        public ushort TagOutRegister => tagOutRegister;
    }
}
