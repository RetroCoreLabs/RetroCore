//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The NCR89C105 (SLAVIO) chip-level address map: which access sizes each address range takes,
    /// and which ranges are reserved.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// NCR89C105 manual, the chip-level address map and the text under it: "Reads or writes of
    /// reserved addresses and accesses using a size that is not valid for the selected address
    /// range will result in an SBus error acknowledgement. Other accesses will result in either a
    /// byte or word acknowledgement, depending on the access." Table 6-9 says the same.
    /// <para><b>Decode</b></para>
    /// "SB_PA[v,w,x,y,z]=PA[24:20], and chip_sel_ = PA[27]": the chip sees PA[24:20] only, so each
    /// range is decoded in 1 MB steps. With the chip in SBus slot 4 the map runs from
    /// <c>0x70000000</c> (boot PROM) to <c>0x71FFFFFF</c>.
    /// <para><b>The map, by PA[24:20]</b></para>
    /// Ranges:
    ///  - 0x00 to 0x0F boot PROM: byte, halfword, word.
    ///  - 0x10 and 0x11 keyboard, mouse and serial ports (the two SCCs): byte.
    ///  - 0x12 TOD / NVRAM: byte, halfword, word.
    ///  - 0x13 generic port: byte.
    ///  - 0x14 floppy controller: byte.
    ///  - 0x15 to 0x17 reserved ("150 0000 -> 170 0000").
    ///  - 0x18 configuration register, 0x19 auxiliary registers, 0x1A diagnostic message
    ///    register, 0x1B modem register: byte.
    ///  - 0x1C reserved.
    ///  - 0x1D counter / timers: word (and doubleword, a two-word burst, to the user timer only).
    ///  - 0x1E interrupt controller and 0x1F system control / status: word.
    /// A doubleword is a burst on the SBus; "Burst accesses to the EPROM or any other address range
    /// other than the counter/timers will receive an error acknowledge."
    /// </remarks>
    public static class Ncr89C105AddressMap
    {
        /// <summary>
        /// The first physical address of the map with the chip in SBus slot 4.
        /// </summary>
        public const uint SlotFourBase = 0x7000_0000u;

        /// <summary>
        /// The size of the map: PA[24:20] decoded, 32 steps of 1 MB.
        /// </summary>
        public const uint MapSize = 0x0200_0000u;

        /// <summary>
        /// The User Timer Count Register, the only address that takes a two-word burst (PA[27:0]
        /// 1D0 0000, Table 6-25, with the chip in SBus slot 4).
        /// </summary>
        public const uint UserTimerCount = 0x71D0_0000u;

        // Allowed sizes per 1 MB step, bit n set when an access of 2^n bytes is allowed
        // (1 byte, 2 halfword, 4 word, 8 doubleword). 0 is a reserved range.
        private const byte B = 1, H = 2, W = 4, D = 8;

        private static readonly byte[] s_allowed =
        {
            // 0x00-0x0F boot PROM
            B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W,
            B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W, B | H | W,
            // 0x10, 0x11 SCCs; 0x12 TOD/NVRAM; 0x13 generic port; 0x14 floppy
            B, B, B | H | W, B, B,
            // 0x15-0x17 reserved
            0, 0, 0,
            // 0x18 configuration, 0x19 auxiliary, 0x1A diagnostic, 0x1B modem
            B, B, B, B,
            // 0x1C reserved
            0,
            // 0x1D counter/timers, 0x1E interrupt controller, 0x1F system control/status
            W | D, W, W,
        };

        /// <summary>
        /// What the 89C105 does with an access, by the map.
        /// </summary>
        public enum Response
        {
            /// <summary>
            /// The access is outside the map.
            /// </summary>
            NotInMap,

            /// <summary>
            /// A reserved range, or a size the range does not take: SBus error acknowledge.
            /// </summary>
            ErrorAcknowledge,

            /// <summary>
            /// A valid access: the device in the range answers with a byte or word acknowledge.
            /// </summary>
            Acknowledge,
        }

        /// <summary>
        /// Looks up an access in the map.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, with the chip in SBus slot 4.
        /// </param>
        /// <param name="sizeBytes">
        /// The access size: 1, 2, 4 or 8.
        /// </param>
        /// <returns>
        /// The 89C105's response.
        /// </returns>
        public static Response Classify(uint physicalAddress, int sizeBytes)
        {
            uint offset = physicalAddress - SlotFourBase;
            if (offset >= MapSize)
            {
                return Response.NotInMap;
            }
            byte allowed = s_allowed[(offset >> 20) & 0x1Fu];
            return (allowed & sizeBytes) != 0 && (sizeBytes & (sizeBytes - 1)) == 0
                ? Response.Acknowledge
                : Response.ErrorAcknowledge;
        }

        /// <summary>
        /// Looks up an access in the map, with the burst rule of the SBus interface text.
        /// </summary>
        /// <remarks>
        /// The map gives the counter/timers "W,D", but the text under it narrows the doubleword:
        /// "The counter/timers will accept two word burst accesses, but only to the User Timer
        /// Count Register, and only when configured to use the user timer mode of operation." The
        /// User Timer Count Register is the processor counter pair at PA[27:0] 1D0 0000 (MSW) and
        /// 1D0 0004 (LSW), Table 6-25; a burst starts at its first word.
        /// </remarks>
        /// <param name="physicalAddress">
        /// The physical address of the first byte, with the chip in SBus slot 4.
        /// </param>
        /// <param name="sizeBytes">
        /// The access size: 1, 2, 4 or 8.
        /// </param>
        /// <param name="userTimerMode">
        /// True when the processor counter is configured as the user timer (the Timer
        /// Configuration Register).
        /// </param>
        /// <returns>
        /// The 89C105's response.
        /// </returns>
        public static Response Classify(uint physicalAddress, int sizeBytes, bool userTimerMode)
        {
            Response response = Classify(physicalAddress, sizeBytes);
            if (response == Response.Acknowledge && sizeBytes == 8
                && (physicalAddress != UserTimerCount || !userTimerMode))
            {
                return Response.ErrorAcknowledge;
            }
            return response;
        }
    }
}
