//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>Recording density of a nine-track tape unit (set by Mode Set 2).</summary>
    public enum S370TapeDensity
    {
        /// <summary>800 bytes per inch, NRZI (3420 Models 3, 5, 7 with the nine-track NRZI feature).</summary>
        Nrzi800 = 800,

        /// <summary>1600 bytes per inch, phase encoded (all 3420 models).</summary>
        PhaseEncoded1600 = 1600,

        /// <summary>6250 bytes per inch, group coded (3420 Models 4, 6, 8).</summary>
        GroupCoded6250 = 6250,
    }

    /// <summary>Which tape unit family a profile describes.</summary>
    public enum S370TapeFamily
    {
        /// <summary>IBM 3420 Models 3 to 8 on a 3803 Model 2 (GA32-0021-1).</summary>
        Ibm3420,

        /// <summary>IBM 2401 Models 1 to 6 on a 2803 or 2804 tape control (A22-6866-4).</summary>
        Ibm2401,
    }

    /// <summary>
    /// One tape unit model: a 3420 on a 3803 Model 2, or a 2401 on a 2803/2804 tape control:
    /// its speed, start and access times, rewind time and sense identification.
    /// </summary>
    /// <remarks>
    /// <para>3420 figures are from IBM GA32-0021-1 (3803-2/3420 Subsystem Description, March 1974),
    /// Figure 1 "Subsystem Characteristics" page 12, the same table in S229-6019-2 page 1,
    /// and Sense Byte 6 on page 44.</para>
    /// <para>2401 figures are from IBM A22-6866-4 (2400 tape units, 2803/2804 tape controls,
    /// September 1968): Figure 12 page 9 (speed, densities, gaps) and Figure 39 page 50 (time per
    /// byte, nominal interblock gap time, load point and direction change times, Write Tape Mark,
    /// rewind and rewind-unload times). Chosen values (not in those manuals) are marked CHOSEN.</para>
    /// </remarks>
    public sealed class S370TapeProfile
    {
        // A22-6866-4 Figure 39 (page 50), indexed by speed group: 0 = Model 1 or 4, 1 = Model 2
        // or 5, 2 = Model 3 or 6. "With PE tape controls (2803/2804 Model 2)" first, then "with
        // NRZI tape controls 2803/4 Mod 1".
        private static readonly double[] LoadPointMsPe = { 320, 64, 48 };
        private static readonly double[] LoadPointMsNrzi = { 350, 75, 48 };
        private static readonly double[] ForwardToBackwardAfterReadMsPe = { 224, 16, 16 };
        private static readonly double[] ForwardToBackwardAfterReadMsNrzi = { 264, 32, 16 };
        private static readonly double[] ForwardToBackwardAfterWriteMsPe = { 236, 20.8, 20.8 };
        private static readonly double[] ForwardToBackwardAfterWriteMsNrzi = { 276, 36.8, 20.8 };
        private static readonly double[] BackwardToForwardBeforeReadMsPe = { 224, 16, 16 };
        private static readonly double[] BackwardToForwardBeforeReadMsNrzi = { 264, 32, 16 };
        private static readonly double[] BackwardToForwardBeforeWriteMsPe = { 236.2, 22.4, 21 };
        private static readonly double[] BackwardToForwardBeforeWriteMsNrzi = { 264, 32, 16 };
        private static readonly double[] WriteTapeMarkSevenTrackMsPe = { 104.4, 52.2, 34.8 };
        private static readonly double[] WriteTapeMarkSevenTrackMsNrzi = { 103, 51, 35 };
        private static readonly double[] WriteTapeMark800MsPe = { 100.0, 50.5, 33.5 };
        private static readonly double[] WriteTapeMark800MsNrzi = { 44, 49, 33.5 };
        private static readonly double[] WriteTapeMark1600MsPe = { 101.2, 50.0, 33.7 };
        private static readonly double[] RewindFullReelMinutes2401 = { 3.0, 1.4, 1.0 };
        private static readonly double[] RewindUnloadFullReelMinutes2401 = { 2.2, 1.5, 1.1 };

        // Figure 39 "Time/byte (usec)": nine-track 800 bpi (all models), nine-track 1600 bpi
        // (Models 4-6), seven-track 800 / 556 / 200 bpi (Models 1-3).
        private static readonly double[] Microseconds800 = { 33.3, 16.7, 11.1 };
        private static readonly double[] Microseconds1600 = { 16.7, 8.3, 5.6 };
        private static readonly double[] MicrosecondsSeven800 = { 33.3, 16.6, 11.1 };
        private static readonly double[] MicrosecondsSeven556 = { 48.0, 24.0, 16.0 };
        private static readonly double[] MicrosecondsSeven200 = { 133.0, 67.0, 44.0 };

        // Figure 39 "Nominal interblock gap (ms)": nine-track 16.0 / 8.0 / 5.3, seven-track
        // 20.0 / 10.0 / 6.6.
        private static readonly double[] GapMsNine = { 16.0, 8.0, 5.3 };
        private static readonly double[] GapMsSeven = { 20.0, 10.0, 6.6 };

        private S370TapeProfile(int model, int inchesPerSecond, double read1600Ms, double read6250Ms, double write1600Ms, double write6250Ms, int rewindSeconds, byte modelId, bool sevenTrack = false)
        {
            Family = S370TapeFamily.Ibm3420;
            Model = model;
            InchesPerSecond = inchesPerSecond;
            ReadAccess1600Nanoseconds = Ms(read1600Ms);
            ReadAccess6250Nanoseconds = Ms(read6250Ms);
            WriteAccess1600Nanoseconds = Ms(write1600Ms);
            WriteAccess6250Nanoseconds = Ms(write6250Ms);
            FullRewindNanoseconds = rewindSeconds * 1_000_000_000L;
            ModelIdentification = modelId;
            SevenTrack = sevenTrack;
        }

        // A 2401 (A22-6866-4): model 1 to 6, with or without the dual density feature
        // (Models 4-6, page 20), nine-track or seven-track (Models 1-3, page 10).
        private S370TapeProfile(int model2401, bool dualDensity, bool sevenTrack)
        {
            Family = S370TapeFamily.Ibm2401;
            Model = model2401;
            DualDensity = dualDensity;
            SevenTrack = sevenTrack;

            // Figure 12 (page 9): 37.5, 75, 112.5 inches per second for Model 1 or 4, 2 or 5, 3 or 6.
            InchesPerSecondExact = SpeedGroup switch { 0 => 37.5, 1 => 75.0, _ => 112.5 };
            InchesPerSecond = (int)InchesPerSecondExact;
            FullRewindNanoseconds = (long)Math.Round(RewindFullReelMinutes2401[SpeedGroup] * 60e9);
        }

        /// <summary>Gets the tape unit family (3420 on a 3803, or 2401 on a 2803/2804).</summary>
        public S370TapeFamily Family { get; }

        /// <summary>Gets the model number (3420: 3 to 8; 2401: 1 to 6).</summary>
        public int Model { get; }

        /// <summary>Gets the device type the channel reports: 0x3420, or 0x2401.</summary>
        public ushort DeviceType => Family == S370TapeFamily.Ibm2401 ? (ushort)0x2401 : (ushort)0x3420;

        /// <summary>Gets the read/write tape speed in inches per second (3420 Figure 1: 75, 125, 200; 2401 Figure 12: 37, 75, 112, the whole part of 37.5 and 112.5).</summary>
        public int InchesPerSecond { get; }

        /// <summary>Gets the read/write tape speed in inches per second without rounding (2401: 37.5, 75, 112.5).</summary>
        public double InchesPerSecondExact { get; }

        /// <summary>Gets a value indicating whether the model writes 6250 BPI (3420 Models 4, 6, 8).</summary>
        public bool Has6250 => Family == S370TapeFamily.Ibm3420 && (Model & 1) == 0;

        /// <summary>
        /// Gets a value indicating whether a 2401 Model 4, 5 or 6 has the dual density feature: it
        /// reads and writes 800 BPI NRZI as well as 1600 BPI (A22-6866-4 page 20).
        /// </summary>
        public bool DualDensity { get; }

        /// <summary>Gets the 2401 speed group: 0 for Model 1 or 4, 1 for Model 2 or 5, 2 for Model 3 or 6 (A22-6866-4 Figures 12 and 39).</summary>
        public int SpeedGroup => (Model - 1) % 3;

        /// <summary>Gets a value indicating whether a 2401 is a phase-encoded model (4, 5, 6; A22-6866-4 page 9).</summary>
        public bool PhaseEncoded2401 => Family == S370TapeFamily.Ibm2401 && Model >= 4;

        /// <summary>
        /// True for a 3420 Model 3, 5 or 7 with the seven-track feature: a seven-track unit,
        /// 200/556/800 BPI (GA32-0021-1 pages 11 and 16). It reads and writes only seven-track.
        /// </summary>
        public bool SevenTrack { get; }

        /// <summary>Gets the nominal 1600 BPI read access time (Figure 1).</summary>
        public long ReadAccess1600Nanoseconds { get; }

        /// <summary>Gets the nominal 6250 BPI read access time (Figure 1; 0 on Models 3, 5, 7).</summary>
        public long ReadAccess6250Nanoseconds { get; }

        /// <summary>Gets the nominal 1600 BPI write access time (Figure 1).</summary>
        public long WriteAccess1600Nanoseconds { get; }

        /// <summary>Gets the nominal 6250 BPI write access time (Figure 1; 0 on Models 3, 5, 7).</summary>
        public long WriteAccess6250Nanoseconds { get; }

        /// <summary>Gets the rewind time of a full 2400-foot reel (Figure 1: 60 s, Models 7/8 45 s).</summary>
        public long FullRewindNanoseconds { get; }

        /// <summary>
        /// Gets the tape unit model identification, sense byte 6 bits 4-7 (page 44: Model 3 0011,
        /// 4 1011, 5 0100, 6 1100, 7 0101, 8 1101).
        /// </summary>
        public byte ModelIdentification { get; }

        /// <summary>Gets the length of a full reel the rewind time is given for: 2400 feet (Figure 1).</summary>
        public static double FullReelInches => 2400.0 * 12.0;

        /// <summary>
        /// Gets the distance from the load-point marker to the end-of-tape marker. GA32-0006-5
        /// Figure 1: the load-point marker is 25 feet from the start of a 2400-foot reel, the
        /// end-of-tape marker 16 feet (or 25 feet; both are given) before its end. CHOSEN: the
        /// 16-foot value, the one the figure calls the new ANSI and ISO value.
        /// </summary>
        public static double LoadPointToEndOfTapeInches => (2400.0 - 25.0 - 16.0) * 12.0;

        /// <summary>The 3420 Model 3 (75 ips, 1600/800 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model3() => new S370TapeProfile(3, 75, 4.0, 0, 4.0, 0, 60, 0x3);

        /// <summary>The 3420 Model 4 (75 ips, 6250/1600 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model4() => new S370TapeProfile(4, 75, 4.0, 2.3, 3.0, 2.1, 60, 0xB);

        /// <summary>The 3420 Model 5 (125 ips, 1600/800 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model5() => new S370TapeProfile(5, 125, 2.9, 0, 2.9, 0, 60, 0x4);

        /// <summary>The 3420 Model 6 (125 ips, 6250/1600 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model6() => new S370TapeProfile(6, 125, 2.6, 1.6, 2.0, 1.5, 60, 0xC);

        /// <summary>The 3420 Model 7 (200 ips, 1600/800 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model7() => new S370TapeProfile(7, 200, 2.0, 0, 2.0, 0, 45, 0x5);

        /// <summary>The 3420 Model 8 (200 ips, 6250/1600 BPI).</summary>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420Model8() => new S370TapeProfile(8, 200, 1.65, 1.1, 1.28, 0.95, 45, 0xD);

        /// <summary>
        /// A 3420 Model 3, 5 or 7 with the seven-track feature (GA32-0021-1 page 16). Speed,
        /// access times and rewind are those of the nine-track model (Figure 1 page 12 gives no
        /// separate seven-track access time; INTERPRETATION: the 1600 BPI row, as for 800 BPI NRZI).
        /// </summary>
        /// <param name="model">3, 5 or 7.</param>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm3420SevenTrack(int model) => model switch
        {
            3 => new S370TapeProfile(3, 75, 4.0, 0, 4.0, 0, 60, 0x3, sevenTrack: true),
            5 => new S370TapeProfile(5, 125, 2.9, 0, 2.9, 0, 60, 0x4, sevenTrack: true),
            7 => new S370TapeProfile(7, 200, 2.0, 0, 2.0, 0, 45, 0x5, sevenTrack: true),
            _ => throw new ArgumentOutOfRangeException(nameof(model), "The seven-track feature is for 3420 Models 3, 5 and 7 (GA32-0021-1 page 16)."),
        };

        /// <summary>
        /// Gets the read access time at a density. Figure 1 gives no figure for 800 BPI NRZI;
        /// CHOSEN: the 1600 BPI figure is used for it.
        /// </summary>
        /// <param name="density">The density.</param>
        /// <returns>Nanoseconds.</returns>
        public long ReadAccessNanoseconds(S370TapeDensity density) =>
            density == S370TapeDensity.GroupCoded6250 ? ReadAccess6250Nanoseconds : ReadAccess1600Nanoseconds;

        /// <summary>
        /// Gets the write access time at a density (800 BPI: the 1600 BPI figure, CHOSEN as for read).
        /// </summary>
        /// <param name="density">The density.</param>
        /// <returns>Nanoseconds.</returns>
        public long WriteAccessNanoseconds(S370TapeDensity density) =>
            density == S370TapeDensity.GroupCoded6250 ? WriteAccess6250Nanoseconds : WriteAccess1600Nanoseconds;

        /// <summary>
        /// Gets a value indicating whether the model records at a density: 1600 on every model,
        /// 6250 on Models 4, 6, 8, 800 NRZI on Models 3, 5, 7 (page 11 and Mode Set 2, page 27).
        /// </summary>
        /// <param name="density">The density.</param>
        /// <returns>True when the model has it.</returns>
        public bool Supports(S370TapeDensity density) => Family == S370TapeFamily.Ibm2401 ? Supports2401(density) : !SevenTrack && density switch
        {
            S370TapeDensity.PhaseEncoded1600 => true,
            S370TapeDensity.GroupCoded6250 => Has6250,
            S370TapeDensity.Nrzi800 => !Has6250,
            _ => false,
        };

        /// <summary>Interblock gap length in inches (page 11: 6250 BPI 0.3 in, 800/1600 BPI 0.6 in nominal).</summary>
        /// <param name="density">The density.</param>
        /// <returns>Inches.</returns>
        public static double GapInches(S370TapeDensity density) => density == S370TapeDensity.GroupCoded6250 ? 0.3 : 0.6;

        /// <summary>
        /// Erase Gap length in inches (page 26: 6250 BPI 3.75 in single, 3.45 in successive;
        /// 1600 and 800 BPI nine-track 4.2 in single, 3.6 in successive).
        /// </summary>
        /// <param name="density">The density.</param>
        /// <param name="successive">True when the previous command was also an Erase Gap.</param>
        /// <returns>Inches.</returns>
        public static double EraseGapInches(S370TapeDensity density, bool successive)
        {
            if (density == S370TapeDensity.GroupCoded6250) return successive ? 3.45 : 3.75;
            return successive ? 3.6 : 4.2;
        }

        /// <summary>Nanoseconds the tape takes to move a distance at read/write speed.</summary>
        /// <param name="inches">The distance.</param>
        /// <returns>Nanoseconds.</returns>
        public long MoveNanoseconds(double inches) =>
            (long)Math.Round(inches * 1e9 / (Family == S370TapeFamily.Ibm2401 ? InchesPerSecondExact : InchesPerSecond));

        /// <summary>
        /// An IBM 2401 nine-track tape unit (A22-6866-4 Figure 12, page 9): Models 1-3 record
        /// 800 BPI NRZI, Models 4-6 1600 BPI phase encoded, and with the dual density feature
        /// also 800 BPI (page 20).
        /// </summary>
        /// <param name="model">1 to 6.</param>
        /// <param name="dualDensity">True for a Model 4, 5 or 6 with the dual density feature.</param>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm2401(int model, bool dualDensity = false)
        {
            if (model < 1 || model > 6) throw new ArgumentOutOfRangeException(nameof(model), "The 2401 has Models 1 to 6 (A22-6866-4 page 10).");
            if (dualDensity && model < 4) throw new ArgumentException("The dual density feature is for 2401 Models 4, 5 and 6 (A22-6866-4 page 20).", nameof(dualDensity));
            return new S370TapeProfile(model, dualDensity, sevenTrack: false);
        }

        /// <summary>
        /// An IBM 2401 Model 1, 2 or 3 with the seven-track read/write head (A22-6866-4 page 10;
        /// "The 7-track read/write head cannot be installed on 2401-2403 Models 4-6", Figure 24 page 27).
        /// </summary>
        /// <param name="model">1, 2 or 3.</param>
        /// <returns>The profile.</returns>
        public static S370TapeProfile Ibm2401SevenTrack(int model)
        {
            if (model < 1 || model > 3) throw new ArgumentOutOfRangeException(nameof(model), "The seven-track head is for 2401 Models 1, 2 and 3 (A22-6866-4 Figure 24, page 27).");
            return new S370TapeProfile(model, dualDensity: false, sevenTrack: true);
        }

        /// <summary>
        /// Gets a value indicating whether a 2401 records at a nine-track density: Models 1-3 800
        /// BPI only, Models 4-6 1600 BPI, and 800 BPI too with the dual density feature (A22-6866-4
        /// pages 9 and 20). A seven-track unit records no nine-track density.
        /// </summary>
        /// <param name="density">The density.</param>
        /// <returns>True when the unit has it.</returns>
        public bool Supports2401(S370TapeDensity density)
        {
            if (SevenTrack) return false;
            if (density == S370TapeDensity.Nrzi800) return Model < 4 || DualDensity;
            return density == S370TapeDensity.PhaseEncoded1600 && Model >= 4;
        }

        /// <summary>
        /// Gets the 2401 time to move one byte past the head, A22-6866-4 Figure 39 "Time/byte".
        /// </summary>
        /// <param name="ninetrackDensity">The nine-track density (ignored for a seven-track unit).</param>
        /// <param name="sevenTrackDensity">The seven-track density, 200, 556 or 800.</param>
        /// <returns>Nanoseconds per byte.</returns>
        public double NanosecondsPerByte2401(S370TapeDensity ninetrackDensity, int sevenTrackDensity)
        {
            int g = SpeedGroup;
            if (SevenTrack)
            {
                double us = sevenTrackDensity switch { 200 => MicrosecondsSeven200[g], 556 => MicrosecondsSeven556[g], _ => MicrosecondsSeven800[g] };
                return us * 1000.0;
            }

            return (ninetrackDensity == S370TapeDensity.PhaseEncoded1600 ? Microseconds1600[g] : Microseconds800[g]) * 1000.0;
        }

        /// <summary>Gets the 2401 nominal interblock gap time, Figure 39 (nine-track 16.0 / 8.0 / 5.3 ms, seven-track 20.0 / 10.0 / 6.6 ms).</summary>
        /// <returns>Nanoseconds.</returns>
        public long GapNanoseconds2401() => Ms(SevenTrack ? GapMsSeven[SpeedGroup] : GapMsNine[SpeedGroup]);

        /// <summary>Gets the 2401 load point time, Figure 39 "When writing or reading from load point, add".</summary>
        /// <param name="peControl">True on a 2803/2804 Model 2 (PE tape control), false on a Model 1 (NRZI).</param>
        /// <returns>Nanoseconds.</returns>
        public long LoadPointNanoseconds2401(bool peControl) => Ms((peControl ? LoadPointMsPe : LoadPointMsNrzi)[SpeedGroup]);

        /// <summary>
        /// Gets the 2401 forward/backward motion change time, Figure 39: "Forward/backward status
        /// change time must be added for every forward following a backward operation, every
        /// backward following a forward operation, and for every forward operation initiated at
        /// load point."
        /// </summary>
        /// <param name="peControl">True on a Model 2 (PE) tape control.</param>
        /// <param name="toBackward">True when the change is forward to backward.</param>
        /// <param name="write">Forward to backward: the operation before was a write. Backward to forward: the operation now is a write-type one.</param>
        /// <returns>Nanoseconds.</returns>
        public long MotionChangeNanoseconds2401(bool peControl, bool toBackward, bool write)
        {
            double[] row = toBackward
                ? (write ? (peControl ? ForwardToBackwardAfterWriteMsPe : ForwardToBackwardAfterWriteMsNrzi) : (peControl ? ForwardToBackwardAfterReadMsPe : ForwardToBackwardAfterReadMsNrzi))
                : (write ? (peControl ? BackwardToForwardBeforeWriteMsPe : BackwardToForwardBeforeWriteMsNrzi) : (peControl ? BackwardToForwardBeforeReadMsPe : BackwardToForwardBeforeReadMsNrzi));
            return Ms(row[SpeedGroup]);
        }

        /// <summary>
        /// Gets the 2401 Write Tape Mark time "from initiation to disconnect", Figure 39. The
        /// NRZI (Model 1) control has no 1600 BPI column ("NA").
        /// </summary>
        /// <param name="peControl">True on a Model 2 (PE) tape control.</param>
        /// <param name="density">The nine-track density (ignored for seven-track).</param>
        /// <returns>Nanoseconds.</returns>
        public long WriteTapeMarkNanoseconds2401(bool peControl, S370TapeDensity density)
        {
            int g = SpeedGroup;
            if (SevenTrack) return Ms((peControl ? WriteTapeMarkSevenTrackMsPe : WriteTapeMarkSevenTrackMsNrzi)[g]);
            if (density == S370TapeDensity.PhaseEncoded1600) return Ms(WriteTapeMark1600MsPe[g]);
            return Ms((peControl ? WriteTapeMark800MsPe : WriteTapeMark800MsNrzi)[g]);
        }

        /// <summary>Gets the 2401 Rewind-unload time of a full reel, Figure 39 (2.2 / 1.5 / 1.1 minutes).</summary>
        /// <returns>Nanoseconds.</returns>
        public long FullRewindUnloadNanoseconds2401() => (long)Math.Round(RewindUnloadFullReelMinutes2401[SpeedGroup] * 60e9);

        private static long Ms(double ms) => (long)Math.Round(ms * 1_000_000.0);
    }
}
