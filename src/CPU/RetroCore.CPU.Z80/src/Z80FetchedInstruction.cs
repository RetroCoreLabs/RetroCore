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
    /// Z80 fetched-instruction record — extends <see cref="FetchedInstructionBase"/>
    /// with Z80-specific fields the decoder populates before dispatch:
    /// <list type="bullet">
    ///   <item><description><see cref="OperandData"/> — immediate 8- or 16-bit value following the opcode.</description></item>
    ///   <item><description><see cref="DisplacementOperand"/> — signed byte for DD / FD indexed addressing (IX+d, IY+d).</description></item>
    ///   <item><description><see cref="HasPrefix"/> — true for CB / DD / ED / FD prefixed instructions.</description></item>
    ///   <item><description><see cref="IsPrefixFallback"/> — true when DD / ED / FD is followed by an unrecognised opcode; the prefix byte cost 4 T-states before the CPU falls through to the main-table handler.</description></item>
    /// </list>
    ///
    /// <para>A single instance is pooled on the CPU and cleared between fetches
    /// so the hot path stays allocation-free.</para>
    /// </summary>
    public class Z80FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>Pre-fetched operand value. <c>Immediate8</c> / <c>Relative8</c>: low byte. <c>Immediate16</c> / <c>Address16</c>: full 16-bit little-endian value.</summary>
        public ushort OperandData;

        /// <summary>Signed displacement byte for DD / FD indexed addressing (<c>LD A,(IX+d)</c>, <c>BIT 7,(IY-5)</c>).</summary>
        public sbyte DisplacementOperand;

        /// <summary>True when a prefix byte (CB / DD / ED / FD) was consumed before the opcode. Drives R-register refresh counting (R increments once per M1 cycle, including each prefix).</summary>
        public bool HasPrefix;

        /// <summary>
        /// True when a DD / ED / FD prefix was followed by an unrecognised opcode
        /// byte — the prefix takes 4 T-states, then the following byte executes
        /// as a main-table instruction. Cycle accounting adds the 4-state
        /// prefix cost when this flag is set.
        /// </summary>
        public bool IsPrefixFallback;

        /// <summary>
        /// True when this is a DD or FD byte with another prefix (DD, FD or ED) after it: one byte
        /// that does nothing but take 4 T-states. The next instruction begins at the next byte.
        /// </summary>
        public bool IsLostPrefix;

        /// <summary>
        /// Back-cast to the Z80-specific instruction descriptor — saves every
        /// handler from doing the cast on every dispatch.
        /// </summary>
        public Z80Instruction? Instruction
        {
            get
            {
                if (base.instruction is Z80Instruction inst) return inst;
                return null;
            }
        }

        /// <summary>Construct a fetched-instruction descriptor for the instruction at <paramref name="address"/>.</summary>
        public Z80FetchedInstruction(uint address)
        {
            StartAddress = address;
        }

        /// <summary>Reset every field (including Z80-specific ones) so the record can be pool-reused.</summary>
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
