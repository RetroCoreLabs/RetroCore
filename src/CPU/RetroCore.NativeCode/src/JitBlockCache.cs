//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// The blocks a CPU has started on: one entry per slot, found by guest PC, replaced when
    /// another PC lands in the same slot.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A CPU looks its PC up with <see cref="Slot"/> before running anything. An entry that does
    /// not hold the PC under the CPU's two key words is started over for it
    /// (<see cref="Start"/>); an entry with no code counts the entry and gets code once it has been
    /// entered <see cref="Threshold"/> times, so only hot code is translated.
    /// </para>
    /// <para>
    /// Changed guest code is caught by a copy of the guest bytes each block was made from
    /// (<see cref="Keep"/>), compared with the guest memory on every entry (<see cref="Matches"/>):
    /// a block whose bytes changed is started over.
    /// </para>
    /// <para>
    /// Replacing an entry does not free its code or its byte copy: both stay until the
    /// <see cref="ExecutableMemory"/> is cleared, which must clear this cache too
    /// (<see cref="Clear"/>).
    /// </para>
    /// <para>
    /// Generated code reads the entries too: a block that leaves for a guest PC looks up that
    /// PC's entry at <see cref="SlotAddress"/> and jumps to its <see cref="JitBlock.ChainEntry"/>
    /// when the entry holds the PC under the same two key words (<see cref="X64Block.ChainTo"/>).
    /// The entries are therefore kept in an array the garbage collector never moves.
    /// </para>
    /// </remarks>
    public sealed class JitBlockCache
    {
        // The entries, set after set: way w of set s is _blocks[(s << _wayShift) + w], so a set's
        // ways lie side by side (four 64-byte entries in one 256-byte stretch) and way 0 is where
        // Slot and generated code find it. Until 2026-11-02 the ways were laid out way after way
        // (way w of set s at w * sets + s), so a lookup that went past way 0 read entries 4 MiB
        // apart, each in another memory page.
        private readonly JitBlock[] _blocks;
        private readonly int _mask;
        private readonly int _ways;
        private readonly int _wayShift;
        private readonly byte[] _bytes;
        private int _bytesUsed;

        /// <summary>
        /// The size of the byte store for the guest code copies when none is given: 4 MiB.
        /// </summary>
        public const int DefaultGuestBytes = 4 * 1024 * 1024;

        /// <summary>The byte offset of <see cref="JitBlock.Pc"/> in an entry.</summary>
        public static readonly int PcOffset = FieldOffset(0);

        /// <summary>The byte offset of <see cref="JitBlock.Context"/> in an entry.</summary>
        public static readonly int ContextOffset = FieldOffset(1);

        /// <summary>The byte offset of <see cref="JitBlock.AddressSpace"/> in an entry.</summary>
        public static readonly int AddressSpaceOffset = FieldOffset(2);

        /// <summary>The byte offset of <see cref="JitBlock.ChainEntry"/> in an entry.</summary>
        public static readonly int ChainEntryOffset = FieldOffset(3);

        /// <summary>
        /// An entry is 1 &lt;&lt; this many bytes (64), so generated code finds a slot with a shift.
        /// </summary>
        public static readonly int EntryShift = EntryShiftOf(Unsafe.SizeOf<JitBlock>());

        /// <summary>
        /// An empty cache of <paramref name="slots"/> sets of <paramref name="ways"/> entries each.
        /// </summary>
        /// <param name="slots">
        /// How many sets; a power of two. A PC picks its set; <see cref="Slot"/> is the set's
        /// first entry.
        /// </param>
        /// <param name="guestBytes">
        /// The size of the store for the copies of the guest bytes the blocks were made from.
        /// </param>
        /// <param name="ways">
        /// How many blocks one set holds; a power of two. With more than one, blocks for one PC with
        /// different guest bytes (two processes with different code at one virtual address) and
        /// blocks for PCs that share a set live side by side (<see cref="Lookup"/>).
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="slots"/> or <paramref name="ways"/> is not a positive power of two, or
        /// <paramref name="guestBytes"/> is not positive.
        /// </exception>
        public JitBlockCache(int slots, int guestBytes = DefaultGuestBytes, int ways = 1)
        {
            if (slots <= 0 || (slots & (slots - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(slots), slots, "must be a positive power of two");
            if (guestBytes <= 0) throw new ArgumentOutOfRangeException(nameof(guestBytes), guestBytes, "must be positive");
            if (ways <= 0 || (ways & (ways - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(ways), ways, "must be a positive power of two");
            // Pinned: generated code holds the addresses of entries (SlotAddress).
            _blocks = GC.AllocateArray<JitBlock>(checked(slots * ways), pinned: true);
            _mask = slots - 1;
            _ways = ways;
            _wayShift = System.Numerics.BitOperations.Log2((uint)ways);
            _bytes = new byte[guestBytes];
        }

        /// <summary>
        /// How often a start PC must be entered before its block gets code; at least 1.
        /// </summary>
        public uint Threshold { get; set; } = 1000;

        /// <summary>
        /// How many times the cache was emptied.
        /// </summary>
        public long Clears { get; private set; }

        /// <summary>
        /// How many blocks with code <see cref="Lookup"/> pushed out of a full set.
        /// </summary>
        public long Evictions { get; private set; }

        /// <summary>
        /// How many times <see cref="Lookup"/> found a block with code for the PC under the key
        /// words whose guest bytes were not the ones at the PC now.
        /// </summary>
        public long Mismatches { get; private set; }

        /// <summary>
        /// How many times <see cref="Lookup"/> started a new block in an entry that had no code
        /// but had been entered (it was counting towards <see cref="Threshold"/>), so that count
        /// was lost.
        /// </summary>
        public long CountsLost { get; private set; }

        /// <summary>
        /// The entries counted by the blocks <see cref="CountsLost"/> counts, all together.
        /// </summary>
        public long EntriesLost { get; private set; }

        /// <summary>
        /// The entries, for measurements.
        /// </summary>
        public ReadOnlySpan<JitBlock> Blocks => _blocks;

        /// <summary>
        /// The host address of entry 0, for generated code that finds a slot at run time
        /// (<see cref="X64Block.ChainIndirect"/>); the entry of PC p is at
        /// <c>Address + (((p &gt;&gt; 1) &amp; SlotMask) &lt;&lt; SlotShift)</c>. It stays the same
        /// for the life of the cache.
        /// </summary>
        public unsafe nint Address => (nint)Unsafe.AsPointer(ref _blocks[0]);

        /// <summary>
        /// The mask that turns a PC shifted right by one into its slot.
        /// </summary>
        public int SlotMask => _mask;

        /// <summary>
        /// A set is 1 &lt;&lt; this many bytes: <see cref="EntryShift"/> plus log2 of the ways, so
        /// generated code finds a set's first entry (<see cref="Slot"/>) with a shift.
        /// </summary>
        public int SlotShift => EntryShift + _wayShift;

        /// <summary>
        /// Starts <paramref name="block"/> over for <paramref name="pc"/> under the two key words,
        /// with no code and no entries.
        /// </summary>
        /// <param name="block">The entry, from <see cref="Slot"/>.</param>
        /// <param name="pc">The guest PC.</param>
        /// <param name="context">The CPU's mode word.</param>
        /// <param name="addressSpace">The CPU's address-space word.</param>
        public static void Start(ref JitBlock block, ulong pc, ulong context, ulong addressSpace)
        {
            block.Pc = pc;
            block.Context = context;
            block.AddressSpace = addressSpace;
            block.Code = 0;
            block.ChainEntry = 0;
            block.Entries = 0;
            block.Used = true;
            block.FirstByte = 0;
            block.ByteCount = 0;
            block.Instructions = 0;
            block.FirstSegment = 0;
        }

        /// <summary>
        /// The entry the block starting at <paramref name="pc"/> lives in.
        /// </summary>
        /// <param name="pc">
        /// The guest PC. Bit 0 is not used: no CPU this serves starts code at an odd address.
        /// </param>
        /// <returns>
        /// The entry; check it with <see cref="JitBlock.Holds"/>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref JitBlock Slot(ulong pc) => ref _blocks[((int)(pc >> 1) & _mask) << _wayShift];

        /// <summary>
        /// The block for <paramref name="pc"/> under the two key words whose code was made from
        /// <paramref name="guest"/>, moved to the front of its set (<see cref="Slot"/>), where
        /// generated code and later calls find it.
        /// </summary>
        /// <remarks>
        /// A block with code whose guest bytes match is taken first; else a block for the PC with
        /// no code yet, which keeps counting its entries; else a new block is started for the PC
        /// (<see cref="Start"/>) in the set's least recently used entry with no code, or, when
        /// every entry has code, in its least recently used entry. A block whose
        /// bytes do not match is kept: it may be another address space's code at the same PC.
        /// </remarks>
        /// <param name="pc">The guest PC.</param>
        /// <param name="context">The CPU's mode word.</param>
        /// <param name="addressSpace">The CPU's address-space word.</param>
        /// <param name="guest">
        /// The guest memory from <paramref name="pc"/>; it may run on past the block.
        /// </param>
        /// <returns>
        /// The set's first entry, now holding the block.
        /// </returns>
        public ref JitBlock Lookup(ulong pc, ulong context, ulong addressSpace, ReadOnlySpan<byte> guest)
        {
            int set = ((int)(pc >> 1) & _mask) << _wayShift;
            ref JitBlock front = ref _blocks[set];
            if (front.Holds(pc, context, addressSpace) && front.Code != 0 && Matches(in front, guest)) return ref front;

            // A block with matching code anywhere in the set, then one with no code yet.
            int found = -1;
            int empty = -1;
            for (int w = 0; w < _ways; w++)
            {
                ref JitBlock b = ref _blocks[set + w];
                if (!b.Holds(pc, context, addressSpace)) continue;
                if (b.Code == 0)
                {
                    if (empty < 0) empty = w;
                }
                else if (Matches(in b, guest))
                {
                    found = w;
                    break;
                }
                else
                {
                    Mismatches++;
                }
            }
            if (found < 0) found = empty;
            if (found >= 0)
            {
                MoveToFront(set, found);
                return ref front;
            }

            // A new block. It takes the least recently used entry with no code (a start that has not
            // got hot yet, or an empty one), so a start entered once does not push code out; only
            // when every entry has code does the least recently used of them go.
            int victim = _ways - 1;
            for (int w = _ways - 1; w >= 0; w--)
            {
                if (_blocks[set + w].Code == 0)
                {
                    victim = w;
                    break;
                }
            }
            ref JitBlock taken = ref _blocks[set + victim];
            if (taken.Code != 0) Evictions++;
            else if (taken.Used && taken.Entries != 0)
            {
                CountsLost++;
                EntriesLost += taken.Entries;
            }
            MoveToFront(set, victim);
            Start(ref front, pc, context, addressSpace);
            return ref front;
        }

        /// <summary>
        /// The host address of the entry the block starting at <paramref name="pc"/> lives in, for
        /// generated code to read; it stays the same for the life of the cache.
        /// </summary>
        /// <param name="pc">The guest PC.</param>
        /// <returns>The address of the entry <see cref="Slot"/> returns.</returns>
        public unsafe nint SlotAddress(ulong pc) => (nint)Unsafe.AsPointer(ref Slot(pc));

        /// <summary>
        /// Counts one entry into a block that has no code yet.
        /// </summary>
        /// <remarks>
        /// The count lives in the entry, so a start whose entry another start takes before it gets
        /// code starts counting again from 0 when it comes back (<see cref="CountsLost"/>). Keeping
        /// those counts apart from the entries was tried and measured 2026-11-02 over 40 billion
        /// desktop-boot instructions (threshold 1000): it did not reduce the lookups that find a
        /// block not hot yet (415 million against 394 million), because a block whose code is
        /// pushed out of a full set was then made again on its very next entry; 4 to 8 times as
        /// many blocks were made from the 10th billion on, and the run was slower. Counted in
        /// the entry, a block pushed out must get hot again first.
        /// </remarks>
        /// <param name="block">The entry, holding the PC.</param>
        /// <returns>
        /// True when the block has now been entered <see cref="Threshold"/> times and should get code.
        /// </returns>
        public bool Enter(ref JitBlock block)
        {
            if (block.Entries < uint.MaxValue) block.Entries++;
            return block.Entries >= Threshold;
        }

        /// <summary>
        /// Keeps a copy of the guest bytes <paramref name="block"/>'s code was made from.
        /// </summary>
        /// <param name="block">The entry.</param>
        /// <param name="guest">The guest bytes, from the block's start.</param>
        /// <returns>
        /// False when the byte store has no room left; then clear the cache (and the code) and
        /// make the block again.
        /// </returns>
        public bool Keep(ref JitBlock block, ReadOnlySpan<byte> guest)
        {
            if (guest.Length > _bytes.Length - _bytesUsed) return false;
            guest.CopyTo(_bytes.AsSpan(_bytesUsed));
            block.FirstByte = _bytesUsed;
            block.ByteCount = guest.Length;
            _bytesUsed += guest.Length;
            return true;
        }

        /// <summary>
        /// True when the guest bytes at the block's start are still the ones its code was made from.
        /// </summary>
        /// <param name="block">The entry.</param>
        /// <param name="guest">
        /// The guest memory from the block's start; it may run on past the block.
        /// </param>
        /// <returns>
        /// True when the first <see cref="JitBlock.ByteCount"/> bytes of <paramref name="guest"/>
        /// are the copy.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(in JitBlock block, ReadOnlySpan<byte> guest)
            => guest.Length >= block.ByteCount
               && _bytes.AsSpan(block.FirstByte, block.ByteCount).SequenceEqual(guest.Slice(0, block.ByteCount));

        /// <summary>
        /// Empties every entry and the byte store.
        /// </summary>
        public void Clear()
        {
            Array.Clear(_blocks);
            _bytesUsed = 0;
            Clears++;
        }

        // Moves way `way` of the set (set is the index of its way 0) to way 0, the ways before it
        // one back each.
        private void MoveToFront(int set, int way)
        {
            if (way == 0) return;
            JitBlock moved = _blocks[set + way];
            for (int w = way; w > 0; w--) _blocks[set + w] = _blocks[set + w - 1];
            _blocks[set] = moved;
        }

        // log2 of the entry size, which must be a power of two for generated code's shift.
        private static int EntryShiftOf(int bytes)
        {
            if ((bytes & (bytes - 1)) != 0) throw new InvalidOperationException($"a JitBlock is {bytes} bytes, not a power of two");
            return System.Numerics.BitOperations.Log2((uint)bytes);
        }

        // The byte offset in a JitBlock of Pc (which 0), Context (1), AddressSpace (2) or
        // ChainEntry (3).
        private static int FieldOffset(int which)
        {
            JitBlock probe = default;
            ref byte start = ref Unsafe.As<JitBlock, byte>(ref probe);
            if (which == 0) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.Pc));
            if (which == 1) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.Context));
            if (which == 2) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.AddressSpace));
            return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<nint, byte>(ref probe.ChainEntry));
        }
    }
}
