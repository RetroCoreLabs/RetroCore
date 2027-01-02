//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80 fetched-instruction record: extends <see cref="FetchedInstructionBase"/> with Z80-specific fields the
    /// decoder fills before dispatch.
    /// </summary>
    /// <remarks>
    /// The fields:
    ///  - <see cref="OperandData"/>: immediate 8- or 16-bit value that follows the opcode.
    ///  - <see cref="DisplacementOperand"/>: signed byte for DD and FD indexed addressing (IX+d, IY+d).
    ///  - <see cref="HasPrefix"/>: true for CB-, DD-, ED- and FD-prefixed instructions.
    ///  - <see cref="IsPrefixFallback"/>: true when DD or FD is followed by an opcode without a slot in its table; the
    ///    prefix byte costs 4 T-states before the CPU falls through to the main-table handler.
    ///  - <see cref="IsLostPrefix"/>: true when this is a DD or FD byte with another prefix after it.
    /// <para>
    /// A single instance is pooled on the CPU and cleared between fetches, so the hot path stays allocation-free.
    /// </para>
    /// </remarks>
    public class Z80FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>
        /// Operand value fetched with the opcode.
        /// </summary>
        /// <remarks>
        /// For <c>Immediate8</c> and <c>Relative8</c> it is in the low byte; for <c>Immediate16</c> and
        /// <c>Address16</c> it is the full 16-bit little-endian value.
        /// </remarks>
        public ushort OperandData;

        /// <summary>
        /// Signed displacement byte for DD / FD indexed addressing (<c>LD A,(IX+d)</c>, <c>BIT 7,(IY-5)</c>).
        /// </summary>
        public sbyte DisplacementOperand;

        /// <summary>
        /// True when a prefix byte (CB / DD / ED / FD) was consumed before the opcode. Drives R-register refresh
        /// counting (R increments once per M1 cycle, including each prefix).
        /// </summary>
        public bool HasPrefix;

        /// <summary>
        /// True when a DD or FD prefix was followed by an opcode without a slot in its table.
        /// </summary>
        /// <remarks>
        /// The prefix takes 4 T-states, then the byte after it executes as a main-table instruction. Cycle accounting
        /// adds the 4 T-states of the prefix when this flag is set.
        /// </remarks>
        public bool IsPrefixFallback;

        /// <summary>
        /// True when this is a DD or FD byte with another prefix (DD, FD or ED) after it: one byte
        /// that does nothing but take 4 T-states. The next instruction begins at the next byte.
        /// </summary>
        public bool IsLostPrefix;

        /// <summary>
        /// Constructs a record for the instruction at <paramref name="address"/>.
        /// </summary>
        /// <param name="address">
        /// Address of the first byte of the instruction.
        /// </param>
        public Z80FetchedInstruction(uint address)
        {
            StartAddress = address;
        }

        /// <summary>
        /// Gets the instruction as the Z80-specific descriptor, which saves every handler the cast.
        /// </summary>
        public Z80Instruction? Instruction
        {
            get
            {
                if (base.instruction is Z80Instruction inst) return inst;
                return null;
            }
        }

        /// <summary>
        /// Reset every field (including Z80-specific ones) so the record can be pool-reused.
        /// </summary>
        public override void Clear()
        {
            base.Clear();
            OperandData = 0;
            DisplacementOperand = 0;
            HasPrefix = false;
            IsPrefixFallback = false;
            IsLostPrefix = false;
        }
    }
}
