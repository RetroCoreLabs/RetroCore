//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The hardware branch of the sequencer: a few microwords run between two words of the microprogram
    /// when the operand the prefetch presents needs work the prefetch cannot do.
    /// </summary>
    /// <remarks>
    /// <para>Read from the ND-500/2 drawings, sequencer 5106 sheets 2 and 3, prefetch 5104 sheet 5 and
    /// control 2 5107 sheets 3 and 4:</para>
    /// <list type="bullet">
    /// <item><description>It is asked for by a word whose prefetch command takes the prefetch to its next
    /// step (PCONT, EOP or FADC), when that step has an operand (ADACT).</description></item>
    /// <item><description>It is decided at the start of that word. The address of the word after it is
    /// already chosen then, by a jump, a condition or the opcode map, and that address goes
    /// to the hardware branch register. The word itself runs to its end.</description></item>
    /// <item><description>The next word is the entry given by the PROMs 302-00 and 302-01. HBRET goes to the
    /// saved address. An entry for the first operand ends with JMPMAP, which gives the same
    /// address, since the map still shows the instruction.</description></item>
    /// </list>
    /// <para>The PROMs are not dumped. The entries come from the microcode: they are the words no other word
    /// goes to, and what each one does and how it ends tells which case it serves.</para>
    /// </remarks>
    public static class HardwareBranch
    {
        // Whole number to single float.
        private const ushort FloatFirst = 0x169;            // 000551B, ends with JMPMAP
        private const ushort FloatLater = 0x16B;            // 000553B, ends with HBRET

        // Whole number to double float.
        private const ushort DoubleFirst = 0x16D;           // 000555B
        private const ushort DoubleLater = 0x170;           // 000560B

        // A word or single float used as a double: the least half is cleared.
        private const ushort LeastZeroFirst = 0x173;        // 000563B
        private const ushort LeastZeroLater = 0x174;        // 000564B

        /// <summary>
        /// True when a constant needs the microprogram: gate 5E of 5106 sheet 3. A whole number (6, 8 or 16
        /// bits) for a single float, and everything but a double constant for a double float.
        /// </summary>
        /// <param name="operand">Type the instruction gives the operand.</param>
        /// <param name="treatment">What Table 13 of ND-05.009.4 says about the constant.</param>
        /// <returns>True when the branch is taken.</returns>
        public static bool IsWantedForConstant(OperandType operand, ConstantTreatment treatment)
        {
            return (operand is OperandType.Float or OperandType.Double)
                && treatment is not (ConstantTreatment.None or ConstantTreatment.IllegalOperand);
        }

        /// <summary>The first word for a constant.</summary>
        /// <param name="treatment">What Table 13 says about the constant.</param>
        /// <param name="first">The operand belongs to the first step of the instruction (PFIRST).</param>
        /// <returns>The control store address.</returns>
        public static ushort EntryForConstant(ConstantTreatment treatment, bool first)
        {
            return treatment switch
            {
                ConstantTreatment.ConvertToFloat => first ? FloatFirst : FloatLater,
                ConstantTreatment.ConvertToDouble => first ? DoubleFirst : DoubleLater,
                ConstantTreatment.LeastHalfZero => first ? LeastZeroFirst : LeastZeroLater,
                _ => throw new ArgumentOutOfRangeException(nameof(treatment), treatment, "this constant needs no microwords"),
            };
        }
    }
}
