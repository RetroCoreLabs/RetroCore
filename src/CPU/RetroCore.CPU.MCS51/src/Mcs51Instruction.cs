//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// One entry of the MCS-51 opcode table: what the opcode is called, how long it is, how many
    /// machine cycles it takes, and the handler that runs it.
    /// </summary>
    /// <remarks>
    /// Lengths and cycle counts are from Table 10 of the manual (pages 2-21 to 2-24), which gives
    /// bytes and oscillator periods; cycles here are oscillator periods divided by 12.
    /// </remarks>
    public sealed class Mcs51Instruction : InstructionBase
    {
        /// <summary>
        /// Instruction length in bytes, opcode included (1 to 3).
        /// </summary>
        public readonly byte Length;

        /// <summary>
        /// The handler. It runs after the opcode byte has been fetched; it fetches the operand
        /// bytes itself.
        /// </summary>
        public readonly Mcs51OpHandler Handler;

        /// <summary>
        /// The disassembly pattern. Operand tokens: {d1} and {d2} a direct address in operand
        /// byte 1 or 2, {i1} and {i2} immediate data, {b1} a bit address, {nb1} a complemented
        /// bit address, {r1} and {r2} a relative jump target, {a11} an 11-bit target, {a16} a
        /// 16-bit target, {i16} 16-bit immediate data.
        /// </summary>
        public readonly string Format;

        /// <summary>
        /// Build an entry.
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte.
        /// </param>
        /// <param name="format">
        /// The disassembly pattern (see <see cref="Format"/>).
        /// </param>
        /// <param name="length">
        /// Length in bytes.
        /// </param>
        /// <param name="cycles">
        /// Machine cycles.
        /// </param>
        /// <param name="handler">
        /// The handler.
        /// </param>
        /// <param name="flags">
        /// Debugger flags (call, return, branch, ...).
        /// </param>
        public Mcs51Instruction(byte opcode, string format, byte length, byte cycles, Mcs51OpHandler handler, InstructionFlags flags)
        {
            OpCode = opcode;
            Format = format;
            int space = format.IndexOf(' ');
            OpCodeName = space < 0 ? format : format.Substring(0, space);
            Length = length;
            Cycles = cycles;
            Handler = handler;
            Flags = flags;
        }
    }
}
