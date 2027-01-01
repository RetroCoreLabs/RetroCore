//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{
    /// <summary>
    /// Whether the commands of the floppy controller take time.
    /// </summary>
    public enum FdcTimingMode
    {
        /// <summary>
        /// A command does its work when it is written, and each byte of data is there at once. Needs no clock.
        /// </summary>
        Instant = 0,

        /// <summary>
        /// Steps, head settling, spin-up, searches and bytes take the time of the data sheets, in emulated time. The
        /// chip has to be given the time through its clock.
        /// </summary>
        Accurate = 1
    }

    /// <summary>
    /// The times of Western Digital's floppy disk controllers, in nanoseconds of emulated time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sources, by the short names used below:
    /// </para>
    /// <para>
    ///  - 179X: FD179X-02 data sheet, May 1980.
    ///  - 279X: WD279X-02 data sheet, in the Storage Management Products Handbook of 1984, pages 111-132.
    ///  - 1770: WD1770/1772 data sheet, same handbook, pages 43-66.
    ///  - 1986: data sheet WD177X-00, in the Storage Management Products Handbook of 1986, pages 1-1 and up.
    ///  - 1772-02: data sheet WD1772-02, same handbook, pages 1-27 and up.
    /// </para>
    /// <para>
    /// The times of the 179X and 279X are those with a 1 MHz clock, which is the clock for 5¼-inch drives (179X, page
    /// 2, pin 24). With the 2 MHz of 8-inch drives they are half as long.
    /// </para>
    /// </remarks>
    public static class FloppyTiming
    {
        /// <summary>
        /// Nanoseconds in a microsecond.
        /// </summary>
        public const long Microsecond = 1_000L;

        /// <summary>
        /// Nanoseconds in a millisecond.
        /// </summary>
        public const long Millisecond = 1_000L * Microsecond;

        private const long Second = 1_000L * Millisecond;

        // Milliseconds from one step pulse to the next, by the bits r1 r0.

        // 179X, page 6, table "Stepping rates", and 279X, page 118, both at 1 MHz; 1770, page 48, and 1986, page 1-6,
        // for the WD1770.
        private static readonly byte[] s_stepMs = { 6, 12, 20, 30 };

        // 1986, page 1-6, and 1772-02, page 1-32. The sheet of 1984 has 2, 3, 5 and 6 (page 48).
        private static readonly byte[] s_stepMsWd1772 = { 6, 12, 2, 3 };

        private const long HeadSettle = 30 * Millisecond;
        private const long HeadSettleWd1772 = 15 * Millisecond;

        // The data rates for 5¼-inch drives: 125 kbit/s in single and 250 kbit/s in double density (1770, page 43;
        // 279X, page 118, has the 250).
        private const long BitsPerSecondFm = 125_000;
        private const long BitsPerSecondMfm = 250_000;
        private const long ByteFm = 8 * Second / BitsPerSecondFm;
        private const long ByteMfm = 8 * Second / BitsPerSecondMfm;

        private const int StandardTurnsPerMinute = 300;

        /// <summary>
        /// Index pulses a WD1770 or WD1772 waits for after it has switched the motor on: 6 (1770, page 48 and the charts
        /// on pages 49 and 51; 1986, page 1-7; 1772-02, page 1-32).
        /// </summary>
        public const int MotorSpinupIndexPulses = 6;

        /// <summary>
        /// Turns without a command after which a WD1770 or WD1772 switches the motor off: 9 (1986, page 1-7; 1772-02,
        /// page 1-32). The sheet of 1984 has 10 (1770, page 48).
        /// </summary>
        public const int MotorSpindownIdleRevs = 9;

        /// <summary>
        /// Index pulses without a command after which an FD179X or WD279X unloads the head: 15 (179X, page 6; 279X, page
        /// 119).
        /// </summary>
        public const int HeadUnloadIdleIndexPulses = 15;

        /// <summary>
        /// Index pulses until a drive that has been switched on says that it is ready: 2.
        /// </summary>
        /// <remarks>
        /// NOT FROM A DATA SHEET: READY comes from the drive, and the sheets of the controllers say nothing of when. The
        /// controller here does not use the value.
        /// </remarks>
        public const int DriveReadyIndexPulses = 2;

        /// <summary>
        /// Index pulses after which the search for an ID field is given up: 5 (179X, page 6, the chart on page 11 and
        /// page 12; 279X, pages 119, 121 and 122; 1770, pages 48 and 51; 1986, page 1-7).
        /// </summary>
        /// <remarks>
        /// The text on Type II commands says four turns in two of the sheets (179X, page 11; 1770, page 50), against the
        /// chart beside it and the example of sector 27.
        /// </remarks>
        public const int AddressMarkSearchGiveupIndexPulses = 5;

        /// <summary>
        /// The time from one step pulse to the next.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="rateIndex">
        /// The bits r1 r0 of the command; higher bits are not looked at.
        /// </param>
        /// <returns>
        /// 6, 12, 20 or 30 ms; on the WD1772 6, 12, 2 or 3 ms.
        /// </returns>
        public static long StepRateNs(ChipType chip, int rateIndex) =>
            (chip == ChipType.WD1772 ? s_stepMsWd1772 : s_stepMs)[rateIndex & 0b11] * Millisecond;

        /// <summary>
        /// The time between the last step and the verify of a Type I command with V = 1, on all chips but the WD1772:
        /// 30 ms (179X, pages 6 and 7; 279X, page 118; 1770, page 48; 1986, page 1-6).
        /// </summary>
        /// <returns>
        /// The time.
        /// </returns>
        public static long PostSeekStabilisationNs() => HeadSettle;

        /// <summary>
        /// The time between the last step and the verify of a Type I command with V = 1.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <returns>
        /// The same time as <see cref="SettleTimeNs"/>: the sheets have one settling time for both.
        /// </returns>
        public static long PostSeekStabilisationNs(ChipType chip) => SettleTimeNs(chip);

        /// <summary>
        /// The head settling time of a Type II or Type III command with E = 1.
        /// </summary>
        /// <remarks>
        /// 30 ms (179X, page 6 and the chart on page 11; 279X, pages 117 to 121; 1770, pages 48, 50 and 51; 1986, page
        /// 1-6). On the WD1772 15 ms (1772-02, page 1-32; 1986, page 1-6: "1772 Add 15ms Delay"); the sheet of 1984 has
        /// the WD1770 and the WD1772 alike. The controller here does not wait this time: with E = 1 and with E = 0 the
        /// command begins at once.
        /// </remarks>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <returns>
        /// The time.
        /// </returns>
        public static long SettleTimeNs(ChipType chip) => chip == ChipType.WD1772 ? HeadSettleWd1772 : HeadSettle;

        /// <summary>
        /// The time a Type I command takes when its motor is running: its steps, and the settling before the verify.
        /// </summary>
        /// <remarks>
        /// The search for an ID field that a verify does is not in it.
        /// </remarks>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="rateIndex">
        /// The bits r1 r0 of the command.
        /// </param>
        /// <param name="steps">
        /// The step pulses; a negative number counts as none.
        /// </param>
        /// <param name="verify">
        /// The V flag.
        /// </param>
        /// <returns>
        /// The time.
        /// </returns>
        public static long Type1CommandNs(ChipType chip, int rateIndex, int steps, bool verify)
        {
            long time = steps > 0 ? steps * StepRateNs(chip, rateIndex) : 0;
            return verify ? time + PostSeekStabilisationNs(chip) : time;
        }

        /// <summary>
        /// The time one byte takes under the head of a 5¼-inch drive: 64 µs at 125 kbit/s, 32 µs at 250 kbit/s (1770, page
        /// 43).
        /// </summary>
        /// <param name="doubleDensity">
        /// <see langword="true"/> for MFM, <see langword="false"/> for FM.
        /// </param>
        /// <returns>
        /// The time.
        /// </returns>
        public static long ByteTransferNs(bool doubleDensity) => doubleDensity ? ByteMfm : ByteFm;

        /// <summary>
        /// The time of one turn of the disk.
        /// </summary>
        /// <param name="rpm">
        /// Turns in a minute.
        /// </param>
        /// <returns>
        /// The time, 0 when the disk does not turn.
        /// </returns>
        public static long RevolutionNs(int rpm) => rpm > 0 ? 60 * Second / rpm : 0;

        /// <summary>
        /// The time from one index pulse to the next: a turn of the disk.
        /// </summary>
        /// <param name="rpm">
        /// Turns in a minute; 300 for a 5¼-inch drive (1770, page 48).
        /// </param>
        /// <returns>
        /// The time, 0 when the disk does not turn.
        /// </returns>
        public static long IndexPeriodNs(int rpm = StandardTurnsPerMinute) => RevolutionNs(rpm);

        /// <summary>
        /// The time the index pulse lasts: 3.25 ms.
        /// </summary>
        /// <remarks>
        /// NOT FROM A DATA SHEET OF THE CONTROLLER: the drive makes the pulse. The sheets only say how short it may be: 20
        /// µs at 1 MHz (179X, page 22, and 279X, page 130: 10 µs at 2 MHz, doubled at 1 MHz), and 20 µs on the WD1770 and
        /// WD1772 (1770, page 64).
        /// </remarks>
        public const long IndexPulseWidthNs = 3_250 * Microsecond;

        /// <summary>
        /// The bytes that go by in one turn in double density: 6250, which is 250 kbit/s at 300 turns a minute.
        /// </summary>
        public const int TrackBytesStandardDD = (int)(60 * Second / StandardTurnsPerMinute / ByteMfm);
    }
}
