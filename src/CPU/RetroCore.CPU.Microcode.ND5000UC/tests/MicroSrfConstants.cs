//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Reproduces the SRF constant table that the real B30 cold-boot microcode loads at
    /// <c>INIT_REG</c> (control-store octal 014621), for use by the bare oracle/sweep harnesses that
    /// start a fresh CPU at NoopEntry and therefore never run the reset path.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists.</b></para>
    /// The scratch file (SRF) is RAM, so the float/compare microcode relies on a handful of constant
    /// cells that reset loads ONCE via INIT_REG (@014621..014634): SRF0..SRF7. Chiefly SRF4 = the
    /// float magnitude mask 0x7FC00000, which the single/double float TEST and COMP words AND against
    /// the operand to detect a float zero:
    /// <code>003001 TESTF+1: ALU,AND A,SRF4 B,SC1 ... [ADDR=TESTFD]</code>
    /// A bare harness leaves SRF4 = 0, so <c>AND</c> yields 0 for EVERY float and the zero-detect
    /// wrongly fires (nonzero floats reported Z=1). Seeding the real INIT_REG table fixes the whole
    /// float-TEST/COMP flag cluster. The functional CpuND500 (the golden) needs no SRF at all - it
    /// computes float flags directly - so the golden is correct and only the microword needs the table.
    /// <para>The table is captured by RUNNING the real INIT_REG microcode (not hardcoded) so it stays
    /// authoritative if the control store changes. Captured once (deterministic) and cached.</para>
    /// </remarks>
    internal static class MicroSrfConstants
    {
        // INIT_REG loads SRF cells 0..7, then MATH_CONST (@014635) walks the *_CONST tables
        // (SIND_CONST @020074, TAND_CONST @020027, EXPD_CONST @020244, ...) depositing the
        // transcendental double constants into the high SRF cells (e.g. SIND's table walks DOWN
        // from Srf[0x868], first cell 0x3FD17CC1) via the A,SARG->D,RFA1 / A,LARG->D,RF1D
        // constant-word pattern, before falling into EXECUTE (@014636). The capture used to stop
        // at SRF0..7 - which left the D-lane transcendental XREDU_D range check (@026152/026153,
        // a 64-bit A,RF1D compare against the SRF limit constant) comparing against ZEROS, so
        // EVERY double sin/cos/exp/atan/... argument classified as BIGARG -> IVOZRO and the
        // instruction returned its input. Capture now runs INIT_REG through MATH_CONST until the
        // EXECUTE entry and snapshots the WHOLE scratch file. [D-lane transcendentals 2026-08-08]
        private const int ConstantCellCount = Registers.SrfCount;
        private static readonly ushort InitRegEntry = Convert.ToUInt16("14621", 8);
        private static readonly ushort ExecuteEntry = Convert.ToUInt16("14636", 8);

        private static uint[]? _table;
        private static readonly object Gate = new object();

        /// <summary>
        /// The SRF0..SRF7 constant values, captured once by running INIT_REG over the supplied
        /// (already-loaded) control store.
        /// </summary>
        public static uint[] Table(ControlStore cs, MicrowordCache cache)
        {
            if (_table != null)
            {
                return _table;
            }
            lock (Gate)
            {
                if (_table != null)
                {
                    return _table;
                }

                CpuND5000UC cpu = new CpuND5000UC(cs, cache);
                cpu.Memory = new ArrayMicroMemory(64 * 1024);
                cpu.State.Mpc = InitRegEntry;

                // 014621..014634 write SRF0..7, then MATH_CONST (@014635) walks every *_CONST
                // table. STOP at the EXECUTE entry (@014636): past it the reset tail writes boot
                // context (mailbox cells etc) that must NOT leak into per-vector seeding. A throw
                // also stops the capture (whatever was deposited so far is kept); the cap is a
                // generous bound for the full constant walk.
                for (int t = 0; t < 20000; t++)
                {
                    if (cpu.State.Mpc == ExecuteEntry)
                    {
                        break;
                    }
                    try
                    {
                        cpu.Tick();
                    }
                    catch
                    {
                        break;
                    }
                }

                uint[] table = new uint[ConstantCellCount];
                for (int i = 0; i < ConstantCellCount; i++)
                {
                    table[i] = cpu.Regs.Srf[i];
                }
                _table = table;
                return _table;
            }
        }

        /// <summary>
        /// Seeds the INIT_REG SRF constant cells (0..7) into a fresh per-vector CPU. Leaves every
        /// other register untouched, so it composes with the harness's architectural-state seeding.
        /// </summary>
        public static void Seed(CpuND5000UC cpu, ControlStore cs, MicrowordCache cache)
        {
            uint[] table = Table(cs, cache);
            for (int i = 0; i < ConstantCellCount; i++)
            {
                cpu.Regs.Srf[i] = table[i];
            }
        }

        /// <summary>
        /// Seeds the INIT_REG SRF constant cells into <paramref name="cpu"/> using its own loaded
        /// control store and cache (for harnesses that build a standalone CpuND5000UC).
        /// </summary>
        public static void Seed(CpuND5000UC cpu)
        {
            Seed(cpu, cpu.Cs, cpu.Cache);
        }
    }
}
