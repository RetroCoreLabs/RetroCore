//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// CadSet (cad:=) - Load the CAD (Current Alternative Domain) register.
        /// Operation: &lt;source&gt; -&gt; CAD (a domain/capability install).
        /// Reference: ND-500 Reference Manual ch.16.33 (CAD '87 extension), opcode 0xFDBA (176672B).
        ///
        /// Data status: NONE. cad:= does NOT touch Z/S/C/O. This is a control-register / alternative-
        /// domain install (microcode LOACAD 001024-001025 -&gt; LOADCAD1 004610 installs CAD/ADOM and
        /// loads the capability), and the traced LOACAD/LOADCAD1 microcode cells carry NO ST,SAVA - so
        /// <para><b>THOSE MICROCODE ADDRESSES ARE nd500x's, NOT THE CLASSIC ND-500 STORE'S. Do not
        /// look them up in CONT-STORE-10611.</b> Checked 2026-09-21: 001024B-001025B in the classic
        /// store are the middle pair of a six-word packed-decimal variant block (1022B-1027B =
        /// PADD/PADDR, PSUB/PSUBR, PSHIFT/PSHIFTR - near-identical words differing in one nibble,
        /// the first four jumping to 7170B and the PSHIFT pair to 7176B), and 004610B is not a CAD
        /// install either. The data-status conclusion below still stands - it came from the traced
        /// cells and from all three cores agreeing - but the ADDRESSES belong to a different control
        /// store and cost a wrong lead when read as if they were ours.</para>
        /// no data-status is written (verified: the ND-5000 microword leaves Z/S clear, and nd500x's
        /// own microcode trace notes "traced LOACAD cells carry no ST,SAVA", MOVE.md:567). The earlier
        /// SetStatusZS here was an unverified "moves set Z/S" assumption (nd500x flagged the same as
        /// UNKNOWN) - removed to align all three cores (microword + functional + nd500x) which now
        /// agree cad:= leaves the data-status untouched. Contrast cad=: (CadGet / STORCAD) which DOES
        /// carry ST,SAVA and flags Z/S from the read value. [cad:= data-status 2026-07-25]
        /// </summary>
        void CadSet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.CAD = (uint)value;
            // NO SetStatusZS: cad:= is a control-register/domain install; the microcode has no ST,SAVA
            // (see the method doc). Setting Z/S here diverged from the microword on 76 sweep vectors.
        }
    }
}
