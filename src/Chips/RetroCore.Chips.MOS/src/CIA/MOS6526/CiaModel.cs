//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The versions of the chip. The text on the case does not tell reliably which one it is.
    /// </summary>
    public enum DeviceType
    {
        /// <summary>
        /// The first 6526: the interrupt pin follows its source by one clock.
        /// </summary>
        CIA6526R1 = 0,

        /// <summary>
        /// The 6526A and the 8521: the interrupt pin goes low together with the flag.
        /// </summary>
        CIA6526R2 = 1,

        /// <summary>
        /// The 8520 of the Amiga and the 1581: a counter of 24 bits in place of the time of day.
        /// </summary>
        CIA8520 = 2,
    }

    /// <summary>
    /// Everything in which the versions of the chip differ, one row for each difference.
    /// </summary>
    internal sealed class CiaModel
    {
        //                                              6526    6526A, 8521   8520
        // Interrupt pin after the flag                1 clock    at once    at once   irqdelay, cia-timer (test programs)
        // Interrupt sources are held back one clock     no         no         yes     8520 study, section 10
        // Flags still show in the clock after a read    no         yes        yes     dd0dtest (test programs)
        // Early read hides the flag of timer B          yes        no         no      cia-timer; Transactor, February 1989
        // High byte starts a one-shot timer             no         no         yes     8520 specification 1.5.7
        // Clocks from port B access to PC pulse         1          1          3       8520 specification 1.5.2
        // Registers 8 to B                              time       time       counter 8520 specification 1.5.10
        // Control A bit 7, 50 or 60 Hz                  yes        yes        no      8520 study, section 7a
        // Port A: a high output can be pulled low       yes        yes        no      ciaports; 8520 specification 1.5.1
        // Port B: a high output can be pulled low       no         no         yes     the same
        //
        // "Test programs" are those of the C64, recorded on real machines. The studies are the transistor-level ones
        // of the 8521R1 and the 8520R4 in the 6502.org forum, topics 7418 and 7368.
        private static readonly CiaModel s_first6526 = new CiaModel
        {
            LineFollowsFlag = true,
            HoldsSourcesBack = false,
            HighByteStartsOneShot = false,
            ClocksToHandshake = 1,
            HasTimeOfDay = true,
            ControlABits = 0xFF,
            PortAGivesWay = 0xFF,
            PortBGivesWay = 0x00,
        };

        private static readonly CiaModel s_6526A = new CiaModel
        {
            LineFollowsFlag = false,
            HoldsSourcesBack = false,
            HighByteStartsOneShot = false,
            ClocksToHandshake = 1,
            HasTimeOfDay = true,
            ControlABits = 0xFF,
            PortAGivesWay = 0xFF,
            PortBGivesWay = 0x00,
        };

        private static readonly CiaModel s_8520 = new CiaModel
        {
            LineFollowsFlag = false,
            HoldsSourcesBack = true,
            HighByteStartsOneShot = true,
            ClocksToHandshake = 3,
            HasTimeOfDay = false,
            ControlABits = 0x7F,
            PortAGivesWay = 0x00,
            PortBGivesWay = 0xFF,
        };

        private CiaModel()
        {
        }

        /// <summary>
        /// The interrupt logic of the first 6526: flag first, pin one clock later (<see cref="CiaFirstInterrupt"/>).
        /// False: the logic of all later chips (<see cref="CiaLaterInterrupt"/>).
        /// </summary>
        public bool LineFollowsFlag { get; private init; }

        /// <summary>
        /// Each interrupt source waits one clock before it reaches the interrupt logic.
        /// </summary>
        public bool HoldsSourcesBack { get; private init; }

        /// <summary>
        /// Writing the high byte of a timer in one-shot mode loads and starts it.
        /// </summary>
        public bool HighByteStartsOneShot { get; private init; }

        /// <summary>
        /// Clocks from an access to port B to the pulse on the PC pin.
        /// </summary>
        public int ClocksToHandshake { get; private init; }

        /// <summary>
        /// Registers 8 to B are a time of day; false: an event counter of 24 bits.
        /// </summary>
        public bool HasTimeOfDay { get; private init; }

        /// <summary>
        /// The bits of control register A that exist.
        /// </summary>
        public byte ControlABits { get; private init; }

        /// <summary>
        /// Port A outputs that read 0 when they are high and a part outside pulls the pin low the way a pressed key
        /// does. The ciaports program of the C64 test programs, on real machines, reads 0 on port A and 1 on port B
        /// with one key between them. Port A of the 8520 drives both ways (8520 specification 1.5.1).
        /// </summary>
        public byte PortAGivesWay { get; private init; }

        /// <summary>
        /// The same for port B. That of the 8520 only pulls low and has a resistor to 5 V for the high level.
        /// </summary>
        public byte PortBGivesWay { get; private init; }

        /// <summary>
        /// Finds the description of a version.
        /// </summary>
        /// <param name="device">
        /// The version.
        /// </param>
        /// <returns>
        /// Its description.
        /// </returns>
        public static CiaModel Of(DeviceType device) => device switch
        {
            DeviceType.CIA6526R2 => s_6526A,
            DeviceType.CIA8520 => s_8520,
            _ => s_first6526,
        };
    }
}
