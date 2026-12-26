// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Helpers for converting between individual flag fields and the packed SR/CCR format.
    /// SR is reconstructed on demand only — individual flag fields are authoritative.
    ///
    /// SR layout:
    ///   15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
    ///  +---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
    ///  | T1| T0|  S|  M| 0 | I2| I1| I0| 0 | 0 | 0 |  X|  N|  Z|  V|  C|
    ///  +---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
    ///
    /// T0 and M bits are 68020+ only.
    /// </summary>
    public static class SRHelpers
    {
        // SR bit positions
        private const int BitC = 0;
        private const int BitV = 1;
        private const int BitZ = 2;
        private const int BitN = 3;
        private const int BitX = 4;
        private const int BitI0 = 8;
        private const int BitS = 13;
        private const int BitM = 12;
        private const int BitT0 = 14;
        private const int BitT1 = 15;

        // SR masks for validation by CPU type
        /// <summary>
        /// Mask of valid Status Register bits on the 68000: T1, S, I2-I0, X, N, Z, V, C.
        /// </summary>
        public const ushort SRMask68000 = 0xA71F; // T1, S, I2-I0, X, N, Z, V, C

        /// <summary>
        /// Mask of valid Status Register bits on the 68010 (same as the 68000).
        /// </summary>
        public const ushort SRMask68010 = 0xA71F; // Same as 68000

        /// <summary>
        /// Mask of valid Status Register bits on the 68020 and later, which add the T0 trace bit and the M master-stack bit.
        /// </summary>
        public const ushort SRMask68020 = 0xF71F; // Adds T0 and M

        // Reserved bits mask: bits 5-7, 11 — not used by CPU but stored in the SR register.
        // Real 68000 silicon preserves these bits on write and returns them on read.
        private const int ReservedBitsMask = 0x08E0;

        /// <summary>
        /// Reconstruct the full 16-bit SR from individual flag fields.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort GetSR(ref CpuState cpu)
        {
            int sr = 0;

            // CCR portion
            if ((cpu.CFlag & 0x100) != 0) sr |= (1 << BitC);
            if ((cpu.VFlag & 0x80) != 0) sr |= (1 << BitV);
            if (cpu.NotZFlag == 0) sr |= (1 << BitZ);
            if ((cpu.NFlag & 0x80) != 0) sr |= (1 << BitN);
            if ((cpu.XFlag & 0x100) != 0) sr |= (1 << BitX);

            // System portion
            sr |= (cpu.InterruptMask & 7) << BitI0;
            if (cpu.MasterFlag != 0) sr |= (1 << BitM);
            if (cpu.SupervisorFlag != 0) sr |= (1 << BitS);
            if (cpu.TraceFlagT0 != 0) sr |= (1 << BitT0);
            if (cpu.TraceFlag != 0) sr |= (1 << BitT1);

            // Include reserved bits (5-7, 11) — preserved by real silicon
            sr |= cpu.ReservedSRBits;

            return (ushort)sr;
        }

        /// <summary>
        /// Decompose a 16-bit SR value into individual flag fields.
        /// Handles supervisor mode switching (USP/SSP/MSP).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetSR(ref CpuState cpu, ushort sr)
        {
            // Save current state for stack pointer switching
            int wasSupervisor = cpu.SupervisorFlag;
            int wasMaster = cpu.MasterFlag;

            // Store reserved bits (5-7, 11) — real silicon preserves them
            cpu.ReservedSRBits = sr & ReservedBitsMask;

            // CCR portion
            cpu.CFlag = ((sr >> BitC) & 1) != 0 ? 0x100 : 0;
            cpu.VFlag = ((sr >> BitV) & 1) != 0 ? 0x80 : 0;
            cpu.NotZFlag = ((sr >> BitZ) & 1) != 0 ? 0 : 1;  // Inverted: Z=1 means NotZFlag=0
            cpu.NFlag = ((sr >> BitN) & 1) != 0 ? 0x80 : 0;
            cpu.XFlag = ((sr >> BitX) & 1) != 0 ? 0x100 : 0;

            // System portion
            cpu.InterruptMask = (sr >> BitI0) & 7;
            int newMaster = ((sr >> BitM) & 1) != 0 ? 1 : 0;
            cpu.SupervisorFlag = ((sr >> BitS) & 1) != 0 ? 1 : 0;
            cpu.TraceFlagT0 = ((sr >> BitT0) & 1) != 0 ? 1 : 0;
            cpu.TraceFlag = ((sr >> BitT1) & 1) != 0 ? 1 : 0;

            // Handle supervisor mode transition — swap A7 ↔ USP/SSP/MSP
            if (wasSupervisor != 0 && cpu.SupervisorFlag == 0)
            {
                // Leaving supervisor mode: save current SP, load USP
                if (cpu.Is020Plus != 0 && wasMaster != 0)
                    cpu.MSP = RegisterAccess.GetA7(ref cpu, isSupervisor: true);
                else
                    cpu.SSP = RegisterAccess.GetA7(ref cpu, isSupervisor: true);
                // Now in user mode — USP becomes active
            }
            else if (wasSupervisor == 0 && cpu.SupervisorFlag != 0)
            {
                // Entering supervisor mode: save USP, load SSP/MSP
                cpu.USP = RegisterAccess.GetA7(ref cpu, isSupervisor: false);
                // Now in supervisor mode — SSP or MSP becomes active based on new M flag
            }
            else if (wasSupervisor != 0 && cpu.SupervisorFlag != 0 && cpu.Is020Plus != 0)
            {
                // Staying in supervisor mode: handle M-bit transition (MSP ↔ ISP)
                if (wasMaster != 0 && newMaster == 0)
                {
                    // M 1→0: save MSP, load ISP (SSP)
                    cpu.MSP = RegisterAccess.GetA7(ref cpu, isSupervisor: true);
                    // ISP (SSP) will become active after MasterFlag is set below
                }
                else if (wasMaster == 0 && newMaster != 0)
                {
                    // M 0→1: save ISP (SSP), load MSP
                    cpu.SSP = RegisterAccess.GetA7(ref cpu, isSupervisor: true);
                    // MSP will become active after MasterFlag is set below
                }
            }

            // Set M flag after SP switching so GetA7 reads the old state correctly
            cpu.MasterFlag = newMaster;
        }

        /// <summary>
        /// Get just the CCR (lower 5 bits of SR).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte GetCCR(ref CpuState cpu)
        {
            return (byte)(GetSR(ref cpu) & 0x1F);
        }

        /// <summary>
        /// Set just the CCR (lower 5 bits). System byte is unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetCCR(ref CpuState cpu, byte ccr)
        {
            cpu.CFlag = (ccr & (1 << BitC)) != 0 ? 0x100 : 0;
            cpu.VFlag = (ccr & (1 << BitV)) != 0 ? 0x80 : 0;
            cpu.NotZFlag = (ccr & (1 << BitZ)) != 0 ? 0 : 1;
            cpu.NFlag = (ccr & (1 << BitN)) != 0 ? 0x80 : 0;
            cpu.XFlag = (ccr & (1 << BitX)) != 0 ? 0x100 : 0;
        }

        /// <summary>
        /// Get the appropriate SR mask for the given CPU level.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort GetSRMask(CpuLevel level)
        {
            if (level >= CpuLevel.M68020)
                return SRMask68020;
            return SRMask68000;
        }
    }
}
