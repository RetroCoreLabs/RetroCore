//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   pages 11 and 12 (Initiator Command), page 13 (TARGETMODE, MONITOR BUSY), page 14 (Target
//   Command), page 16 (BUSY ERROR), page 22 (phase mismatch takes the data off the bus)
//

using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The open collector line drivers: works out from the register bits and the automatic
    /// signals which bus lines the chip pulls true, and puts that on the bus.
    /// </summary>
    internal sealed class Ncr5380LineDrivers
    {
        // The three phase lines have the same bit numbers on the bus and in the Target Command
        // register: I/O is bit 0, C/D bit 1, MSG bit 2.
        private const uint PhaseLines = (uint)(SCSIControl.Input | SCSIControl.Control | SCSIControl.Message);

        // Fields and not properties from here on: the chip looks at them on every clock.

        /// <summary>
        /// Control lines the chip drives now.
        /// </summary>
        public uint Control;

        /// <summary>
        /// The chip drives the data lines now.
        /// </summary>
        public bool DataOn;

        /// <summary>
        /// The byte the chip drives on the data lines; 0 while <see cref="DataOn"/> is false.
        /// </summary>
        public byte Data;

        /// <summary>
        /// Works out the control lines the chip pulls true.
        /// </summary>
        /// <param name="initiatorCommand">
        /// The stored bits of Initiator Command.
        /// </param>
        /// <param name="targetCommand">
        /// The stored bits of Target Command.
        /// </param>
        /// <param name="targetMode">
        /// The TARGETMODE bit of Mode.
        /// </param>
        /// <param name="arbitrationDrives">
        /// The arbitration logic drives BSY.
        /// </param>
        /// <param name="automaticAck">
        /// The DMA handshake asserts ACK.
        /// </param>
        /// <param name="automaticReq">
        /// The DMA handshake asserts REQ.
        /// </param>
        /// <param name="outputsOff">
        /// The outputs are disabled: TEST MODE (page 12) or BUSY ERROR (page 16).
        /// </param>
        /// <returns>
        /// The lines, as bits of <see cref="SCSIControl"/>.
        /// </returns>
        public static uint ControlLines(
            byte initiatorCommand,
            byte targetCommand,
            bool targetMode,
            bool arbitrationDrives,
            bool automaticAck,
            bool automaticReq,
            bool outputsOff)
        {
            uint lines = 0;

            // The loss of BSY resets the lower six bits of Initiator Command and takes all
            // signals off the bus (page 13); ASSERT RST is bit 7 and stays (page 12: RST stays
            // until the bit is reset).
            if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertRst) != 0) lines |= (uint)SCSIControl.Reset;

            // TEST MODE would take RST off too ("disable all output drivers", page 12), but the
            // two never meet: every write that has ASSERT RST set resets the chip, and with it
            // TEST MODE.
            if (outputsOff) return lines;

            if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertBsy) != 0 || arbitrationDrives) lines |= (uint)SCSIControl.Busy;
            if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertSel) != 0) lines |= (uint)SCSIControl.Select;

            if (targetMode)
            {
                // "In order for the signals C/D, I/O, MSG and REQ to be asserted on the SCSI bus,
                // the TARGETMODE bit must be set" (page 13).
                lines |= targetCommand & PhaseLines;
                if ((targetCommand & (byte)Ncr5380TargetCommandBits.AssertReq) != 0 || automaticReq) lines |= (uint)SCSIControl.Request;
            }
            else
            {
                // "In order for the signals ATN and ACK to be asserted on the SCSI bus, the
                // TARGETMODE bit must be reset" (page 13).
                if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertAtn) != 0) lines |= (uint)SCSIControl.Attention;
                if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertAck) != 0 || automaticAck) lines |= (uint)SCSIControl.Acknowledge;
            }
            return lines;
        }

        /// <summary>
        /// Tells whether the data drivers are on.
        /// </summary>
        /// <param name="initiatorCommand">
        /// The stored bits of Initiator Command.
        /// </param>
        /// <param name="targetCommand">
        /// The stored bits of Target Command.
        /// </param>
        /// <param name="targetMode">
        /// The TARGETMODE bit of Mode.
        /// </param>
        /// <param name="arbitrationDrives">
        /// The arbitration logic drives the Output Data byte.
        /// </param>
        /// <param name="bus">
        /// The control lines of the bus as they are now.
        /// </param>
        /// <param name="outputsOff">
        /// The outputs are disabled: TEST MODE or BUSY ERROR.
        /// </param>
        /// <returns>
        /// True when the Output Data byte is on the data lines.
        /// </returns>
        public static bool DataDriversOn(byte initiatorCommand, byte targetCommand, bool targetMode, bool arbitrationDrives, uint bus, bool outputsOff)
        {
            if (outputsOff) return false;

            // AIP: "the chip has asserted BSY and the contents of the Output Data Register onto
            // the SCSI bus" (page 12).
            if (arbitrationDrives) return true;
            if ((initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertDataBus) == 0) return false;
            if (targetMode) return true;

            // "When connected as an Initiator, the outputs are only enabled if the TARGETMODE bit
            // is false, the received signal I/O is false, and the phase signals match the
            // contents of ... the Target Command Register" (page 12).
            return (bus & (uint)SCSIControl.Input) == 0 && (bus & PhaseLines) == (targetCommand & PhaseLines);
        }

        /// <summary>
        /// Tells whether the phase lines of the bus equal the phase bits of Target Command
        /// (page 16, PHASE MATCH).
        /// </summary>
        /// <param name="bus">
        /// The control lines of the bus.
        /// </param>
        /// <param name="targetCommand">
        /// The stored bits of Target Command.
        /// </param>
        /// <returns>
        /// True when all three lines are equal.
        /// </returns>
        public static bool PhaseMatches(uint bus, byte targetCommand)
        {
            return (bus & PhaseLines) == (targetCommand & PhaseLines);
        }
    }
}
