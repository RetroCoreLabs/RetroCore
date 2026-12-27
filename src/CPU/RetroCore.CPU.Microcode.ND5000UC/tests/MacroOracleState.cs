//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The canonical ND-5000 MACRO-visible architectural state used by the instruction
    /// oracle (ORACLE-VALIDATION-PLAN-2026-07-21.md, axis B / phase O1). This is the state
    /// that both the functional ND-500 interpreter (CpuND500) and the microword CpuND5000UC
    /// must agree on after executing one macro instruction: the program counter/link, the
    /// three architectural register banks, and the MAIN-status flags.
    /// </summary>
    /// <remarks>
    /// Deliberately EXCLUDED: the SC1..SC14 scratch registers, the DAC/IDU/MIC latches and
    /// the MICRO-status flags (MZro/MSgn/MCry/MOvfl). Those are microarchitectural internals
    /// of the microword engine - the functional interpreter has no equivalent and they are
    /// not part of the macro contract. Only the architecturally-visible register+flag set is
    /// compared.
    ///
    /// WRF encoding order (Registers.cs:43-46 [V]): X1-X4 = Wrf[0..3], A1-A4 = Wrf[4..7],
    /// E1-E4 = Wrf[12..15]. Main-status flags are the ST,SAV*-latched Zro/Sgn/Cry/Ovfl
    /// (Registers.cs:193-211), normalised here to 0/1.
    ///
    /// This file depends ONLY on the microword CpuND5000UC (the CpuND500 adapter half of O1
    /// lands once the Emulated.HW project reference is committed - it is another session's
    /// in-flight change today, so keeping this half self-contained avoids a shared-tree
    /// entanglement).
    /// </remarks>
    public sealed class MacroOracleState
    {
        /// <summary>IAC program counter P.</summary>
        public uint P;

        /// <summary>IAC link register L.</summary>
        public uint L;

        /// <summary>Record (R-relative) base register R. A genuine architectural result: the
        /// load-address family (LADDR/RLADDR/BLADDR) writes the resolved effective address
        /// here, so without R the oracle/sweep cannot observe those instructions' result at
        /// all (their X/A/E banks stay untouched). [load-address bring-up 2026-07-23]</summary>
        public uint R;

        /// <summary>Local (B-relative) base register B. The BLADDR / LOADB family and the CALL/ENT
        /// frame setup write it, and it is invisible to the X/A/E banks - carried here so the
        /// oracle can observe those instructions' result. [BLADDR bring-up 2026-07-23]</summary>
        public uint B;

        /// <summary>Architectural index registers X1-X4.</summary>
        public readonly uint[] X = new uint[4];

        /// <summary>Architectural accumulator registers A1-A4.</summary>
        public readonly uint[] A = new uint[4];

        /// <summary>Architectural extended registers E1-E4.</summary>
        public readonly uint[] E = new uint[4];

        /// <summary>Main-status zero flag (0/1).</summary>
        public int Zro;

        /// <summary>Main-status sign flag (0/1).</summary>
        public int Sgn;

        /// <summary>Main-status carry flag (0/1).</summary>
        public int Cry;

        /// <summary>Main-status overflow flag (0/1).</summary>
        public int Ovfl;

        /// <summary>
        /// Main-status K flag (ST1 bit8, 0/1). Tested by IF K GO / IF -K GO and set/cleared by
        /// SETK / CLTE etc. Carried in the oracle state so the K-polarity of the K-conditional
        /// branch and the RETK/RETBK/IFKRET frame ops can be seeded and observed. [coverage audit
        /// 2026-07-30]
        /// </summary>
        public int K;

        /// <summary>
        /// PIA - Privileged Instructions Allowed (macrostatus / ST1 bit 1, 0/1). Gates every
        /// privileged SYSTEM op (dmon/pmon/dctsb/cpgu/lcntxt/...); the microcode checks MIC,STS
        /// bit 1 (BM01) and traps to ILLEG->DUMMY when it is clear, and the functional CpuND500
        /// checks <c>regs.ST.PIA</c> and calls TrapIllegalInstruction. On real hardware this bit
        /// is DERIVED from the running domain's DIT/PCB <c>pcb_pia</c> byte (MmsUnit.PcbPiaOffset
        /// 0xC8) during CONTEXT LOAD (CNTXTLOAD DPA+0x48 -> macrostatus bit 1; see MmsUnit and
        /// SwapperStartDiagnosticTests). The bare single-instruction oracle harness runs no
        /// context load, so - exactly as it seeds Z/S/C/O directly rather than computing them
        /// from a prior instruction - it seeds the resulting architectural precondition (PIA set)
        /// straight into the macrostatus of BOTH engines. Carried for seeding/observation only;
        /// it is NOT part of the cross-engine register/flag diff (like <see cref="K"/>).
        /// [privileged-SYSTEM coverage 2026-07-30]
        /// </summary>
        public int Pia;

        /// <summary>The macrostatus PIA bit within the microword MIC,STS register (bit 1).</summary>
        private const uint MicStsPiaBit = 1u << 1;

        /// <summary>
        /// Snapshots the macro-visible architectural state OUT of a microword CpuND5000UC.
        /// </summary>
        public static MacroOracleState FromMicro(CpuND5000UC cpu)
        {
            Registers r = cpu.Regs;
            MacroOracleState s = new MacroOracleState
            {
                P = r.P,
                L = r.L,
                R = r.R,
                B = r.B,
                // Normalise the branch-free "nonzero = set" flags to a strict 0/1 so a
                // compare against the functional CPU cannot trip over a 0x8000-vs-1 encoding.
                Zro = r.Zro != 0 ? 1 : 0,
                Sgn = r.Sgn != 0 ? 1 : 0,
                Cry = r.Cry != 0 ? 1 : 0,
                Ovfl = r.Ovfl != 0 ? 1 : 0,
                K = r.K != 0 ? 1 : 0,
                Pia = (r.MicSts & MicStsPiaBit) != 0 ? 1 : 0,
            };
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = r.Wrf[i];        // X1-X4 = Wrf[0..3]
                s.A[i] = r.Wrf[4 + i];    // A1-A4 = Wrf[4..7]
                s.E[i] = r.Wrf[12 + i];   // E1-E4 = Wrf[12..15]
            }
            return s;
        }

        /// <summary>
        /// Seeds this architectural state INTO a microword CpuND5000UC (the inverse of
        /// <see cref="FromMicro"/>), so both engines can be started from identical state.
        /// </summary>
        public void ToMicro(CpuND5000UC cpu)
        {
            Registers r = cpu.Regs;
            r.P = P;
            r.L = L;
            r.R = R;
            r.B = B;
            r.Zro = Zro != 0 ? 1 : 0;
            r.Sgn = Sgn != 0 ? 1 : 0;
            r.Cry = Cry != 0 ? 1 : 0;
            r.Ovfl = Ovfl != 0 ? 1 : 0;
            r.K = K != 0 ? 1 : 0;
            // Seed the macrostatus PIA bit (bit 1) so privileged SYSTEM ops pass the MIC,STS gate.
            // Only SET on Pia=1; leave MIC,STS untouched otherwise so the Pia=0 path (every non-
            // privileged oracle run) is byte-identical to the pre-PIA harness. MIC,STS bit 1 is
            // already clear out of reset, so this needs no explicit clear.
            if (Pia != 0) { r.MicSts |= MicStsPiaBit; }
            for (int i = 0; i < 4; i++)
            {
                r.Wrf[i] = X[i];
                r.Wrf[4 + i] = A[i];
                r.Wrf[12 + i] = E[i];
            }
        }

        /// <summary>
        /// Returns a human-readable list of field-level differences vs another state, or the
        /// empty string when the two are identical. This is the diff the O3 replay driver
        /// reports for a MISMATCH; kept here so the state definition owns its own comparison.
        /// </summary>
        public string Diff(MacroOracleState other)
        {
            return Diff(other, includeP: true);
        }

        /// <summary>
        /// The SEMANTIC diff used by the cross-engine oracle: every architectural register and
        /// flag EXCEPT the program counter P. P is excluded on purpose - the microword engine's
        /// StepOneMacroInstruction retires an instruction at the G,OOPS that FETCHES the NEXT
        /// instruction, so on the microword side P runs exactly one instruction-fetch AHEAD of
        /// the functional CPU's PC at the step boundary (verified 2026-07-21: for 1 CLR/W2 INV
        /// every register and flag matched, and micro_P - len(next instr) == functional_P).
        /// That prefetch offset is a boundary convention, NOT a semantic disagreement, so the
        /// register/flag parity the oracle actually validates must not be masked by it. The link
        /// register L IS a genuine architectural result and stays in this compare.
        /// </summary>
        public string DiffSemantic(MacroOracleState other)
        {
            return Diff(other, includeP: false);
        }

        private string Diff(MacroOracleState other, bool includeP)
        {
            StringBuilder sb = new StringBuilder();
            if (includeP)
            {
                AppendIf(sb, P != other.P, "P", P, other.P);
            }
            AppendIf(sb, L != other.L, "L", L, other.L);
            AppendIf(sb, R != other.R, "R", R, other.R);
            AppendIf(sb, B != other.B, "B", B, other.B);
            for (int i = 0; i < 4; i++)
            {
                AppendIf(sb, X[i] != other.X[i], $"X{i + 1}", X[i], other.X[i]);
            }
            for (int i = 0; i < 4; i++)
            {
                AppendIf(sb, A[i] != other.A[i], $"A{i + 1}", A[i], other.A[i]);
            }
            for (int i = 0; i < 4; i++)
            {
                AppendIf(sb, E[i] != other.E[i], $"E{i + 1}", E[i], other.E[i]);
            }
            AppendIf(sb, Zro != other.Zro, "Z", (uint)Zro, (uint)other.Zro);
            AppendIf(sb, Sgn != other.Sgn, "S", (uint)Sgn, (uint)other.Sgn);
            AppendIf(sb, Cry != other.Cry, "C", (uint)Cry, (uint)other.Cry);
            AppendIf(sb, Ovfl != other.Ovfl, "O", (uint)Ovfl, (uint)other.Ovfl);
            // NOTE: K is deliberately NOT part of the register/flag diff. It is carried for explicit
            // seeding/observation by the K-conditional tests (r.Micro.K), but the cross-engine corpus
            // sweeps do not assert it (the goldens never seed it). [coverage audit 2026-07-30]
            return sb.ToString();
        }

        private static void AppendIf(StringBuilder sb, bool differ, string name, uint a, uint b)
        {
            if (!differ)
            {
                return;
            }
            if (sb.Length != 0)
            {
                sb.Append("; ");
            }
            sb.Append(name).Append('=').Append(a.ToString("X8")).Append("!=").Append(b.ToString("X8"));
        }
    }
}
