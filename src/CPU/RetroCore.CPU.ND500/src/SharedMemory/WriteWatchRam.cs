//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory;

namespace RetroCore.CPU.ND500.SharedMemory
{
    /// <summary>
    /// A memory that writes down who writes to one cell: the memory an ND-100 shares with an ND-500
    /// or ND-5000. The ND-500 interface card's memory is built on it; for the Octobus card a test
    /// puts one in before the first processor is attached.
    /// </summary>
    /// <remarks>
    /// In the old repository these members sat in the RAM class every machine uses, where each write
    /// paid for them. The ND bus and the ND-500 write the shared memory with <c>Write</c> and
    /// <c>Exchange</c> only (counted 2026-12-29: no call of <c>WriteFast</c>), so a derived class sees them all.
    /// </remarks>
    public class WriteWatchRam : RAM
    {
        /// <summary>Makes a memory with the watch off.</summary>
        /// <param name="startAddress">First address.</param>
        /// <param name="length">Size in bytes.</param>
        /// <param name="name">Name shown in lists.</param>
        public WriteWatchRam(uint startAddress, uint length, string name) : base(startAddress, length, name)
        {
        }

        /// <summary>
        /// DIAGNOSTIC: internal OFFSET to watch for writes. Zero disables. Note this is the
        /// post-<c>FilterAddress</c> offset into this bank, not a machine physical address.
        /// </summary>
        /// <remarks>
        /// <para><b>Why the hook belongs on the RAM and not on a port</b></para>
        /// The MPM is dual-port: the ND-100 reaches it through <c>ND100Memory</c>, while the
        /// octobus station and the ND-5000 CPU hold the same <c>RAM</c> object and write it
        /// directly. Every diagnostic built on the ND-100 path - RecordMpmWrite, RecordPortAWrite,
        /// the managed-stack capture, the cell probe - is therefore blind to Port B, and they all
        /// agreed with each other because they shared that blind spot.
        ///
        /// Measured (standoff 224): a byte written through Port A is present when read straight
        /// back out of this object, and gone by the time the ND-100 next reads it, with no Port-A
        /// access in between. A hook HERE sees every writer whichever port it arrives on.
        ///
        /// <para><b>Both entry points are hooked</b></para>
        /// <see cref="Write"/> and <see cref="Exchange"/> alike - hooking only one would rebuild
        /// the same kind of blind spot one layer down.
        /// </remarks>
        public uint WatchWriteOffset { get; set; }

        /// <summary>DIAGNOSTIC: captured writer records for <see cref="WatchWriteOffset"/>, oldest first.</summary>
        public readonly System.Collections.Generic.List<string> WatchWriteLog
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: maximum records kept.</summary>
        public int WatchWriteMax { get; set; } = 24;

        /// <summary>
        /// DIAGNOSTIC: how many bytes on either side of <see cref="WatchWriteOffset"/> to record.
        /// </summary>
        /// <remarks>
        /// An exact-address watch that reports nothing is reporting about the ADDRESS, not about
        /// the traffic - it cannot tell "nobody wrote this cell" from "the offset is not what I
        /// think it is". Measured the hard way: this watch saw ONE write to 0x8DBA in a run where
        /// the ND-100-side probe recorded two stores of 0x8E to the same cell, each confirmed
        /// landed by a read-back. Widening turns that silence into data. [standoff 225]
        /// </remarks>
        public uint WatchWriteSpan { get; set; } = 4;

        /// <summary>DIAGNOSTIC: identity of this RAM, so a watch and a port-side probe can be
        /// compared for whether they are even talking about the same object.</summary>
        public int InstanceId => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        /// <summary>
        /// DIAGNOSTIC: arm the write watch by MACHINE address and let the bank fold it, instead of
        /// the caller working the offset out by hand.
        /// </summary>
        /// <param name="machineAddress">
        /// The physical address as the rest of the machine names it, e.g. <c>0x428DBA</c>.
        /// </param>
        /// <returns>
        /// The folded offset actually armed, so a caller can print it and see the fold.
        /// </returns>
        /// <remarks>
        /// <para><b>Why this exists - the fold is a MASK, not a subtraction</b></para>
        /// <see cref="MemoryBase.FilterAddress"/> is <c>address AND _addressBitsMask</c>, and the
        /// mask comes from <c>AutoSetAddressBits(length)</c>. The octobus 5MPM is created 8 MB long
        /// (<c>NDBusND500IF.DEFAULT_SHARED_MEMORY_SIZE</c>), so the mask is 23 bits, <c>0x7FFFFF</c>,
        /// and the cell at machine <c>0x428DBA</c> lives at offset <c>0x028DBA</c> - NOT at
        /// <c>0x428DBA - 0x420000 = 0x8DBA</c>. Those two agree only when the bank length happens to
        /// be a power of two that starts on its own boundary, which this one is not.
        ///
        /// Cost of getting it wrong (standoff 225-226): a watch armed on <c>0x8DBA</c> reported ONE
        /// write of <c>0x00</c> while the ND-100-side probe reported two stores of <c>0x8E</c> to
        /// the same cell, each read back. That looked like two instruments contradicting each other
        /// about the machine. They never disagreed - the watch was folded to a different cell, and
        /// its one hit was an unrelated address aliasing into <c>0x008DBA</c>. Arming by machine
        /// address removes the whole class of mistake.
        /// </remarks>
        public uint WatchWriteAtMachineAddress(uint machineAddress)
        {
            WatchWriteOffset = base.FilterAddress(machineAddress);
            return WatchWriteOffset;
        }

        /// <summary>
        /// When true, <see cref="NoteWatchedWrite"/> ignores writes of zero.
        /// </summary>
        /// <remarks>
        /// The log is capped by <see cref="WatchWriteMax"/> and each entry carries a full stack
        /// trace, so a cell that is zeroed in bulk fills the budget with clearing writes and
        /// truncates before the interesting one. Measured 2026-09-07 on a physical-segment-table
        /// entry: all 40 captured entries were `:= 0x00` from one memory-clear loop, and the
        /// question being asked was "who writes a NON-ZERO entry". A budget that runs out is
        /// indistinguishable from a value that never occurs, which is why this filter exists
        /// rather than simply a bigger cap.
        /// </remarks>
        public bool WatchWriteNonZeroOnly;

        private void NoteWatchedWrite(uint filteredAddress, byte value, string via)
        {
            if (WatchWriteOffset == 0) return;
            if (WatchWriteNonZeroOnly && value == 0) return;
            uint lo = WatchWriteOffset >= WatchWriteSpan ? WatchWriteOffset - WatchWriteSpan : 0;
            if (filteredAddress < lo || filteredAddress > WatchWriteOffset + WatchWriteSpan) return;
            if (WatchWriteLog.Count >= WatchWriteMax) return;
            // Stack only for the exact cell; neighbours are recorded as one line so a wide window
            // cannot blow the budget on context.
            string tail = filteredAddress == WatchWriteOffset
                ? "\n" + System.Environment.StackTrace
                : string.Empty;
            WatchWriteLog.Add($"[{via}] bank=#{InstanceId} offset 0x{filteredAddress:X6} := 0x{value:X2}" + tail);
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            NoteWatchedWrite(FilterAddress(address), value, "Write");
            base.Write(address, value);
        }

        /// <inheritdoc/>
        public override byte Exchange(uint address, byte value)
        {
            NoteWatchedWrite(FilterAddress(address), value, "Exchange");
            return base.Exchange(address, value);
        }
    }
}
