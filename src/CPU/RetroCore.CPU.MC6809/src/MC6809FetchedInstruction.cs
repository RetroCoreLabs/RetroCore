//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 fetched-instruction record — extends
    /// <see cref="FetchedInstructionBase"/> with 6809-specific fields the
    /// decoder populates before dispatch.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description><see cref="ImmediateValue"/> — 8- or 16-bit immediate / direct / relative operand.</description></item>
    ///   <item><description><see cref="PostByte"/> — indexed-mode post-byte.</description></item>
    ///   <item><description><see cref="IndexedOffset"/> — offset bytes read after the post-byte (5 / 8 / 16 bits).</description></item>
    ///   <item><description><see cref="HasIndexedOffset8"/> / <see cref="HasIndexedOffset16"/> — which offset width is active.</description></item>
    ///   <item><description><see cref="RequiresPostIncrement"/> — indexed auto-increment must fire after execute.</description></item>
    ///   <item><description><see cref="IndexRegisterDelta"/> — signed delta applied to the index register during post-increment (2 or 4).</description></item>
    ///   <item><description><see cref="IndexedIndirect"/> — indexed mode is the indirect variant (extra memory read).</description></item>
    ///   <item><description><see cref="IndexedRegister"/> — which index register the indexed post-byte selected (0 = X, 1 = Y, 2 = U, 3 = S).</description></item>
    /// </list>
    ///
    /// <para>A single instance is pooled on the CPU and cleared between fetches
    /// so the hot path stays allocation-free.</para>
    /// </remarks>
    public class MC6809FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>Pre-fetched operand value. 8-bit operands sit in the low byte; 16-bit operands use the full <c>ushort</c>. Big-endian on the wire.</summary>
        public ushort ImmediateValue;

        /// <summary>Post-byte for indexed addressing modes — selects the sub-mode (5-bit / 8-bit / 16-bit offset, auto-inc/dec, accumulator-offset, PC-relative, indirect).</summary>
        public byte PostByte;

        /// <summary>Offset value read after the post-byte. 8-bit offsets sit in the low byte; 16-bit offsets use the full <c>ushort</c>.</summary>
        public ushort IndexedOffset;

        /// <summary>True when the indexed post-byte requested an 8-bit offset.</summary>
        public bool HasIndexedOffset8;

        /// <summary>True when the indexed post-byte requested a 16-bit offset.</summary>
        public bool HasIndexedOffset16;

        /// <summary>True when indexed auto-increment (<c>,R+</c> / <c>,R++</c>) needs to fire after execute. Auto-decrement is pre-decrement and handled inline during address computation.</summary>
        public bool RequiresPostIncrement;

        /// <summary>Signed delta applied to the index register during post-increment (2 or 4 bytes).</summary>
        public short IndexRegisterDelta;

        /// <summary>True when the indexed post-byte is the indirect variant (bit 4 of the mode nibble set) — one extra memory read after the initial EA is computed.</summary>
        public bool IndexedIndirect;

        /// <summary>Which index register the post-byte selected: 0 = X, 1 = Y, 2 = U, 3 = S. Also used by disassembly.</summary>
        public byte IndexedRegister;

        /// <summary>
        /// True when <see cref="FetchedInstructionBase.EffectiveAddress"/> is a compile-time
        /// constant derived only from operand bytes (Extended mode) rather than a
        /// runtime value derived from CPU register state. Disassemblers should use
        /// raw operand bytes (<see cref="IndexedOffset"/>, <see cref="ImmediateValue"/>,
        /// <see cref="PostByte"/>) when this flag is false.
        /// </summary>
        public bool IsEffectiveAddressValidForDisassembly;

        /// <summary>Back-cast to the 6809-specific instruction descriptor — handlers avoid the cast on every dispatch.</summary>
        public MC6809Instruction? Instruction
        {
            get
            {
                if (base.instruction is MC6809Instruction inst) return inst;
                return null;
            }
        }

        /// <summary>Construct a fetched-instruction descriptor for the instruction at <paramref name="address"/>.</summary>
        public MC6809FetchedInstruction(uint address)
        {
            StartAddress = address;
        }

        /// <summary>Reset every field (including 6809-specific ones) so the record can be pool-reused.</summary>
        public override void Clear()
        {
            base.Clear();
            ImmediateValue = 0;
            PostByte = 0;
            IndexedOffset = 0;
            HasIndexedOffset8 = false;
            HasIndexedOffset16 = false;
            RequiresPostIncrement = false;
            IndexRegisterDelta = 0;
            IndexedIndirect = false;
            IndexedRegister = 0;
            IsEffectiveAddressValidForDisassembly = false;
        }
    }
}
