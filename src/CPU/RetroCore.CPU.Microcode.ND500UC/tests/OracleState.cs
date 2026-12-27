//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The macro-visible architectural state the differential oracle compares
    /// between the microword <see cref="CpuND500UC"/> (under test) and the
    /// functional CpuND500 interpreter (answer key): P/L/B/R, the three register
    /// banks and the S1 main-status flags Z/C/S/O.
    /// </summary>
    /// <remarks>
    /// <para><b>Register homes on the microword side</b> - PINNED by the context
    /// save/restore JMPREL tables at CS 010362-010447 in CONT-STORE-10611 (slot
    /// order P, L, B, R, X#, AM#, AL#, S1): I1-I4 = <c>Regs.X[0..3]</c>,
    /// A1-A4 = <c>Regs.Am[0..3]</c>, E1-E4 = <c>Regs.Al[0..3]</c>.</para>
    /// <para><b>Flag parity</b>: both CPUs keep the main-status flags at the SAME
    /// S1/ST1 bit positions - Z=5, C=6, S=7, O=9 (ND-05.009.4 §6.5.1 table 7;
    /// microword side ND-05.012.01 + the 3a ST,SAVA pin; functional side
    /// Registers.ReadBits/WriteBits - the same parity the ND5000 package's oracle
    /// verified 2026-07-21).</para>
    /// <para><b>P is COMPARED here</b> (unlike the ND5000 oracle, which runs one
    /// fetch ahead): the 3b engine's decode-at-EOP model sets P to the NEXT
    /// instruction's start when the instruction completes - exactly the
    /// functional CPU's PC after one instruction, branches included.</para>
    /// </remarks>
    public sealed class OracleState
    {
        /// <summary>Program counter P (the next instruction's start after the run).</summary>
        public uint P;

        /// <summary>Link register L.</summary>
        public uint L;

        /// <summary>Local base register B (the local addressing modes' base).</summary>
        public uint B;

        /// <summary>Record base register R.</summary>
        public uint R;

        /// <summary>Integer/index registers W1-W4 (functional I1-I4, microword X#0-3).</summary>
        public readonly uint[] X = new uint[4];

        /// <summary>Float accumulators A1-A4 (microword AM#0-3).</summary>
        public readonly uint[] A = new uint[4];

        /// <summary>Float extensions E1-E4 (microword AL#0-3).</summary>
        public readonly uint[] E = new uint[4];

        /// <summary>Main-status zero flag (0/1; S1 bit 5).</summary>
        public int Zro;

        /// <summary>Main-status carry flag (0/1; S1 bit 6).</summary>
        public int Cry;

        /// <summary>Main-status sign flag (0/1; S1 bit 7).</summary>
        public int Sgn;

        /// <summary>Main-status overflow flag (0/1; S1 bit 9).</summary>
        public int Ovfl;

        /// <summary>The K flag (0/1; S1/ST1 bit 8 on BOTH sides - milestone 7
        /// pin, see Registers.S1K; functional Registers.cs packs K at bit 8
        /// too). Seeded and compared since milestone 7 - the ifkgo/if-kgo/
        /// setk/clrk families ride on it.</summary>
        public int K;

        /// <summary>
        /// Top-of-stack limit TOS (milestone 8 - the ENTS stack-overflow check).
        /// Seeded only, never compared: microword home AM#7 (the ENTS body's
        /// 002421B <c>A-B-1 A,AM#34 B,AM#7 COND,MCRY</c> compares the new SP
        /// against it - INFERRED home, consistent with the guide ch.2 register
        /// allocation area), functional home regs.TOS.
        /// </summary>
        public uint Tos;

        /// <summary>
        /// Trap-handler address THA. Microword home AL#7, pinned three ways:
        /// the context LOAD table drives slot 22 into AL#7 (010451B), the trap
        /// dispatch reads a handler address through it (011623B
        /// <c>DP := AL#7 + trapnum*4</c>), and slot 22 is register 22 = THA in
        /// the LREGBL numbering. Functional home regs.THA. Seeded and compared
        /// since the tha=: store (0xFDCB -> entry 000505B) was mapped.
        /// </summary>
        public uint Tha;

        /// <summary>Deep copy (corpus loops reuse a seed template).</summary>
        public OracleState Clone()
        {
            OracleState s = new OracleState
            {
                P = P,
                L = L,
                B = B,
                R = R,
                Zro = Zro,
                Cry = Cry,
                Sgn = Sgn,
                Ovfl = Ovfl,
                K = K,
                Tos = Tos,
                Tha = Tha,
            };
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = X[i];
                s.A[i] = A[i];
                s.E[i] = E[i];
            }
            return s;
        }

        /// <summary>
        /// Field-level diff vs another state, "name=this!=other" per differing
        /// field ("this" is the answer key by the runner's convention); empty when
        /// identical.
        /// </summary>
        public string Diff(OracleState other)
        {
            StringBuilder sb = new StringBuilder();
            AppendIf(sb, P != other.P, "P", P, other.P);
            AppendIf(sb, L != other.L, "L", L, other.L);
            AppendIf(sb, B != other.B, "B", B, other.B);
            AppendIf(sb, R != other.R, "R", R, other.R);
            for (int i = 0; i < 4; i++)
            {
                AppendIf(sb, X[i] != other.X[i], $"W{i + 1}", X[i], other.X[i]);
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
            AppendIf(sb, Cry != other.Cry, "C", (uint)Cry, (uint)other.Cry);
            AppendIf(sb, Sgn != other.Sgn, "S", (uint)Sgn, (uint)other.Sgn);
            AppendIf(sb, Ovfl != other.Ovfl, "O", (uint)Ovfl, (uint)other.Ovfl);
            AppendIf(sb, K != other.K, "K", (uint)K, (uint)other.K);
            // Milestone 9: TOS joins the compare (the enter family writes it -
            // ENTM/INIT set TOS := bottom + total demand; micro home = AM#7).
            AppendIf(sb, Tos != other.Tos, "TOS", Tos, other.Tos);
            AppendIf(sb, Tha != other.Tha, "THA", Tha, other.Tha);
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
