//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 32 to 35, 42, 49 to 56
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 9 and 15
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 17, 24, 29 and 32
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Every count of input clocks the chip waits, in one place.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three kinds of numbers are kept apart here:
    /// </para>
    /// <para>
    /// GIVEN IN CLOCKS: a document gives the count itself.
    /// </para>
    /// <para>
    /// GIVEN IN NANOSECONDS: the flow charts of the 53C90 data sheet give a time. The sheet says
    /// the bus delay module times these with "a twelve bit counter clocked by the conversion
    /// clock" (page 35) and that the clock conversion factor is 200 divided by the clock period
    /// in nanoseconds (page 34), so one conversion clock is 200 ns and is "factor" input
    /// clocks long. The division of the time by 200 ns is made here and is in no document.
    /// </para>
    /// <para>
    /// IN NO DOCUMENT: a count no document read gives. Each is marked.
    /// </para>
    /// </remarks>
    internal static class Ncr53C90Timing
    {
        // ── GIVEN IN CLOCKS ──

        /// <summary>
        /// Input clocks in one unit of the select/reselect time-out, to be multiplied by the
        /// clock conversion factor: the time-out is register value x 8192 x factor clocks.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 33; 53C90A manual pages 14 and 15; 53C94 data sheet page 17.
        /// </remarks>
        public const long SelectionTimeoutUnit = 8192;

        /// <summary>
        /// Conversion clocks the reset SCSI bus command holds RST: 130 x factor input clocks.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 32 ("2 x clock period x 65 x CCF"); 53C90A manual page 9;
        /// 53C94 data sheet page 29.
        /// </remarks>
        public const long ResetPulseUnits = 130;

        /// <summary>
        /// Input clocks the data lines are driven before REQ or ACK when the chip sends a byte.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 34, slow cable mode: "increases the minimum data setup time
        /// from two cycles to three when transmitting to the SCSI bus".
        /// </remarks>
        public const long DataSetupClocks = 2;

        /// <summary>
        /// The same with slow cable mode switched on.
        /// </summary>
        public const long DataSetupClocksSlowCable = 3;

        /// <summary>
        /// Input clocks both bus IDs are driven before BSY is released in a selection.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 54, flow chart "Select/Reselect": "Wait 4 cycles".
        /// </remarks>
        public const long DestinationIdClocks = 4;

        /// <summary>
        /// Input clocks between BSY seen from the other device and the release of SEL and data.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 54, flow chart "Select/Reselect": deskew wait, "Wait 2 cycles".
        /// </remarks>
        public const long DeskewClocks = 2;

        /// <summary>
        /// Input clocks between the loss of BSY and the disconnect interrupt.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 42 and 53C94 data sheet page 32 give a range: "1.5 to 3.5
        /// cycles". The bus clocks whole cycles; 2 is taken here, counted from the first clock
        /// that finds BSY false.
        /// </remarks>
        public const long DisconnectDetectClocks = 2;

        // ── GIVEN IN NANOSECONDS; counted here in conversion clocks of 200 ns ──

        /// <summary>
        /// The bus must be free for 1200 ns before the chip arbitrates.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 53, flow chart "Arbitrate": "Bus Free for 1200 ns".
        /// </remarks>
        public const long BusFreeUnits = 6;

        /// <summary>
        /// The chip drives BSY and its ID for 2200 ns before it looks who won.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 53, flow chart "Arbitrate": SEL false, more than 2200 ns gone, and won.
        /// </remarks>
        public const long ArbitrationUnits = 11;

        /// <summary>
        /// SEL is driven for 1200 ns before the IDs are put on the data lines.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 54, flow chart "Select/Reselect": assert SEL, "Wait 1200 ns".
        /// </remarks>
        public const long AssertSelUnits = 6;

        /// <summary>
        /// After BSY is released the chip waits 400 ns before it looks for BSY from the other device.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 54, flow chart "Select/Reselect": release BSY, "Wait 400 ns".
        /// </remarks>
        public const long ReleaseBusyUnits = 2;

        /// <summary>
        /// After the time-out the chip waits 200 microseconds more for a late BSY before it gives up.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 54, flow chart "Select/Reselect": time-out abort, BSY false and more than
        /// 200 microseconds gone; page 35: "a selection abort delay (200 microseconds)".
        /// </remarks>
        public const long SelectionAbortUnits = 1000;

        /// <summary>
        /// A selection by another device must stand for 400 ns before the chip answers.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 49, flow chart "Bus Initiated Sequences": bus settle delay, "Wait 400 ns".
        /// </remarks>
        public const long BusSettleUnits = 2;

        /// <summary>
        /// As target the chip waits 400 ns after it changed the phase lines.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 56, flow chart "Target Commands": "else wait 400 ns".
        /// </remarks>
        public const long PhaseSettleUnits = 2;

        /// <summary>
        /// As target the chip waits 800 ns when the new phase turns the data lines from out to in.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 56, flow chart "Target Commands": "If direction chg from out to
        /// in wait 800 ns".
        /// </remarks>
        public const long PhaseTurnUnits = 4;

        // ── IN NO DOCUMENT ──

        /// <summary>
        /// The factor used when the clock conversion register holds 0.
        /// </summary>
        /// <remarks>
        /// IN NO DOCUMENT READ. The three NCR documents list the values 2 to 5 only. Three bits
        /// can hold 0; it is taken as 8 here.
        /// </remarks>
        public const int ClockConversionForZero = 8;

        /// <summary>
        /// Whether a select or reselect command with the DMA bit asks for its bytes at once,
        /// before the other device has answered.
        /// </summary>
        /// <remarks>
        /// IN NO DOCUMENT READ for these commands. The pin description of DREQ says the line is
        /// true "as long as the FIFO ... has room to receive at least one byte from memory"
        /// (53C90A manual page 4); read to the letter that is at once, and after a selection
        /// time-out the bytes are then in the FIFO and the transfer counter has counted them.
        /// The command descriptions (53C94 data sheet pages 30 and 31) do not say when. The
        /// value here is the one this chip has had so far: no byte is asked for until the
        /// other device has answered, so a time-out leaves FIFO and counter untouched.
        /// </remarks>
        public static readonly bool SelectAsksForDmaBytesAtOnce = false;

        /// <summary>
        /// Gives the clock conversion factor for a value of the clock conversion register.
        /// </summary>
        /// <param name="register">
        /// The three bits of the register.
        /// </param>
        /// <returns>
        /// Input clocks per conversion clock.
        /// </returns>
        public static int Factor(byte register)
        {
            int value = register & 0x07;
            return value == 0 ? ClockConversionForZero : value;
        }
    }
}
