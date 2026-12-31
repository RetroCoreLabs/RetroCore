//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Canonical owner of a single memory space on an MMU-based machine
    /// (e.g. MC68K function-code spaces, SPARC ASIs, ND-100 PIL contexts).
    /// Replaces the parallel <c>_space*</c> arrays SystemBus used to maintain
    /// — every per-space concern (fast RAM/ROM ranges, the slow-path device
    /// mapper, the unmapped-access policy, the cold list of installed
    /// devices) is collected here so a future reader can answer "what is in
    /// this space?" by inspecting one object instead of five arrays at the
    /// same index.
    /// </summary>
    /// <remarks>
    /// <para><b>Read/write hot path lives HERE, not on SystemBus.</b> The
    /// <see cref="Read(uint)"/> / <see cref="Write(uint, byte)"/> methods
    /// are <c>[AggressiveInlining]</c>; SystemBus's <c>ReadPhysical</c> /
    /// <c>WritePhysical</c> are thin wrappers that delegate here and add the
    /// optional memory-streamer hook. After JIT, the produced machine code
    /// is identical to the legacy implementation — same one indirection,
    /// same fast-range scan, same fall-through to the slow-path mapper.</para>
    ///
    /// <para><b>16/32-bit fused fast paths share the same shape as the 8-bit
    /// scan.</b> <see cref="Read16"/> reuses the per-range loop with a
    /// straddle check, falling back to two <see cref="ReadSlow"/> calls;
    /// <see cref="Read32"/> is composed of two <see cref="Read16"/> calls.
    /// One scan body, three widths.</para>
    ///
    /// <para><b>Endianness</b> is supplied per-call by SystemBus (the
    /// machine-wide setting). Keeping endianness off MemorySpace avoids
    /// teaching every machine builder about it and lets a single bus host
    /// multiple endian conventions if the hardware ever requires it.</para>
    /// </remarks>
    public sealed class MemorySpace : IMemorySpace
    {
        /// <summary>Slot index this space occupies inside <see cref="SystemBus"/>'s <c>_spaces</c>. Used in the unmapped-handler callback and for diagnostics.</summary>
        public int Index { get; }

        /// <summary>Human-readable name (e.g. <c>"Control"</c>, <c>"OBIO"</c>, <c>"OBMEM"</c>). Plumbed from the machine's fluent builder; surfaces in <c>chip.list</c> and the DAP variable browser.</summary>
        public string Name { get; set; }

        /// <summary>Fast-path RAM/ROM ranges, scanned linearly on every access. Public field — hot path indexes it directly without a property accessor.</summary>
        public FastMemoryRange[] FastRanges;

        /// <summary>Live entry count in <see cref="FastRanges"/> (the backing array is grown by doubling, so length &gt; count is normal).</summary>
        public int FastRangeCount;

        /// <summary>
        /// Names of the fast ranges, index-parallel to <see cref="FastRanges"/>. Kept beside the
        /// array rather than inside <see cref="FastMemoryRange"/> so the hot-path struct stays free
        /// of a reference field; only the memory-map listing reads them.
        /// </summary>
        public string[] FastRangeNames;

        /// <summary>Slow-path device dispatcher — owns the <see cref="IMemoryDevice"/> list for this space. Used when no fast range claims the address.</summary>
        public MemoryMapper SlowMapper;

        /// <summary>Unmapped-access policy. Invoked when neither the fast ranges nor the slow mapper claim the address — may latch a cause register or throw (e.g. MC68K <c>BusErrorException</c>). May be null (default = silent return of <see cref="UnmappedDefault"/>).</summary>
        public UnmappedAccessCallback? UnmappedHandler;

        /// <summary>Byte returned from an unmapped read when no handler is installed or the handler returns normally. Default <c>0xFF</c> (bus-float convention).</summary>
        public byte UnmappedDefault;

        /// <summary>
        /// Wrong-width policy: invoked when a device refuses an access for its width (see
        /// <see cref="WrongWidthAccessCallback"/>). Null makes a refused access throw.
        /// </summary>
        public WrongWidthAccessCallback? WrongWidthHandler;

        /// <summary>
        /// Address decoder in front of the devices: asked before an access on the slow path
        /// reaches a device or the unmapped policy (see <see cref="AccessAdmissionCallback"/>).
        /// Null lets every access go on.
        /// </summary>
        public AccessAdmissionCallback? AdmissionCheck;

        /// <summary>
        /// Unmapped policy with the width of the access (see <see cref="UnmappedSizedAccessCallback"/>).
        /// </summary>
        /// <remarks>
        /// When set, it replaces <see cref="UnmappedHandler"/>: a 16- or 32-bit access whose first
        /// byte nothing answers is reported once, with its width, and is not split into bytes. A
        /// byte that nothing answers inside an access whose first byte is answered (a device that
        /// ends part way through the access) is reported as a 1-byte access.
        /// </remarks>
        public UnmappedSizedAccessCallback? UnmappedSizedHandler;

        /// <summary>Construct an empty space with no ranges, a fresh slow mapper, and the default 0xFF bus-float byte. Every space must be named — pass <c>"space N"</c> explicitly if there is no meaningful name.</summary>
        /// <param name="index">Slot index inside SystemBus's <c>_spaces</c>.</param>
        /// <param name="name">Human-readable name (required).</param>
        public MemorySpace(int index, string name)
        {
            Index = index;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            FastRanges = new FastMemoryRange[8];
            FastRangeNames = new string[8];
            FastRangeCount = 0;
            SlowMapper = new MemoryMapper();
            UnmappedHandler = null;
            UnmappedDefault = 0xFF;
        }

        // ── Install (cold path) ──────────────────────────────────────────

        /// <summary>Install a fast-path RAM/ROM region. Grows <see cref="FastRanges"/> on demand.</summary>
        /// <param name="startAddr">Inclusive low end of the mapped region.</param>
        /// <param name="endAddr">Inclusive high end.</param>
        /// <param name="data">Backing byte array.</param>
        /// <param name="isReadOnly">True for ROM (write path drops stores).</param>
        /// <param name="name">Diagnostic name written to the bus log.</param>
        /// <param name="memoryType">Architecture-specific memory type code (0 = generic).</param>
        public void InstallFastMemory(uint startAddr, uint endAddr, byte[] data, bool isReadOnly, string name, ushort memoryType = 0)
        {
            if (FastRangeCount >= FastRanges.Length)
            {
                Array.Resize(ref FastRanges, FastRanges.Length * 2);
                Array.Resize(ref FastRangeNames, FastRanges.Length);
            }

            uint regionSize = endAddr - startAddr + 1;
            uint addressMask = data.Length < regionSize ? (uint)(data.Length - 1) : 0xFFFFFFFF;

            FastRangeNames[FastRangeCount] = name ?? string.Empty;
            FastRanges[FastRangeCount++] = new FastMemoryRange(startAddr, endAddr, data, addressMask, isReadOnly, memoryType);

            RetroCore.Common.Logger.Log(
                "[SystemBus] Space " + Index + " (" + Name + "): Installed fast "
                + (isReadOnly ? "ROM" : "RAM") + " '" + name + "' at 0x" + startAddr.ToString("X6")
                + "-0x" + endAddr.ToString("X6") + " (" + data.Length + " bytes)",
                RetroCore.Common.Logger.LogLevel.Device);
        }

        /// <summary>
        /// Remove every fast-path range whose start address equals
        /// <paramref name="startAddr"/>, compacting <see cref="FastRanges"/>.
        /// </summary>
        /// <remarks>
        /// Cold path. Used to hot-swap a region installed at a fixed base — most
        /// notably a ROM that is replaced at runtime (e.g. the Atari ST
        /// <c>--rom=</c> switch installing a different OS image at the same TOS
        /// base). Without removal a second <see cref="InstallFastMemory"/> at the
        /// same base would merely APPEND a shadowed range: the linear scan in
        /// <see cref="Read(uint)"/> returns the FIRST match, so the original region
        /// would keep winning and the swap would be silently ignored. Matching by
        /// start address (not name) keeps the hot-path <see cref="FastMemoryRange"/>
        /// struct free of a string field.
        /// </remarks>
        /// <param name="startAddr">Start address of the range(s) to remove.</param>
        /// <returns>The number of ranges removed (0 when none matched).</returns>
        public int RemoveFastMemory(uint startAddr)
        {
            int removed = 0;
            int write = 0;
            for (int read = 0; read < FastRangeCount; read++)
            {
                if (FastRanges[read].StartAddress == startAddr)
                {
                    removed++;
                    continue;
                }
                if (write != read)
                {
                    FastRanges[write] = FastRanges[read];
                    FastRangeNames[write] = FastRangeNames[read];
                }
                write++;
            }
            FastRangeCount = write;
            return removed;
        }

        /// <summary>Set the unmapped-access policy in one shot.</summary>
        /// <param name="handler">Optional handler invoked before the default byte is returned (may throw).</param>
        /// <param name="defaultByte">Byte returned when the handler does not throw.</param>
        public void SetUnmappedPolicy(UnmappedAccessCallback? handler, byte defaultByte = 0xFF)
        {
            UnmappedHandler = handler;
            UnmappedDefault = defaultByte;
        }

        // ── 8-bit hot path ───────────────────────────────────────────────

        /// <summary>Read one byte from this space. Inlinable; folds into SystemBus.ReadPhysical at the call site.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <returns>The byte (or the unmapped default after the handler runs).</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte Read(uint address)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address - range.StartAddress <= range.EndAddress - range.StartAddress)
                {
                    return range.Data[(address - range.StartAddress) & range.AddressMask];
                }
            }
            return ReadSlow(address);
        }

        /// <summary>Slow-path read: try the mapper, then fall through to the unmapped policy. Kept out-of-line so the inlined hot path stays small.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <returns>The byte that the mapper claimed, or the unmapped default after the handler runs.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public byte ReadSlow(uint address)
        {
            if (AdmissionCheck != null && Refused(address, 1, isRead: true))
            {
                return UnmappedDefault;
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 1);
            if (device != null) return device.ReadByte(address);
            if (SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 1, isWrite: false))
            {
                ReportWrongWidth(address, 1, isRead: true);
                return UnmappedDefault;
            }
            return ReadSlowBytes(address);
        }

        /// <summary>One byte of a slow-path read whose width has been checked already.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <returns>The byte that the mapper claimed, or the unmapped default after the handler runs.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private byte ReadSlowBytes(uint address)
        {
            if (SlowMapper.TryRead(address, out byte value)) return value;
            UnmappedSizedAccessCallback? sized = UnmappedSizedHandler;
            if (sized != null)
            {
                sized(address, Index, 1, isRead: true);
                return UnmappedDefault;
            }
            UnmappedHandler?.Invoke(address, Index, isRead: true);
            return UnmappedDefault;
        }

        /// <summary>
        /// Reads one byte of this space for a debugger, without the side effects a read has.
        /// </summary>
        /// <remarks>
        /// Same lookup as <see cref="Read"/>, but a device behind the mapper is asked for its
        /// <c>PeekByte</c> (no status clear, no FIFO pop, no interrupt claim), and an address
        /// nobody claims returns <see cref="UnmappedDefault"/> without calling
        /// <see cref="UnmappedHandler"/>, which may latch a bus-error cause register or throw.
        /// </remarks>
        /// <param name="address">
        /// Post-MMU physical address.
        /// </param>
        /// <returns>
        /// The byte a read would return, or <see cref="UnmappedDefault"/> when nothing claims it.
        /// </returns>
        public byte Peek(uint address)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address - range.StartAddress <= range.EndAddress - range.StartAddress)
                {
                    return range.Data[(address - range.StartAddress) & range.AddressMask];
                }
            }
            return SlowMapper.TryPeek(address, out byte value) ? value : UnmappedDefault;
        }

        /// <summary>Write one byte to this space. Inlinable; folds into SystemBus.WritePhysical.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">Byte to store.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(uint address, byte value)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address - range.StartAddress <= range.EndAddress - range.StartAddress)
                {
                    if (!range.IsReadOnly) range.Data[(address - range.StartAddress) & range.AddressMask] = value;
                    return;
                }
            }
            WriteSlow(address, value);
        }

        /// <summary>Slow-path write: try the mapper, then the unmapped policy.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">Byte to store.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void WriteSlow(uint address, byte value)
        {
            if (AdmissionCheck != null && Refused(address, 1, isRead: false))
            {
                return;
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 1);
            if (device != null)
            {
                device.WriteByte(address, value);
                return;
            }
            if (SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 1, isWrite: true))
            {
                ReportWrongWidth(address, 1, isRead: false);
                return;
            }
            WriteSlowBytes(address, value);
        }

        /// <summary>One byte of a slow-path write whose width has been checked already.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">Byte to store.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteSlowBytes(uint address, byte value)
        {
            if (SlowMapper.TryWrite(address, value)) return;
            UnmappedSizedAccessCallback? sized = UnmappedSizedHandler;
            if (sized != null)
            {
                sized(address, Index, 1, isRead: false);
                return;
            }
            UnmappedHandler?.Invoke(address, Index, isRead: false);
        }

        /// <summary>
        /// Finds the memory of a run of addresses that lies in one range.
        /// </summary>
        /// <param name="address">
        /// The first address.
        /// </param>
        /// <param name="bytes">
        /// How many there are.
        /// </param>
        /// <param name="isWrite">
        /// True for a write, which needs RAM.
        /// </param>
        /// <param name="memory">
        /// The bytes of the range, when they are found.
        /// </param>
        /// <returns>
        /// <c>false</c> when they are in no range, in more than one, in a mirrored one, or in ROM for a write.
        /// </returns>
        internal bool TryFindLine(uint address, uint bytes, bool isWrite, out Span<byte> memory)
        {
            uint last = address + bytes - 1;
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (last < range.StartAddress || address > range.EndAddress) continue;
                // The first range that touches the line decides.
                if (address < range.StartAddress || last > range.EndAddress || range.AddressMask != 0xFFFF_FFFF || (isWrite && range.IsReadOnly)) break;
                memory = range.Data.AsSpan((int)(address - range.StartAddress), (int)bytes);
                return true;
            }
            memory = default;
            return false;
        }

        /// <summary>
        /// Who answers an address, in the words the listeners of the bus are told.
        /// </summary>
        /// <param name="address">
        /// The address in this space.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        /// <returns>
        /// "ram", "rom-dropped" for a write that ROM ignores, or "mapper" for a device and for nothing at all.
        /// </returns>
        internal string NameOfAnswer(uint address, bool isWrite)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address < range.StartAddress || address > range.EndAddress) continue;
                return isWrite && range.IsReadOnly ? "rom-dropped" : "ram";
            }
            return "mapper";
        }

        // ── 16/32-bit hot paths reuse the 8-bit primitives ───────────────

        // True when no decoder and no device can refuse an access for its width. A device that has all bytes of an
        // access then gets it at once; the checks for refused and unanswered accesses would find nothing.
        private bool HasNoRules => AdmissionCheck == null && !SlowMapper.HasWidthRules;

        // The device that gets a whole access at once because it has the page for itself and nobody wants to see or to
        // refuse the access; null sends the access the long way. The memory ranges must have been asked before.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private IMemoryDevice? OnlyDeviceAt(uint address, int widthBytes) =>
            AdmissionCheck == null ? SlowMapper.OnlyDeviceAt(address, widthBytes) : null;

        /// <summary>Try the fused 16-bit fast path — both bytes share one fast range. Falls back to two 8-bit reads when the access straddles ranges or hits the slow path.</summary>
        /// <param name="address">Post-MMU physical address of the high byte (big-endian) or low byte (little-endian).</param>
        /// <param name="bigEndian">True to assemble big-endian; false for little.</param>
        /// <returns>The 16-bit value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort Read16(uint address, bool bigEndian) => Read16Core(address, bigEndian, checkWidth: true);

        /// <summary>The 16-bit read; <paramref name="checkWidth"/> is false for a half of a 32-bit read whose width is checked already.</summary>
        /// <param name="address">Post-MMU physical address of the first byte.</param>
        /// <param name="bigEndian">True to assemble big-endian; false for little.</param>
        /// <param name="checkWidth">True to check the device's width rule for a 2-byte access.</param>
        /// <returns>The 16-bit value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ushort Read16Core(uint address, bool bigEndian, bool checkWidth)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address >= range.StartAddress && (address + 1) <= range.EndAddress)
                {
                    // Mask BOTH byte offsets independently so a 16-bit access
                    // straddling a mirror boundary wraps correctly instead of
                    // running off the end of the underlying data array. Without
                    // this, a 2 KB ROM (AddressMask = 0x7FF) mirrored in a 4 KB
                    // window crashes on a 16-bit read at the boundary
                    // (offset = 0x7FF, offset + 1 = 0x800 = OOB). With it, the
                    // second byte correctly reads data[0] just as two separate
                    // 8-bit Read calls would.
                    uint offset0 = (address - range.StartAddress) & range.AddressMask;
                    uint offset1 = (address + 1 - range.StartAddress) & range.AddressMask;
                    byte[] data = range.Data;
                    byte b0 = data[offset0];
                    byte b1 = data[offset1];
                    return bigEndian ? (ushort)((b0 << 8) | b1) : (ushort)((b1 << 8) | b0);
                }
            }
            IMemoryDevice? device = OnlyDeviceAt(address, 2);
            return device != null ? device.Read16(address, bigEndian) : ReadSplit16(address, bigEndian, checkWidth);
        }

        // A read that no memory range and no single device answers at once. A method of its own, and so for the three
        // below, to keep the ones above short: they run at every access.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private ushort ReadSplit16(uint address, bool bigEndian, bool checkWidth)
        {
            if (HasNoRules && SlowMapper.TryRead16(address, bigEndian, out ushort answer))
            {
                return answer;
            }
            if (checkWidth && AdmissionCheck != null && Refused(address, 2, isRead: true))
            {
                return (ushort)(UnmappedDefault * 0x0101);
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 2);
            if (device != null) return device.Read16(address, bigEndian);
            if (checkWidth && ReportedUnmapped(address, 2, isRead: true))
            {
                return (ushort)(UnmappedDefault * 0x0101);
            }
            if (checkWidth && SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 2, isWrite: false))
            {
                ReportWrongWidth(address, 2, isRead: true);
                return (ushort)(UnmappedDefault * 0x0101);
            }
            // One device answering both bytes gets the access in one call; anything else goes
            // byte by byte.
            if (SlowMapper.TryRead16(address, bigEndian, out ushort wide))
            {
                return wide;
            }
            byte s0 = ReadSlowBytes(address);
            byte s1 = ReadSlowBytes(address + 1);
            return bigEndian ? (ushort)((s0 << 8) | s1) : (ushort)((s1 << 8) | s0);
        }

        /// <summary>Fused 16-bit write. Falls back to two 8-bit writes when the access straddles ranges or hits the slow path.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">16-bit value to write.</param>
        /// <param name="bigEndian">Endianness selector.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write16(uint address, ushort value, bool bigEndian) => Write16Core(address, value, bigEndian, checkWidth: true);

        /// <summary>The 16-bit write; <paramref name="checkWidth"/> is false for a half of a 32-bit write whose width is checked already.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">16-bit value to write.</param>
        /// <param name="bigEndian">Endianness selector.</param>
        /// <param name="checkWidth">True to check the device's width rule for a 2-byte access.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Write16Core(uint address, ushort value, bool bigEndian, bool checkWidth)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address >= range.StartAddress && (address + 1) <= range.EndAddress)
                {
                    if (!range.IsReadOnly)
                    {
                        // Mask BOTH byte offsets independently — see Read16 for
                        // the mirror-straddle rationale. The second byte wraps
                        // to data[0] when the access straddles the mirror
                        // boundary instead of overrunning the underlying array.
                        uint offset0 = (address - range.StartAddress) & range.AddressMask;
                        uint offset1 = (address + 1 - range.StartAddress) & range.AddressMask;
                        byte[] data = range.Data;
                        if (bigEndian)
                        {
                            data[offset0] = (byte)(value >> 8);
                            data[offset1] = (byte)(value & 0xFF);
                        }
                        else
                        {
                            data[offset0] = (byte)(value & 0xFF);
                            data[offset1] = (byte)(value >> 8);
                        }
                    }
                    return;
                }
            }
            IMemoryDevice? device = OnlyDeviceAt(address, 2);
            if (device != null) device.Write16(address, value, bigEndian);
            else WriteSplit16(address, value, bigEndian, checkWidth);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteSplit16(uint address, ushort value, bool bigEndian, bool checkWidth)
        {
            if (HasNoRules && SlowMapper.TryWrite16(address, value, bigEndian))
            {
                return;
            }
            if (checkWidth && AdmissionCheck != null && Refused(address, 2, isRead: false))
            {
                return;
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 2);
            if (device != null)
            {
                device.Write16(address, value, bigEndian);
                return;
            }
            if (checkWidth && ReportedUnmapped(address, 2, isRead: false))
            {
                return;
            }
            if (checkWidth && SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 2, isWrite: true))
            {
                ReportWrongWidth(address, 2, isRead: false);
                return;
            }
            // As in Read16Core: one device answering both bytes gets the access in one call.
            if (SlowMapper.TryWrite16(address, value, bigEndian))
            {
                return;
            }
            if (bigEndian)
            {
                WriteSlowBytes(address, (byte)(value >> 8));
                WriteSlowBytes(address + 1, (byte)(value & 0xFF));
            }
            else
            {
                WriteSlowBytes(address, (byte)(value & 0xFF));
                WriteSlowBytes(address + 1, (byte)(value >> 8));
            }
        }

        /// <summary>32-bit read as two 16-bit reads. Endianness applies to the WORD ordering, not byte ordering inside each word.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="bigEndian">Endianness selector.</param>
        /// <returns>The 32-bit value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Read32(uint address, bool bigEndian)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (range.EndAddress - range.StartAddress >= 3 && address - range.StartAddress <= range.EndAddress - range.StartAddress - 3)
                {
                    // Each byte offset masked on its own, as in Read16: a mirrored ROM smaller
                    // than its window wraps to data[0] instead of running off the array.
                    byte[] data = range.Data;
                    uint b0 = data[(address - range.StartAddress) & range.AddressMask];
                    uint b1 = data[(address + 1 - range.StartAddress) & range.AddressMask];
                    uint b2 = data[(address + 2 - range.StartAddress) & range.AddressMask];
                    uint b3 = data[(address + 3 - range.StartAddress) & range.AddressMask];
                    return bigEndian ? (b0 << 24) | (b1 << 16) | (b2 << 8) | b3 : (b3 << 24) | (b2 << 16) | (b1 << 8) | b0;
                }
            }
            IMemoryDevice? device = OnlyDeviceAt(address, 4);
            return device != null && HasNoHalfInFastRange(address) ? device.Read32(address, bigEndian) : ReadSplit32(address, bigEndian);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private uint ReadSplit32(uint address, bool bigEndian)
        {
            if (HasNoRules && HasNoHalfInFastRange(address) && SlowMapper.TryRead32(address, bigEndian, out uint answer))
            {
                return answer;
            }
            // A 4-byte access that reaches a device is checked as one access of 4 bytes, before
            // it is split into halves (and the halves into bytes). So is an access nothing answers.
            if (AdmissionCheck != null && Refused(address, 4, isRead: true))
            {
                return UnmappedDefault * 0x0101_0101u;
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 4);
            if (device != null && HasNoHalfInFastRange(address)) return device.Read32(address, bigEndian);
            if (ReportedUnmapped(address, 4, isRead: true))
            {
                return UnmappedDefault * 0x0101_0101u;
            }
            if (SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 4, isWrite: false))
            {
                ReportWrongWidth(address, 4, isRead: true);
                return UnmappedDefault * 0x0101_0101u;
            }
            // One device answering all four bytes gets the access in one call, unless a half lies
            // in a RAM region (the halves below would read that half from the region).
            if (HasNoHalfInFastRange(address) && SlowMapper.TryRead32(address, bigEndian, out uint wide))
            {
                return wide;
            }
            ushort w0 = Read16Core(address, bigEndian, checkWidth: false);
            ushort w1 = Read16Core(address + 2, bigEndian, checkWidth: false);
            return bigEndian ? (uint)((w0 << 16) | w1) : (uint)((w1 << 16) | w0);
        }

        /// <summary>32-bit write as two 16-bit writes.</summary>
        /// <param name="address">Post-MMU physical address.</param>
        /// <param name="value">32-bit value to write.</param>
        /// <param name="bigEndian">Endianness selector.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write32(uint address, uint value, bool bigEndian)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (range.EndAddress - range.StartAddress >= 3 && address - range.StartAddress <= range.EndAddress - range.StartAddress - 3)
                {
                    if (!range.IsReadOnly)
                    {
                        byte[] data = range.Data;
                        if (bigEndian)
                        {
                            data[(address - range.StartAddress) & range.AddressMask] = (byte)(value >> 24);
                            data[(address + 1 - range.StartAddress) & range.AddressMask] = (byte)(value >> 16);
                            data[(address + 2 - range.StartAddress) & range.AddressMask] = (byte)(value >> 8);
                            data[(address + 3 - range.StartAddress) & range.AddressMask] = (byte)value;
                        }
                        else
                        {
                            data[(address - range.StartAddress) & range.AddressMask] = (byte)value;
                            data[(address + 1 - range.StartAddress) & range.AddressMask] = (byte)(value >> 8);
                            data[(address + 2 - range.StartAddress) & range.AddressMask] = (byte)(value >> 16);
                            data[(address + 3 - range.StartAddress) & range.AddressMask] = (byte)(value >> 24);
                        }
                    }
                    return;
                }
            }
            IMemoryDevice? device = OnlyDeviceAt(address, 4);
            if (device != null && HasNoHalfInFastRange(address)) device.Write32(address, value, bigEndian);
            else WriteSplit32(address, value, bigEndian);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteSplit32(uint address, uint value, bool bigEndian)
        {
            if (HasNoRules && HasNoHalfInFastRange(address) && SlowMapper.TryWrite32(address, value, bigEndian))
            {
                return;
            }
            // As in Read32: one 4-byte access, checked before it is split.
            if (AdmissionCheck != null && Refused(address, 4, isRead: false))
            {
                return;
            }
            IMemoryDevice? device = SlowMapper.OnlyDeviceAt(address, 4);
            if (device != null && HasNoHalfInFastRange(address))
            {
                device.Write32(address, value, bigEndian);
                return;
            }
            if (ReportedUnmapped(address, 4, isRead: false))
            {
                return;
            }
            if (SlowMapper.HasWidthRules && !SlowMapper.AdmitsWidth(address, 4, isWrite: true))
            {
                ReportWrongWidth(address, 4, isRead: false);
                return;
            }
            // As in Read32.
            if (HasNoHalfInFastRange(address) && SlowMapper.TryWrite32(address, value, bigEndian))
            {
                return;
            }
            if (bigEndian)
            {
                Write16Core(address, (ushort)(value >> 16), true, checkWidth: false);
                Write16Core(address + 2, (ushort)(value & 0xFFFF), true, checkWidth: false);
            }
            else
            {
                Write16Core(address, (ushort)(value & 0xFFFF), false, checkWidth: false);
                Write16Core(address + 2, (ushort)(value >> 16), false, checkWidth: false);
            }
        }

        /// <summary>
        /// Ask <see cref="AdmissionCheck"/> about an access, and report a refusal to
        /// <see cref="WrongWidthHandler"/>.
        /// </summary>
        /// <param name="address">Post-MMU physical address of the first byte.</param>
        /// <param name="widthBytes">The width of the access.</param>
        /// <param name="isRead">True for a read.</param>
        /// <returns>True when the access is refused; no byte of it may move.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Refused(uint address, int widthBytes, bool isRead)
        {
            if (AdmissionCheck!(address, Index, widthBytes, isRead))
            {
                return false;
            }
            ReportWrongWidth(address, widthBytes, isRead);
            return true;
        }

        /// <summary>
        /// Report an access a device refused for its width to <see cref="WrongWidthHandler"/>.
        /// </summary>
        /// <param name="address">Post-MMU physical address of the first byte.</param>
        /// <param name="widthBytes">The width of the access.</param>
        /// <param name="isRead">True for a read.</param>
        /// <exception cref="InvalidOperationException">
        /// The space has no <see cref="WrongWidthHandler"/>.
        /// </exception>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReportWrongWidth(uint address, int widthBytes, bool isRead)
        {
            WrongWidthAccessCallback? handler = WrongWidthHandler;
            if (handler == null)
            {
                throw new InvalidOperationException(
                    $"Memory space '{Name}': a {widthBytes}-byte {(isRead ? "read" : "write")} at 0x{address:X8} is refused " +
                    "(a device's register access-width rule, or the AdmissionCheck decoder), and the space has no WrongWidthHandler to report it to.");
            }
            handler(address, Index, widthBytes, isRead);
        }

        /// <summary>
        /// Report a 2- or 4-byte access whose first byte nothing answers to <see cref="UnmappedSizedHandler"/>.
        /// </summary>
        /// <param name="address">Post-MMU physical address of the first byte.</param>
        /// <param name="widthBytes">The width of the access.</param>
        /// <param name="isRead">True for a read.</param>
        /// <returns>
        /// True when the access was reported and must not go on; false when no sized handler is
        /// set or something answers the first byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ReportedUnmapped(uint address, int widthBytes, bool isRead)
        {
            UnmappedSizedAccessCallback? sized = UnmappedSizedHandler;
            if (sized == null || IsAddressMapped(address))
            {
                return false;
            }
            sized(address, Index, widthBytes, isRead);
            return true;
        }

        // Whether a long that no memory range holds whole has no half in one either.
        private bool HasNoHalfInFastRange(uint address) =>
            FastRangeCount == 0 || (!HalfInFastRange(address) && !HalfInFastRange(address + 2));

        /// <summary>
        /// True when both bytes at <paramref name="address"/> lie in one RAM region: the test
        /// <see cref="Read16Core"/> and <see cref="Write16Core"/> use to take a 2-byte access
        /// from the region instead of the devices.
        /// </summary>
        /// <param name="address">Post-MMU physical address of the first byte.</param>
        /// <returns>True when a 2-byte access there goes to a RAM region.</returns>
        private bool HalfInFastRange(uint address)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address >= range.StartAddress && (address + 1) <= range.EndAddress)
                {
                    return true;
                }
            }
            return false;
        }

        // ── Queries ──────────────────────────────────────────────────────

        /// <summary>True when this space contains <paramref name="address"/> in any fast range or any installed device.</summary>
        /// <param name="address">Address to test.</param>
        /// <returns>True when the address would resolve.</returns>
        public bool IsAddressMapped(uint address)
        {
            for (int i = 0; i < FastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref FastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress) return true;
            }
            return SlowMapper.HasDeviceAt(address);
        }

        /// <summary>Snapshot of the devices currently installed in this space, in registration order. Used by <c>chip.list</c> to label each chip with its space.</summary>
        /// <returns>The slow-path mapper's device list.</returns>
        public IReadOnlyList<IMemoryDevice> GetDevices() => SlowMapper.GetDevices();
    }
}
