//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// A channel command word (GA22-7000-4 "Channel Command Word", pages 210-211):
    /// command code bits 0-7, data address bits 8-31, flags bits 32-37, bits 38-39 zero,
    /// bits 40-47 ignored, count bits 48-63.
    /// </summary>
    public readonly struct S370Ccw
    {
        /// <summary>Flag bit 32: chain data.</summary>
        public const byte ChainData = 0x80;

        /// <summary>Flag bit 33: chain command.</summary>
        public const byte ChainCommand = 0x40;

        /// <summary>Flag bit 34: suppress length indication.</summary>
        public const byte SuppressLength = 0x20;

        /// <summary>Flag bit 35: skip (no data stored on a read).</summary>
        public const byte Skip = 0x10;

        /// <summary>Flag bit 36: program-controlled interruption.</summary>
        public const byte ProgramControlledInterruption = 0x08;

        /// <summary>Flag bit 37: indirect data addressing.</summary>
        public const byte IndirectData = 0x04;

        /// <summary>Bits 38-39, which must be zero except in a transfer in channel.</summary>
        public const byte ReservedFlags = 0x03;

        /// <summary>Build from the doubleword as it sits in storage.</summary>
        /// <param name="doubleword">Bits 0-63, bit 0 the most significant.</param>
        public S370Ccw(ulong doubleword)
        {
            Command = (byte)(doubleword >> 56);
            DataAddress = (uint)(doubleword >> 32) & 0x00FFFFFFu;
            Flags = (byte)(doubleword >> 24);
            Count = (ushort)doubleword;
        }

        /// <summary>Gets the command code.</summary>
        public byte Command { get; }

        /// <summary>Gets the 24-bit data address (absolute).</summary>
        public uint DataAddress { get; }

        /// <summary>Gets the flag byte (bits 32-39).</summary>
        public byte Flags { get; }

        /// <summary>Gets the byte count.</summary>
        public ushort Count { get; }

        /// <summary>
        /// Gets a value indicating whether this is TRANSFER IN CHANNEL: command code with low four
        /// bits 1000 (page 213).
        /// </summary>
        public bool IsTransferInChannel
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (Command & 0x0F) == 0x08;
        }

        /// <summary>Test one flag.</summary>
        /// <param name="flag">One of the flag constants.</param>
        /// <returns>True when set.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Has(byte flag) => (Flags & flag) != 0;
    }

    /// <summary>
    /// The channel address word at location 72 (GA22-7000-4 page 210): protection key bits
    /// 0-3, bits 4-7 zero, CCW address bits 8-31 on a doubleword boundary.
    /// </summary>
    public readonly struct S370Caw
    {
        /// <summary>Build from the word at location 72.</summary>
        /// <param name="word">The word.</param>
        public S370Caw(uint word)
        {
            Key = (int)(word >> 28);
            CcwAddress = word & 0x00FFFFFFu;
            ReservedBitsSet = (word & 0x0F000000u) != 0;
        }

        /// <summary>Gets the protection key for the whole channel program.</summary>
        public int Key { get; }

        /// <summary>Gets the address of the first CCW.</summary>
        public uint CcwAddress { get; }

        /// <summary>Gets a value indicating whether bits 4-7 are not zero (a program check).</summary>
        public bool ReservedBitsSet { get; }

        /// <summary>
        /// Gets a value indicating whether the CAW is well formed: bits 4-7 zero and the CCW
        /// address on a doubleword boundary. Otherwise SIO stores program check (page 210).
        /// </summary>
        public bool IsValid => !ReservedBitsSet && (CcwAddress & 7) == 0;
    }

    /// <summary>
    /// The channel status word stored at location 64 (GA22-7000-4 pages 227-228): key bits 0-3,
    /// logout pending bit 5, deferred condition code bits 6-7, CCW address + 8 bits 8-31, unit
    /// status 32-39, channel status 40-47, residual count 48-63.
    /// </summary>
    public static class S370Csw
    {
        /// <summary>Put the fields together as the doubleword stored at 64.</summary>
        /// <param name="key">Protection key, 0-15.</param>
        /// <param name="deferredConditionCode">Bits 6-7: 0 normal, 1 or 3 deferred (SIOF).</param>
        /// <param name="ccwAddressPlus8">Eight more than the address of the last CCW used.</param>
        /// <param name="unit">Unit status.</param>
        /// <param name="channel">Channel status.</param>
        /// <param name="residualCount">Bytes of the last CCW's count not used.</param>
        /// <returns>The CSW.</returns>
        public static ulong Build(int key, int deferredConditionCode, uint ccwAddressPlus8,
            S370UnitStatus unit, S370ChannelStatus channel, ushort residualCount)
        {
            ulong high = ((ulong)(uint)(key & 0xF) << 28) | ((ulong)(uint)(deferredConditionCode & 3) << 24)
                | (ccwAddressPlus8 & 0x00FFFFFFu);
            ulong low = ((ulong)(byte)unit << 24) | ((ulong)(byte)channel << 16) | residualCount;
            return (high << 32) | low;
        }
    }
}
