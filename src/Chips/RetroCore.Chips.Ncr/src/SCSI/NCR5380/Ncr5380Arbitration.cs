//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   page 12 (AIP and LA), page 13 (ARBITRATE), page 18 (bus free filter),
//   timing table 11.10 on page 33
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The arbitration logic.
    /// </summary>
    /// <remarks>
    /// A bus-free filter times how long BSY and SEL have both been false ("Arbitration is accomplished
    /// using a bus-free filter", page 18). With ARBITRATE set and the bus free for the time of table 11.10,
    /// the chip drives BSY and the Output Data byte and sets AIP. It sets LA when another device asserts
    /// SEL and then lets the bus go. Everything else of arbitration is the program's work: the 2.2
    /// microsecond arbitration delay, the look for a higher ID and the assertion of SEL (page 18).
    /// </remarks>
    internal sealed class Ncr5380Arbitration
    {
        private Ncr5380Wait _clearWait;
        private Ncr5380Wait _freeWait;

        // Fields and not properties from here on: the chip looks at them on every clock.

        /// <summary>
        /// The output of the bus-free filter: BSY and SEL have both been false for the time of table 11.10.
        /// </summary>
        /// <remarks>
        /// The filter is a chain of gates on the two lines and does not know the ARBITRATE bit, so it runs
        /// all the time. A chip that is switched on sits on a bus that has been free for long.
        /// </remarks>
        public bool BusFree = true;

        /// <summary>
        /// AIP, bit 6 of Initiator Command when read: the chip has seen the bus free and drives
        /// BSY and Output Data. It stays set until ARBITRATE is written 0 (page 12).
        /// </summary>
        public bool InProgress;

        /// <summary>
        /// LA, bit 5 of Initiator Command when read: another device asserted SEL during the
        /// arbitration (page 12).
        /// </summary>
        public bool Lost;

        /// <summary>
        /// The arbitration logic drives BSY and the Output Data byte.
        /// </summary>
        public bool DrivesBus;

        /// <summary>
        /// Something of an arbitration is running or left to clear. While it is false and
        /// ARBITRATE is 0, the chip need not look at this logic.
        /// </summary>
        public bool Active;

        /// <summary>
        /// The bus-free filter looks at the two lines.
        /// </summary>
        /// <param name="free">
        /// BSY and SEL on the bus are both false.
        /// </param>
        /// <param name="timing">
        /// The waits.
        /// </param>
        /// <param name="clock">
        /// The clock of the chip.
        /// </param>
        public void Filter(bool free, Ncr5380Timing timing, Ncr5380Clock clock)
        {
            if (!free)
            {
                BusFree = false;
                _freeWait.Running = false;
                return;
            }
            if (BusFree) return;
            if (_freeWait.Due(true, timing.ArbitrationStart, clock)) BusFree = true;
        }

        /// <summary>
        /// Clears the logic: chip reset, or ARBITRATE written 0.
        /// </summary>
        public void Clear()
        {
            InProgress = false;
            Lost = false;
            DrivesBus = false;
            _clearWait.Running = false;
            Active = false;
        }

        /// <summary>
        /// Looks at the bus once and acts.
        /// </summary>
        /// <param name="arbitrate">
        /// The ARBITRATE bit of the Mode register.
        /// </param>
        /// <param name="select">
        /// SEL on the bus.
        /// </param>
        /// <param name="ownSelect">
        /// The chip itself drives SEL (ASSERT SEL), so SEL on the bus is not another device's.
        /// </param>
        /// <param name="timing">
        /// The waits.
        /// </param>
        /// <param name="clock">
        /// The clock of the chip.
        /// </param>
        /// <returns>
        /// True when a latch changed.
        /// </returns>
        public bool Step(bool arbitrate, bool select, bool ownSelect, Ncr5380Timing timing, Ncr5380Clock clock)
        {
            if (!arbitrate)
            {
                // "AIP will remain active until the ARBITRATE bit is reset" (page 12).
                if (!InProgress && !Lost && !DrivesBus)
                {
                    Active = false;
                    return false;
                }
                Clear();
                return true;
            }

            bool changed = false;

            // "Arbitration will begin if the bus is free, SEL is inactive and the ARBITRATION bit
            // is active" (page 18). Table 11.10 counts the time "ARBITRATE start from BSY false":
            // on a bus that has been free for that long, arbitration begins with the bit.
            if (!InProgress && BusFree)
            {
                InProgress = true;
                DrivesBus = true;
                changed = true;
            }

            // "lost arbitration due to SEL being asserted by another bus device" (page 12).
            if (InProgress && !Lost && select && !ownSelect)
            {
                Lost = true;
                changed = true;
            }

            // Table 11.10: bus clear from SEL true.
            if (_clearWait.Due(Lost && DrivesBus, timing.BusClearFromSel, clock))
            {
                DrivesBus = false;
                changed = true;
            }
            Active = true;
            return changed;
        }
    }
}
