//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The timing values come from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/wd_fdc.cpp
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/wd_fdc.h
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{
    /// <summary>
    /// Selects how faithfully the <see cref="WD17XXFDC"/> models the real chip's
    /// timing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Instant"/> is the historical behaviour: a command completes and
    /// raises /INTRQ (or /DRQ) on the same bus cycle it was issued — zero emulated
    /// latency. This is correct for guests that always poll BUSY or take the
    /// interrupt without caring how long the seek took, and it is the fastest path
    /// (no scheduler tick is even required). It is the DEFAULT so every existing
    /// machine keeps running full-speed.
    /// </para>
    /// <para>
    /// <see cref="Accurate"/> defers /INTRQ to the emulated time the real FD179X
    /// would have produced it, derived from <see cref="FloppyTiming"/>. A machine
    /// selects this only when its guest software depends on the delay — e.g. a
    /// busy-loop that measures step time, or a driver that arms a timer and expects
    /// the interrupt to land later, not on the next instruction. Accurate mode
    /// REQUIRES the controller to be ticked by the scheduler
    /// (<c>WD17XXFDC.Clock(in SchedulerTick)</c>) so emulated time advances.
    /// </para>
    /// </remarks>
    public enum FdcTimingMode
    {
        /// <summary>Commands complete with zero emulated latency (full speed). Default.</summary>
        Instant = 0,

        /// <summary>Commands complete after the datasheet-derived delay, scheduled in emulated nanoseconds.</summary>
        Accurate = 1
    }

    /// <summary>
    /// Datasheet-derived timing oracle for the FD179X / WD279X / WD1772 family.
    /// This is the SINGLE SOURCE OF TRUTH for how long each operation takes; both
    /// the controller (when scheduling /INTRQ in <see cref="FdcTimingMode.Accurate"/>)
    /// and the timing test harness consume these values, so a passing harness test
    /// proves the chip fires at the time the spec says — and the spec values
    /// themselves are pinned by their own constant tests.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All public values are in NANOSECONDS so they compose directly with
    /// <c>SchedulerTick.EmulatedNanoseconds</c>.
    /// </para>
    /// <para>
    /// Values and source lines are taken from MAME's reference WD-FDC implementation,
    /// cross-checked against the WD179X-02 datasheet. See
    /// <c>mame/WD17XX_FDC_Timing_Analysis.md</c> and the cited
    /// <c>src/devices/machine/wd_fdc.{cpp,h}</c> line numbers next to each constant.
    /// </para>
    /// <para>
    /// IMPORTANT — split of responsibility (per the analysis doc §1): the
    /// controller owns step rate, post-seek stabilisation and head settle (the
    /// constants below). Rotational latency and the per-byte /DRQ cadence are
    /// properties of the spinning DRIVE + flux image (RPM, cell spacing, FM/MFM)
    /// and are NOT yet modelled here — the byte/revolution helpers below are
    /// first-order approximations provided for the future drive-model slice, not
    /// the flux-accurate PLL MAME uses.
    /// </para>
    /// <para>
    /// Assumed master clock: the step-rate figures assume the standard 1/2 MHz CLK
    /// for the analog FD179X / WD279X parts and the 8 MHz CLK for the digital
    /// WD1772. The 2 MHz / 8-inch variants halve the analog step rates; when that
    /// matters, extend <see cref="StepRateNs"/> with a clock-frequency parameter
    /// rather than adding a second table — keep ONE oracle.
    /// </para>
    /// </remarks>
    public static class FloppyTiming
    {
        // ----- unit helpers ------------------------------------------------
        private const long NsPerMicrosecond = 1_000L;
        private const long NsPerMillisecond = 1_000_000L;

        /// <summary>One millisecond expressed in nanoseconds (convenience for callers/tests).</summary>
        public const long Millisecond = NsPerMillisecond;

        /// <summary>One microsecond expressed in nanoseconds (convenience for callers/tests).</summary>
        public const long Microsecond = NsPerMicrosecond;

        // ----- stepping motor rates (Type I r1r0 field, values 0..3) -------
        //
        // The two low bits of a Type I command index these tables:
        //   step_times[command & 3]   (wd_fdc.cpp:409,442)
        //
        //   fd179x_step_times[4] = { 6000, 12000, 20000, 30000 } us   (wd_fdc.h:116)
        //   wd1772_step_times[4] = { 12000, 24000, 4000, 6000 } us    (wd_fdc.cpp:3098)
        //   wd_digital_step_times[4] = { 12000, 24000, 40000, 60000 } us
        //                                          (wd_fdc.h:400 — WD1770 / WD1773)
        //
        // NOTE the WD1772 REORDERS the field: indices 2 and 3 are the FAST 4/6 ms
        // rates (Atari ST fast-seek), NOT a monotone progression. Earlier drafts of
        // this file had the WD1772 values halved — corrected against MAME.
        //
        // The WD1770 (Acorn 1770 DFS/ADFS) is a THIRD distinct table: the 28-pin
        // "digital" parts step at 12 / 24 / 40 / 60 ms — same first two entries as
        // the WD1772 but SLOW (40/60) where the 1772 is fast (4/6). They are NOT
        // interchangeable, so the 1770 gets its own table rather than reusing either.
        private static readonly long[] Fd179XStepMs = { 6, 12, 20, 30 };
        private static readonly long[] Wd1772StepUs = { 12_000, 24_000, 4_000, 6_000 };
        private static readonly long[] Wd1770StepUs = { 12_000, 24_000, 40_000, 60_000 };

        // ----- post-seek stabilisation (Type I verify bit 0x04) ------------
        //
        // When a Type I command has the V (verify / head-load-after-seek) bit set,
        // the controller asserts HLD and waits a fixed 30 ms stabilisation before
        // completing, so the head is steady before the ID field is verified.
        // Chip-independent. (wd_fdc.cpp:416, 472)
        private const long PostSeekStabilisationMs = 30;

        // ----- head settle (settle_time(), Type II/III data transfer) ------
        //
        // Distinct from the Type I stabilisation above: this is the head-settle the
        // data-transfer commands apply. Default 60 ms (wd_fdc.cpp:2422); the WD1772
        // overrides it to 30 ms (wd_fdc.cpp:3119).
        private const long SettleDefaultMs = 60;
        private const long SettleWd1772Ms = 30;

        // ----- byte-cell (data-transfer) timing — APPROXIMATION -------------
        //
        // MAME does NOT use a fixed per-byte timer; bytes arrive as flux cells pass
        // the head (RPM + cell spacing + PLL). As a first-order stand-in until the
        // drive/flux model lands, we approximate the standard 5.25"/300 RPM rates:
        //   Single density (FM)  125 kbit/s -> 64 us/byte
        //   Double density (MFM) 250 kbit/s -> 32 us/byte
        // FM is exactly half the MFM rate, matching the doubled FM cell time
        // (wd_fdc.cpp:2433-2441). (analysis doc §6.5, §7)
        private const long SingleDensityByteUs = 64;
        private const long DoubleDensityByteUs = 32;

        // ----- index-bounded counts (fixed pulse counts, not times) --------
        //
        // These are COUNTS of index pulses; their wall-clock duration scales with
        // drive RPM (analysis doc §6.3, §6.6, §8.2). Provided for the future
        // drive-model slice; not yet wired into the controller.
        /// <summary>Index pulses the WD177x waits before declaring the disk up to speed (~1.2 s @300 RPM). wd_fdc.cpp:1515.</summary>
        public const int MotorSpinupIndexPulses = 6;

        /// <summary>Idle revolutions before the WD177x spins the motor down. wd_fdc.cpp:1495.</summary>
        public const int MotorSpindownIdleRevs = 8;

        /// <summary>Index pulses after motor-on before the DRIVE asserts READY. floppy.cpp:798.</summary>
        public const int DriveReadyIndexPulses = 2;

        /// <summary>Index pulses (revolutions) the controller searches for an address mark before RECORD NOT FOUND. wd_fdc.cpp:1543.</summary>
        public const int AddressMarkSearchGiveupIndexPulses = 5;

        /// <summary>
        /// Time for ONE step pulse, in nanoseconds, for the given chip and the
        /// Type I command's r1r0 stepping-rate field (0..3).
        /// </summary>
        /// <param name="chip">Concrete chip variant (selects the rate table).</param>
        /// <param name="rateIndex">The two-bit r1r0 stepping-rate field (0..3); higher bits are ignored.</param>
        /// <returns>Nanoseconds the real chip takes to issue one stepping pulse.</returns>
        public static long StepRateNs(ChipType chip, int rateIndex)
        {
            int idx = rateIndex & 0x03;     // r1r0 is a two-bit field
            if (chip == ChipType.WD1772)
                return Wd1772StepUs[idx] * NsPerMicrosecond;
            if (chip == ChipType.WD1770)
                return Wd1770StepUs[idx] * NsPerMicrosecond;
            return Fd179XStepMs[idx] * NsPerMillisecond;
        }

        /// <summary>
        /// Post-seek stabilisation delay in nanoseconds, added to a Type I command
        /// when the V (verify) bit is set. Chip-independent 30 ms.
        /// </summary>
        public static long PostSeekStabilisationNs() => PostSeekStabilisationMs * NsPerMillisecond;

        /// <summary>
        /// Head-settle time in nanoseconds for the data-transfer commands
        /// (<c>settle_time()</c>): 60 ms default, 30 ms on the WD1772.
        /// </summary>
        /// <param name="chip">Concrete chip variant.</param>
        public static long SettleTimeNs(ChipType chip)
            => (chip == ChipType.WD1772 ? SettleWd1772Ms : SettleDefaultMs) * NsPerMillisecond;

        /// <summary>
        /// Total time to complete a Type I seek/restore/step command, in
        /// nanoseconds: <paramref name="steps"/> stepping pulses plus, when the V
        /// (verify) bit is set, the 30 ms post-seek stabilisation.
        /// </summary>
        /// <remarks>
        /// Worked example from the analysis doc §6.2 — RESTORE on an FD1793 at the
        /// 12 ms step rate (command bits = 01), head at track 40, verify on:
        /// <c>40 * 12 ms + 30 ms = 510 ms</c>.
        /// </remarks>
        /// <param name="chip">Concrete chip variant.</param>
        /// <param name="rateIndex">The r1r0 stepping-rate field (0..3).</param>
        /// <param name="steps">Number of stepping pulses the command issues (0 for an in-place verify).</param>
        /// <param name="verify">True when the Type I V (verify) bit 0x04 is set.</param>
        /// <returns>Total emulated nanoseconds from command commit to /INTRQ assertion.</returns>
        public static long Type1CommandNs(ChipType chip, int rateIndex, int steps, bool verify)
        {
            long t = (steps < 0 ? 0 : steps) * StepRateNs(chip, rateIndex);
            if (verify) t += PostSeekStabilisationNs();
            return t;
        }

        /// <summary>
        /// Approximate per-byte data-transfer period in nanoseconds (drives the
        /// future /DRQ cadence). See the byte-cell note above — this is a stand-in
        /// for the flux-accurate model, not MAME's PLL.
        /// </summary>
        /// <param name="doubleDensity">True for MFM (double density), false for FM (single density).</param>
        public static long ByteTransferNs(bool doubleDensity)
            => (doubleDensity ? DoubleDensityByteUs : SingleDensityByteUs) * NsPerMicrosecond;

        /// <summary>
        /// Revolution period in nanoseconds for a given drive RPM
        /// (<c>m_rev_time = 60/RPM</c>, floppy.cpp:454). 300 RPM → 200 ms.
        /// </summary>
        /// <param name="rpm">Drive rotation speed in revolutions per minute (e.g. 300, 360).</param>
        public static long RevolutionNs(int rpm) => rpm <= 0 ? 0 : 60L * 1_000_000_000L / rpm;

        /// <summary>Index-pulse recurrence period in nanoseconds for a given RPM (one pulse per revolution on soft-sectored media).</summary>
        /// <param name="rpm">Drive rotation speed in RPM (defaults to the common 300 RPM).</param>
        public static long IndexPeriodNs(int rpm = 300) => RevolutionNs(rpm);

        /// <summary>
        /// Length of the index pulse in nanoseconds: 3.25 ms.
        /// </summary>
        /// <remarks>
        /// The pulse comes from the drive. A 3.5 inch drive gives 1 to 5.5 ms (TEAC FD-35HFN specification,
        /// section 8.3.10), and this is the middle of that. The controller needs 20 microseconds (WD177x data
        /// sheet, timing table).
        /// </remarks>
        public const long IndexPulseWidthNs = 3_250 * NsPerMicrosecond;

        /// <summary>
        /// Bytes on one turn of a double-density track: 6250.
        /// </summary>
        /// <remarks>
        /// Worked out from 250000 bits a second (WD177x data sheet, double density) and 300 turns a minute (TEAC
        /// FD-35HFN specification): 200 ms at 32 microseconds a byte.
        /// </remarks>
        public const int TrackBytesStandardDD = (int)(60 * 1_000_000L / 300 / DoubleDensityByteUs);
    }
}
