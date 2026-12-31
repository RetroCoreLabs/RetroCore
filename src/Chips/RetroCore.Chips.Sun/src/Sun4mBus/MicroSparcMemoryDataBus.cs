//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The 64-bit memory data bus of the microSPARC: what each byte lane last carried, when that is known.
    /// </summary>
    /// <remarks>
    /// <para><b>Why it exists</b></para>
    /// TMS390S10 section 7.0.2.2 says a read from an empty bank completes with an unknown result.
    /// No DRAM drives the data lines on such a read, so this model returns what the lines last
    /// carried. That choice was made by Ronny on 2026-10-29. It rests on reading the boot PROM: its
    /// sizing code (lx.bin 0x70007A54) stores 0 into the bank just before it reads the bank back,
    /// which only makes sense if that 0 is what an empty bank returns. The manual does not say so.
    /// <para><b>Who drives it</b></para>
    /// Every memory operation of Table 7.1 goes through <see cref="MicroSparcMemorySystem"/>, which
    /// drives the lanes it moves: an 8-byte read or a cache fill drives all eight, a word write or a
    /// read-modify-write drives the four lanes of its word. The table does not say what the other
    /// word of the bus carries during a word operation, so those four lanes become unknown.
    /// <para><b>Unknown lanes</b></para>
    /// A lane is unknown at reset and after any operation that may have driven it with a value this
    /// model does not have. Reading an unknown lane throws: the model never makes up a value.
    /// <para><b>Lanes</b></para>
    /// Table 13: PA bit 2 picks the upper or lower word of the 64-bit bus, so a lane is PA bits 2:0.
    /// </remarks>
    public sealed class MicroSparcMemoryDataBus
    {
        // The eight lanes as one doubleword, lane 0 in the high byte.
        private ulong _lanes;

        // Bit n set: lane n is known.
        private byte _known;

        private const int LaneCount = 8;
        private const byte AllLanes = 0xFF;

        /// <summary>
        /// Creates the bus with every lane unknown.
        /// </summary>
        public MicroSparcMemoryDataBus()
        {
            Reset();
        }

        /// <summary>
        /// True while the reads made are the two words of 64-bit cycles, which drive all eight
        /// lanes: <see cref="ForgetOtherWord"/> then does nothing.
        /// </summary>
        /// <remarks>
        /// The microSPARC-II fills a cache line with "4 longword (64bit) read cycles" or 2 of them
        /// (microSPARC-II User's Manual, Table 46, page 142). Its machine reads such a line one word
        /// at a time and sets this for the length of the fill.
        /// </remarks>
        public bool LongwordCycles { get; set; }

        /// <summary>
        /// Makes every lane unknown.
        /// </summary>
        public void Reset()
        {
            _lanes = 0;
            _known = 0;
        }

        /// <summary>
        /// Records a byte carried on its lane.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address of the byte; bits 2:0 pick the lane.
        /// </param>
        /// <param name="value">
        /// The byte on the lane.
        /// </param>
        public void Drive(uint physicalAddress, byte value)
        {
            int lane = (int)(physicalAddress & (LaneCount - 1));
            int shift = 8 * (LaneCount - 1 - lane);
            _lanes = (_lanes & ~(0xFFul << shift)) | ((ulong)value << shift);
            _known |= (byte)(1 << lane);
        }

        /// <summary>
        /// Records a byte carried on its lane and on the same lane of the other word.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address of the byte; bits 1:0 pick the two lanes.
        /// </param>
        /// <param name="value">
        /// The byte on the lanes.
        /// </param>
        /// <remarks>
        /// The same as two calls of <see cref="Drive"/>. The microSPARC-II puts the word of a store on both halves of the
        /// bus (microSPARC-II User's Manual, page 128).
        /// </remarks>
        public void DriveOnBothWords(uint physicalAddress, byte value)
        {
            const ulong lastLaneOfBoth = 0x0000_0001_0000_0001ul;
            int lane = (int)(physicalAddress & 3u);
            int shift = 8 * (3 - lane);
            _lanes = (_lanes & ~((lastLaneOfBoth * 0xFF) << shift)) | ((lastLaneOfBoth * value) << shift);
            _known |= (byte)(0x11 << lane);
        }

        /// <summary>
        /// Records the four bytes of a word on its lanes and leaves the other word's lanes as they are.
        /// </summary>
        /// <param name="physicalAddress">
        /// An address in the word; bit 2 picks its four lanes.
        /// </param>
        /// <param name="value">
        /// The word; its high byte has the lowest address.
        /// </param>
        /// <remarks>
        /// The same as four calls of <see cref="Drive"/>.
        /// </remarks>
        public void DriveWord(uint physicalAddress, uint value)
        {
            int first = (int)(physicalAddress & 4u);
            int shift = 32 - (8 * first);
            _lanes = (_lanes & ~(0xFFFF_FFFFul << shift)) | ((ulong)value << shift);
            _known |= (byte)(0x0F << first);
        }

        /// <summary>
        /// Records the eight bytes of one doubleword carried on all eight lanes.
        /// </summary>
        /// <param name="value">
        /// The eight bytes; the high one is lane 0 (PA bits 2:0 = 0).
        /// </param>
        /// <remarks>
        /// The same as eight calls of <see cref="Drive"/>, one per lane, for an 8-byte read or a
        /// cache fill doubleword.
        /// </remarks>
        public void DriveDoubleword(ulong value)
        {
            _lanes = value;
            _known = AllLanes;
        }

        /// <summary>
        /// Records the four bytes of a word operation and makes the other word's lanes unknown.
        /// </summary>
        /// <param name="physicalAddress">
        /// An address in the word; bit 2 picks its four lanes.
        /// </param>
        /// <param name="value">
        /// The word; its high byte has the lowest address.
        /// </param>
        /// <remarks>
        /// The same as four calls of <see cref="Drive"/> and one of <see cref="ForgetOtherWord"/>.
        /// </remarks>
        public void DriveOnlyWord(uint physicalAddress, uint value)
        {
            // The word on both halves. The lanes of the other one are unknown, so what they hold is never read as a byte.
            _lanes = ((ulong)value << 32) | value;
            _known = (byte)(0x0F << (int)(physicalAddress & 4u));
        }

        /// <summary>
        /// Makes the four lanes of the other word of the bus unknown.
        /// </summary>
        /// <param name="physicalAddress">
        /// An address in the word the operation moves; bit 2 picks it.
        /// </param>
        /// <remarks>
        /// For a word operation of Table 7.1, which says nothing about the other half of the bus.
        /// </remarks>
        public void ForgetOtherWord(uint physicalAddress)
        {
            if (LongwordCycles)
            {
                return;
            }
            // The four lanes of the other word: lanes 4-7 for a word at PA bit 2 = 0, lanes 0-3 otherwise.
            int other = (int)(~physicalAddress & 4u);
            _known &= (byte)~(0x0F << other);
        }

        /// <summary>
        /// Gives the byte a lane holds, when it is known.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address read; bits 2:0 pick the lane.
        /// </param>
        /// <param name="value">
        /// The byte on the lane, or 0 when it is not known.
        /// </param>
        /// <returns>
        /// True when the lane is known.
        /// </returns>
        public bool TryReadHeld(uint physicalAddress, out byte value)
        {
            int lane = (int)(physicalAddress & (LaneCount - 1));
            bool known = (_known & (1 << lane)) != 0;
            value = known ? (byte)(_lanes >> (8 * (LaneCount - 1 - lane))) : (byte)0;
            return known;
        }

        /// <summary>
        /// Returns the byte still held on a lane.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address read; bits 2:0 pick the lane.
        /// </param>
        /// <param name="who">
        /// The bank name for the error text.
        /// </param>
        /// <returns>
        /// The byte last carried on the lane.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The lane is unknown.
        /// </exception>
        public byte ReadHeld(uint physicalAddress, string who)
        {
            if (!TryReadHeld(physicalAddress, out byte value))
            {
                throw new NotSupportedException(
                    $"{who}: read from empty DRAM bank at PA 0x{physicalAddress:X8}, and what this byte lane of the memory data bus last carried is not known. " +
                    "TMS390S10 section 7.0.2.2: the result of an empty-bank read is unknown; this model returns the held lane only when it knows it.");
            }
            return value;
        }
    }
}
