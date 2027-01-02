//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   section 8 "Interrupts", pages 19 to 22; page 16 (bit 4 of Bus and Status);
//   page 17 (Reset Parity/Interrupts)
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// What set the interrupt latch. The chip keeps no record of the cause: a program finds it from the
    /// status registers (design manual, page 19).
    /// </summary>
    /// <remarks>
    /// The names are for log lines.
    /// </remarks>
    internal enum Ncr5380InterruptCause
    {
        /// <summary>
        /// SEL true, BSY false and an ID bit of Select Enable on the data lines (page 19).
        /// </summary>
        Selection,

        /// <summary>
        /// EOP during a DMA cycle, with ENABLE EOP INTERRUPT (page 20).
        /// </summary>
        EndOfDma,

        /// <summary>
        /// RST went true on the bus, or ASSERT RST was written 1 (page 21).
        /// </summary>
        BusReset,

        /// <summary>
        /// A parity error with ENABLE PARITY INTERRUPT (page 21).
        /// </summary>
        ParityError,

        /// <summary>
        /// REQ went true in DMA mode while the phase lines differ from Target Command (page 22).
        /// </summary>
        PhaseMismatch,

        /// <summary>
        /// BSY false with MONITOR BUSY (page 22).
        /// </summary>
        LossOfBusy,
    }

    /// <summary>
    /// The interrupt logic: one latch that every cause sets and that only a read of address 7 or
    /// the RESET pin clears (design manual, pages 16, 17 and 19).
    /// </summary>
    internal sealed class Ncr5380Interrupts
    {
        // A field and not a property: the chip looks at it on every clock.

        /// <summary>
        /// The latch. It is bit 4 of Bus and Status and the level of the IRQ pin.
        /// </summary>
        public bool Active;

        /// <summary>
        /// Sets the latch.
        /// </summary>
        /// <returns>
        /// True when the IRQ pin changed: the latch was clear before.
        /// </returns>
        public bool Raise()
        {
            if (Active) return false;
            Active = true;
            return true;
        }

        /// <summary>
        /// Clears the latch.
        /// </summary>
        /// <returns>
        /// True when the IRQ pin changed: the latch was set before.
        /// </returns>
        public bool Clear()
        {
            if (!Active) return false;
            Active = false;
            return true;
        }
    }
}
