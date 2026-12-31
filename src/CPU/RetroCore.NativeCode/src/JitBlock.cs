//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.NativeCode
{
    /// <summary>
    /// One entry of a <see cref="JitBlockCache"/>: the guest code a block starts at, how often it
    /// was entered, and its generated code once it has some.
    /// </summary>
    /// <remarks>
    /// The two key words besides the PC are the CPU's own: everything that changes what the same
    /// PC means or how its code behaves. The RISC-V hart puts its privilege and translation bits in
    /// <see cref="Context"/> and leaves <see cref="AddressSpace"/> 0: its blocks compare their guest
    /// bytes with the memory the PC translates to on every entry and look their loads and stores up
    /// at run time, so nothing in them depends on SATP, and every address space shares them.
    /// </remarks>
    public struct JitBlock
    {
        /// <summary>The guest PC the block starts at.</summary>
        public ulong Pc;

        /// <summary>The CPU's mode word the block was made under.</summary>
        public ulong Context;

        /// <summary>The CPU's address-space word the block was made under.</summary>
        public ulong AddressSpace;

        /// <summary>The block's generated code; 0 while it has none.</summary>
        public nint Code;

        /// <summary>
        /// Where another block's generated code may jump into this block's code instead of
        /// returning to the CPU (see <see cref="X64Block.ChainTo"/>); 0 while the block has none.
        /// </summary>
        public nint ChainEntry;

        /// <summary>How often the start PC was entered while the entry had no code, up to the threshold.</summary>
        public uint Entries;

        /// <summary>False for an entry that holds nothing.</summary>
        public bool Used;

        /// <summary>Where the copy of the guest bytes the code was made from starts in the cache's byte store.</summary>
        public int FirstByte;

        /// <summary>How many guest bytes the code was made from; 0 while the entry has no code.</summary>
        public int ByteCount;

        /// <summary>
        /// How many guest instructions the code translates; 0 while the entry has no code, and 0
        /// for code that leaves at once (nothing at the start PC could be translated).
        /// </summary>
        public int Instructions;

        /// <summary>
        /// How many guest instructions the code's first segment charges to the step budget when it
        /// is called: called with a smaller budget, the code runs nothing, so the CPU need not call
        /// it. 0 while the entry has no code.
        /// </summary>
        public int FirstSegment;

        /// <summary>
        /// True when this entry is for <paramref name="pc"/> under the two key words.
        /// </summary>
        /// <param name="pc">The guest PC.</param>
        /// <param name="context">The CPU's mode word.</param>
        /// <param name="addressSpace">The CPU's address-space word.</param>
        /// <returns>True when every key matches and the entry is used.</returns>
        public readonly bool Holds(ulong pc, ulong context, ulong addressSpace)
            => Used && Pc == pc && Context == context && AddressSpace == addressSpace;
    }
}
