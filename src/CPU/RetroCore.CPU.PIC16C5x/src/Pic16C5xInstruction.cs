//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// One instruction of the family, with its bit pattern as the data sheet prints it.
    /// </summary>
    /// <remarks>
    /// One instruction stands for many 12-bit words, because its operand is part of the word.
    /// <see cref="InstructionBase.OpCode"/> is the word with every operand bit 0.
    /// </remarks>
    public class Pic16C5xInstruction : InstructionBase
    {
        private readonly uint _fixedBits;

        /// <summary>
        /// The 12 bits from high to low: 0 and 1 for fixed bits, a letter for each operand bit, such as
        /// "0001 11df ffff".
        /// </summary>
        public readonly string Pattern;

        /// <summary>
        /// Makes an instruction.
        /// </summary>
        /// <param name="mnemonic">
        /// Its name, in capitals.
        /// </param>
        /// <param name="pattern">
        /// Its bit pattern; spaces do not count.
        /// </param>
        /// <param name="cycles">
        /// Its cycles when it neither skips nor writes to the program counter.
        /// </param>
        /// <param name="execute">
        /// What runs it.
        /// </param>
        /// <param name="flags">
        /// What it does, for the debugger.
        /// </param>
        public Pic16C5xInstruction(string mnemonic, string pattern, byte cycles, InstructionExecute execute, InstructionFlags flags = InstructionFlags.None)
        {
            OpCodeName = mnemonic;
            Pattern = pattern;
            Cycles = cycles;
            Execute = execute;
            Flags = flags;
            int bits = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == ' ') continue;
                bits++;
                OpCode <<= 1;
                _fixedBits <<= 1;
                if (c == '0' || c == '1') _fixedBits |= 1;
                if (c == '1') OpCode |= 1;
            }
            if (bits != 12) throw new ArgumentException("An instruction word has 12 bits: " + pattern, nameof(pattern));
        }

        /// <summary>
        /// Tells whether a word is this instruction.
        /// </summary>
        /// <param name="word">
        /// The 12-bit word.
        /// </param>
        /// <returns>
        /// True when every fixed bit fits.
        /// </returns>
        public bool Matches(uint word) => (word & _fixedBits) == OpCode;
    }
}
