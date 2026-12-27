//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using Nd500Reg = RetroCore.CPU.ND500.IND500Cpu.ND500Register;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The FUNCTIONAL-CPU half of the macro-instruction oracle (axis B). Snapshots the same
    /// canonical <see cref="MacroOracleState"/> OUT of / seeds it INTO the functional ND-500
    /// interpreter (<see cref="CpuND500"/>, via its <see cref="IND500Cpu"/> contract), so the
    /// exact register+flag set the microword <see cref="CpuND5000UC"/> is compared against can
    /// be read from - and forced onto - the "answer key" CPU with no guessing.
    ///
    /// This is deliberately a SEPARATE file from <see cref="MacroOracleState"/>: that type stays
    /// engine-neutral (it depends only on the microword CPU); the Emulated.HW / CpuND500
    /// coupling lives here alone. The two CPUs map cleanly (no invented fields):
    ///
    ///   MacroOracleState   CpuND500 (ND500Register)   note
    ///   ----------------   ------------------------   -----------------------------------------
    ///   P                  P (== PC)                  program counter
    ///   L                  L                          link register
    ///   X1..X4             I1..I4                     ND-500 names the index/integer regs "I"
    ///   A1..A4             A1..A4                     float accumulators
    ///   E1..E4             E1..E4                     float extensions
    ///   Zro/Sgn/Cry/Ovfl   ST1 bits 5/6/7/9           SAME layout both CPUs - see below
    ///
    /// FLAG PARITY [V, confirmed both sides 2026-07-21]: the ND-500 main-status flags live at
    /// FIXED bit positions in ST1, identical on the two engines:
    ///   Z = bit 5, C = bit 6, S = bit 7, O = bit 9
    /// - CpuND500: Registers.cs ReadBits()/WriteBits() (Z=1&lt;&lt;5, C=1&lt;&lt;6, S=1&lt;&lt;7, O=1&lt;&lt;9),
    ///   corroborated by InstructionHelpers.IsStatusBitSet ("Reference Manual 6.5.1 Table 7").
    /// - CpuND5000UC/nd500x: instruction_helpers.h "matching RetroCore format" (Z=5,C=6,S=7,O=9).
    /// This is what unblocked the oracle - the flag-parity pin that was the top open risk.
    /// </summary>
    internal static class MacroOracleNd500Bridge
    {
        // ST1 flag bit positions (see class remarks). Named constants so the pack/unpack below
        // reads the same as the CpuND500 ReadBits()/WriteBits() source it must agree with.
        private const int St1BitZ = 5;   // Zero
        private const int St1BitC = 6;   // Carry
        private const int St1BitS = 7;   // Sign
        private const int St1BitO = 9;   // Overflow
        private const int St1BitK = 8;   // K flag
        private const int St1BitPia = 1; // PIA - Privileged Instructions Allowed (Registers.cs:355)

        /// <summary>
        /// Snapshots the macro-visible architectural state OUT of the functional CpuND500.
        /// The flags are decoded from ST1 at the fixed Z/C/S/O bit positions and normalised to
        /// a strict 0/1 so a compare against <see cref="MacroOracleState.FromMicro"/> cannot
        /// trip over an encoding difference.
        /// </summary>
        public static MacroOracleState FromNd500(IND500Cpu cpu)
        {
            uint st1 = cpu.ReadRegister(Nd500Reg.ST1);
            MacroOracleState s = new MacroOracleState
            {
                P = cpu.ReadRegister(Nd500Reg.P),
                L = cpu.ReadRegister(Nd500Reg.L),
                R = cpu.ReadRegister(Nd500Reg.R),
                B = cpu.ReadRegister(Nd500Reg.B),
                Zro = ((st1 >> St1BitZ) & 1) != 0 ? 1 : 0,
                Cry = ((st1 >> St1BitC) & 1) != 0 ? 1 : 0,
                Sgn = ((st1 >> St1BitS) & 1) != 0 ? 1 : 0,
                Ovfl = ((st1 >> St1BitO) & 1) != 0 ? 1 : 0,
                K = ((st1 >> St1BitK) & 1) != 0 ? 1 : 0,
                Pia = ((st1 >> St1BitPia) & 1) != 0 ? 1 : 0,
            };
            // X1..X4 = I1..I4, A1..A4, E1..E4 - enum values are consecutive, so index off the base.
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = cpu.ReadRegister((Nd500Reg)((int)Nd500Reg.I1 + i));
                s.A[i] = cpu.ReadRegister((Nd500Reg)((int)Nd500Reg.A1 + i));
                s.E[i] = cpu.ReadRegister((Nd500Reg)((int)Nd500Reg.E1 + i));
            }
            return s;
        }

        /// <summary>
        /// Seeds an architectural state INTO the functional CpuND500 (inverse of
        /// <see cref="FromNd500"/>), so both engines can be started from identical state.
        ///
        /// NOTE the flags are written by rebuilding ST1 with ONLY the Z/C/S/O bits set - this
        /// clears the other low status bits (PIA/PD/K/trap-enables), which is exactly what an
        /// oracle seed wants: a known, minimal status word. It matches the microword seed
        /// <see cref="MacroOracleState.ToMicro"/>, which likewise sets only the four main flags.
        /// </summary>
        public static void ToNd500(IND500Cpu cpu, MacroOracleState s)
        {
            cpu.WriteRegister(Nd500Reg.P, s.P);
            cpu.WriteRegister(Nd500Reg.L, s.L);
            cpu.WriteRegister(Nd500Reg.R, s.R);
            cpu.WriteRegister(Nd500Reg.B, s.B);
            for (int i = 0; i < 4; i++)
            {
                cpu.WriteRegister((Nd500Reg)((int)Nd500Reg.I1 + i), s.X[i]);
                cpu.WriteRegister((Nd500Reg)((int)Nd500Reg.A1 + i), s.A[i]);
                cpu.WriteRegister((Nd500Reg)((int)Nd500Reg.E1 + i), s.E[i]);
            }
            uint st1 = 0;
            if (s.Zro != 0) st1 |= 1u << St1BitZ;
            if (s.Cry != 0) st1 |= 1u << St1BitC;
            if (s.Sgn != 0) st1 |= 1u << St1BitS;
            if (s.Ovfl != 0) st1 |= 1u << St1BitO;
            if (s.K != 0) st1 |= 1u << St1BitK;
            // Seed PIA so privileged SYSTEM ops pass the functional CpuND500 regs.ST.PIA gate,
            // mirroring the microword MIC,STS bit-1 seed in MacroOracleState.ToMicro.
            if (s.Pia != 0) st1 |= 1u << St1BitPia;
            cpu.WriteRegister(Nd500Reg.ST1, st1);
        }
    }
}
